import Foundation

public struct CommandResult {
    public let status: Int32
    public let stdout: String
    public let stderr: String
    public var ok: Bool { status == 0 }

    public init(status: Int32, stdout: String, stderr: String) {
        self.status = status
        self.stdout = stdout
        self.stderr = stderr
    }

    /// Trimmed stdout+stderr, useful for one-line error reporting.
    public var combinedOutput: String {
        let text = [stdout, stderr].filter { !$0.isEmpty }.joined(separator: "\n")
        return text.trimmingCharacters(in: .whitespacesAndNewlines)
    }
}

public enum ShellError: Error, CustomStringConvertible {
    case launchFailed(String, String)
    case timedOut(String, TimeInterval)

    public var description: String {
        switch self {
        case let .launchFailed(tool, message): return "cannot run \(tool): \(message)"
        case let .timedOut(tool, seconds): return "\(tool) timed out after \(Int(seconds))s"
        }
    }
}

public enum Shell {

    /// Runs an executable without a shell, capturing stdout/stderr, with a hard timeout.
    @discardableResult
    public static func run(_ executable: String,
                           _ arguments: [String] = [],
                           environment: [String: String] = [:],
                           timeout: TimeInterval = 20) throws -> CommandResult {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: executable)
        process.arguments = arguments
        if !environment.isEmpty {
            var env = ProcessInfo.processInfo.environment
            for (key, value) in environment { env[key] = value }
            process.environment = env
        }

        let outPipe = Pipe()
        let errPipe = Pipe()
        process.standardOutput = outPipe
        process.standardError = errPipe
        process.standardInput = FileHandle.nullDevice

        let lock = NSLock()
        var outData = Data()
        var errData = Data()
        // One group for the two pipe readers so that EOF is observed before reading the buffers.
        let ioGroup = DispatchGroup()
        ioGroup.enter()
        ioGroup.enter()

        outPipe.fileHandleForReading.readabilityHandler = { handle in
            let chunk = handle.availableData
            if chunk.isEmpty {
                handle.readabilityHandler = nil
                ioGroup.leave()
            } else {
                lock.lock(); outData.append(chunk); lock.unlock()
            }
        }
        errPipe.fileHandleForReading.readabilityHandler = { handle in
            let chunk = handle.availableData
            if chunk.isEmpty {
                handle.readabilityHandler = nil
                ioGroup.leave()
            } else {
                lock.lock(); errData.append(chunk); lock.unlock()
            }
        }

        do {
            try process.run()
        } catch {
            outPipe.fileHandleForReading.readabilityHandler = nil
            errPipe.fileHandleForReading.readabilityHandler = nil
            throw ShellError.launchFailed(executable, error.localizedDescription)
        }

        let exitGroup = DispatchGroup()
        exitGroup.enter()
        DispatchQueue.global(qos: .userInitiated).async {
            process.waitUntilExit()
            exitGroup.leave()
        }

        if exitGroup.wait(timeout: .now() + timeout) == .timedOut {
            process.terminate()
            _ = exitGroup.wait(timeout: .now() + 2)
            outPipe.fileHandleForReading.readabilityHandler = nil
            errPipe.fileHandleForReading.readabilityHandler = nil
            throw ShellError.timedOut(executable, timeout)
        }

        // The process is gone; give the readers a moment to drain the remaining bytes.
        _ = ioGroup.wait(timeout: .now() + 2)
        outPipe.fileHandleForReading.readabilityHandler = nil
        errPipe.fileHandleForReading.readabilityHandler = nil

        lock.lock()
        let out = outData
        let err = errData
        lock.unlock()

        return CommandResult(
            status: process.terminationStatus,
            stdout: String(decoding: out, as: UTF8.self),
            stderr: String(decoding: err, as: UTF8.self)
        )
    }

    /// Runs a command string through `/bin/sh -c` (used for user hooks).
    @discardableResult
    public static func sh(_ command: String,
                          environment: [String: String] = [:],
                          timeout: TimeInterval = 20) throws -> CommandResult {
        try run("/bin/sh", ["-c", command], environment: environment, timeout: timeout)
    }
}

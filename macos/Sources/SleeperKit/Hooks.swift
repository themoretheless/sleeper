import Foundation

/// User-supplied shell commands executed around a mode change.
public enum Hooks {

    public static func run(_ commands: [String],
                           mode: String,
                           event: String,
                           timeout: Int,
                           report: inout Report) {
        guard !commands.isEmpty else { return }
        if report.dryRun {
            report.add("hooks-\(event)", true, "будет выполнено команд: \(commands.count)")
            return
        }

        var okCount = 0
        var failures: [String] = []
        for command in commands {
            let environment = [
                "SLEEPER_MODE": mode,
                "SLEEPER_EVENT": event,
                "SLEEPER_STATE": Paths.state.path,
                "SLEEPER_CONFIG": Paths.config.path,
            ]
            do {
                let result = try Shell.sh(command, environment: environment, timeout: TimeInterval(timeout))
                if result.ok {
                    okCount += 1
                    if !result.stdout.isEmpty {
                        Log.info("hook[\(event)] output: \(result.stdout.trimmingCharacters(in: .whitespacesAndNewlines))")
                    }
                } else {
                    failures.append("\(command) (exit \(result.status)): \(result.combinedOutput)")
                }
            } catch {
                failures.append("\(command): \(error)")
            }
        }

        if failures.isEmpty {
            report.add("hooks-\(event)", true, "выполнено: \(okCount)")
        } else {
            report.add("hooks-\(event)", false, failures.joined(separator: "; "))
        }
    }
}

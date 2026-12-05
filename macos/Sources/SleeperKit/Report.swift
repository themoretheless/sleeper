import Foundation

/// Outcome of one step of a mode change, mirrored in `status --json`.
public struct StepResult: Codable {
    public var id: String
    public var ok: Bool
    public var detail: String

    public init(id: String, ok: Bool, detail: String) {
        self.id = id
        self.ok = ok
        self.detail = detail
    }
}

/// Collects step results plus non-fatal warnings for one quiet/loud run.
public struct Report {
    public var steps: [StepResult] = []
    public var warnings: [String] = []
    public var changed = false
    public var dryRun = false
    /// Set when the command cannot do its job at all (e.g. a damaged state file): exit 1.
    public var hardError = false

    public init(dryRun: Bool = false) {
        self.dryRun = dryRun
    }

    public mutating func add(_ id: String, _ ok: Bool, _ detail: String) {
        steps.append(StepResult(id: id, ok: ok, detail: detail))
        if ok {
            Log.info("\(id): \(detail)")
        } else {
            Log.warn("\(id): \(detail)")
        }
    }

    public mutating func skipped(_ id: String, _ detail: String) {
        steps.append(StepResult(id: id, ok: true, detail: detail))
        Log.info("\(id): skipped (\(detail))")
    }

    public mutating func warn(_ message: String) {
        warnings.append(message)
        Log.warn(message)
    }

    public var ok: Bool { steps.allSatisfy(\.ok) }

    /// 0 = everything applied, 1 = hard error, 3 = partial success.
    public var exitCode: Int32 {
        if hardError { return 1 }
        return ok ? 0 : 3
    }

    public var failedSteps: [StepResult] { steps.filter { !$0.ok } }
}

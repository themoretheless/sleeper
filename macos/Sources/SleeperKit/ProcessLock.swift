import Darwin
import Foundation

/// Cross-process exclusive lock so the menu bar app, the CLI and the schedule agent
/// cannot change displays at the same time and interleave their snapshots.
public final class ProcessLock {

    private var descriptor: Int32

    public init?(path: URL, timeout: TimeInterval = 30) {
        try? Paths.ensureHome()
        descriptor = open(path.path, O_CREAT | O_RDWR, 0o644)
        guard descriptor >= 0 else { return nil }
        let deadline = Date().addingTimeInterval(timeout)
        while flock(descriptor, LOCK_EX | LOCK_NB) != 0 {
            if Date() > deadline {
                Darwin.close(descriptor)
                descriptor = -1
                return nil
            }
            usleep(50_000)
        }
    }

    /// Releases the lock. Safe to call more than once.
    public func close() {
        guard descriptor >= 0 else { return }
        flock(descriptor, LOCK_UN)
        Darwin.close(descriptor)
        descriptor = -1
    }

    // No deinit on purpose: the lock must live until `close()` is called from `defer`,
    // otherwise a temporary release by ARC would unlock too early.
}

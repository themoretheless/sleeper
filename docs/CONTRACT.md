# Sleeper — shared contract (macOS + Windows)

Both platform implementations MUST expose the same CLI surface, config schema and
state semantics. Platform-specific behaviour is allowed only where an OS API has no
equivalent (documented in the `doctor` output and README).

## 1. Binary and commands

Binary name: `sleeper` (macOS), `sleeper.exe` (Windows).

```
sleeper quiet    [--dry-run] [--json] [--force] [--no-hooks]
sleeper loud     [--dry-run] [--json] [--no-hooks] [--force]
sleeper toggle   [--dry-run] [--json]
sleeper status   [--json]
sleeper doctor   [--json]
sleeper config   [--path] [--show] [--init] [--edit]
sleeper nightshift on|off|status [--strength=0.55]   (macOS)
sleeper schedule install|remove|show
sleeper autostart enable|disable|status
sleeper version
sleeper help
```

Exit codes:

| code | meaning |
|------|---------|
| 0 | success, everything applied |
| 1 | hard error (config unreadable, state corrupt) |
| 2 | usage error (unknown command/flag) |
| 3 | partial: mode applied, but one or more steps failed (details in output) |

`quiet` is idempotent: if state already exists, it re-applies the quiet settings and
keeps the *original* snapshot (never overwrite the saved "before" values, otherwise
`loud` can no longer restore). `--force` re-snapshots anyway (documented risk).

`loud` with no state file is a no-op that exits 0 and prints "nothing to restore".
After a successful `loud` the state file is deleted. When a restore cannot complete
(a display from the snapshot is no longer connected, a DDC write fails, etc.) the
snapshot is kept and `loud` exits 3, so the restore can be retried later; `--force`
discards the snapshot anyway. A damaged state file is moved to `state.json.corrupt`
and `loud` exits 1.

`--dry-run` prints the planned actions and touches nothing (no state write).

## 2. Paths

| item | macOS | Windows |
|------|-------|---------|
| config | `~/Library/Application Support/Sleeper/config.json` | `%APPDATA%\Sleeper\config.json` |
| state | `~/Library/Application Support/Sleeper/state.json` | `%APPDATA%\Sleeper\state.json` |
| log | `.../Sleeper/sleeper.log` | `%APPDATA%\Sleeper\sleeper.log` |
| generated wallpaper | `.../Sleeper/wallpaper-<hash>.png` | `.../Sleeper/wallpaper-<hash>.bmp` |

Env override: `SLEEPER_CONFIG` (full path to config), `SLEEPER_HOME` (override the
directory for config/state/log).

Logs: append-only, rotate at 1 MB (keep one `.1` file). Format:
`2026-12-05T11:22:33Z INFO  quiet: display 1 brightness 1.0 -> 0.0`.

## 3. config.json

Unknown keys are ignored (forward compatible). All keys optional; missing → defaults.

```json
{
  "version": 1,
  "quiet": {
    "brightness": {
      "enabled": true,
      "nativeMin": 0.10,
      "ddcMinPercent": 10,
      "softwareDim": 1.0,
      "restoreDelayMs": 400
    },
    "color": {
      "enabled": false,
      "kelvin": 3400,
      "strength": 1.0
    },
    "nightshift": {
      "enabled": true,
      "strength": 0.55
    },
    "wallpaper": {
      "enabled": true,
      "color": "#141414",
      "image": null,
      "hideDesktopIcons": true
    },
    "appearance": {
      "darkMode": true,
      "reduceTransparency": true,
      "reduceMotion": true
    },
    "audio": {
      "mute": true
    },
    "keyboard": {
      "backlightOff": true
    },
    "power": {
      "enabled": false,
      "lowPowerMode": true,
      "displaySleepMinutes": 5
    },
    "hooks": {
      "enter": [],
      "exit": [],
      "timeoutSeconds": 20
    }
  },
  "hotkey": { "key": "q", "modifiers": ["control", "option", "command"] },
  "schedule": {
    "enabled": false,
    "quietAt": "23:00",
    "loudAt": "08:00",
    "days": ["mon", "tue", "wed", "thu", "fri", "sat", "sun"]
  },
  "idle": { "enabled": false, "quietAfterMinutes": 10 },
  "ui": { "notifications": true, "launchAtLogin": false }
}
```

Semantics:

- `nativeMin` / `ddcMinPercent` — hardware level. `0` is a black panel, not "dim";
  the default (`0.10` / `10`) keeps the screen readable and is the agreed floor. A config with `0` is
  accepted but reported as a warning by the config sanitiser.
- `softwareDim` — extra dimming on top of the hardware minimum, `0.05..1.0`
  (1.0 = no extra dimming). Implemented as a gamma/ramp scale, so screenshots stay
  untouched. Restored to identity on `loud`.
- `nightshift` — macOS only: toggles the system Night Shift and sets its strength,
  remembering the previous state for `loud`. Implementations without the feature
  ignore the key.
- `kelvin` — 1000..6500 warm filter implemented as per-channel gamma scaling. Off by
  default on macOS, where Night Shift is the primary warm filter.
- `wallpaper.color` — `#rrggbb`, must be a flat gray-ish colour (validated: R, G and B
  within 24 of each other, otherwise a warning is logged but applied).
- `wallpaper.image` — absolute path; overrides `color` when set.
- `power` — requires root/admin on macOS (`pmset`) and is skipped with a warning if
  not available; on Windows `powercfg` works as a normal user.
- `hooks.*` — shell command strings, executed in order, with a per-hook timeout.
  Failures never abort the mode change; they are reported as warnings.

## 4. state.json

Written atomically (`tmp` + rename) before applying changes, so a crash during `quiet`
still leaves a restorable snapshot. `loud` reads it and restores in reverse order.

```json
{
  "version": 1,
  "platform": "macos",
  "enteredAt": "2026-12-05T20:00:00Z",
  "displays": [
    {
      "id": "37D8832A-2D66-02CA-B9F7-8F30A301B230",
      "name": "Color LCD",
      "method": "native",
      "brightness": 1.0,
      "ddc": null
    },
    {
      "id": "dispext0",
      "name": "M27P6",
      "method": "ddc",
      "brightness": null,
      "ddc": { "current": 60, "max": 100 }
    }
  ],
  "softwareDim": 1.0,
  "color": { "kelvin": 6500 },
  "wallpapers": [{ "screen": "Color LCD", "url": "file:///Users/me/wall.jpg", "displayID": 1 }],
  "nightShift": { "enabled": true, "strength": 0.5 },
  "appearance": { "darkMode": false, "reduceTransparency": false, "reduceMotion": false },
  "desktopIcons": true,
  "audio": { "muted": false, "volume": 0.62 },
  "keyboard": { "backlight": 0.5, "supported": true },
  "power": { "lowPowerMode": false, "displaySleep": 10, "applied": true, "source": "-c" }
}
```

Unknown / unsupported fields are `null` and skipped on restore. `displayID` / `source`
are optional and were added later: older files decode with `null` and fall back to
matching by screen name / the current power source.

If a display listed in the state is no longer connected and it had a saved brightness
value, restore reports a failure, keeps the snapshot and exits 3: the panel keeps its
dimmed hardware state and the user can retry after reconnecting. Displays without a
saved value are skipped silently. `loud --force` discards the snapshot anyway.

## 5. `status --json`

```json
{
  "quiet": true,
  "since": "2026-12-05T20:00:00Z",
  "platform": "macos",
  "version": "1.0.0",
  "steps": [
    { "id": "brightness", "ok": true, "detail": "3 displays dimmed" },
    { "id": "power", "ok": false, "detail": "skipped: pmset requires root" }
  ]
}
```

`steps` is empty when not in quiet mode.

## 6. `doctor`

Prints a checklist (✓/!/✗) of capabilities, then a JSON object with `--json`:

- displays found (name, method: native / ddc / gamma-only, current brightness)
- DDC support (read test), native brightness support
- keyboard backlight support
- dark mode / wallpaper / audio API availability
- power control availability and whether it runs privileged
- config path, state present, last error from log

Exit code is always 0 unless the runtime is fundamentally broken (then 1).

## 7. Hooks

`enter` hooks run after all other steps succeed or fail (best-effort), `exit` hooks run
at the start of `loud` (before restoring) and again after restore finishes. Each hook is
run through the platform shell (`/bin/sh -c` / `cmd /c`), `SLEEPER_MODE=quiet|loud` and
`SLEEPER_EVENT=enter|exit|before-restore|after-restore` are exported.

## 8. Scheduling

macOS: a user `launchd` agent `com.sleeper.schedule` with `StartInterval` 300 that runs
`sleeper schedule tick`, created by `sleeper schedule install` (no admin rights). The
tick is idempotent and decides from `quietAt` / `loudAt` / `days` whether to enter or
leave quiet mode, so config edits apply without reinstalling. Transitions therefore may
happen up to 5 minutes after the configured time.

At `loudAt` the tick restores **any** quiet mode that was entered before that moment —
by the schedule, the hotkey, the menu, the URL scheme or idle. Quiet mode started after
`loudAt` is left alone until the next morning. A manual `loud` inside the window still
suppresses re-entry until the window ends.
Windows: two Task Scheduler tasks (`Sleeper Quiet`, `Sleeper Loud`) created via
`schtasks /Create` for the current user.

`schedule.days` uses lowercase 3-letter English names; empty/omitted = every day.

## 9. Autostart

macOS: a per-user LaunchAgent `com.sleeper.agent` that runs `open -a Sleeper.app` at
login (toggled from the app menu or `sleeper autostart enable`). SMAppService is not
used: one mechanism serves both the app and the CLI.
Windows: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value `Sleeper`.

## 10. UI conventions

- macOS: `LSUIElement=true` agent app, menu bar icon, hotkey from config (default
  ⌃⌥⌘Q), URL scheme `sleeper://quiet|loud|toggle|status`, notifications on failures.
- Windows: tray icon (`NotifyIcon`), same hotkey (Ctrl+Alt+Win+Q), no console window
  when started without arguments, console output attached when run from a terminal,
  URL scheme `sleeper://` via `HKCU\Software\Classes\sleeper`.

#pragma once

/// Keyboard backlight control, backed by the private CoreBrightness framework.
/// Returns -1 from sleeper_kb_brightness() when the hardware is not supported.

#ifdef __cplusplus
extern "C" {
#endif

int sleeper_kb_supported(void);
double sleeper_kb_brightness(void);
int sleeper_kb_set(double value);

#ifdef __cplusplus
}
#endif

/// Night Shift (CoreBrightness CBBlueLightClient).
/// sleeper_ns_enabled/strength return -1 when the status cannot be read.

int sleeper_ns_supported(void);
int sleeper_ns_enabled(void);
double sleeper_ns_strength(void);
int sleeper_ns_set(int enabled, double strength);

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

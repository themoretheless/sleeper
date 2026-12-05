using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Sleeper
{
    internal sealed class StateException : Exception
    {
        public StateException(string message) : base(message)
        {
        }

        public StateException(string message, Exception inner) : base(message, inner)
        {
        }
    }

    internal sealed class DdcState
    {
        public int? Current { get; set; }
        public int? Max { get; set; }
        public int? Min { get; set; }
    }

    internal sealed class DisplayState
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Method { get; set; }
        public string DeviceName { get; set; }
        public double? Brightness { get; set; }
        public DdcState Ddc { get; set; }
        public bool? DdcFallback { get; set; }
        public string GammaRamp { get; set; }
    }

    internal sealed class WallpaperState
    {
        public string Screen { get; set; }
        public string Url { get; set; }
        public string MonitorId { get; set; }
    }

    internal sealed class ColorState
    {
        public double? Kelvin { get; set; }
    }

    internal sealed class AppearanceState
    {
        public bool? DarkMode { get; set; }
        public bool? ReduceTransparency { get; set; }
        public bool? ReduceMotion { get; set; }

        public int? AppsLightTheme { get; set; }
        public int? SystemLightTheme { get; set; }
        public int? TransparencyEnabled { get; set; }
        public string MinAnimate { get; set; }
    }

    internal sealed class AudioState
    {
        public bool? Muted { get; set; }
        public double? Volume { get; set; }
    }

    internal sealed class KeyboardState
    {
        public double? Backlight { get; set; }
        public bool? Supported { get; set; }
    }

    internal sealed class PowerState
    {
        public bool? LowPowerMode { get; set; }
        public int? DisplaySleep { get; set; }
        public bool? Applied { get; set; }
        public string SchemeGuid { get; set; }
        public int? AcTimeoutSeconds { get; set; }
    }

    internal sealed class StepRecord
    {
        public string Id { get; set; }
        public bool Ok { get; set; }
        public string Detail { get; set; }
    }

    internal sealed class State
    {
        public int Version { get; set; } = 1;
        public string Platform { get; set; } = AppInfo.Platform;
        public string EnteredAt { get; set; }
        public List<DisplayState> Displays { get; set; } = new List<DisplayState>();
        public double? SoftwareDim { get; set; }
        public ColorState Color { get; set; } = new ColorState();
        public List<WallpaperState> Wallpapers { get; set; } = new List<WallpaperState>();
        public AppearanceState Appearance { get; set; }
        public bool? DesktopIcons { get; set; }
        public AudioState Audio { get; set; }
        public KeyboardState Keyboard { get; set; }
        public PowerState Power { get; set; }
        public int? WallpaperPosition { get; set; }
        public List<StepRecord> Steps { get; set; } = new List<StepRecord>();

        public static bool Exists
        {
            get { return File.Exists(Paths.StateFile); }
        }

        public static State Load()
        {
            bool ignored;
            return Load(true, out ignored);
        }

        public static State Load(bool quarantineCorrupt)
        {
            bool ignored;
            return Load(quarantineCorrupt, out ignored);
        }

        public static State Load(out bool wasCorrupt)
        {
            return Load(true, out wasCorrupt);
        }

        public static State Load(bool quarantineCorrupt, out bool wasCorrupt)
        {
            wasCorrupt = false;
            if (!File.Exists(Paths.StateFile))
            {
                return null;
            }

            string text;
            try
            {
                // Allow concurrent replacement/deletion: the tray timer reads state
                // periodically while another process may be finishing a restore.
                using (var stream = new FileStream(Paths.StateFile, FileMode.Open, FileAccess.Read,
                           FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                {
                    text = reader.ReadToEnd();
                }
            }
            catch (Exception ex)
            {
                throw new StateException("не удалось прочитать " + Paths.StateFile + ": " + ex.Message, ex);
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                if (!quarantineCorrupt)
                {
                    throw new StateException("state.json пуст; исправьте или удалите его (--dry-run не меняет файлы)");
                }

                return QuarantineCorruptState("файл состояния пуст", out wasCorrupt);
            }

            try
            {
                return FromJson(text);
            }
            catch (Exception ex)
            {
                if (!quarantineCorrupt)
                {
                    throw new StateException("state.json повреждён: " + ex.Message +
                                             " (--dry-run не меняет файлы)", ex);
                }

                return QuarantineCorruptState("некорректный state.json: " + ex.Message, out wasCorrupt);
            }
        }

        private static State QuarantineCorruptState(string reason, out bool wasCorrupt)
        {
            wasCorrupt = false;
            string corruptPath = Paths.StateFile + ".corrupt";
            try
            {
                if (File.Exists(corruptPath))
                {
                    File.Delete(corruptPath);
                }

                File.Move(Paths.StateFile, corruptPath);
            }
            catch (Exception ex)
            {
                throw new StateException("state.json повреждён (" + reason + "), но переместить его в " +
                                         corruptPath + " не удалось: " + ex.Message, ex);
            }

            wasCorrupt = true;
            Log.Warn("state.json is corrupt; moved to " + corruptPath + ": " + reason);
            return null;
        }

        public static State FromJson(string text)
        {
            Dictionary<string, object> root = Json.ParseObject(text);
            var state = new State
            {
                Version = Json.GetInt(root, "version", 1),
                Platform = Json.GetString(root, "platform", null),
                EnteredAt = Json.GetString(root, "enteredAt", null),
                SoftwareDim = Json.GetNullableDouble(root, "softwareDim"),
                DesktopIcons = Json.GetNullableBool(root, "desktopIcons"),
                WallpaperPosition = Json.GetNullableInt(root, "wallpaperPosition")
            };

            Dictionary<string, object> color = Json.GetObject(root, "color");
            if (color != null)
            {
                state.Color = new ColorState { Kelvin = Json.GetNullableDouble(color, "kelvin") };
            }

            List<object> displays = Json.GetArray(root, "displays");
            if (displays != null)
            {
                foreach (object item in displays)
                {
                    var displayObject = item as Dictionary<string, object>;
                    if (displayObject == null)
                    {
                        continue;
                    }

                    var display = new DisplayState
                    {
                        Id = Json.GetString(displayObject, "id", null),
                        Name = Json.GetString(displayObject, "name", null),
                        Method = Json.GetString(displayObject, "method", null),
                        DeviceName = Json.GetString(displayObject, "deviceName", null),
                        Brightness = Json.GetNullableDouble(displayObject, "brightness"),
                        DdcFallback = Json.GetNullableBool(displayObject, "ddcFallback"),
                        GammaRamp = Json.GetString(displayObject, "gammaRamp", null)
                    };

                    Dictionary<string, object> ddc = Json.GetObject(displayObject, "ddc");
                    if (ddc != null)
                    {
                        display.Ddc = new DdcState
                        {
                            Current = Json.GetNullableInt(ddc, "current"),
                            Max = Json.GetNullableInt(ddc, "max"),
                            Min = Json.GetNullableInt(ddc, "min")
                        };
                    }

                    if (!string.IsNullOrEmpty(display.Id) || !string.IsNullOrEmpty(display.DeviceName))
                    {
                        state.Displays.Add(display);
                    }
                }
            }

            List<object> wallpapers = Json.GetArray(root, "wallpapers");
            if (wallpapers != null)
            {
                foreach (object item in wallpapers)
                {
                    var wallpaperObject = item as Dictionary<string, object>;
                    if (wallpaperObject == null)
                    {
                        continue;
                    }

                    state.Wallpapers.Add(new WallpaperState
                    {
                        Screen = Json.GetString(wallpaperObject, "screen", null),
                        Url = Json.GetString(wallpaperObject, "url", null),
                        MonitorId = Json.GetString(wallpaperObject, "monitorId", null)
                    });
                }
            }

            Dictionary<string, object> appearance = Json.GetObject(root, "appearance");
            if (appearance != null)
            {
                state.Appearance = new AppearanceState
                {
                    DarkMode = Json.GetNullableBool(appearance, "darkMode"),
                    ReduceTransparency = Json.GetNullableBool(appearance, "reduceTransparency"),
                    ReduceMotion = Json.GetNullableBool(appearance, "reduceMotion"),
                    AppsLightTheme = Json.GetNullableInt(appearance, "appsLightTheme"),
                    SystemLightTheme = Json.GetNullableInt(appearance, "systemLightTheme"),
                    TransparencyEnabled = Json.GetNullableInt(appearance, "transparencyEnabled"),
                    MinAnimate = Json.GetString(appearance, "minAnimate", null)
                };
            }

            Dictionary<string, object> audio = Json.GetObject(root, "audio");
            if (audio != null)
            {
                state.Audio = new AudioState
                {
                    Muted = Json.GetNullableBool(audio, "muted"),
                    Volume = Json.GetNullableDouble(audio, "volume")
                };
            }

            Dictionary<string, object> keyboard = Json.GetObject(root, "keyboard");
            if (keyboard != null)
            {
                state.Keyboard = new KeyboardState
                {
                    Backlight = Json.GetNullableDouble(keyboard, "backlight"),
                    Supported = Json.GetNullableBool(keyboard, "supported")
                };
            }

            Dictionary<string, object> power = Json.GetObject(root, "power");
            if (power != null)
            {
                state.Power = new PowerState
                {
                    LowPowerMode = Json.GetNullableBool(power, "lowPowerMode"),
                    DisplaySleep = Json.GetNullableInt(power, "displaySleep"),
                    Applied = Json.GetNullableBool(power, "applied"),
                    SchemeGuid = Json.GetString(power, "schemeGuid", null),
                    AcTimeoutSeconds = Json.GetNullableInt(power, "acTimeoutSeconds")
                };
            }

            List<object> steps = Json.GetArray(root, "steps");
            if (steps != null)
            {
                foreach (object item in steps)
                {
                    var stepObject = item as Dictionary<string, object>;
                    if (stepObject == null)
                    {
                        continue;
                    }

                    state.Steps.Add(new StepRecord
                    {
                        Id = Json.GetString(stepObject, "id", null),
                        Ok = Json.GetBool(stepObject, "ok", false),
                        Detail = Json.GetString(stepObject, "detail", null)
                    });
                }
            }

            if (string.IsNullOrEmpty(state.Platform))
            {
                state.Platform = AppInfo.Platform;
            }

            if (string.IsNullOrEmpty(state.EnteredAt) && state.Version > 0)
            {
                Log.Warn("state.json has no enteredAt value");
            }

            return state;
        }

        public string ToJson()
        {
            var root = new Dictionary<string, object>
            {
                ["version"] = Version,
                ["platform"] = Platform,
                ["enteredAt"] = EnteredAt
            };

            var displays = new List<object>();
            foreach (DisplayState display in Displays)
            {
                var item = new Dictionary<string, object>
                {
                    ["id"] = display.Id,
                    ["name"] = display.Name,
                    ["method"] = display.Method,
                    ["brightness"] = display.Brightness,
                    ["ddc"] = display.Ddc == null
                        ? null
                        : new Dictionary<string, object>
                        {
                            ["current"] = display.Ddc.Current,
                            ["max"] = display.Ddc.Max,
                            ["min"] = display.Ddc.Min
                        }
                };

                if (!string.IsNullOrEmpty(display.DeviceName))
                {
                    item["deviceName"] = display.DeviceName;
                }

                if (display.DdcFallback.HasValue)
                {
                    item["ddcFallback"] = display.DdcFallback.Value;
                }

                if (!string.IsNullOrEmpty(display.GammaRamp))
                {
                    item["gammaRamp"] = display.GammaRamp;
                }

                displays.Add(item);
            }

            root["displays"] = displays;
            root["softwareDim"] = SoftwareDim;
            root["color"] = new Dictionary<string, object>
            {
                ["kelvin"] = Color != null ? Color.Kelvin : null
            };

            var wallpapers = new List<object>();
            foreach (WallpaperState wallpaper in Wallpapers)
            {
                var item = new Dictionary<string, object>
                {
                    ["screen"] = wallpaper.Screen,
                    ["url"] = wallpaper.Url
                };
                if (!string.IsNullOrEmpty(wallpaper.MonitorId))
                {
                    item["monitorId"] = wallpaper.MonitorId;
                }

                wallpapers.Add(item);
            }

            root["wallpapers"] = wallpapers;

            if (Appearance != null)
            {
                var appearance = new Dictionary<string, object>
                {
                    ["darkMode"] = Appearance.DarkMode,
                    ["reduceTransparency"] = Appearance.ReduceTransparency,
                    ["reduceMotion"] = Appearance.ReduceMotion
                };
                if (Appearance.AppsLightTheme.HasValue)
                {
                    appearance["appsLightTheme"] = Appearance.AppsLightTheme.Value;
                }

                if (Appearance.SystemLightTheme.HasValue)
                {
                    appearance["systemLightTheme"] = Appearance.SystemLightTheme.Value;
                }

                if (Appearance.TransparencyEnabled.HasValue)
                {
                    appearance["transparencyEnabled"] = Appearance.TransparencyEnabled.Value;
                }

                if (Appearance.MinAnimate != null)
                {
                    appearance["minAnimate"] = Appearance.MinAnimate;
                }

                root["appearance"] = appearance;
            }
            else
            {
                root["appearance"] = null;
            }

            root["desktopIcons"] = DesktopIcons;
            root["audio"] = Audio == null
                ? null
                : new Dictionary<string, object>
                {
                    ["muted"] = Audio.Muted,
                    ["volume"] = Audio.Volume
                };
            root["keyboard"] = Keyboard == null
                ? null
                : new Dictionary<string, object>
                {
                    ["backlight"] = Keyboard.Backlight,
                    ["supported"] = Keyboard.Supported
                };
            root["power"] = Power == null
                ? null
                : new Dictionary<string, object>
                {
                    ["lowPowerMode"] = Power.LowPowerMode,
                    ["displaySleep"] = Power.DisplaySleep,
                    ["applied"] = Power.Applied,
                    ["schemeGuid"] = Power.SchemeGuid,
                    ["acTimeoutSeconds"] = Power.AcTimeoutSeconds
                };

            if (WallpaperPosition.HasValue)
            {
                root["wallpaperPosition"] = WallpaperPosition.Value;
            }

            var steps = new List<object>();
            foreach (StepRecord step in Steps)
            {
                steps.Add(new Dictionary<string, object>
                {
                    ["id"] = step.Id,
                    ["ok"] = step.Ok,
                    ["detail"] = step.Detail
                });
            }

            root["steps"] = steps;

            return Json.Serialize(root);
        }

        public void Save()
        {
            try
            {
                Paths.EnsureStateDirectory();
                FileUtil.WriteAtomic(Paths.StateFile, ToJson());
            }
            catch (Exception ex)
            {
                throw new StateException("не удалось сохранить " + Paths.StateFile + ": " + ex.Message, ex);
            }
        }

        public static void Delete()
        {
            try
            {
                if (File.Exists(Paths.StateFile))
                {
                    File.Delete(Paths.StateFile);
                }
            }
            catch (Exception ex)
            {
                throw new StateException("не удалось удалить " + Paths.StateFile + ": " + ex.Message, ex);
            }
        }

        public string EnteredAtLocal
        {
            get { return TimeUtil.LocalDisplay(EnteredAt); }
        }

        public static int MinutesFromSeconds(int seconds)
        {
            if (seconds <= 0)
            {
                return 0;
            }

            return (int)Math.Ceiling(seconds / 60.0);
        }

        public static int SecondsFromMinutes(int minutes)
        {
            if (minutes <= 0)
            {
                return 0;
            }

            return checked(minutes * 60);
        }

        public static string FormatPowerMinutes(int? seconds)
        {
            if (!seconds.HasValue)
            {
                return "неизвестно";
            }

            int minutes = MinutesFromSeconds(seconds.Value);
            if (minutes == 0)
            {
                return "никогда";
            }

            return minutes.ToString(CultureInfo.InvariantCulture) + " мин";
        }
    }
}

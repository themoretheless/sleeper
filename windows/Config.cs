using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Sleeper
{
    internal sealed class ConfigException : Exception
    {
        public ConfigException(string message) : base(message)
        {
        }

        public ConfigException(string message, Exception inner) : base(message, inner)
        {
        }
    }

    internal sealed class BrightnessConfig
    {
        public bool Enabled { get; set; } = true;
        public double NativeMin { get; set; } = 0.10;
        public int DdcMinPercent { get; set; } = 10;
        public double SoftwareDim { get; set; } = 1.0;
        public int RestoreDelayMs { get; set; } = 400;
    }

    internal sealed class ColorConfig
    {
        public bool Enabled { get; set; } = true;
        public int Kelvin { get; set; } = 3400;
        public double Strength { get; set; } = 1.0;
    }

    internal sealed class WallpaperConfig
    {
        public bool Enabled { get; set; } = true;
        public string Color { get; set; } = "#141414";
        public string Image { get; set; }
        public bool HideDesktopIcons { get; set; } = true;
    }

    internal sealed class AppearanceConfig
    {
        public bool DarkMode { get; set; } = true;
        public bool ReduceTransparency { get; set; } = true;
        public bool ReduceMotion { get; set; } = true;
    }

    internal sealed class AudioConfig
    {
        public bool Mute { get; set; } = true;
    }

    internal sealed class KeyboardConfig
    {
        public bool BacklightOff { get; set; } = true;
    }

    internal sealed class PowerConfig
    {
        public bool Enabled { get; set; } = false;
        public bool LowPowerMode { get; set; } = true;
        public int DisplaySleepMinutes { get; set; } = 5;
    }

    internal sealed class HooksConfig
    {
        public List<string> Enter { get; set; } = new List<string>();
        public List<string> Exit { get; set; } = new List<string>();
        public int TimeoutSeconds { get; set; } = 20;
    }

    internal sealed class QuietConfig
    {
        public BrightnessConfig Brightness { get; set; } = new BrightnessConfig();
        public ColorConfig Color { get; set; } = new ColorConfig();
        public WallpaperConfig Wallpaper { get; set; } = new WallpaperConfig();
        public AppearanceConfig Appearance { get; set; } = new AppearanceConfig();
        public AudioConfig Audio { get; set; } = new AudioConfig();
        public KeyboardConfig Keyboard { get; set; } = new KeyboardConfig();
        public PowerConfig Power { get; set; } = new PowerConfig();
        public HooksConfig Hooks { get; set; } = new HooksConfig();
    }

    internal sealed class HotkeyConfig
    {
        public string Key { get; set; } = "q";
        public List<string> Modifiers { get; set; } = new List<string> { "control", "option", "command" };
    }

    internal sealed class ScheduleConfig
    {
        public bool Enabled { get; set; } = false;
        public string QuietAt { get; set; } = "23:00";
        public string LoudAt { get; set; } = "08:00";
        public List<string> Days { get; set; } = new List<string>
        {
            "mon", "tue", "wed", "thu", "fri", "sat", "sun"
        };
    }

    internal sealed class IdleConfig
    {
        public bool Enabled { get; set; } = false;
        public int QuietAfterMinutes { get; set; } = 10;
    }

    internal sealed class UiConfig
    {
        public bool Notifications { get; set; } = true;
        public bool LaunchAtLogin { get; set; } = false;
    }

    internal sealed class Config
    {
        private static readonly string[] ValidDays = { "mon", "tue", "wed", "thu", "fri", "sat", "sun" };
        private static readonly Regex TimePattern = new Regex(@"^([01]?\d|2[0-3]):([0-5]\d)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex ColorPattern = new Regex(@"^#[0-9a-fA-F]{6}$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public int Version { get; set; } = 1;
        public QuietConfig Quiet { get; set; } = new QuietConfig();
        public HotkeyConfig Hotkey { get; set; } = new HotkeyConfig();
        public ScheduleConfig Schedule { get; set; } = new ScheduleConfig();
        public IdleConfig Idle { get; set; } = new IdleConfig();
        public UiConfig Ui { get; set; } = new UiConfig();

        public static bool Exists
        {
            get { return File.Exists(Paths.ConfigFile); }
        }

        public static Config Defaults()
        {
            return new Config();
        }

        public static Config Load(List<string> warnings = null)
        {
            if (!File.Exists(Paths.ConfigFile))
            {
                Config defaults = Defaults();
                defaults.Validate(warnings);
                return defaults;
            }

            string text;
            try
            {
                text = File.ReadAllText(Paths.ConfigFile);
            }
            catch (Exception ex)
            {
                throw new ConfigException("не удалось прочитать файл конфигурации " + Paths.ConfigFile, ex);
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                if (warnings != null)
                {
                    warnings.Add("файл конфигурации пуст, используются значения по умолчанию");
                }

                Config defaults = Defaults();
                defaults.Validate(warnings);
                return defaults;
            }

            try
            {
                return FromJson(text, warnings);
            }
            catch (JsonException ex)
            {
                throw new ConfigException("некорректный JSON в " + Paths.ConfigFile + ": " + ex.Message, ex);
            }
        }

        public static Config FromJson(string text, List<string> warnings = null)
        {
            Dictionary<string, object> root = Json.ParseObject(text);
            var config = new Config();

            config.Version = Json.GetInt(root, "version", config.Version);
            if (config.Version != 1 && warnings != null)
            {
                warnings.Add("неизвестная версия конфигурации " + config.Version + ", известные ключи прочитаны");
            }

            Dictionary<string, object> quiet = Json.GetObject(root, "quiet");
            if (quiet != null)
            {
                Dictionary<string, object> brightness = Json.GetObject(quiet, "brightness");
                if (brightness != null)
                {
                    config.Quiet.Brightness.Enabled = Json.GetBool(brightness, "enabled",
                        config.Quiet.Brightness.Enabled);
                    config.Quiet.Brightness.NativeMin = Json.GetDouble(brightness, "nativeMin",
                        config.Quiet.Brightness.NativeMin);
                    config.Quiet.Brightness.DdcMinPercent = Json.GetInt(brightness, "ddcMinPercent",
                        config.Quiet.Brightness.DdcMinPercent);
                    config.Quiet.Brightness.SoftwareDim = Json.GetDouble(brightness, "softwareDim",
                        config.Quiet.Brightness.SoftwareDim);
                    config.Quiet.Brightness.RestoreDelayMs = Json.GetInt(brightness, "restoreDelayMs",
                        config.Quiet.Brightness.RestoreDelayMs);
                }

                Dictionary<string, object> color = Json.GetObject(quiet, "color");
                if (color != null)
                {
                    config.Quiet.Color.Enabled = Json.GetBool(color, "enabled", config.Quiet.Color.Enabled);
                    config.Quiet.Color.Kelvin = Json.GetInt(color, "kelvin", config.Quiet.Color.Kelvin);
                    config.Quiet.Color.Strength = Json.GetDouble(color, "strength", config.Quiet.Color.Strength);
                }

                Dictionary<string, object> wallpaper = Json.GetObject(quiet, "wallpaper");
                if (wallpaper != null)
                {
                    config.Quiet.Wallpaper.Enabled = Json.GetBool(wallpaper, "enabled",
                        config.Quiet.Wallpaper.Enabled);
                    config.Quiet.Wallpaper.Color = Json.GetString(wallpaper, "color",
                        config.Quiet.Wallpaper.Color);
                    config.Quiet.Wallpaper.Image = Json.GetString(wallpaper, "image", null);
                    config.Quiet.Wallpaper.HideDesktopIcons = Json.GetBool(wallpaper, "hideDesktopIcons",
                        config.Quiet.Wallpaper.HideDesktopIcons);
                }

                Dictionary<string, object> appearance = Json.GetObject(quiet, "appearance");
                if (appearance != null)
                {
                    config.Quiet.Appearance.DarkMode = Json.GetBool(appearance, "darkMode",
                        config.Quiet.Appearance.DarkMode);
                    config.Quiet.Appearance.ReduceTransparency = Json.GetBool(appearance, "reduceTransparency",
                        config.Quiet.Appearance.ReduceTransparency);
                    config.Quiet.Appearance.ReduceMotion = Json.GetBool(appearance, "reduceMotion",
                        config.Quiet.Appearance.ReduceMotion);
                }

                Dictionary<string, object> audio = Json.GetObject(quiet, "audio");
                if (audio != null)
                {
                    config.Quiet.Audio.Mute = Json.GetBool(audio, "mute", config.Quiet.Audio.Mute);
                }

                Dictionary<string, object> keyboard = Json.GetObject(quiet, "keyboard");
                if (keyboard != null)
                {
                    config.Quiet.Keyboard.BacklightOff = Json.GetBool(keyboard, "backlightOff",
                        config.Quiet.Keyboard.BacklightOff);
                }

                Dictionary<string, object> power = Json.GetObject(quiet, "power");
                if (power != null)
                {
                    config.Quiet.Power.Enabled = Json.GetBool(power, "enabled", config.Quiet.Power.Enabled);
                    config.Quiet.Power.LowPowerMode = Json.GetBool(power, "lowPowerMode",
                        config.Quiet.Power.LowPowerMode);
                    config.Quiet.Power.DisplaySleepMinutes = Json.GetInt(power, "displaySleepMinutes",
                        config.Quiet.Power.DisplaySleepMinutes);
                }

                Dictionary<string, object> hooks = Json.GetObject(quiet, "hooks");
                if (hooks != null)
                {
                    config.Quiet.Hooks = new HooksConfig
                    {
                        Enter = ReadStringList(hooks, "enter", warnings, "quiet.hooks.enter"),
                        Exit = ReadStringList(hooks, "exit", warnings, "quiet.hooks.exit"),
                        TimeoutSeconds = Json.GetInt(hooks, "timeoutSeconds",
                            config.Quiet.Hooks.TimeoutSeconds)
                    };
                }
            }

            Dictionary<string, object> hotkey = Json.GetObject(root, "hotkey");
            if (hotkey != null)
            {
                config.Hotkey.Key = Json.GetString(hotkey, "key", config.Hotkey.Key);
                List<string> modifiers = ReadStringList(hotkey, "modifiers", warnings, "hotkey.modifiers");
                if (modifiers != null && modifiers.Count > 0)
                {
                    config.Hotkey.Modifiers = modifiers;
                }
            }

            Dictionary<string, object> schedule = Json.GetObject(root, "schedule");
            if (schedule != null)
            {
                config.Schedule.Enabled = Json.GetBool(schedule, "enabled", config.Schedule.Enabled);
                config.Schedule.QuietAt = Json.GetString(schedule, "quietAt", config.Schedule.QuietAt);
                config.Schedule.LoudAt = Json.GetString(schedule, "loudAt", config.Schedule.LoudAt);
                List<string> days = ReadStringList(schedule, "days", warnings, "schedule.days");
                if (days != null)
                {
                    config.Schedule.Days = days;
                }
            }

            Dictionary<string, object> idle = Json.GetObject(root, "idle");
            if (idle != null)
            {
                config.Idle.Enabled = Json.GetBool(idle, "enabled", config.Idle.Enabled);
                config.Idle.QuietAfterMinutes = Json.GetInt(idle, "quietAfterMinutes",
                    config.Idle.QuietAfterMinutes);
            }

            Dictionary<string, object> ui = Json.GetObject(root, "ui");
            if (ui != null)
            {
                config.Ui.Notifications = Json.GetBool(ui, "notifications", config.Ui.Notifications);
                config.Ui.LaunchAtLogin = Json.GetBool(ui, "launchAtLogin", config.Ui.LaunchAtLogin);
            }

            config.Validate(warnings);
            return config;
        }

        public List<string> Validate(List<string> warnings = null)
        {
            List<string> target = warnings ?? new List<string>();

            Quiet.Brightness.NativeMin = ClampDouble(Quiet.Brightness.NativeMin, 0.0, 1.0,
                "quiet.brightness.nativeMin", target);
            Quiet.Brightness.DdcMinPercent = ClampInt(Quiet.Brightness.DdcMinPercent, 0, 100,
                "quiet.brightness.ddcMinPercent", target);
            Quiet.Brightness.SoftwareDim = ClampDouble(Quiet.Brightness.SoftwareDim, 0.05, 1.0,
                "quiet.brightness.softwareDim", target);
            Quiet.Brightness.RestoreDelayMs = ClampInt(Quiet.Brightness.RestoreDelayMs, 0, 5000,
                "quiet.brightness.restoreDelayMs", target);
            Quiet.Color.Kelvin = ClampInt(Quiet.Color.Kelvin, 1000, 6500, "quiet.color.kelvin", target);
            Quiet.Color.Strength = ClampDouble(Quiet.Color.Strength, 0.0, 1.0, "quiet.color.strength", target);
            Quiet.Hooks.TimeoutSeconds = ClampInt(Quiet.Hooks.TimeoutSeconds, 1, 600,
                "quiet.hooks.timeoutSeconds", target);
            Quiet.Power.DisplaySleepMinutes = ClampInt(Quiet.Power.DisplaySleepMinutes, 0, 1440,
                "quiet.power.displaySleepMinutes", target);
            Idle.QuietAfterMinutes = ClampInt(Idle.QuietAfterMinutes, 1, 1440,
                "idle.quietAfterMinutes", target);

            if (string.IsNullOrWhiteSpace(Quiet.Wallpaper.Color) ||
                !ColorPattern.IsMatch(Quiet.Wallpaper.Color.Trim()))
            {
                target.Add("wallpaper.color должен быть в формате #rrggbb, используется #141414");
                Quiet.Wallpaper.Color = "#141414";
            }
            else
            {
                Quiet.Wallpaper.Color = Quiet.Wallpaper.Color.Trim().ToLowerInvariant();
                int red = int.Parse(Quiet.Wallpaper.Color.Substring(1, 2), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture);
                int green = int.Parse(Quiet.Wallpaper.Color.Substring(3, 2), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture);
                int blue = int.Parse(Quiet.Wallpaper.Color.Substring(5, 2), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture);
                int max = Math.Max(red, Math.Max(green, blue));
                int min = Math.Min(red, Math.Min(green, blue));
                if (max - min > 24)
                {
                    target.Add("wallpaper.color не является серым (R/G/B различаются более чем на 24), " +
                               "значение всё равно будет применено");
                }
            }

            if (!string.IsNullOrWhiteSpace(Quiet.Wallpaper.Image))
            {
                string image = Quiet.Wallpaper.Image.Trim();
                if (!Path.IsPathRooted(image))
                {
                    target.Add("wallpaper.image должен быть абсолютным путём, значение проигнорировано");
                    Quiet.Wallpaper.Image = null;
                }
                else
                {
                    Quiet.Wallpaper.Image = image;
                }
            }
            else
            {
                Quiet.Wallpaper.Image = null;
            }

            Schedule.QuietAt = NormalizeTime(Schedule.QuietAt, "23:00", "schedule.quietAt", target);
            Schedule.LoudAt = NormalizeTime(Schedule.LoudAt, "08:00", "schedule.loudAt", target);
            if (Schedule.QuietAt == Schedule.LoudAt)
            {
                target.Add("schedule.quietAt и schedule.loudAt совпадают");
            }

            if (Schedule.Days == null)
            {
                Schedule.Days = new List<string>();
            }

            var normalizedDays = new List<string>();
            foreach (string day in Schedule.Days)
            {
                string normalized = (day ?? string.Empty).Trim().ToLowerInvariant();
                if (normalized.Length == 0)
                {
                    continue;
                }

                if (Array.IndexOf(ValidDays, normalized) >= 0)
                {
                    if (!normalizedDays.Contains(normalized))
                    {
                        normalizedDays.Add(normalized);
                    }
                }
                else
                {
                    target.Add("неизвестный день недели в schedule.days: " + day + " (пропущен)");
                }
            }

            Schedule.Days = normalizedDays;

            if (Hotkey.Modifiers == null)
            {
                Hotkey.Modifiers = new List<string>();
            }

            if (string.IsNullOrWhiteSpace(Hotkey.Key))
            {
                target.Add("hotkey.key пуст, используется q");
                Hotkey.Key = "q";
            }
            else
            {
                Hotkey.Key = Hotkey.Key.Trim();
            }

            var modifiers = new List<string>();
            foreach (string modifier in Hotkey.Modifiers)
            {
                string normalized = (modifier ?? string.Empty).Trim().ToLowerInvariant();
                if (normalized.Length == 0)
                {
                    continue;
                }

                if (normalized == "control" || normalized == "ctrl" || normalized == "option" ||
                    normalized == "alt" || normalized == "command" || normalized == "cmd" ||
                    normalized == "win" || normalized == "windows" || normalized == "shift")
                {
                    if (!modifiers.Contains(normalized))
                    {
                        modifiers.Add(normalized);
                    }
                }
                else
                {
                    target.Add("неизвестный модификатор hotkey.modifiers: " + modifier + " (пропущен)");
                }
            }

            if (modifiers.Count == 0)
            {
                modifiers.Add("control");
                modifiers.Add("option");
                modifiers.Add("command");
                target.Add("hotkey.modifiers пуст или содержит только неизвестные значения; " +
                           "используются control+option+command");
            }

            Hotkey.Modifiers = modifiers;

            if (Quiet.Hooks.Enter == null)
            {
                Quiet.Hooks.Enter = new List<string>();
            }

            if (Quiet.Hooks.Exit == null)
            {
                Quiet.Hooks.Exit = new List<string>();
            }

            if (Version <= 0)
            {
                Version = 1;
            }

            return target;
        }

        public Dictionary<string, object> ToDictionary()
        {
            var root = new Dictionary<string, object>
            {
                ["version"] = Version,
                ["quiet"] = new Dictionary<string, object>
                {
                    ["brightness"] = new Dictionary<string, object>
                    {
                        ["enabled"] = Quiet.Brightness.Enabled,
                        ["nativeMin"] = Quiet.Brightness.NativeMin,
                        ["ddcMinPercent"] = Quiet.Brightness.DdcMinPercent,
                        ["softwareDim"] = Quiet.Brightness.SoftwareDim,
                        ["restoreDelayMs"] = Quiet.Brightness.RestoreDelayMs
                    },
                    ["color"] = new Dictionary<string, object>
                    {
                        ["enabled"] = Quiet.Color.Enabled,
                        ["kelvin"] = Quiet.Color.Kelvin,
                        ["strength"] = Quiet.Color.Strength
                    },
                    ["wallpaper"] = new Dictionary<string, object>
                    {
                        ["enabled"] = Quiet.Wallpaper.Enabled,
                        ["color"] = Quiet.Wallpaper.Color,
                        ["image"] = Quiet.Wallpaper.Image,
                        ["hideDesktopIcons"] = Quiet.Wallpaper.HideDesktopIcons
                    },
                    ["appearance"] = new Dictionary<string, object>
                    {
                        ["darkMode"] = Quiet.Appearance.DarkMode,
                        ["reduceTransparency"] = Quiet.Appearance.ReduceTransparency,
                        ["reduceMotion"] = Quiet.Appearance.ReduceMotion
                    },
                    ["audio"] = new Dictionary<string, object>
                    {
                        ["mute"] = Quiet.Audio.Mute
                    },
                    ["keyboard"] = new Dictionary<string, object>
                    {
                        ["backlightOff"] = Quiet.Keyboard.BacklightOff
                    },
                    ["power"] = new Dictionary<string, object>
                    {
                        ["enabled"] = Quiet.Power.Enabled,
                        ["lowPowerMode"] = Quiet.Power.LowPowerMode,
                        ["displaySleepMinutes"] = Quiet.Power.DisplaySleepMinutes
                    },
                    ["hooks"] = new Dictionary<string, object>
                    {
                        ["enter"] = Quiet.Hooks.Enter,
                        ["exit"] = Quiet.Hooks.Exit,
                        ["timeoutSeconds"] = Quiet.Hooks.TimeoutSeconds
                    }
                },
                ["hotkey"] = new Dictionary<string, object>
                {
                    ["key"] = Hotkey.Key,
                    ["modifiers"] = Hotkey.Modifiers
                },
                ["schedule"] = new Dictionary<string, object>
                {
                    ["enabled"] = Schedule.Enabled,
                    ["quietAt"] = Schedule.QuietAt,
                    ["loudAt"] = Schedule.LoudAt,
                    ["days"] = Schedule.Days
                },
                ["idle"] = new Dictionary<string, object>
                {
                    ["enabled"] = Idle.Enabled,
                    ["quietAfterMinutes"] = Idle.QuietAfterMinutes
                },
                ["ui"] = new Dictionary<string, object>
                {
                    ["notifications"] = Ui.Notifications,
                    ["launchAtLogin"] = Ui.LaunchAtLogin
                }
            };

            return root;
        }

        public string ToJson(bool pretty)
        {
            return pretty ? Json.Pretty(ToDictionary()) : Json.Serialize(ToDictionary());
        }

        public void Save()
        {
            Paths.EnsureConfigDirectory();
            FileUtil.WriteAtomic(Paths.ConfigFile, ToJson(true));
        }

        public static void EnsureFile(out bool created)
        {
            if (File.Exists(Paths.ConfigFile))
            {
                created = false;
                return;
            }

            Defaults().Save();
            created = true;
        }

        public static bool TryOpenInEditor(out string error)
        {
            error = null;
            try
            {
                EnsureFile(out _);
            }
            catch (Exception ex)
            {
                error = "не удалось создать конфигурацию: " + ex.Message;
                Log.Warn("creating the config file failed: " + ex.Message);
                return false;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = Paths.ConfigFile,
                    UseShellExecute = true
                });
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("opening config with the default editor failed: " + ex.Message);
            }

            try
            {
                Process.Start("notepad.exe", "\"" + Paths.ConfigFile + "\"");
                return true;
            }
            catch (Exception ex)
            {
                error = "не удалось открыть " + Paths.ConfigFile + ": " + ex.Message;
                Log.Warn("opening the config in notepad failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Updates only ui.launchAtLogin, preserving unknown keys in the existing file.
        /// Returns false when the existing file is malformed (it is then left untouched).
        /// </summary>
        public static bool TrySetLaunchAtLogin(bool enabled)
        {
            try
            {
                Dictionary<string, object> root;
                if (File.Exists(Paths.ConfigFile))
                {
                    root = Json.ParseObject(File.ReadAllText(Paths.ConfigFile));
                }
                else
                {
                    root = Defaults().ToDictionary();
                }

                Dictionary<string, object> ui = Json.GetObject(root, "ui");
                if (ui == null)
                {
                    ui = new Dictionary<string, object>();
                    root["ui"] = ui;
                }

                ui["launchAtLogin"] = enabled;
                FileUtil.WriteAtomic(Paths.ConfigFile, Json.Pretty(root));
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("failed to update ui.launchAtLogin: " + ex.Message);
                return false;
            }
        }

        private static List<string> ReadStringList(Dictionary<string, object> parent, string key,
            List<string> warnings, string path)
        {
            List<object> array = Json.GetArray(parent, key);
            if (array == null)
            {
                return null;
            }

            var result = new List<string>();
            foreach (object item in array)
            {
                var text = item as string;
                if (text == null)
                {
                    if (warnings != null)
                    {
                        warnings.Add(path + ": нестроковое значение пропущено");
                    }

                    continue;
                }

                result.Add(text);
            }

            return result;
        }

        private static string NormalizeTime(string value, string fallback, string path, List<string> warnings)
        {
            string text = (value ?? string.Empty).Trim();
            Match match = TimePattern.Match(text);
            if (!match.Success)
            {
                warnings.Add(path + " должен быть в формате HH:MM, используется " + fallback);
                return fallback;
            }

            return match.Groups[1].Value.PadLeft(2, '0') + ":" + match.Groups[2].Value;
        }

        private static double ClampDouble(double value, double min, double max, string path,
            List<string> warnings)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < min || value > max)
            {
                double replacement = double.IsNaN(value) || double.IsInfinity(value) ? min : Math.Min(max, Math.Max(min, value));
                warnings.Add(path + " вне диапазона [" + min.ToString(CultureInfo.InvariantCulture) + ", " +
                             max.ToString(CultureInfo.InvariantCulture) + "], используется " +
                             replacement.ToString(CultureInfo.InvariantCulture));
                return replacement;
            }

            return value;
        }

        private static int ClampInt(int value, int min, int max, string path, List<string> warnings)
        {
            if (value < min || value > max)
            {
                int replacement = Math.Min(max, Math.Max(min, value));
                warnings.Add(path + " вне диапазона [" + min + ", " + max + "], используется " + replacement);
                return replacement;
            }

            return value;
        }
    }
}

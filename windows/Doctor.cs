using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Principal;

namespace Sleeper
{
    internal sealed class DoctorReport
    {
        public bool FundamentalFailure { get; set; }
        public string FatalError { get; set; }

        public string ConfigPath { get; set; }
        public bool ConfigPresent { get; set; }
        public bool ConfigOk { get; set; }
        public string ConfigError { get; set; }
        public List<string> ConfigWarnings { get; set; } = new List<string>();

        public string StatePath { get; set; }
        public bool StatePresent { get; set; }
        public bool StateOk { get; set; } = true;
        public string StateError { get; set; }

        public List<DisplayInfo> DisplayList { get; set; } = new List<DisplayInfo>();
        public string DisplayError { get; set; }
        public bool DdcSupported { get; set; }
        public bool NativeSupported { get; set; }
        public bool GammaSupported { get; set; }
        public bool KeyboardBacklightSupported { get; set; }

        public bool AppearanceAvailable { get; set; }
        public string AppearanceError { get; set; }
        public bool WallpaperAvailable { get; set; }
        public bool AudioAvailable { get; set; }
        public bool PowerAvailable { get; set; }
        public string PowerError { get; set; }
        public string PowerScheme { get; set; }
        public bool Elevated { get; set; }

        public bool UrlSchemeRegistered { get; set; }
        public bool AutostartEnabled { get; set; }
        public List<string> ScheduledTasks { get; set; } = new List<string>();
        public string LastError { get; set; }
        public string UnexpectedError { get; set; }

        public string ReportText { get; set; }

        public static DoctorReport Build()
        {
            var report = new DoctorReport
            {
                ConfigPath = Paths.ConfigFile,
                StatePath = Paths.StateFile
            };

            try
            {
                string home = Paths.EnsureHome();
                string probe = Path.Combine(home, ".doctor-probe-" + Guid.NewGuid().ToString("N"));
                using (File.Create(probe))
                {
                }

                File.Delete(probe);
            }
            catch (Exception ex)
            {
                report.FundamentalFailure = true;
                report.FatalError = "каталог " + Paths.Home + " недоступен для записи: " + ex.Message;
                report.ReportText = "✗ " + report.FatalError;
                Log.Error("doctor: home directory is not writable", ex);
                return report;
            }

            report.Elevated = IsElevated();

            try
            {
                List<string> warnings = report.ConfigWarnings;
                report.ConfigPresent = Config.Exists;
                Config.Load(warnings);
                report.ConfigOk = true;
            }
            catch (ConfigException ex)
            {
                report.ConfigOk = false;
                report.ConfigError = ex.Message;
            }
            catch (Exception ex)
            {
                report.ConfigOk = false;
                report.ConfigError = ex.Message;
            }

            report.StatePresent = State.Exists;
            if (report.StatePresent)
            {
                try
                {
                    bool wasCorrupt;
                    State loaded = State.Load(out wasCorrupt);
                    if (wasCorrupt)
                    {
                        report.StatePresent = false;
                        report.StateOk = false;
                        report.StateError = "state.json был повреждён и перемещён в state.json.corrupt";
                    }
                    else
                    {
                        report.StateOk = loaded != null;
                        if (loaded == null)
                        {
                            report.StatePresent = false;
                        }
                    }
                }
                catch (Exception ex)
                {
                    report.StateOk = false;
                    report.StateError = ex.Message;
                }
            }

            try
            {
                report.DisplayList = Displays.Enumerate(true);
            }
            catch (Exception ex)
            {
                report.DisplayError = ex.Message;
                Log.Warn("doctor: display probe failed: " + ex.Message);
            }

            foreach (DisplayInfo display in report.DisplayList)
            {
                report.DdcSupported |= display.DdcSupported;
                report.NativeSupported |= display.NativeSupported;
                report.GammaSupported |= display.GammaSupported;
            }

            report.KeyboardBacklightSupported = KeyboardBacklight.Supported;

            try
            {
                string error;
                report.AppearanceAvailable = Appearance.IsAvailable(out error);
                report.AppearanceError = error;
            }
            catch (Exception ex)
            {
                report.AppearanceAvailable = false;
                report.AppearanceError = ex.Message;
            }

            try
            {
                report.WallpaperAvailable = Wallpaper.IsApiAvailable();
            }
            catch (Exception ex)
            {
                report.WallpaperAvailable = false;
                Log.Warn("doctor: wallpaper probe failed: " + ex.Message);
            }

            try
            {
                report.AudioAvailable = Audio.IsAvailable();
            }
            catch (Exception ex)
            {
                report.AudioAvailable = false;
                Log.Warn("doctor: audio probe failed: " + ex.Message);
            }

            try
            {
                string scheme;
                string powerError;
                report.PowerAvailable = Power.TryGetActiveScheme(out scheme, out powerError);
                report.PowerError = powerError;
                report.PowerScheme = scheme;
            }
            catch (Exception ex)
            {
                report.PowerAvailable = false;
                report.PowerError = ex.Message;
            }

            try
            {
                report.UrlSchemeRegistered = UrlScheme.IsRegistered();
            }
            catch (Exception ex)
            {
                Log.Warn("doctor: URL scheme check failed: " + ex.Message);
            }

            try
            {
                report.AutostartEnabled = Autostart.GetStatus().Enabled;
            }
            catch (Exception ex)
            {
                Log.Warn("doctor: autostart check failed: " + ex.Message);
            }

            try
            {
                report.ScheduledTasks = Schedule.InstalledTasks();
            }
            catch (Exception ex)
            {
                Log.Warn("doctor: schedule check failed: " + ex.Message);
            }

            report.LastError = Log.LastError();
            report.ReportText = RenderText(report);
            return report;
        }

        public string ToJson()
        {
            var displays = new List<object>();
            foreach (DisplayInfo display in DisplayList)
            {
                displays.Add(new Dictionary<string, object>
                {
                    ["id"] = display.MonitorId,
                    ["name"] = display.Name,
                    ["device"] = display.DeviceName,
                    ["method"] = display.Method,
                    ["primary"] = display.Primary,
                    ["ddcSupported"] = display.DdcSupported,
                    ["ddcCurrent"] = display.DdcCurrent,
                    ["ddcMax"] = display.DdcMax,
                    ["nativeSupported"] = display.NativeSupported,
                    ["nativeBrightness"] = display.NativeBrightness,
                    ["gammaSupported"] = display.GammaSupported
                });
            }

            var root = new Dictionary<string, object>
            {
                ["platform"] = AppInfo.Platform,
                ["version"] = AppInfo.Version,
                ["configPath"] = ConfigPath,
                ["configPresent"] = ConfigPresent,
                ["configOk"] = ConfigOk,
                ["configError"] = ConfigError,
                ["configWarnings"] = ConfigWarnings,
                ["statePath"] = StatePath,
                ["statePresent"] = StatePresent,
                ["stateOk"] = StateOk,
                ["stateError"] = StateError,
                ["displays"] = displays,
                ["displayError"] = DisplayError,
                ["ddcSupported"] = DdcSupported,
                ["nativeBrightnessSupported"] = NativeSupported,
                ["gammaSupported"] = GammaSupported,
                ["keyboardBacklightSupported"] = KeyboardBacklightSupported,
                ["appearanceAvailable"] = AppearanceAvailable,
                ["appearanceError"] = AppearanceError,
                ["wallpaperAvailable"] = WallpaperAvailable,
                ["audioAvailable"] = AudioAvailable,
                ["powerAvailable"] = PowerAvailable,
                ["powerError"] = PowerError,
                ["powerScheme"] = PowerScheme,
                ["powerRequiresAdmin"] = false,
                ["elevated"] = Elevated,
                ["urlSchemeRegistered"] = UrlSchemeRegistered,
                ["autostartEnabled"] = AutostartEnabled,
                ["scheduledTasks"] = ScheduledTasks,
                ["lastError"] = LastError,
                ["fatalError"] = FatalError,
                ["fundamentalFailure"] = FundamentalFailure
            };

            return Json.Serialize(root);
        }

        private static string RenderText(DoctorReport report)
        {
            var lines = new List<string>();
            lines.Add("Sleeper " + AppInfo.Version + " для Windows");
            lines.Add(string.Empty);

            lines.Add((report.ConfigOk ? "✓" : "✗") + " Конфигурация: " + report.ConfigPath +
                      (report.ConfigPresent ? string.Empty : " (файл не найден, используются значения по умолчанию)"));
            if (!report.ConfigOk)
            {
                lines.Add("    " + report.ConfigError);
            }

            foreach (string warning in report.ConfigWarnings)
            {
                lines.Add("    ! " + warning);
            }

            if (!report.StatePresent)
            {
                if (!string.IsNullOrEmpty(report.StateError))
                {
                    lines.Add("✗ Состояние: " + report.StateError);
                }
                else
                {
                    lines.Add("✓ Состояние: state.json отсутствует (тихий режим выключен)");
                }
            }
            else if (report.StateOk)
            {
                lines.Add("✓ Состояние: state.json корректен (" + report.StatePath + ")");
            }
            else
            {
                lines.Add("✗ Состояние: state.json повреждён — " + report.StateError);
            }

            if (!string.IsNullOrEmpty(report.DisplayError))
            {
                lines.Add("✗ Дисплеи: ошибка перечисления — " + report.DisplayError);
            }
            else if (report.DisplayList.Count == 0)
            {
                lines.Add("✗ Дисплеи: не найдены");
            }
            else
            {
                lines.Add("✓ Дисплеи: " + report.DisplayList.Count + " " +
                          Text.Plural(report.DisplayList.Count, "монитор", "монитора", "мониторов"));
                foreach (DisplayInfo display in report.DisplayList)
                {
                    string symbol = string.Equals(display.Method, "none", StringComparison.OrdinalIgnoreCase)
                        ? "✗"
                        : (string.Equals(display.Method, "gamma-only", StringComparison.OrdinalIgnoreCase) ? "!" : "✓");
                    lines.Add("  " + symbol + " " + display.DeviceName + " (" + display.Name + ") — " +
                              MethodText(display.Method) + ", яркость: " + Displays.FormatBrightness(display) +
                              (display.GammaSupported ? "; гамма: да" : "; гамма: нет"));
                }
            }

            lines.Add((report.DdcSupported ? "✓" : "!") + " DDC/CI: " +
                      (report.DdcSupported ? "поддерживается" : "не обнаружен"));
            lines.Add((report.NativeSupported ? "✓" : "!") + " Встроенная панель (WMI): " +
                      (report.NativeSupported ? "поддерживается" : "не обнаружена"));
            lines.Add((report.GammaSupported ? "✓" : "✗") + " Гамма-коррекция: " +
                      (report.GammaSupported ? "доступна" : "недоступна"));
            lines.Add("✗ Подсветка клавиатуры: не поддерживается в Windows");
            lines.Add((report.AppearanceAvailable ? "✓" : "✗") + " Тёмная тема и оформление: " +
                      (report.AppearanceAvailable ? "доступны" : "недоступны") +
                      (string.IsNullOrEmpty(report.AppearanceError) ? string.Empty : " — " + report.AppearanceError));
            lines.Add((report.WallpaperAvailable ? "✓" : "!") + " Обои (IDesktopWallpaper): " +
                      (report.WallpaperAvailable ? "доступны" : "недоступны, будет использован SPI"));
            lines.Add((report.AudioAvailable ? "✓" : "!") + " Звук (CoreAudio): " +
                      (report.AudioAvailable ? "доступен" : "устройство воспроизведения не найдено"));
            lines.Add((report.PowerAvailable ? "✓" : "✗") + " Питание (powercfg): " +
                      (report.PowerAvailable ? "доступно" : "недоступно") +
                      (report.PowerAvailable
                          ? "; схема: " + (report.PowerScheme ?? "неизвестно") +
                            (report.Elevated ? "; процесс с правами администратора" : "; обычные права")
                          : " — " + report.PowerError));
            lines.Add((report.UrlSchemeRegistered ? "✓" : "!") + " Схема sleeper://: " +
                      (report.UrlSchemeRegistered ? "зарегистрирована" : "не зарегистрирована"));
            lines.Add((report.AutostartEnabled ? "✓" : "!") + " Автозапуск: " +
                      (report.AutostartEnabled ? "включён" : "выключен"));
            if (report.ScheduledTasks.Count == 0)
            {
                lines.Add("! Задачи планировщика: не установлены");
            }
            else
            {
                lines.Add("✓ Задачи планировщика: " + string.Join(", ", report.ScheduledTasks));
            }

            lines.Add(string.IsNullOrEmpty(report.LastError)
                ? "✓ Последняя ошибка в журнале: нет"
                : "! Последняя ошибка в журнале: " + Text.Trim(report.LastError, 300));

            if (!string.IsNullOrEmpty(report.UnexpectedError))
            {
                lines.Add("! " + report.UnexpectedError);
            }

            lines.Add(string.Empty);
            lines.Add("Журнал: " + Paths.LogFile);
            return string.Join(Environment.NewLine, lines);
        }

        private static string MethodText(string method)
        {
            if (string.Equals(method, "native", StringComparison.OrdinalIgnoreCase))
            {
                return "встроенная панель (WMI)";
            }

            if (string.Equals(method, "ddc", StringComparison.OrdinalIgnoreCase))
            {
                return "DDC/CI";
            }

            if (string.Equals(method, "gamma-only", StringComparison.OrdinalIgnoreCase))
            {
                return "только гамма";
            }

            return "яркость недоступна";
        }

        private static bool IsElevated()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }
    }
}

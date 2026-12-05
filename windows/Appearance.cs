using System;
using System.Globalization;
using Microsoft.Win32;

namespace Sleeper
{
    internal sealed class AppearanceSnapshot
    {
        public int AppsLightTheme { get; set; }
        public int SystemLightTheme { get; set; }
        public int TransparencyEnabled { get; set; }
        public string MinAnimate { get; set; }
    }

    internal sealed class AppearanceApplyResult
    {
        public bool DarkModeOk { get; set; } = true;
        public bool TransparencyOk { get; set; } = true;
        public bool MotionOk { get; set; } = true;
        public string Error { get; set; }
    }

    internal static class Appearance
    {
        public const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        public const string WindowMetricsKey = @"Control Panel\Desktop\WindowMetrics";

        public static AppearanceSnapshot Capture()
        {
            return new AppearanceSnapshot
            {
                AppsLightTheme = ReadDword(PersonalizeKey, "AppsUseLightTheme") ?? 1,
                SystemLightTheme = ReadDword(PersonalizeKey, "SystemUsesLightTheme") ?? 1,
                TransparencyEnabled = ReadDword(PersonalizeKey, "EnableTransparency") ?? 1,
                MinAnimate = ReadString(WindowMetricsKey, "MinAnimate") ?? "1"
            };
        }

        public static AppearanceApplyResult Apply(QuietConfig config)
        {
            var result = new AppearanceApplyResult();
            if (config == null)
            {
                result.Error = "конфигурация оформления отсутствует";
                return result;
            }

            if (config.Appearance.DarkMode)
            {
                string error;
                if (!WriteDword(PersonalizeKey, "AppsUseLightTheme", 0, out error) ||
                    !WriteDword(PersonalizeKey, "SystemUsesLightTheme", 0, out error))
                {
                    result.DarkModeOk = false;
                    result.Error = Append(result.Error, error);
                }
                else
                {
                    BroadcastImmersiveColorSet();
                    Log.Info("dark mode enabled (AppsUseLightTheme/SystemUsesLightTheme = 0)");
                }
            }

            if (config.Appearance.ReduceTransparency)
            {
                string error;
                if (!WriteDword(PersonalizeKey, "EnableTransparency", 0, out error))
                {
                    result.TransparencyOk = false;
                    result.Error = Append(result.Error, error);
                }
                else
                {
                    BroadcastImmersiveColorSet();
                    Log.Info("transparency effects disabled (EnableTransparency = 0)");
                }
            }

            if (config.Appearance.ReduceMotion)
            {
                string error;
                if (!WriteString(WindowMetricsKey, "MinAnimate", "0", out error))
                {
                    result.MotionOk = false;
                    result.Error = Append(result.Error, error);
                }
                else
                {
                    NativeMethods.BroadcastSettingChange("WindowMetrics");
                    Log.Info("window animations disabled (MinAnimate = 0)");
                }
            }

            return result;
        }

        public static bool Restore(AppearanceState state, out string error)
        {
            error = null;
            if (state == null)
            {
                return true;
            }

            bool ok = true;

            int? apps = state.AppsLightTheme;
            int? system = state.SystemLightTheme;
            if (!apps.HasValue && state.DarkMode.HasValue)
            {
                apps = state.DarkMode.Value ? 0 : 1;
            }

            if (!system.HasValue && state.DarkMode.HasValue)
            {
                system = state.DarkMode.Value ? 0 : 1;
            }

            string writeError;
            if (apps.HasValue && !WriteDword(PersonalizeKey, "AppsUseLightTheme", apps.Value, out writeError))
            {
                ok = false;
                error = Append(error, writeError);
            }

            if (system.HasValue &&
                !WriteDword(PersonalizeKey, "SystemUsesLightTheme", system.Value, out writeError))
            {
                ok = false;
                error = Append(error, writeError);
            }

            int? transparency = state.TransparencyEnabled;
            if (!transparency.HasValue && state.ReduceTransparency.HasValue)
            {
                transparency = state.ReduceTransparency.Value ? 0 : 1;
            }

            if (transparency.HasValue &&
                !WriteDword(PersonalizeKey, "EnableTransparency", transparency.Value, out writeError))
            {
                ok = false;
                error = Append(error, writeError);
            }

            string minAnimate = state.MinAnimate;
            if (minAnimate == null && state.ReduceMotion.HasValue)
            {
                minAnimate = state.ReduceMotion.Value ? "0" : "1";
            }

            if (minAnimate != null && !WriteString(WindowMetricsKey, "MinAnimate", minAnimate, out writeError))
            {
                ok = false;
                error = Append(error, writeError);
            }

            BroadcastImmersiveColorSet();
            NativeMethods.BroadcastSettingChange("WindowMetrics");
            if (ok)
            {
                Log.Info("appearance restored");
            }

            return ok;
        }

        public static bool IsAvailable(out string error)
        {
            error = null;
            try
            {
                // Opening with write access is enough to prove that the current user can
                // change appearance settings; do not create keys from a read-only probe.
                using (Registry.CurrentUser.OpenSubKey(PersonalizeKey, true))
                {
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Warn("appearance availability check failed: " + ex.Message);
                return false;
            }
        }

        private static void BroadcastImmersiveColorSet()
        {
            NativeMethods.BroadcastSettingChange("ImmersiveColorSet");
        }

        private static int? ReadDword(string path, string name)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path, false))
                {
                    object value = key != null ? key.GetValue(name) : null;
                    if (value == null)
                    {
                        return null;
                    }

                    return Convert.ToInt32(value, CultureInfo.InvariantCulture);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("reading registry " + path + "\\" + name + " failed: " + ex.Message);
                return null;
            }
        }

        private static string ReadString(string path, string name)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path, false))
                {
                    object value = key != null ? key.GetValue(name) : null;
                    return value != null ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("reading registry " + path + "\\" + name + " failed: " + ex.Message);
                return null;
            }
        }

        private static bool WriteDword(string path, string name, int value, out string error)
        {
            error = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(path))
                {
                    if (key == null)
                    {
                        error = "не удалось открыть раздел реестра " + path;
                        return false;
                    }

                    key.SetValue(name, value, RegistryValueKind.DWord);
                }

                return true;
            }
            catch (Exception ex)
            {
                error = "не удалось записать " + path + "\\" + name + ": " + ex.Message;
                Log.Warn("writing registry " + path + "\\" + name + " failed: " + ex.Message);
                return false;
            }
        }

        private static bool WriteString(string path, string name, string value, out string error)
        {
            error = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(path))
                {
                    if (key == null)
                    {
                        error = "не удалось открыть раздел реестра " + path;
                        return false;
                    }

                    key.SetValue(name, value, RegistryValueKind.String);
                }

                return true;
            }
            catch (Exception ex)
            {
                error = "не удалось записать " + path + "\\" + name + ": " + ex.Message;
                Log.Warn("writing registry " + path + "\\" + name + " failed: " + ex.Message);
                return false;
            }
        }

        private static string Append(string current, string addition)
        {
            if (string.IsNullOrEmpty(addition))
            {
                return current;
            }

            return string.IsNullOrEmpty(current) ? addition : current + "; " + addition;
        }
    }
}

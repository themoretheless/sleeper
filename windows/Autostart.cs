using System;
using System.Globalization;
using Microsoft.Win32;

namespace Sleeper
{
    internal sealed class AutostartStatus
    {
        public bool Enabled { get; set; }
        public bool PointsToCurrent { get; set; }
        public string Command { get; set; }
    }

    internal static class Autostart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "Sleeper";

        public static bool Enable(out string error)
        {
            error = null;
            try
            {
                string command = ExpectedCommand;
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (key == null)
                    {
                        error = "не удалось открыть раздел реестра автозапуска";
                        return false;
                    }

                    key.SetValue(ValueName, command, RegistryValueKind.String);
                }

                Log.Info("autostart enabled: " + command);
                return true;
            }
            catch (Exception ex)
            {
                error = "не удалось включить автозапуск: " + ex.Message;
                Log.Warn("enabling autostart failed: " + ex.Message);
                return false;
            }
        }

        public static bool Disable(out string error)
        {
            error = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (key != null)
                    {
                        key.DeleteValue(ValueName, false);
                    }
                }

                Log.Info("autostart disabled");
                return true;
            }
            catch (Exception ex)
            {
                error = "не удалось выключить автозапуск: " + ex.Message;
                Log.Warn("disabling autostart failed: " + ex.Message);
                return false;
            }
        }

        public static bool IsEnabled()
        {
            AutostartStatus status = GetStatus();
            return status.Enabled;
        }

        public static AutostartStatus GetStatus()
        {
            var status = new AutostartStatus();
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    object value = key != null ? key.GetValue(ValueName) : null;
                    status.Command = value != null ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;
                    status.Enabled = !string.IsNullOrWhiteSpace(status.Command);
                    status.PointsToCurrent = status.Enabled && CommandMatches(status.Command);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("reading autostart status failed: " + ex.Message);
            }

            return status;
        }

        public static string ExpectedCommand
        {
            get { return "\"" + Paths.ExecutablePath + "\""; }
        }

        private static bool CommandMatches(string command)
        {
            string cleaned = (command ?? string.Empty).Trim();
            if (cleaned.Length >= 2 && cleaned[0] == '"' && cleaned[cleaned.Length - 1] == '"')
            {
                cleaned = cleaned.Substring(1, cleaned.Length - 2);
            }

            try
            {
                return string.Equals(System.IO.Path.GetFullPath(cleaned), Paths.ExecutablePath,
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return string.Equals(cleaned, Paths.ExecutablePath, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}

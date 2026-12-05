using System;
using Microsoft.Win32;

namespace Sleeper
{
    internal static class UrlScheme
    {
        private const string SchemeKey = @"Software\Classes\sleeper";

        public static bool Register(out string error)
        {
            error = null;
            try
            {
                string executable = Paths.ExecutablePath;
                string command = "\"" + executable + "\" \"%1\"";
                string icon = "\"" + executable + "\",0";

                using (RegistryKey scheme = Registry.CurrentUser.CreateSubKey(SchemeKey))
                {
                    if (scheme == null)
                    {
                        error = "не удалось создать раздел реестра " + SchemeKey;
                        return false;
                    }

                    scheme.SetValue(null, "URL:Sleeper", RegistryValueKind.String);
                    scheme.SetValue("URL Protocol", string.Empty, RegistryValueKind.String);

                    using (RegistryKey defaultIcon = scheme.CreateSubKey("DefaultIcon"))
                    {
                        if (defaultIcon != null)
                        {
                            defaultIcon.SetValue(null, icon, RegistryValueKind.String);
                        }
                    }

                    using (RegistryKey openCommand = scheme.CreateSubKey(@"shell\open\command"))
                    {
                        if (openCommand == null)
                        {
                            error = "не удалось создать команду открытия sleeper://";
                            return false;
                        }

                        openCommand.SetValue(null, command, RegistryValueKind.String);
                    }
                }

                Log.Info("URL scheme registered: sleeper:// -> " + command);
                return true;
            }
            catch (Exception ex)
            {
                error = "не удалось зарегистрировать схему sleeper://: " + ex.Message;
                Log.Warn("registering the sleeper:// URL scheme failed: " + ex.Message);
                return false;
            }
        }

        public static bool IsRegistered()
        {
            try
            {
                using (RegistryKey commandKey = Registry.CurrentUser.OpenSubKey(SchemeKey + @"\shell\open\command",
                           false))
                using (RegistryKey scheme = Registry.CurrentUser.OpenSubKey(SchemeKey, false))
                {
                    if (scheme == null || commandKey == null)
                    {
                        return false;
                    }

                    if (scheme.GetValue("URL Protocol") == null)
                    {
                        return false;
                    }

                    string command = Convert.ToString(commandKey.GetValue(null), System.Globalization.CultureInfo.InvariantCulture);
                    return !string.IsNullOrEmpty(command) &&
                           command.IndexOf(Paths.ExecutablePath, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("URL scheme check failed: " + ex.Message);
                return false;
            }
        }

        public static bool EnsureRegistered()
        {
            if (IsRegistered())
            {
                return true;
            }

            string error;
            if (Register(out error))
            {
                return true;
            }

            Log.Warn("URL scheme registration skipped; see the message shown to the user");
            return false;
        }
    }
}

using System;
using System.Globalization;

namespace Sleeper
{
    internal static class AppInfo
    {
        public const string Product = "Sleeper";
        public const string Version = "1.0.0";
        public const string Platform = "windows";
    }

    internal static class TimeUtil
    {
        public const string IsoFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

        public static string IsoNow()
        {
            return DateTime.UtcNow.ToString(IsoFormat, CultureInfo.InvariantCulture);
        }

        public static string LocalDisplay(string iso)
        {
            if (string.IsNullOrWhiteSpace(iso))
            {
                return null;
            }

            DateTime parsed;
            if (!DateTime.TryParse(iso, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out parsed))
            {
                return null;
            }

            return parsed.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture);
        }
    }
}

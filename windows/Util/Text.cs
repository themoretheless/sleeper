using System;

namespace Sleeper
{
    internal static class Text
    {
        /// <summary>Russian plural form helper (1 монитор, 2 монитора, 5 мониторов).</summary>
        public static string Plural(int count, string one, string few, string many)
        {
            int n = Math.Abs(count);
            int mod100 = n % 100;
            int mod10 = n % 10;
            string word;
            if (mod100 >= 11 && mod100 <= 14)
            {
                word = many;
            }
            else if (mod10 == 1)
            {
                word = one;
            }
            else if (mod10 >= 2 && mod10 <= 4)
            {
                word = few;
            }
            else
            {
                word = many;
            }

            return count.ToString() + " " + word;
        }

        public static string Symbol(bool ok, bool skipped)
        {
            if (skipped)
            {
                return "!";
            }

            return ok ? "✓" : "✗";
        }

        public static string Trim(string value, int max)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            value = value.Trim();
            if (value.Length <= max)
            {
                return value;
            }

            return value.Substring(0, Math.Max(0, max - 1)) + "…";
        }

        public static string SingleLine(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.Replace("\r", " ").Replace("\n", " ").Trim();
        }
    }
}

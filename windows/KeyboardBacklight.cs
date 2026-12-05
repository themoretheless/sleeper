namespace Sleeper
{
    internal static class KeyboardBacklight
    {
        /// <summary>
        /// Windows has no documented, generally available API for keyboard backlight
        /// control. The contract allows reporting this capability as unsupported.
        /// </summary>
        public const bool Supported = false;

        public static bool TryApply(out string error)
        {
            error = "в Windows нет документированного API управления подсветкой клавиатуры";
            Log.Info("keyboard backlight: skipped (no documented Windows API)");
            return false;
        }
    }
}

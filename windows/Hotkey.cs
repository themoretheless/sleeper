using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Sleeper
{
    internal sealed class HotkeyBinding
    {
        public uint Modifiers { get; set; }
        public uint VirtualKey { get; set; }
        public string Description { get; set; }

        public static HotkeyBinding Default()
        {
            var binding = new HotkeyBinding
            {
                Modifiers = NativeMethods.ModControl | NativeMethods.ModAlt | NativeMethods.ModWin |
                            NativeMethods.ModNoRepeat,
                VirtualKey = 0x51,
                Description = "Ctrl+Alt+Win+Q"
            };
            return binding;
        }

        public static HotkeyBinding Create(HotkeyConfig config)
        {
            string error;
            HotkeyBinding binding = TryCreate(config, out error);
            return binding ?? Default();
        }

        public static HotkeyBinding TryCreate(HotkeyConfig config, out string error)
        {
            error = null;
            if (config == null)
            {
                error = "hotkey config is missing";
                return null;
            }

            uint virtualKey;
            if (!TryParseKey(config.Key, out virtualKey))
            {
                error = "unknown hotkey key: " + config.Key;
                return null;
            }

            uint modifiers = NativeMethods.ModNoRepeat;
            var names = new List<string>();
            if (config.Modifiers != null)
            {
                foreach (string raw in config.Modifiers)
                {
                    string modifier = (raw ?? string.Empty).Trim().ToLowerInvariant();
                    switch (modifier)
                    {
                        case "control":
                        case "ctrl":
                            modifiers |= NativeMethods.ModControl;
                            AddName(names, "Ctrl");
                            break;
                        case "option":
                        case "alt":
                            modifiers |= NativeMethods.ModAlt;
                            AddName(names, "Alt");
                            break;
                        case "command":
                        case "cmd":
                        case "win":
                        case "windows":
                            modifiers |= NativeMethods.ModWin;
                            AddName(names, "Win");
                            break;
                        case "shift":
                            modifiers |= NativeMethods.ModShift;
                            AddName(names, "Shift");
                            break;
                        case "":
                            break;
                        default:
                            error = "unknown hotkey modifier: " + raw;
                            return null;
                    }
                }
            }

            AddName(names, KeyName(config.Key));
            return new HotkeyBinding
            {
                Modifiers = modifiers,
                VirtualKey = virtualKey,
                Description = string.Join("+", names)
            };
        }

        private static void AddName(ICollection<string> names, string name)
        {
            if (!names.Contains(name))
            {
                names.Add(name);
            }
        }

        private static string KeyName(string key)
        {
            string normalized = (key ?? string.Empty).Trim();
            if (normalized.Length == 1)
            {
                return normalized.ToUpperInvariant();
            }

            return char.ToUpperInvariant(normalized[0]) + normalized.Substring(1).ToLowerInvariant();
        }

        private static bool TryParseKey(string key, out uint virtualKey)
        {
            virtualKey = 0;
            string normalized = (key ?? string.Empty).Trim().ToLowerInvariant();
            if (normalized.Length == 0)
            {
                return false;
            }

            if (normalized.Length == 1)
            {
                char c = char.ToUpperInvariant(normalized[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                {
                    virtualKey = c;
                    return true;
                }
            }

            if (normalized.Length >= 2 && normalized[0] == 'f')
            {
                int number;
                if (int.TryParse(normalized.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out number) && number >= 1 && number <= 24)
                {
                    virtualKey = (uint)(0x70 + number - 1);
                    return true;
                }
            }

            var named = new Dictionary<string, uint>(StringComparer.Ordinal)
            {
                ["space"] = 0x20,
                ["escape"] = 0x1B,
                ["esc"] = 0x1B,
                ["tab"] = 0x09,
                ["enter"] = 0x0D,
                ["return"] = 0x0D,
                ["backspace"] = 0x08,
                ["insert"] = 0x2D,
                ["delete"] = 0x2E,
                ["del"] = 0x2E,
                ["home"] = 0x24,
                ["end"] = 0x23,
                ["pageup"] = 0x21,
                ["pgup"] = 0x21,
                ["pagedown"] = 0x22,
                ["pgdn"] = 0x22,
                ["left"] = 0x25,
                ["up"] = 0x26,
                ["right"] = 0x27,
                ["down"] = 0x28,
                ["printscreen"] = 0x2C,
                ["pause"] = 0x13
            };

            uint value;
            if (named.TryGetValue(normalized, out value))
            {
                virtualKey = value;
                return true;
            }

            return false;
        }
    }
}

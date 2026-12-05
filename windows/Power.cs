using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Sleeper
{
    internal sealed class PowerApplyResult
    {
        public bool Ok { get; set; }
        public int Failed { get; set; }
        public List<string> Errors { get; set; } = new List<string>();
    }

    internal static class Power
    {
        public const string PowerSaverGuid = "a1841308-3541-4fab-bc81-f71556f20b4a";

        private static readonly Regex GuidPattern = new Regex(
            @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex HexPattern = new Regex(@"0[xX]([0-9a-fA-F]+)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static bool IsAvailable(out string error)
        {
            string scheme;
            return TryGetActiveScheme(out scheme, out error);
        }

        public static bool TryCapture(out PowerState state, out string error)
        {
            state = null;
            error = null;

            string scheme;
            if (!TryGetActiveScheme(out scheme, out error))
            {
                return false;
            }

            int? acSeconds;
            int? dcSeconds;
            string queryError;
            TryGetTimeouts(out acSeconds, out dcSeconds, out queryError);
            if (!string.IsNullOrEmpty(queryError))
            {
                Log.Warn("power timeout capture failed; see the powercfg message above");
            }

            state = new PowerState
            {
                SchemeGuid = scheme,
                LowPowerMode = string.Equals(scheme, PowerSaverGuid, StringComparison.OrdinalIgnoreCase),
                AcTimeoutSeconds = acSeconds,
                DisplaySleep = acSeconds.HasValue ? State.MinutesFromSeconds(acSeconds.Value) : (int?)null,
                Applied = false
            };
            return true;
        }

        public static PowerApplyResult Apply(PowerConfig config, bool allowTimeout)
        {
            var result = new PowerApplyResult();
            if (config == null)
            {
                result.Errors.Add("конфигурация питания отсутствует");
                result.Failed++;
                return result;
            }

            if (config.LowPowerMode)
            {
                ProcResult process = RunPowerCfg("/setactive " + PowerSaverGuid);
                if (process.ExitCode != 0)
                {
                    result.Failed++;
                    result.Errors.Add(DescribeFailure("switching to the Power saver scheme",
                        "переключение на схему «Экономия энергии»", process));
                }
                else
                {
                    Log.Info("power: active scheme set to Power saver");
                }
            }

            if (config.DisplaySleepMinutes >= 0)
            {
                if (!allowTimeout)
                {
                    Log.Warn("power: monitor timeout left unchanged because the previous value was not captured");
                }
                else
                {
                    ProcResult process = RunPowerCfg("/change monitor-timeout-ac " +
                                                     config.DisplaySleepMinutes.ToString(CultureInfo.InvariantCulture));
                    if (process.ExitCode != 0)
                    {
                        result.Failed++;
                        result.Errors.Add(DescribeFailure("setting the monitor timeout",
                            "установка таймаута отключения экрана", process));
                    }
                    else
                    {
                        Log.Info("power: monitor-timeout-ac set to " + config.DisplaySleepMinutes + " min");
                    }
                }
            }

            result.Ok = result.Failed == 0;
            return result;
        }

        public static bool Restore(PowerState state, out string error)
        {
            error = null;
            if (state == null)
            {
                return true;
            }

            bool ok = true;
            if (!string.IsNullOrWhiteSpace(state.SchemeGuid))
            {
                ProcResult process = RunPowerCfg("/setactive " + state.SchemeGuid);
                if (process.ExitCode != 0)
                {
                    ok = false;
                    error = Append(error, DescribeFailure("restoring the power scheme",
                        "восстановление схемы питания", process));
                }
                else
                {
                    Log.Info("power: active scheme restored to " + state.SchemeGuid);
                }
            }

            if (state.AcTimeoutSeconds.HasValue)
            {
                int minutes = State.MinutesFromSeconds(state.AcTimeoutSeconds.Value);
                ProcResult process = RunPowerCfg("/change monitor-timeout-ac " +
                                                 minutes.ToString(CultureInfo.InvariantCulture));
                if (process.ExitCode != 0)
                {
                    ok = false;
                    error = Append(error, DescribeFailure("restoring the monitor timeout",
                        "восстановление таймаута отключения экрана", process));
                }
                else
                {
                    Log.Info("power: monitor-timeout-ac restored to " + minutes + " min");
                }
            }

            return ok;
        }

        public static bool TryGetActiveScheme(out string scheme, out string error)
        {
            scheme = null;
            error = null;
            ProcResult process = RunPowerCfg("/getactivescheme");
            if (process.ExitCode != 0)
            {
                error = DescribeFailure("reading the active power scheme",
                    "чтение активной схемы питания", process);
                return false;
            }

            Match match = GuidPattern.Match(process.Combined);
            if (!match.Success)
            {
                error = "не удалось разобрать вывод powercfg /getactivescheme: " + Text.Trim(process.Combined, 300);
                return false;
            }

            scheme = match.Value.ToLowerInvariant();
            return true;
        }

        public static bool TryGetTimeouts(out int? acSeconds, out int? dcSeconds, out string error)
        {
            acSeconds = null;
            dcSeconds = null;
            error = null;

            ProcResult process = RunPowerCfg("/query SCHEME_CURRENT SUB_VIDEO VIDEOIDLE");
            if (process.ExitCode != 0)
            {
                error = DescribeFailure("reading the display timeouts",
                    "чтение таймаутов экрана", process);
                return false;
            }

            // The labels of powercfg are localized, but current values are always printed
            // as hexadecimal. The last two hex values are the AC and DC indexes.
            MatchCollection matches = HexPattern.Matches(process.Combined);
            if (matches.Count >= 2)
            {
                int ac;
                int dc;
                if (int.TryParse(matches[matches.Count - 2].Groups[1].Value, NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out ac) &&
                    int.TryParse(matches[matches.Count - 1].Groups[1].Value, NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out dc))
                {
                    acSeconds = ac;
                    dcSeconds = dc;
                    return true;
                }
            }

            if (matches.Count == 1)
            {
                int ac;
                if (int.TryParse(matches[0].Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                        out ac))
                {
                    acSeconds = ac;
                    return true;
                }
            }

            error = "в выводе powercfg не найдены текущие таймауты";
            return false;
        }

        private static ProcResult RunPowerCfg(string arguments)
        {
            string executable = Path.Combine(Environment.SystemDirectory, "powercfg.exe");
            if (!File.Exists(executable))
            {
                executable = "powercfg.exe";
            }

            ProcResult result = Proc.Run(executable, arguments, 15000);
            if (result.ExitCode != 0)
            {
                Log.Warn("powercfg " + arguments + " failed (exit " + result.ExitCode + "): " +
                         Text.SingleLine(result.Combined));
            }

            return result;
        }

        private static string DescribeFailure(string operationEnglish, string operationRussian,
            ProcResult process)
        {
            string output = Text.Trim(Text.SingleLine(process.Combined), 400);
            string details = string.IsNullOrEmpty(output)
                ? "код " + process.ExitCode
                : "код " + process.ExitCode + ": " + output;
            string message = operationRussian + " не удалась (" + details + "); команда: " +
                             process.CommandLine;
            Log.Warn("power: " + operationEnglish + " failed; command: " + process.CommandLine +
                     "; output: " + output);
            return message;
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

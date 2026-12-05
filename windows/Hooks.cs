using System;
using System.Collections.Generic;
using System.IO;

namespace Sleeper
{
    internal sealed class HookRunResult
    {
        public int Total { get; set; }
        public int Failed { get; set; }
        public int TimedOut { get; set; }
        public List<string> Warnings { get; set; } = new List<string>();
    }

    internal static class Hooks
    {
        public static HookRunResult Run(IList<string> commands, string mode, string eventName,
            int timeoutSeconds, bool dryRun)
        {
            var result = new HookRunResult();
            if (commands == null || commands.Count == 0)
            {
                return result;
            }

            string shell = Environment.GetEnvironmentVariable("ComSpec");
            if (string.IsNullOrWhiteSpace(shell))
            {
                shell = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            }

            int timeout = Math.Max(1, Math.Min(600, timeoutSeconds));
            foreach (string raw in commands)
            {
                string command = raw == null ? string.Empty : raw.Trim();
                if (command.Length == 0)
                {
                    continue;
                }

                result.Total++;
                if (dryRun)
                {
                    Log.Info("hook " + eventName + " (dry-run): " + command);
                    continue;
                }

                var environment = new Dictionary<string, string>
                {
                    ["SLEEPER_MODE"] = mode,
                    ["SLEEPER_EVENT"] = eventName
                };

                Log.Info("hook " + eventName + " starting: " + command);
                ProcResult process = Proc.Run(shell, "/c " + command, timeout * 1000, environment);
                if (process.TimedOut)
                {
                    result.Failed++;
                    result.TimedOut++;
                    string warning = "хук " + eventName + " №" + result.Total + " превысил таймаут " + timeout +
                                     " с: " + command;
                    result.Warnings.Add(warning);
                    Log.Warn("hook " + eventName + " #" + result.Total + " timed out after " + timeout +
                             "s: " + command);
                }
                else if (process.ExitCode != 0)
                {
                    result.Failed++;
                    string warning = "хук " + eventName + " №" + result.Total + " завершился с кодом " +
                                     process.ExitCode + ": " + command;
                    result.Warnings.Add(warning);
                    Log.Warn("hook " + eventName + " #" + result.Total + " failed with exit code " +
                             process.ExitCode + ": " + command + " | " +
                             Text.Trim(process.Combined, 2000));
                }
                else
                {
                    Log.Info("hook " + eventName + " ok: " + command);
                }
            }

            return result;
        }
    }
}

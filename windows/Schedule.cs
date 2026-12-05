using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Sleeper
{
    internal sealed class ScheduleResult
    {
        public int Succeeded { get; set; }
        public int Failed { get; set; }
        public List<string> Lines { get; set; } = new List<string>();
        public List<string> Errors { get; set; } = new List<string>();

        public bool AllFailed
        {
            get { return Succeeded == 0 && Failed > 0; }
        }
    }

    internal static class Schedule
    {
        public const string QuietTask = "Sleeper Quiet";
        public const string LoudTask = "Sleeper Loud";

        private static readonly string[] DayKeys = { "mon", "tue", "wed", "thu", "fri", "sat", "sun" };
        private static readonly string[] DayNames = { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" };
        private static readonly Regex TimePattern = new Regex(@"^([01]?\d|2[0-3]):([0-5]\d)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static ScheduleResult Install(Config config)
        {
            var result = new ScheduleResult();
            if (config == null)
            {
                result.Failed++;
                result.Errors.Add("конфигурация не загружена");
                return result;
            }

            if (!config.Schedule.Enabled)
            {
                result.Lines.Add("Примечание: schedule.enabled = false, но задачи будут установлены по явной команде.");
            }

            string executable = Paths.ExecutablePath;
            if (!File.Exists(executable))
            {
                result.Failed++;
                result.Errors.Add("исполняемый файл не найден: " + executable);
                return result;
            }

            string quietTime;
            string loudTime;
            if (!TryNormalizeTime(config.Schedule.QuietAt, out quietTime) ||
                !TryNormalizeTime(config.Schedule.LoudAt, out loudTime))
            {
                result.Failed++;
                result.Errors.Add("некорректное время в schedule.quietAt/schedule.loudAt (ожидается HH:MM)");
                return result;
            }

            string days = BuildDays(config.Schedule.Days);
            InstallOne(result, QuietTask, "quiet", quietTime, days);
            InstallOne(result, LoudTask, "loud", loudTime, days);
            return result;
        }

        public static ScheduleResult Remove()
        {
            var result = new ScheduleResult();
            RemoveOne(result, QuietTask);
            RemoveOne(result, LoudTask);
            return result;
        }

        public static ScheduleResult Show()
        {
            var result = new ScheduleResult();
            ShowOne(result, QuietTask);
            ShowOne(result, LoudTask);
            return result;
        }

        public static bool IsInstalled(string taskName)
        {
            ProcResult process = RunSchtasks("/Query /TN \"" + taskName + "\"");
            return process.ExitCode == 0;
        }

        public static List<string> InstalledTasks()
        {
            var installed = new List<string>();
            if (IsInstalled(QuietTask))
            {
                installed.Add(QuietTask);
            }

            if (IsInstalled(LoudTask))
            {
                installed.Add(LoudTask);
            }

            return installed;
        }

        public static string BuildCreateArguments(string taskName, string mode, string time, string days)
        {
            string executable = Paths.ExecutablePath;
            string taskRun = "\"" + executable + "\" " + mode;
            string escapedTaskRun = taskRun.Replace("\"", "\\\"");
            return "/Create /F /SC WEEKLY /D " + days +
                   " /ST " + time +
                   " /TN \"" + taskName + "\"" +
                   " /TR \"" + escapedTaskRun + "\"";
        }

        private static void InstallOne(ScheduleResult result, string taskName, string mode, string time,
            string days)
        {
            string arguments = BuildCreateArguments(taskName, mode, time, days);
            ProcResult process = RunSchtasks(arguments);
            if (process.ExitCode == 0)
            {
                result.Succeeded++;
                result.Lines.Add("Задача «" + taskName + "» установлена (ежедневно/еженедельно в " + time + ").");
                Log.Info("schedule: installed task " + taskName + " at " + time + " days=" + days);
            }
            else
            {
                result.Failed++;
                string description = "не удалось установить задачу «" + taskName + "»: " + Failure(process);
                result.Errors.Add(description + Environment.NewLine + "Команда: schtasks.exe " + arguments);
                Log.Warn("schedule install failed for " + taskName + " (exit " + process.ExitCode +
                         "): " + Text.Trim(Text.SingleLine(process.Combined), 500) +
                         "; command: schtasks.exe " + arguments);
            }
        }

        private static void RemoveOne(ScheduleResult result, string taskName)
        {
            if (!IsInstalled(taskName))
            {
                result.Lines.Add("Задача «" + taskName + "» не установлена.");
                return;
            }

            string arguments = "/Delete /F /TN \"" + taskName + "\"";
            ProcResult process = RunSchtasks(arguments);
            if (process.ExitCode == 0)
            {
                result.Succeeded++;
                result.Lines.Add("Задача «" + taskName + "» удалена.");
                Log.Info("schedule: removed task " + taskName);
            }
            else
            {
                result.Failed++;
                string description = "не удалось удалить задачу «" + taskName + "»: " + Failure(process);
                result.Errors.Add(description + Environment.NewLine + "Команда: schtasks.exe " + arguments);
                Log.Warn("schedule remove failed for " + taskName + " (exit " + process.ExitCode +
                         "): " + Text.Trim(Text.SingleLine(process.Combined), 500));
            }
        }

        private static void ShowOne(ScheduleResult result, string taskName)
        {
            string arguments = "/Query /TN \"" + taskName + "\" /FO LIST /V";
            ProcResult process = RunSchtasks(arguments);
            if (process.ExitCode != 0)
            {
                result.Lines.Add("Задача «" + taskName + "» не установлена.");
                return;
            }

            result.Lines.Add("Задача «" + taskName + "»:");
            string output = process.StdOut.Trim();
            if (output.Length > 0)
            {
                result.Lines.Add(output);
            }
            else if (!string.IsNullOrWhiteSpace(process.StdErr))
            {
                result.Lines.Add(process.StdErr.Trim());
            }
        }

        private static string BuildDays(List<string> days)
        {
            var selected = new List<string>();
            if (days != null)
            {
                foreach (string day in days)
                {
                    string normalized = (day ?? string.Empty).Trim().ToLowerInvariant();
                    if (Array.IndexOf(DayKeys, normalized) >= 0 && !selected.Contains(normalized))
                    {
                        selected.Add(normalized);
                    }
                }
            }

            if (selected.Count == 0)
            {
                return string.Join(",", DayNames);
            }

            var builder = new StringBuilder();
            for (int i = 0; i < DayKeys.Length; i++)
            {
                if (!selected.Contains(DayKeys[i]))
                {
                    continue;
                }

                if (builder.Length > 0)
                {
                    builder.Append(',');
                }

                builder.Append(DayNames[i]);
            }

            return builder.ToString();
        }

        private static bool TryNormalizeTime(string value, out string normalized)
        {
            normalized = null;
            Match match = TimePattern.Match((value ?? string.Empty).Trim());
            if (!match.Success)
            {
                return false;
            }

            normalized = match.Groups[1].Value.PadLeft(2, '0') + ":" + match.Groups[2].Value;
            return true;
        }

        private static ProcResult RunSchtasks(string arguments)
        {
            string executable = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
            if (!File.Exists(executable))
            {
                executable = "schtasks.exe";
            }

            return Proc.Run(executable, arguments, 30000);
        }

        private static string Failure(ProcResult process)
        {
            string output = Text.Trim(Text.SingleLine(process.Combined), 500);
            if (string.IsNullOrEmpty(output))
            {
                return "schtasks завершился с кодом " + process.ExitCode;
            }

            return "код " + process.ExitCode + ": " + output;
        }
    }
}

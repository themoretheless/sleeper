using System;
using System.Collections.Generic;

namespace Sleeper
{
    internal sealed class StatusInfo
    {
        public bool Quiet { get; set; }
        public string Since { get; set; }
        public List<StepRecord> Steps { get; set; } = new List<StepRecord>();
    }

    internal static class StatusReport
    {
        public static StatusInfo Load()
        {
            var info = new StatusInfo();
            State state = State.Load();
            if (state == null)
            {
                return info;
            }

            info.Quiet = true;
            info.Since = state.EnteredAt;
            info.Steps = state.Steps ?? new List<StepRecord>();
            return info;
        }

        public static string Text(StatusInfo info)
        {
            if (info == null || !info.Quiet)
            {
                return "Тихий режим: выключен.";
            }

            var lines = new List<string>();
            lines.Add("Тихий режим: включён.");
            if (!string.IsNullOrEmpty(info.Since))
            {
                string local = TimeUtil.LocalDisplay(info.Since);
                lines.Add("Действует с: " + info.Since + (local != null ? " (" + local + ")" : string.Empty));
            }

            if (info.Steps.Count == 0)
            {
                lines.Add("Сохранённых шагов нет.");
            }
            else
            {
                lines.Add("Шаги:");
                foreach (StepRecord step in info.Steps)
                {
                    lines.Add("  " + (step.Ok ? "✓" : "!") + " " + (step.Id ?? "?") + " — " +
                              (step.Detail ?? string.Empty));
                }
            }

            return string.Join(Environment.NewLine, lines);
        }

        public static string JsonText(StatusInfo info)
        {
            var steps = new List<object>();
            if (info != null)
            {
                foreach (StepRecord step in info.Steps)
                {
                    steps.Add(new Dictionary<string, object>
                    {
                        ["id"] = step.Id,
                        ["ok"] = step.Ok,
                        ["detail"] = step.Detail
                    });
                }
            }

            var root = new Dictionary<string, object>
            {
                ["quiet"] = info != null && info.Quiet,
                ["since"] = info != null ? info.Since : null,
                ["platform"] = AppInfo.Platform,
                ["version"] = AppInfo.Version,
                ["steps"] = steps
            };

            return Json.Serialize(root);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Sleeper
{
    internal sealed class UsageException : Exception
    {
        public string Usage { get; private set; }

        public UsageException(string message, string usage = null) : base(message)
        {
            Usage = usage;
        }
    }

    internal static class Cli
    {
        private const string HelpUsage = "sleeper.exe help";
        private const string QuietUsage = "sleeper.exe quiet [--dry-run] [--json] [--force] [--no-hooks]";
        private const string LoudUsage = "sleeper.exe loud [--dry-run] [--json] [--force] [--no-hooks]";
        private const string ToggleUsage = "sleeper.exe toggle [--dry-run] [--json]";
        private const string StatusUsage = "sleeper.exe status [--json]";
        private const string DoctorUsage = "sleeper.exe doctor [--json]";
        private const string ConfigUsage = "sleeper.exe config [--path] [--show] [--init] [--edit]";
        private const string ScheduleUsage = "sleeper.exe schedule install|remove|show";
        private const string AutostartUsage = "sleeper.exe autostart enable|disable|status";

        public static int Run(string[] args)
        {
            try
            {
                return RunInternal(args);
            }
            catch (UsageException ex)
            {
                Log.Warn("usage error: " + ex.Message);
                Console.Error.WriteLine("Ошибка: " + ex.Message);
                if (!string.IsNullOrEmpty(ex.Usage))
                {
                    Console.Error.WriteLine("Использование: " + ex.Usage);
                }

                return 2;
            }
            catch (ConfigException ex)
            {
                Log.Error("config error: " + ex.Message);
                Console.Error.WriteLine("Ошибка конфигурации: " + ex.Message);
                return 1;
            }
            catch (StateException ex)
            {
                Log.Error("state error: " + ex.Message);
                Console.Error.WriteLine("Ошибка состояния: " + ex.Message);
                return 1;
            }
            catch (Exception ex)
            {
                Log.Error("unexpected CLI failure", ex);
                Console.Error.WriteLine("Внутренняя ошибка: " + ex.Message);
                return 1;
            }
        }

        private static int RunInternal(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                throw new UsageException("не указана команда", HelpUsage);
            }

            string command = (args[0] ?? string.Empty).Trim();
            if (command.Length == 0)
            {
                throw new UsageException("пустая команда", HelpUsage);
            }

            if (IsHelpFlag(command))
            {
                PrintHelp();
                return 0;
            }

            for (int i = 1; i < args.Length; i++)
            {
                if (IsHelpFlag(args[i]))
                {
                    PrintHelp();
                    return 0;
                }
            }

            string[] rest = new string[Math.Max(0, args.Length - 1)];
            if (rest.Length > 0)
            {
                Array.Copy(args, 1, rest, 0, rest.Length);
            }

            switch (command.ToLowerInvariant())
            {
                case "quiet":
                    return RunMode(command.ToLowerInvariant(), rest);
                case "loud":
                    return RunMode(command.ToLowerInvariant(), rest);
                case "toggle":
                    return RunMode(command.ToLowerInvariant(), rest);
                case "status":
                    return RunStatus(rest);
                case "doctor":
                    return RunDoctor(rest);
                case "config":
                    return RunConfig(rest);
                case "schedule":
                    return RunSchedule(rest);
                case "autostart":
                    return RunAutostart(rest);
                case "version":
                    if (rest.Length > 0)
                    {
                        throw new UsageException("команда version не принимает аргументов", "sleeper.exe version");
                    }

                    Console.Out.WriteLine("sleeper " + AppInfo.Version + " (" + AppInfo.Platform + ")");
                    return 0;
                case "help":
                    if (rest.Length > 0)
                    {
                        throw new UsageException("команда help не принимает аргументов", HelpUsage);
                    }

                    PrintHelp();
                    return 0;
                default:
                    throw new UsageException("неизвестная команда: " + command, HelpUsage);
            }
        }

        private static int RunMode(string command, string[] rest)
        {
            string usage;
            string[] allowed;
            switch (command)
            {
                case "quiet":
                    usage = QuietUsage;
                    allowed = new[] { "--dry-run", "--json", "--force", "--no-hooks" };
                    break;
                case "loud":
                    usage = LoudUsage;
                    allowed = new[] { "--dry-run", "--json", "--force", "--no-hooks" };
                    break;
                default:
                    usage = ToggleUsage;
                    allowed = new[] { "--dry-run", "--json" };
                    break;
            }

            HashSet<string> flags = ParseFlags(usage, rest, allowed);
            bool json = flags.Contains("--json");
            var options = new ModeOptions
            {
                DryRun = flags.Contains("--dry-run"),
                Force = flags.Contains("--force"),
                NoHooks = flags.Contains("--no-hooks")
            };

            Config config = LoadConfig();
            if (!options.DryRun)
            {
                EnsureUrlScheme();
            }

            ModeResult result;
            if (command == "quiet")
            {
                result = Modes.Quiet(config, options);
            }
            else if (command == "loud")
            {
                result = Modes.Loud(config, options);
            }
            else
            {
                result = Modes.Toggle(config, options);
            }

            foreach (string warning in result.Warnings)
            {
                WriteWarning(warning);
            }

            if (json)
            {
                Console.Out.WriteLine(BuildModeJson(result));
            }
            else
            {
                PrintModeText(result);
            }

            return result.Partial ? 3 : 0;
        }

        private static int RunStatus(string[] rest)
        {
            HashSet<string> flags = ParseFlags(StatusUsage, rest, "--json");
            StatusInfo info = StatusReport.Load();
            if (flags.Contains("--json"))
            {
                Console.Out.WriteLine(StatusReport.JsonText(info));
            }
            else
            {
                Console.Out.WriteLine(StatusReport.Text(info));
            }

            return 0;
        }

        private static int RunDoctor(string[] rest)
        {
            HashSet<string> flags = ParseFlags(DoctorUsage, rest, "--json");
            DoctorReport report = DoctorReport.Build();
            if (flags.Contains("--json"))
            {
                Console.Out.WriteLine(report.ToJson());
            }
            else
            {
                Console.Out.WriteLine(report.ReportText);
            }

            return report.FundamentalFailure ? 1 : 0;
        }

        private static int RunConfig(string[] rest)
        {
            HashSet<string> flags = ParseFlags(ConfigUsage, rest, "--path", "--show", "--init", "--edit");

            int actions = 0;
            actions += flags.Contains("--show") ? 1 : 0;
            actions += flags.Contains("--init") ? 1 : 0;
            actions += flags.Contains("--edit") ? 1 : 0;
            if (actions > 1)
            {
                throw new UsageException("одновременно можно указать только один из флагов --show/--init/--edit",
                    ConfigUsage);
            }

            if (flags.Contains("--path") && actions > 0)
            {
                throw new UsageException("флаг --path нельзя комбинировать с --show/--init/--edit", ConfigUsage);
            }

            if (flags.Contains("--show"))
            {
                if (!Config.Exists)
                {
                    Console.Error.WriteLine("Предупреждение: файл конфигурации не найден, показаны значения по умолчанию.");
                }

                Config config = LoadConfig();
                Console.Out.WriteLine(config.ToJson(true));
                return 0;
            }

            if (flags.Contains("--init"))
            {
                try
                {
                    Config.EnsureFile(out bool created);
                    Console.Out.WriteLine(created
                        ? "Конфигурация создана: " + Paths.ConfigFile
                        : "Конфигурация уже существует: " + Paths.ConfigFile);
                    return 0;
                }
                catch (Exception ex)
                {
                    Log.Error("creating config failed", ex);
                    Console.Error.WriteLine("Ошибка: не удалось создать конфигурацию: " + ex.Message);
                    return 1;
                }
            }

            if (flags.Contains("--edit"))
            {
                string error;
                if (Config.TryOpenInEditor(out error))
                {
                    Console.Out.WriteLine("Открываю " + Paths.ConfigFile);
                    return 0;
                }

                Console.Error.WriteLine("Ошибка: " + error);
                return 1;
            }

            Console.Out.WriteLine(Paths.ConfigFile);
            return 0;
        }

        private static int RunSchedule(string[] rest)
        {
            if (rest.Length != 1)
            {
                throw new UsageException("укажите одно действие: install, remove или show", ScheduleUsage);
            }

            string action = (rest[0] ?? string.Empty).Trim().ToLowerInvariant();
            if (action.Length == 0 || action[0] == '-')
            {
                throw new UsageException("неизвестное действие schedule: " + rest[0], ScheduleUsage);
            }

            ScheduleResult result;
            if (action == "install")
            {
                Config config = LoadConfig();
                result = Schedule.Install(config);
            }
            else if (action == "remove")
            {
                result = Schedule.Remove();
            }
            else if (action == "show")
            {
                result = Schedule.Show();
            }
            else
            {
                throw new UsageException("неизвестное действие schedule: " + rest[0], ScheduleUsage);
            }

            foreach (string line in result.Lines)
            {
                Console.Out.WriteLine(line);
            }

            foreach (string error in result.Errors)
            {
                Console.Error.WriteLine("Ошибка: " + error);
            }

            if (action == "show")
            {
                return 0;
            }

            return result.AllFailed ? 1 : (result.Failed > 0 ? 3 : 0);
        }

        private static int RunAutostart(string[] rest)
        {
            if (rest.Length != 1)
            {
                throw new UsageException("укажите одно действие: enable, disable или status", AutostartUsage);
            }

            string action = (rest[0] ?? string.Empty).Trim().ToLowerInvariant();
            if (action == "enable")
            {
                string error;
                if (!Autostart.Enable(out error))
                {
                    Console.Error.WriteLine("Ошибка: " + error);
                    return 1;
                }

                Config.TrySetLaunchAtLogin(true);
                Console.Out.WriteLine("Автозапуск включён: " + Autostart.ExpectedCommand);
                return 0;
            }

            if (action == "disable")
            {
                string error;
                if (!Autostart.Disable(out error))
                {
                    Console.Error.WriteLine("Ошибка: " + error);
                    return 1;
                }

                Config.TrySetLaunchAtLogin(false);
                Console.Out.WriteLine("Автозапуск выключен.");
                return 0;
            }

            if (action == "status")
            {
                AutostartStatus status = Autostart.GetStatus();
                if (!status.Enabled)
                {
                    Console.Out.WriteLine("Автозапуск выключен.");
                    return 0;
                }

                Console.Out.WriteLine("Автозапуск включён: " + status.Command +
                                      (status.PointsToCurrent ? string.Empty : " (указывает на другой файл)"));
                return 0;
            }

            throw new UsageException("неизвестное действие autostart: " + rest[0], AutostartUsage);
        }

        private static Config LoadConfig()
        {
            var warnings = new List<string>();
            Config config = Config.Load(warnings);
            foreach (string warning in warnings)
            {
                Log.Warn("config warning: " + warning);
                Console.Error.WriteLine("Предупреждение: " + warning);
            }

            return config;
        }

        private static HashSet<string> ParseFlags(string usage, string[] args, params string[] allowed)
        {
            var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in args)
            {
                string argument = (raw ?? string.Empty).Trim();
                if (argument.Length == 0)
                {
                    continue;
                }

                if (!argument.StartsWith("-", StringComparison.Ordinal))
                {
                    throw new UsageException("лишний аргумент: " + argument, usage);
                }

                string normalized = argument.ToLowerInvariant();
                if (Array.IndexOf(allowed, normalized) < 0)
                {
                    throw new UsageException("неизвестный флаг: " + argument, usage);
                }

                flags.Add(normalized);
            }

            return flags;
        }

        private static bool IsHelpFlag(string value)
        {
            return string.Equals(value, "-h", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, "--help", StringComparison.OrdinalIgnoreCase);
        }

        private static void EnsureUrlScheme()
        {
            try
            {
                UrlScheme.EnsureRegistered();
            }
            catch (Exception ex)
            {
                Log.Warn("URL scheme registration failed: " + ex.Message);
            }
        }

        private static void WriteWarning(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            Console.Error.WriteLine("Предупреждение: " + message);
        }

        private static string BuildModeJson(ModeResult result)
        {
            var steps = new List<object>();
            foreach (StepResult step in result.Steps)
            {
                steps.Add(new Dictionary<string, object>
                {
                    ["id"] = step.Id,
                    ["ok"] = step.Ok,
                    ["detail"] = step.Detail
                });
            }

            var root = new Dictionary<string, object>
            {
                ["mode"] = result.Mode,
                ["dryRun"] = result.DryRun,
                ["alreadyQuiet"] = result.AlreadyQuiet,
                ["restored"] = result.Restored,
                ["nothingToRestore"] = result.NothingToRestore,
                ["partial"] = result.Partial,
                ["since"] = result.EnteredAt,
                ["steps"] = steps
            };
            return Json.Serialize(root);
        }

        private static void PrintModeText(ModeResult result)
        {
            if (result.DryRun)
            {
                Console.Out.WriteLine("Пробный запуск (--dry-run): изменения не применялись.");
            }

            if (result.NothingToRestore)
            {
                Console.Out.WriteLine("Нечего восстанавливать: тихий режим не включён.");
                return;
            }

            if (string.Equals(result.Mode, "quiet", StringComparison.OrdinalIgnoreCase))
            {
                if (result.DryRun)
                {
                    Console.Out.WriteLine("План включения тихого режима:");
                }
                else if (result.AlreadyQuiet)
                {
                    Console.Out.WriteLine("Тихий режим уже включён; настройки применены повторно, " +
                                          "исходный снимок сохранён.");
                }
                else
                {
                    Console.Out.WriteLine("Тихий режим включён.");
                }
            }
            else
            {
                if (result.DryRun)
                {
                    Console.Out.WriteLine("План выключения тихого режима:");
                }
                else if (result.Partial)
                {
                    Console.Out.WriteLine(result.StateRemoved
                        ? "Восстановление выполнено частично; снимок удалён по --force."
                        : "Восстановление выполнено частично; state.json сохранён для повторной попытки.");
                }
                else
                {
                    Console.Out.WriteLine("Тихий режим выключен.");
                }
            }

            foreach (StepResult step in result.Steps)
            {
                Console.Out.WriteLine("  " + Text.Symbol(step.Ok, step.Skipped) + " " + step.Id + " — " +
                                      step.Detail);
            }

            if (!result.DryRun && !string.IsNullOrEmpty(result.EnteredAt) &&
                string.Equals(result.Mode, "quiet", StringComparison.OrdinalIgnoreCase))
            {
                Console.Out.WriteLine("Снимок состояния: " + result.EnteredAt);
            }

            if (result.Partial)
            {
                Console.Out.WriteLine("Некоторые шаги завершились с ошибкой (код 3).");
            }
        }

        private static void PrintHelp()
        {
            string[] lines =
            {
                "Sleeper " + AppInfo.Version + " — тихий режим для Windows",
                string.Empty,
                "Запуск без аргументов открывает приложение в системном трее.",
                string.Empty,
                "Использование:",
                "  " + QuietUsage,
                "  " + LoudUsage,
                "  " + ToggleUsage,
                "  " + StatusUsage,
                "  " + DoctorUsage,
                "  " + ConfigUsage,
                "  " + ScheduleUsage,
                "  " + AutostartUsage,
                "  sleeper.exe version",
                "  sleeper.exe help",
                string.Empty,
                "Команды:",
                "  quiet      включить тихий режим (идемпотентно; --force перезаписывает снимок)",
                "  loud       восстановить настройки; без state.json — ничего не делает; " +
                "--force удаляет снимок даже при частичном восстановлении",
                "  toggle     переключить режим в зависимости от наличия state.json",
                "  status     показать состояние; --json — машиночитаемый вывод",
                "  doctor     проверить доступные возможности Windows",
                "  config     путь к конфигурации; --show/--init/--edit",
                "  schedule   задачи планировщика: install, remove, show",
                "  autostart  запись HKCU\\...\\Run: enable, disable, status",
                string.Empty,
                "Коды выхода: 0 — успех; 1 — ошибка; 2 — неверные аргументы; 3 — частичный успех.",
                "Горячая клавиша в трее: Ctrl+Alt+Win+Q. Схема: sleeper://quiet|loud|toggle|status.",
                "Пути: %APPDATA%\\Sleeper\\config.json, state.json, sleeper.log.",
                "Переопределение: SLEEPER_HOME, SLEEPER_CONFIG; отладка: SLEEPER_DEBUG=1."
            };

            foreach (string line in lines)
            {
                Console.Out.WriteLine(line);
            }
        }
    }
}

using System;
using System.IO;
using System.Windows.Forms;

namespace Sleeper
{
    internal static class SleeperUri
    {
        private static readonly string[] Actions = { "quiet", "loud", "toggle", "status" };

        public static bool IsUri(string value)
        {
            return !string.IsNullOrEmpty(value) &&
                   value.TrimStart().StartsWith("sleeper:", StringComparison.OrdinalIgnoreCase);
        }

        public static string[] Normalize(string[] args)
        {
            if (args == null || args.Length == 0 || !IsUri(args[0]))
            {
                return args;
            }

            if (args.Length > 1)
            {
                throw new UsageException("ссылка sleeper:// не принимает дополнительных аргументов",
                    "sleeper://quiet|loud|toggle|status");
            }

            string action = args[0].Trim().Substring("sleeper:".Length).TrimStart('/');
            int cut = action.IndexOfAny(new[] { '/', '?', '#' });
            if (cut >= 0)
            {
                action = action.Substring(0, cut);
            }

            action = action.Trim().ToLowerInvariant();
            if (Array.IndexOf(Actions, action) < 0)
            {
                throw new UsageException("неизвестное действие в ссылке sleeper://: " +
                                         (action.Length > 0 ? action : "(пусто)"),
                    "sleeper://quiet|loud|toggle|status");
            }

            return new[] { action };
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length > 0)
                {
                    ConsoleHost.AttachForCli();
                }

                Log.Info("sleeper " + AppInfo.Version + " starting; args=[" + string.Join(" ", args) + "]");

                if (args.Length == 0)
                {
                    return TrayHost.Run();
                }

                string[] normalized = SleeperUri.Normalize(args);
                if (!ConsoleHost.HasConsole && IsTextUiInvocation(normalized))
                {
                    return RunTextCommandInDialog(normalized);
                }

                return Cli.Run(normalized);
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
                Log.Error("unhandled startup failure", ex);
                Console.Error.WriteLine("Внутренняя ошибка: " + ex.Message);
                if (args.Length == 0)
                {
                    try
                    {
                        Ui.ShowError("Sleeper", "Не удалось запустить Sleeper:\n" + ex.Message);
                    }
                    catch
                    {
                        // Nothing else we can do.
                    }
                }

                return 1;
            }
        }

        private static bool IsTextUiInvocation(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                return false;
            }

            string command = (args[0] ?? string.Empty).Trim().ToLowerInvariant();
            if (command == "status" || command == "doctor" || command == "help" ||
                IsHelpFlag(command))
            {
                return true;
            }

            for (int i = 1; i < args.Length; i++)
            {
                if (IsHelpFlag(args[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsHelpFlag(string value)
        {
            return string.Equals(value, "-h", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, "--help", StringComparison.OrdinalIgnoreCase);
        }

        private static string TextDialogTitle(string[] args)
        {
            string command = args != null && args.Length > 0
                ? (args[0] ?? string.Empty).Trim().ToLowerInvariant()
                : string.Empty;
            if (command == "help" || IsHelpFlag(command))
            {
                return "Sleeper — справка";
            }

            if (command == "doctor")
            {
                return "Sleeper — диагностика";
            }

            if (args != null)
            {
                for (int i = 1; i < args.Length; i++)
                {
                    if (IsHelpFlag(args[i]))
                    {
                        return "Sleeper — справка";
                    }
                }
            }

            return "Sleeper — статус";
        }

        private static int RunTextCommandInDialog(string[] args)
        {
            TextWriter originalOut = Console.Out;
            TextWriter originalError = Console.Error;
            var buffer = new StringWriter();
            int exitCode;
            try
            {
                Console.SetOut(buffer);
                Console.SetError(buffer);
                exitCode = Cli.Run(args);
            }
            catch (Exception ex)
            {
                Log.Error("text command in dialog failed", ex);
                buffer.WriteLine("Внутренняя ошибка: " + ex.Message);
                exitCode = 1;
            }
            finally
            {
                Console.SetOut(originalOut);
                Console.SetError(originalError);
            }

            string text = buffer.ToString().Trim();
            string title = TextDialogTitle(args);
            try
            {
                Application.EnableVisualStyles();
            }
            catch
            {
                // Visual styles are cosmetic.
            }

            if (text.Length == 0)
            {
                Ui.ShowError(title, "Команда завершилась с кодом " + exitCode + " и не вернула текст.");
            }
            else
            {
                Ui.ShowOutput(title, text);
            }

            return exitCode;
        }
    }
}

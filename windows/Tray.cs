using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace Sleeper
{
    internal static class TrayHost
    {
        private const string MutexName = @"Local\Sleeper.Tray.Instance";
        private const string ShowMenuEventName = @"Local\Sleeper.Tray.ShowMenu";

        public static int Run()
        {
            try
            {
                Paths.EnsureHome();
            }
            catch (Exception ex)
            {
                Log.Error("tray: cannot create Sleeper home directory", ex);
                Ui.ShowError("Sleeper", "Не удалось создать каталог настроек " + Paths.Home + ":\n" + ex.Message);
                return 1;
            }

            EventWaitHandle showMenu = null;
            try
            {
                showMenu = new EventWaitHandle(false, EventResetMode.AutoReset, ShowMenuEventName);
            }
            catch (Exception ex)
            {
                Log.Warn("tray: cannot create the show-menu event: " + ex.Message);
            }

            try
            {
                using (var mutex = new Mutex(false, MutexName))
                {
                    bool ownsMutex;
                    try
                    {
                        ownsMutex = mutex.WaitOne(0, false);
                    }
                    catch (AbandonedMutexException)
                    {
                        ownsMutex = true;
                        Log.Warn("tray: previous instance abandoned its mutex");
                    }

                    if (!ownsMutex)
                    {
                        SignalExistingInstance();
                        Log.Info("tray: another instance is running, signal sent");
                        return 0;
                    }

                    try
                    {
                        return RunApplication(showMenu);
                    }
                    finally
                    {
                        try
                        {
                            mutex.ReleaseMutex();
                        }
                        catch (Exception ex)
                        {
                            Log.Warn("tray: releasing mutex failed: " + ex.Message);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("tray: startup failed", ex);
                Ui.ShowError("Sleeper", "Не удалось запустить Sleeper:\n" + ex.Message);
                return 1;
            }
            finally
            {
                if (showMenu != null)
                {
                    showMenu.Dispose();
                }
            }
        }

        private static int RunApplication(EventWaitHandle showMenu)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                Log.Error("UI thread exception", e.Exception);
                Ui.ShowError("Sleeper", "Внутренняя ошибка: " + e.Exception.Message);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                var exception = e.ExceptionObject as Exception;
                Log.Error("unhandled exception", exception);
            };

            Config config = null;
            string configError = null;
            var warnings = new List<string>();
            try
            {
                config = Config.Load(warnings);
                foreach (string warning in warnings)
                {
                    Log.Warn("config warning: " + warning);
                }
            }
            catch (ConfigException ex)
            {
                Log.Error("tray: config is invalid, using defaults", ex);
                configError = ex.Message;
                config = Config.Defaults();
            }

            if (config.Ui.LaunchAtLogin)
            {
                AutostartStatus status = Autostart.GetStatus();
                if (!status.Enabled || !status.PointsToCurrent)
                {
                    string autostartError;
                    if (!Autostart.Enable(out autostartError))
                    {
                        Log.Warn("tray: enabling autostart from config failed; the registry write was rejected");
                    }
                }
            }

            try
            {
                UrlScheme.EnsureRegistered();
            }
            catch (Exception ex)
            {
                Log.Warn("tray: URL scheme registration failed: " + ex.Message);
            }

            using (var context = new TrayContext(showMenu, config, configError))
            {
                Application.Run(context);
            }

            return 0;
        }

        private static void SignalExistingInstance()
        {
            try
            {
                using (EventWaitHandle waitHandle = EventWaitHandle.OpenExisting(ShowMenuEventName))
                {
                    waitHandle.Set();
                }
            }
            catch (Exception ex)
            {
                Log.Info("tray: no running instance to signal: " + ex.Message);
            }
        }
    }

    internal sealed class TrayContext : ApplicationContext
    {
        private enum ModeKind
        {
            Quiet,
            Loud,
            Toggle
        }

        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _menu;
        private readonly ToolStripMenuItem _autostartItem;
        private readonly HotkeyWindow _hotkeyWindow;
        private readonly HotkeyBinding _hotkey;
        private readonly EventWaitHandle _showMenuEvent;
        private readonly System.Windows.Forms.Timer _statusTimer;
        private readonly Control _dispatcher;
        private readonly Icon _idleIcon;
        private readonly Icon _quietIcon;
        private Config _config;
        private bool _hotkeyRegistered;
        private bool _busy;
        private bool _doctorRunning;
        private bool _disposed;

        public TrayContext(EventWaitHandle showMenu, Config config, string configError)
        {
            _showMenuEvent = showMenu;
            _config = config ?? LoadConfigSafe();
            _idleIcon = Ui.CreateTrayIcon(false);
            _quietIcon = Ui.CreateTrayIcon(true);

            _dispatcher = CreateDispatcher();
            string hotkeyParseError;
            _hotkey = HotkeyBinding.TryCreate(_config.Hotkey, out hotkeyParseError) ?? HotkeyBinding.Default();
            if (!string.IsNullOrEmpty(hotkeyParseError))
            {
                Log.Warn("tray: " + hotkeyParseError + "; using Ctrl+Alt+Win+Q");
            }

            _menu = BuildMenu(out _autostartItem);
            _menu.Opening += delegate { _autostartItem.Checked = Autostart.IsEnabled(); };

            _notifyIcon = new NotifyIcon
            {
                ContextMenuStrip = _menu,
                Icon = _idleIcon,
                Text = "Sleeper — обычный режим",
                Visible = true
            };
            _notifyIcon.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    ShowMenu();
                }
            };

            _hotkeyWindow = null;
            try
            {
                var hotkeyWindow = new HotkeyWindow();
                hotkeyWindow.HotkeyPressed += delegate(int id)
                {
                    if (id == 1)
                    {
                        RunMode(ModeKind.Toggle);
                    }
                };

                _hotkeyWindow = hotkeyWindow;
                _hotkeyRegistered = NativeMethods.RegisterHotKey(hotkeyWindow.Handle, 1,
                    _hotkey.Modifiers, _hotkey.VirtualKey);
            }
            catch (Exception ex)
            {
                Log.Error("tray: hotkey window setup failed", ex);
            }

            if (!_hotkeyRegistered)
            {
                int code = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                string hotkeyError = "не удалось зарегистрировать горячую клавишу " + _hotkey.Description +
                                     (code != 0 ? " (ошибка " + code + ")" : string.Empty);
                Log.Warn("tray: hotkey " + _hotkey.Description + " is not available (Win32 " + code + ")");
                Notify("Sleeper", hotkeyError, ToolTipIcon.Warning);
            }

            RefreshIcon();
            StartMenuWaiter();

            _statusTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            _statusTimer.Tick += delegate
            {
                if (!_busy && !_disposed)
                {
                    RefreshIcon();
                }
            };
            _statusTimer.Start();

            if (!string.IsNullOrEmpty(configError))
            {
                Notify("Sleeper", "Конфигурация повреждена, используются значения по умолчанию. " +
                                  "Подробности — в «Диагностика».", ToolTipIcon.Warning);
            }
        }

        protected override void ExitThreadCore()
        {
            _disposed = true;
            try
            {
                if (_showMenuEvent != null)
                {
                    _showMenuEvent.Set();
                }
            }
            catch
            {
                // Ignore.
            }

            try
            {
                if (_hotkeyRegistered && _hotkeyWindow != null)
                {
                    NativeMethods.UnregisterHotKey(_hotkeyWindow.Handle, 1);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("tray: UnregisterHotKey failed: " + ex.Message);
            }

            try
            {
                if (_hotkeyWindow != null)
                {
                    _hotkeyWindow.Dispose();
                }
            }
            catch
            {
                // Ignore.
            }

            try
            {
                if (_notifyIcon != null)
                {
                    _notifyIcon.Visible = false;
                    _notifyIcon.Dispose();
                }
            }
            catch
            {
                // Ignore.
            }

            try
            {
                if (_statusTimer != null)
                {
                    _statusTimer.Stop();
                    _statusTimer.Dispose();
                }
            }
            catch
            {
                // Ignore.
            }

            try
            {
                _menu.Dispose();
            }
            catch
            {
                // Ignore.
            }

            try
            {
                _dispatcher.Dispose();
            }
            catch
            {
                // Ignore.
            }

            _idleIcon.Dispose();
            _quietIcon.Dispose();
            base.ExitThreadCore();
        }

        private Control CreateDispatcher()
        {
            var control = new Control();
            try
            {
                control.CreateControl();
            }
            catch (Exception ex)
            {
                Log.Warn("tray: dispatcher control creation failed: " + ex.Message);
            }

            if (control.IsHandleCreated)
            {
                return control;
            }

            control.Dispose();
            var form = new Form
            {
                ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.FixedToolWindow,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                Size = new Size(1, 1),
                ShowIcon = false,
                Opacity = 0.01
            };
            form.Show();
            return form;
        }

        private ContextMenuStrip BuildMenu(out ToolStripMenuItem autostartItem)
        {
            var menu = new ContextMenuStrip
            {
                Renderer = new DarkMenuRenderer(),
                BackColor = Ui.Surface,
                ForeColor = Ui.TextColor,
                Font = new Font("Segoe UI", 9f),
                ShowImageMargin = false,
                ShowCheckMargin = true,
                Padding = new Padding(0, 4, 0, 4),
                DropShadowEnabled = true
            };

            ToolStripMenuItem quiet = MenuItem("Тихий режим", delegate { RunMode(ModeKind.Quiet); });
            quiet.ShortcutKeyDisplayString = _hotkey != null ? _hotkey.Description : null;
            ToolStripMenuItem loud = MenuItem("Восстановить", delegate { RunMode(ModeKind.Loud); });
            ToolStripMenuItem status = MenuItem("Статус", delegate { ShowStatus(); });
            ToolStripMenuItem config = MenuItem("Открыть конфиг", delegate { OpenConfig(); });
            ToolStripMenuItem doctor = MenuItem("Диагностика", delegate { ShowDoctor(); });
            autostartItem = MenuItem("Запускать при входе", delegate { ToggleAutostart(); });
            autostartItem.CheckOnClick = false;
            autostartItem.Checked = Autostart.IsEnabled();
            ToolStripMenuItem quit = MenuItem("Выход", delegate { Quit(); });

            menu.Items.Add(quiet);
            menu.Items.Add(loud);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(status);
            menu.Items.Add(config);
            menu.Items.Add(doctor);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(autostartItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(quit);
            return menu;
        }

        private ToolStripMenuItem MenuItem(string text, EventHandler click)
        {
            var item = new ToolStripMenuItem(text)
            {
                ForeColor = Ui.TextColor,
                BackColor = Color.Transparent,
                Padding = new Padding(4, 2, 4, 2)
            };
            item.Click += click;
            return item;
        }

        private void StartMenuWaiter()
        {
            if (_showMenuEvent == null)
            {
                return;
            }

            var waiter = new Thread(delegate()
            {
                while (!_disposed)
                {
                    bool signaled;
                    try
                    {
                        signaled = _showMenuEvent.WaitOne(1000);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("tray: show-menu wait failed: " + ex.Message);
                        return;
                    }

                    if (signaled && !_disposed)
                    {
                        Post(ShowMenu);
                    }
                }
            })
            {
                IsBackground = true,
                Name = "Sleeper tray menu waiter"
            };
            waiter.Start();
        }

        private void Post(Action action)
        {
            try
            {
                if (_dispatcher != null && !_dispatcher.IsDisposed && _dispatcher.IsHandleCreated)
                {
                    _dispatcher.BeginInvoke(action);
                }
                else
                {
                    Log.Warn("tray: dispatcher is not available, dropping UI action");
                }
            }
            catch (Exception ex)
            {
                Log.Warn("tray: posting UI action failed: " + ex.Message);
            }
        }

        private void ShowMenu()
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _menu.Show(Cursor.Position);
            }
            catch (Exception ex)
            {
                Log.Warn("tray: showing menu failed: " + ex.Message);
            }
        }

        private void RunMode(ModeKind kind)
        {
            if (_busy)
            {
                Notify("Sleeper", "Операция уже выполняется.", ToolTipIcon.Info);
                return;
            }

            _busy = true;
            try
            {
                _notifyIcon.Text = "Sleeper — выполняется…";
            }
            catch
            {
                // Tooltip text is cosmetic.
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                ModeResult result = null;
                Exception error = null;
                Config config = null;
                try
                {
                    config = LoadConfigForAction();
                    var options = new ModeOptions();
                    if (kind == ModeKind.Quiet)
                    {
                        result = Modes.Quiet(config, options);
                    }
                    else if (kind == ModeKind.Loud)
                    {
                        result = Modes.Loud(config, options);
                    }
                    else
                    {
                        result = Modes.Toggle(config, options);
                    }
                }
                catch (Exception ex)
                {
                    error = ex;
                    Log.Error("tray: mode operation failed", ex);
                }

                Config finishConfig = config;
                Post(delegate { FinishMode(result, error, finishConfig); });
            });
        }

        private void FinishMode(ModeResult result, Exception error, Config config)
        {
            _busy = false;
            RefreshIcon();

            string message;
            ToolTipIcon icon = ToolTipIcon.Info;
            if (error != null)
            {
                message = "Ошибка: " + error.Message;
                icon = ToolTipIcon.Error;
            }
            else if (result == null)
            {
                message = "Операция завершилась без результата.";
                icon = ToolTipIcon.Warning;
            }
            else if (result.NothingToRestore)
            {
                message = "Нечего восстанавливать: тихий режим не включён.";
            }
            else if (string.Equals(result.Mode, "quiet", StringComparison.OrdinalIgnoreCase))
            {
                if (result.Partial)
                {
                    message = "Тихий режим включён частично: часть шагов завершилась с ошибкой. " +
                              "Подробности — в «Статус».";
                    icon = ToolTipIcon.Warning;
                }
                else if (result.AlreadyQuiet)
                {
                    message = "Тихий режим уже включён; настройки применены повторно.";
                }
                else
                {
                    message = "Тихий режим включён.";
                }
            }
            else
            {
                if (result.Partial)
                {
                    message = "Восстановление выполнено частично; state.json сохранён для повторной попытки.";
                    icon = ToolTipIcon.Warning;
                }
                else
                {
                    message = "Тихий режим выключен.";
                }
            }

            if ((config ?? _config).Ui.Notifications)
            {
                Notify("Sleeper", message, icon);
            }
        }

        private void ShowStatus()
        {
            try
            {
                StatusInfo info = StatusReport.Load();
                Ui.ShowOutput("Sleeper — статус", StatusReport.Text(info));
            }
            catch (Exception ex)
            {
                Log.Error("tray: reading status failed", ex);
                Ui.ShowError("Sleeper — статус", ex.Message);
            }
        }

        private void ShowDoctor()
        {
            if (_doctorRunning)
            {
                Notify("Sleeper", "Диагностика уже выполняется.", ToolTipIcon.Info);
                return;
            }

            _doctorRunning = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                DoctorReport report = null;
                Exception error = null;
                try
                {
                    report = DoctorReport.Build();
                }
                catch (Exception ex)
                {
                    error = ex;
                    Log.Error("tray: doctor failed", ex);
                }

                Post(delegate
                {
                    _doctorRunning = false;
                    if (error != null)
                    {
                        Ui.ShowError("Sleeper — диагностика", error.Message);
                    }
                    else
                    {
                        Ui.ShowOutput("Sleeper — диагностика", report.ReportText);
                    }
                });
            });
        }

        private void OpenConfig()
        {
            string error;
            if (!Config.TryOpenInEditor(out error))
            {
                Ui.ShowError("Sleeper — конфигурация", error);
            }
        }

        private void ToggleAutostart()
        {
            bool enable = !Autostart.IsEnabled();
            string error;
            bool ok = enable ? Autostart.Enable(out error) : Autostart.Disable(out error);
            if (!ok)
            {
                Ui.ShowError("Sleeper — автозапуск", error);
                return;
            }

            Config.TrySetLaunchAtLogin(enable);
            _autostartItem.Checked = enable;
            Notify("Sleeper", enable ? "Автозапуск включён." : "Автозапуск выключен.", ToolTipIcon.Info);
        }

        private void Quit()
        {
            try
            {
                _notifyIcon.Visible = false;
            }
            catch
            {
                // Ignore.
            }

            ExitThread();
        }

        private void RefreshIcon()
        {
            bool quiet;
            try
            {
                // Loading (not just File.Exists) also quarantines a corrupt state.json,
                // so the tray stops reporting a phantom quiet mode.
                quiet = State.Load() != null;
            }
            catch (Exception ex)
            {
                quiet = State.Exists;
                Log.Warn("tray: state check failed: " + ex.Message);
            }

            _notifyIcon.Icon = quiet ? _quietIcon : _idleIcon;
            _notifyIcon.Text = quiet ? "Sleeper — тихий режим" : "Sleeper — обычный режим";
        }

        private void Notify(string title, string message, ToolTipIcon icon)
        {
            try
            {
                if (!_config.Ui.Notifications)
                {
                    return;
                }

                _notifyIcon.ShowBalloonTip(4000, title, Text.Trim(message, 250), icon);
            }
            catch (Exception ex)
            {
                Log.Warn("tray: balloon notification failed: " + ex.Message);
            }
        }

        private Config LoadConfigSafe()
        {
            try
            {
                return LoadConfigForAction();
            }
            catch (Exception ex)
            {
                Log.Error("tray: config load failed, using defaults for startup only", ex);
                return Config.Defaults();
            }
        }

        private Config LoadConfigForAction()
        {
            var warnings = new List<string>();
            Config config = Config.Load(warnings);
            foreach (string warning in warnings)
            {
                Log.Warn("config warning: " + warning);
            }

            return config;
        }

        private sealed class HotkeyWindow : NativeWindow, IDisposable
        {
            public event Action<int> HotkeyPressed;

            public HotkeyWindow()
            {
                CreateHandle(new CreateParams
                {
                    Caption = "SleeperHotkeyWindow",
                    ClassName = "STATIC",
                    Style = unchecked((int)0x80000000)
                });
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == NativeMethods.WmHotkey)
                {
                    Action<int> handler = HotkeyPressed;
                    if (handler != null)
                    {
                        handler(m.WParam.ToInt32());
                    }
                }

                base.WndProc(ref m);
            }

            public void Dispose()
            {
                try
                {
                    DestroyHandle();
                }
                catch
                {
                    // Ignore.
                }
            }
        }
    }
}

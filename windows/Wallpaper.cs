using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace Sleeper
{
    internal sealed class WallpaperCapture
    {
        public List<WallpaperState> Monitors { get; set; } = new List<WallpaperState>();
        public int? Position { get; set; }
        public bool ComAvailable { get; set; }
        public string Error { get; set; }
    }

    internal sealed class WallpaperApplyInfo
    {
        public bool Ok { get; set; }
        public bool Generated { get; set; }
        public bool UsedFallback { get; set; }
        public string Path { get; set; }
        public int Applied { get; set; }
        public int Failed { get; set; }
        public List<string> Errors { get; set; } = new List<string>();
    }

    internal sealed class WallpaperRestoreInfo
    {
        public bool Ok { get; set; }
        public int Restored { get; set; }
        public int Failed { get; set; }
        public int WarningCount { get; set; }
        public int Skipped { get; set; }
        public List<string> Errors { get; set; } = new List<string>();
    }

    internal static class Wallpaper
    {
        private const uint SpiSetDesktopWallpaper = 0x0014;
        private const uint SpifUpdateIniFile = 0x01;
        private const uint SpifSendWinIniChange = 0x02;
        private const int DesktopWallpaperFill = 4;
        private const uint WmCommand = 0x0111;
        private const uint DesktopToggleIconsCommand = 0x7402;
        private const string PersonalizeKey = @"Control Panel\Desktop";
        private const string ExplorerAdvancedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SystemParametersInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint parameter, string value, uint winIni);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className,
            string windowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [ComImport]
        [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDesktopWallpaper
        {
            void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId,
                [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);

            void GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId, out IntPtr wallpaper);
            void GetMonitorDevicePathAt(uint monitorIndex, out IntPtr monitorId);
            void GetMonitorDevicePathCount(out uint count);
            void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId, out RECT rect);
            void SetBackgroundColor(uint color);
            void GetBackgroundColor(out uint color);
            void SetPosition(int position);
            void GetPosition(out int position);
            void SetSlideshow(IntPtr items);
            void GetSlideshow(out IntPtr items);
            void SetSlideshowOptions(int options, uint slideshowTick);
            void GetSlideshowOptions(out int options, out uint slideshowTick);

            void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string monitorId, int direction);
            void GetStatus(out int status);
            void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
        }

        private sealed class WallpaperMonitor
        {
            public string Id;
            public RECT Rect;
        }

        public static bool IsApiAvailable()
        {
            string error;
            IDesktopWallpaper api = CreateApi(out error);
            if (api == null)
            {
                return false;
            }

            Release(api);
            return true;
        }

        public static WallpaperCapture Capture(IList<DisplayInfo> displays)
        {
            var capture = new WallpaperCapture();
            string error;
            IDesktopWallpaper api = CreateApi(out error);
            capture.ComAvailable = api != null;
            capture.Error = error;

            if (api == null)
            {
                Log.Warn("IDesktopWallpaper unavailable, using registry/SPI fallback: " + error);
                capture.Monitors.Add(new WallpaperState
                {
                    Screen = "all displays",
                    Url = ReadRegistryWallpaper(),
                    MonitorId = null
                });
                return capture;
            }

            try
            {
                try
                {
                    int position;
                    api.GetPosition(out position);
                    capture.Position = position;
                }
                catch (Exception ex)
                {
                    Log.Warn("GetPosition failed: " + ex.Message);
                }

                List<WallpaperMonitor> monitors = GetMonitors(api);
                if (monitors.Count == 0)
                {
                    capture.Monitors.Add(new WallpaperState
                    {
                        Screen = "all displays",
                        Url = ReadWallpaper(api, null),
                        MonitorId = null
                    });
                    return capture;
                }

                foreach (WallpaperMonitor monitor in monitors)
                {
                    DisplayInfo match = FindByRect(monitor.Rect, displays);
                    capture.Monitors.Add(new WallpaperState
                    {
                        Screen = match != null ? match.Label : monitor.Id,
                        Url = ReadWallpaper(api, monitor.Id),
                        MonitorId = monitor.Id
                    });
                }
            }
            catch (Exception ex)
            {
                capture.Error = ex.Message;
                Log.Warn("wallpaper capture failed: " + ex.Message);
                if (capture.Monitors.Count == 0)
                {
                    capture.ComAvailable = false;
                    capture.Monitors.Add(new WallpaperState
                    {
                        Screen = "all displays",
                        Url = ReadRegistryWallpaper(),
                        MonitorId = null
                    });
                }
            }
            finally
            {
                Release(api);
            }

            return capture;
        }

        public static WallpaperApplyInfo Apply(WallpaperConfig config, IList<DisplayInfo> displays)
        {
            var info = new WallpaperApplyInfo();
            if (config == null)
            {
                info.Errors.Add("конфигурация обоев отсутствует");
                return info;
            }

            string path;
            bool generated;
            string resolveError;
            if (!TryResolveTarget(config, true, out path, out generated, out resolveError))
            {
                info.Errors.Add(resolveError);
                return info;
            }

            info.Path = path;
            info.Generated = generated;

            if (!string.IsNullOrEmpty(resolveError))
            {
                info.Errors.Add(resolveError);
            }

            string error;
            IDesktopWallpaper api = CreateApi(out error);
            if (api == null)
            {
                Log.Warn("IDesktopWallpaper unavailable, applying wallpaper via SPI: " + error);
                info.UsedFallback = true;
                if (SetViaSpi(path, out error))
                {
                    info.Ok = true;
                    info.Applied = 1;
                }
                else
                {
                    info.Errors.Add(error);
                }

                return info;
            }

            try
            {
                if (generated)
                {
                    try
                    {
                        api.SetPosition(DesktopWallpaperFill);
                    }
                    catch (Exception ex)
                    {
                        info.Failed++;
                        info.Errors.Add("не удалось установить режим Fill для обоев: " + ex.Message);
                        Log.Warn("SetPosition failed: " + ex.Message);
                    }
                }

                List<WallpaperMonitor> monitors = GetMonitors(api);
                if (monitors.Count == 0)
                {
                    try
                    {
                        api.SetWallpaper(null, path);
                        info.Applied = 1;
                    }
                    catch (Exception ex)
                    {
                        info.Errors.Add(ex.Message);
                        Log.Warn("SetWallpaper(all) failed: " + ex.Message);
                    }
                }
                else
                {
                    foreach (WallpaperMonitor monitor in monitors)
                    {
                        try
                        {
                            api.SetWallpaper(monitor.Id, path);
                            info.Applied++;
                        }
                        catch (Exception ex)
                        {
                            info.Failed++;
                            string message = "SetWallpaper failed for " + monitor.Id + ": " + ex.Message;
                            info.Errors.Add(message);
                            Log.Warn(message);
                        }
                    }
                }

            }
            catch (Exception ex)
            {
                string message = "IDesktopWallpaper apply failed: " + ex.Message;
                info.Errors.Add(message);
                Log.Warn(message);
            }
            finally
            {
                Release(api);
            }

            if (info.Applied == 0)
            {
                Log.Warn("all IDesktopWallpaper calls failed; falling back to SPI");
                info.UsedFallback = true;
                if (SetViaSpi(path, out error))
                {
                    info.Applied = 1;
                }
                else
                {
                    info.Errors.Add(error);
                }
            }

            info.Ok = info.Applied > 0;
            return info;
        }

        public static WallpaperRestoreInfo Restore(IList<WallpaperState> wallpapers, int? position)
        {
            var info = new WallpaperRestoreInfo();
            if ((wallpapers == null || wallpapers.Count == 0) && !position.HasValue)
            {
                info.Ok = true;
                return info;
            }

            string error;
            IDesktopWallpaper api = CreateApi(out error);
            if (api == null)
            {
                Log.Warn("IDesktopWallpaper unavailable during restore: " + error);
                string fallbackUrl = null;
                if (wallpapers != null)
                {
                    foreach (WallpaperState wallpaper in wallpapers)
                    {
                        if (!string.IsNullOrEmpty(wallpaper.Url))
                        {
                            fallbackUrl = wallpaper.Url;
                            break;
                        }
                    }
                }

                if (fallbackUrl == null)
                {
                    if (wallpapers != null && wallpapers.Count > 0)
                    {
                        info.WarningCount++;
                        info.Errors.Add("прежние обои были сплошным цветом; восстановление через SPI невозможно");
                    }
                    else if (position.HasValue)
                    {
                        info.WarningCount++;
                        info.Errors.Add("режим размещения обоев нельзя восстановить без IDesktopWallpaper");
                    }
                }
                else if (SetViaSpi(fallbackUrl, out error))
                {
                    info.Restored = 1;
                }
                else
                {
                    info.Failed++;
                    info.Errors.Add(error);
                }

                info.Ok = info.Failed == 0;
                return info;
            }

            try
            {
                HashSet<string> currentMonitorIds = GetMonitorIdSet(api);
                if (wallpapers != null)
                {
                    foreach (WallpaperState wallpaper in wallpapers)
                    {
                        if (!string.IsNullOrEmpty(wallpaper.MonitorId) && currentMonitorIds != null &&
                            !currentMonitorIds.Contains(wallpaper.MonitorId))
                        {
                            info.Skipped++;
                            Log.Info("wallpaper restore: monitor is no longer connected: " +
                                     wallpaper.MonitorId);
                            continue;
                        }

                        if (string.IsNullOrEmpty(wallpaper.MonitorId))
                        {
                            if (!string.IsNullOrEmpty(wallpaper.Url) && SetViaSpi(wallpaper.Url, out error))
                            {
                                info.Restored++;
                            }
                            else
                            {
                                info.WarningCount++;
                                info.Errors.Add("не удалось восстановить обои через SPI");
                            }

                            continue;
                        }

                        try
                        {
                            if (string.IsNullOrEmpty(wallpaper.Url))
                            {
                                api.SetWallpaper(wallpaper.MonitorId, null);
                            }
                            else
                            {
                                api.SetWallpaper(wallpaper.MonitorId, wallpaper.Url);
                            }

                            info.Restored++;
                        }
                        catch (Exception ex)
                        {
                            if (string.IsNullOrEmpty(wallpaper.Url))
                            {
                                info.WarningCount++;
                                info.Errors.Add("обои на " + DisplayName(wallpaper) +
                                                " были сплошным цветом и не восстанавливаются через IDesktopWallpaper");
                            }
                            else
                            {
                                info.Failed++;
                                info.Errors.Add("не удалось восстановить обои на " + DisplayName(wallpaper) +
                                                ": " + ex.Message);
                            }

                            Log.Warn("wallpaper restore failed for " + DisplayName(wallpaper) + ": " +
                                     ex.Message);
                        }
                    }
                }

                if (position.HasValue)
                {
                    try
                    {
                        api.SetPosition(position.Value);
                    }
                    catch (Exception ex)
                    {
                        info.Failed++;
                        info.Errors.Add("не удалось восстановить режим размещения обоев: " + ex.Message);
                        Log.Warn("wallpaper position restore failed: " + ex.Message);
                    }
                }
            }
            finally
            {
                Release(api);
            }

            info.Ok = info.Failed == 0;
            return info;
        }

        public static bool TryResolveTarget(WallpaperConfig config, bool generate, out string path,
            out bool generated, out string error)
        {
            path = null;
            generated = false;
            error = null;

            if (config == null)
            {
                error = "конфигурация обоев отсутствует";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(config.Image))
            {
                string image = config.Image.Trim();
                if (File.Exists(image))
                {
                    path = Path.GetFullPath(image);
                    return true;
                }

                error = "файл wallpaper.image не найден: " + image + "; используется цвет";
                Log.Warn("wallpaper.image not found: " + image + "; falling back to a solid colour");
            }

            string colorText = string.IsNullOrWhiteSpace(config.Color) ? "#141414" : config.Color.Trim();
            if (!IsHexColor(colorText))
            {
                colorText = "#141414";
            }

            string hash = ShortHash("solid:" + colorText.ToLowerInvariant());
            path = Path.Combine(Paths.Home, "wallpaper-" + hash + ".bmp");
            generated = true;

            if (!generate)
            {
                return true;
            }

            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > 0)
                {
                    return true;
                }

                Paths.EnsureHome();
                Color color;
                try
                {
                    color = ColorTranslator.FromHtml(colorText);
                }
                catch
                {
                    color = Color.FromArgb(0x14, 0x14, 0x14);
                }

                using (var bitmap = new Bitmap(16, 16))
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.Clear(color);
                    bitmap.Save(path, ImageFormat.Bmp);
                }

                Log.Info("generated wallpaper " + path + " (" + colorText + ")");
                return true;
            }
            catch (Exception ex)
            {
                error = "не удалось создать обои " + path + ": " + ex.Message;
                Log.Error("wallpaper generation failed", ex);
                return false;
            }
        }

        public static bool GetHideIcons()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(ExplorerAdvancedKey, false))
                {
                    object value = key != null ? key.GetValue("HideIcons") : null;
                    if (value == null)
                    {
                        return false;
                    }

                    return Convert.ToInt32(value, CultureInfo.InvariantCulture) != 0;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("reading HideIcons failed: " + ex.Message);
                return false;
            }
        }

        public static bool SetHideIcons(bool hide, out string error, out string note)
        {
            error = null;
            note = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(ExplorerAdvancedKey))
                {
                    if (key == null)
                    {
                        error = "не удалось открыть раздел реестра " + ExplorerAdvancedKey;
                        return false;
                    }

                    key.SetValue("HideIcons", hide ? 1 : 0, RegistryValueKind.DWord);
                }

                string liveNote;
                try
                {
                    TrySetDesktopIconsVisible(!hide, out liveNote);
                }
                catch (Exception ex)
                {
                    liveNote = "не удалось обновить значки на живом рабочем столе; " +
                               "изменение применится после обновления Explorer: " + ex.Message;
                    Log.Warn("desktop icons: live update failed: " + ex.Message);
                }

                if (!string.IsNullOrEmpty(liveNote))
                {
                    note = liveNote;
                }

                NativeMethods.BroadcastSettingChange("TraySettings");
                NativeMethods.NotifyShellAssociationsChanged();
                Log.Info("desktop icons " + (hide ? "hidden" : "shown") + "; " +
                         (note ?? "live desktop state not checked"));
                return true;
            }
            catch (Exception ex)
            {
                error = "не удалось изменить HideIcons: " + ex.Message;
                Log.Warn("changing HideIcons failed: " + ex.Message);
                return false;
            }
        }

        private static void TrySetDesktopIconsVisible(bool visible, out string note)
        {
            note = null;
            IntPtr defView = FindDesktopView();
            if (defView == IntPtr.Zero)
            {
                note = (visible ? "показ" : "скрытие") + " значков применится после обновления Explorer: " +
                       "окно SHELLDLL_DefView не найдено";
                Log.Warn("desktop icons: SHELLDLL_DefView not found; registry updated only");
                return;
            }

            IntPtr listView = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
            IntPtr stateWindow = listView != IntPtr.Zero ? listView : defView;
            if (IsWindowVisible(stateWindow) == visible)
            {
                note = visible ? "значки уже показаны" : "значки уже скрыты";
                return;
            }

            UIntPtr ignored;
            IntPtr result = NativeMethods.SendMessageTimeout(defView, WmCommand,
                new UIntPtr(DesktopToggleIconsCommand), IntPtr.Zero, NativeMethods.SmtoAbortIfHung,
                2000, out ignored);
            bool sent = result != IntPtr.Zero;
            if (IsWindowVisible(stateWindow) == visible)
            {
                note = visible ? "значки показаны" : "значки скрыты";
                return;
            }

            note = (visible ? "показ" : "скрытие") + " значков применится после обновления Explorer: " +
                   (sent ? "Explorer не переключил значки" : "не удалось отправить WM_COMMAND 0x7402");
            Log.Warn(sent
                ? "desktop icons: Explorer did not apply WM_COMMAND 0x7402"
                : "desktop icons: SendMessageTimeout(WM_COMMAND 0x7402) failed or timed out");
        }

        private static IntPtr FindDesktopView()
        {
            IntPtr progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                IntPtr view = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (view != IntPtr.Zero)
                {
                    return view;
                }
            }

            IntPtr found = IntPtr.Zero;
            EnumWindowsProc callback = delegate(IntPtr hWnd, IntPtr lParam)
            {
                try
                {
                    var className = new StringBuilder(64);
                    if (GetClassName(hWnd, className, className.Capacity) <= 0)
                    {
                        return true;
                    }

                    if (!string.Equals(className.ToString(), "WorkerW", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    IntPtr view = FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                    if (view == IntPtr.Zero)
                    {
                        return true;
                    }

                    found = view;
                    return false;
                }
                catch (Exception ex)
                {
                    Log.Warn("desktop icons: inspecting a window failed: " + ex.Message);
                    return true;
                }
            };

            try
            {
                EnumWindows(callback, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                Log.Warn("desktop icons: EnumWindows failed: " + ex.Message);
            }
            finally
            {
                GC.KeepAlive(callback);
            }

            return found;
        }

        private static IDesktopWallpaper CreateApi(out string error)
        {
            error = null;
            try
            {
                Guid clsid = new Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD");
                Type type = Type.GetTypeFromCLSID(clsid, false);
                if (type == null)
                {
                    error = "DesktopWallpaper COM class is not registered";
                    return null;
                }

                var api = Activator.CreateInstance(type) as IDesktopWallpaper;
                if (api == null)
                {
                    error = "DesktopWallpaper COM object does not implement IDesktopWallpaper";
                }

                return api;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Warn("creating IDesktopWallpaper failed: " + ex.Message);
                return null;
            }
        }

        private static void Release(IDesktopWallpaper api)
        {
            try
            {
                if (api != null)
                {
                    Marshal.FinalReleaseComObject(api);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("releasing IDesktopWallpaper failed: " + ex.Message);
            }
        }

        private static HashSet<string> GetMonitorIdSet(IDesktopWallpaper api)
        {
            try
            {
                var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (WallpaperMonitor monitor in GetMonitors(api))
                {
                    ids.Add(monitor.Id);
                }

                return ids;
            }
            catch (Exception ex)
            {
                Log.Warn("could not enumerate current wallpaper monitors: " + ex.Message);
                return null;
            }
        }

        private static List<WallpaperMonitor> GetMonitors(IDesktopWallpaper api)
        {
            var monitors = new List<WallpaperMonitor>();
            uint count;
            api.GetMonitorDevicePathCount(out count);
            for (uint i = 0; i < count; i++)
            {
                IntPtr pointer = IntPtr.Zero;
                try
                {
                    api.GetMonitorDevicePathAt(i, out pointer);
                    string id = pointer != IntPtr.Zero ? Marshal.PtrToStringUni(pointer) : null;
                    if (string.IsNullOrEmpty(id))
                    {
                        continue;
                    }

                    RECT rect = new RECT();
                    try
                    {
                        api.GetMonitorRECT(id, out rect);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("GetMonitorRECT failed for " + id + ": " + ex.Message);
                    }

                    monitors.Add(new WallpaperMonitor { Id = id, Rect = rect });
                }
                finally
                {
                    if (pointer != IntPtr.Zero)
                    {
                        Marshal.FreeCoTaskMem(pointer);
                    }
                }
            }

            return monitors;
        }

        private static string ReadWallpaper(IDesktopWallpaper api, string monitorId)
        {
            IntPtr pointer = IntPtr.Zero;
            try
            {
                api.GetWallpaper(monitorId, out pointer);
                string path = pointer != IntPtr.Zero ? Marshal.PtrToStringUni(pointer) : null;
                return string.IsNullOrWhiteSpace(path) ? null : path;
            }
            catch (Exception ex)
            {
                Log.Warn("GetWallpaper failed for " + (monitorId ?? "all") + ": " + ex.Message);
                return null;
            }
            finally
            {
                if (pointer != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(pointer);
                }
            }
        }

        private static bool SetViaSpi(string path, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(path))
            {
                error = "путь к обоям не задан";
                return false;
            }

            try
            {
                if (!SystemParametersInfo(SpiSetDesktopWallpaper, 0, path,
                        SpifUpdateIniFile | SpifSendWinIniChange))
                {
                    error = "SystemParametersInfo(SPI_SETDESKWALLPAPER) завершился с ошибкой " +
                            Marshal.GetLastWin32Error();
                    Log.Warn("SystemParametersInfo(SPI_SETDESKWALLPAPER) failed with Win32 error " +
                             Marshal.GetLastWin32Error());
                    return false;
                }

                Log.Info("wallpaper set via SPI: " + path);
                return true;
            }
            catch (Exception ex)
            {
                error = "SPI_SETDESKWALLPAPER: " + ex.Message;
                Log.Warn("SPI_SETDESKWALLPAPER threw: " + ex.Message);
                return false;
            }
        }

        private static string ReadRegistryWallpaper()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(PersonalizeKey, false))
                {
                    string path = key != null ? key.GetValue("WallPaper") as string : null;
                    return string.IsNullOrWhiteSpace(path) ? null : path;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("reading WallPaper registry value failed: " + ex.Message);
                return null;
            }
        }

        private static DisplayInfo FindByRect(RECT rect, IList<DisplayInfo> displays)
        {
            if (displays == null || (rect.Right == 0 && rect.Bottom == 0))
            {
                return null;
            }

            foreach (DisplayInfo display in displays)
            {
                if (display.Bounds.Left == rect.Left && display.Bounds.Top == rect.Top &&
                    display.Bounds.Right == rect.Right && display.Bounds.Bottom == rect.Bottom)
                {
                    return display;
                }
            }

            return null;
        }

        private static string DisplayName(WallpaperState wallpaper)
        {
            return !string.IsNullOrEmpty(wallpaper.Screen) ? wallpaper.Screen : "монитор";
        }

        private static bool IsHexColor(string value)
        {
            if (value == null || value.Length != 7 || value[0] != '#')
            {
                return false;
            }

            for (int i = 1; i < value.Length; i++)
            {
                if (!Uri.IsHexDigit(value[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static string ShortHash(string value)
        {
            using (SHA1 sha1 = SHA1.Create())
            {
                byte[] hash = sha1.ComputeHash(Encoding.UTF8.GetBytes(value));
                var builder = new StringBuilder();
                for (int i = 0; i < 4; i++)
                {
                    builder.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }

                return builder.ToString();
            }
        }
    }
}

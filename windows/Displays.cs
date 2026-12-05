using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Sleeper
{
    internal sealed class DisplayInfo
    {
        public IntPtr HMonitor { get; set; }
        public string DeviceName { get; set; }
        public string MonitorId { get; set; }
        public string Name { get; set; }
        public bool Primary { get; set; }
        public RECT Bounds { get; set; }

        public bool NativeSupported { get; set; }
        public int? NativeBrightness { get; set; }
        public string NativeInstance { get; set; }

        public bool DdcSupported { get; set; }
        public int? DdcCurrent { get; set; }
        public int? DdcMin { get; set; }
        public int? DdcMax { get; set; }
        public string DdcError { get; set; }

        public bool GammaSupported { get; set; }
        public string GammaError { get; set; }

        public string Method
        {
            get
            {
                if (NativeSupported)
                {
                    return "native";
                }

                if (DdcSupported)
                {
                    return "ddc";
                }

                return GammaSupported ? "gamma-only" : "none";
            }
        }

        public string Label
        {
            get
            {
                if (!string.IsNullOrEmpty(Name))
                {
                    return Name;
                }

                return DeviceName ?? "display";
            }
        }
    }

    internal static class Displays
    {
        private const uint MonitorInfoPrimary = 0x00000001;
        private static readonly Regex HardwareIdPattern = new Regex(@"^[A-Z]{3}[0-9A-Z]{4}",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAY_DEVICE
        {
            public int cb;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;

            public uint StateFlags;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback,
            IntPtr data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetMonitorInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX monitorInfo);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "EnumDisplayDevicesW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayDevices(string device, uint deviceNumber, ref DISPLAY_DEVICE displayDevice,
            uint flags);

        public static List<DisplayInfo> Enumerate(bool probe)
        {
            var displays = new List<DisplayInfo>();
            try
            {
                MonitorEnumProc callback = (IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data) =>
                {
                    try
                    {
                        DisplayInfo display = CreateDisplayInfo(hMonitor);
                        if (display != null)
                        {
                            displays.Add(display);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("enumerating one monitor failed: " + ex.Message);
                    }

                    return true;
                };

                if (!EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero))
                {
                    Log.Warn("EnumDisplayMonitors failed: " + Marshal.GetLastWin32Error());
                }

                GC.KeepAlive(callback);
            }
            catch (Exception ex)
            {
                Log.Error("display enumeration failed", ex);
                return displays;
            }

            if (displays.Count == 0)
            {
                Log.Warn("no displays detected");
                return displays;
            }

            if (probe)
            {
                ProbeCapabilities(displays);
            }

            return displays;
        }

        public static DisplayInfo Match(DisplayState saved, IList<DisplayInfo> current)
        {
            if (saved == null || current == null)
            {
                return null;
            }

            foreach (DisplayInfo display in current)
            {
                if (!string.IsNullOrEmpty(saved.Id) && !string.IsNullOrEmpty(display.MonitorId) &&
                    string.Equals(saved.Id, display.MonitorId, StringComparison.OrdinalIgnoreCase))
                {
                    return display;
                }
            }

            foreach (DisplayInfo display in current)
            {
                if (!string.IsNullOrEmpty(saved.DeviceName) && !string.IsNullOrEmpty(display.DeviceName) &&
                    string.Equals(saved.DeviceName, display.DeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    return display;
                }
            }

            DisplayInfo nameMatch = null;
            foreach (DisplayInfo display in current)
            {
                if (!string.IsNullOrEmpty(saved.Name) &&
                    string.Equals(saved.Name, display.Name, StringComparison.OrdinalIgnoreCase))
                {
                    if (nameMatch != null)
                    {
                        nameMatch = null;
                        break;
                    }

                    nameMatch = display;
                }
            }

            return nameMatch;
        }

        public static DisplayState FindState(DisplayInfo display, IList<DisplayState> states)
        {
            if (display == null || states == null)
            {
                return null;
            }

            foreach (DisplayState saved in states)
            {
                if (!string.IsNullOrEmpty(saved.Id) && !string.IsNullOrEmpty(display.MonitorId) &&
                    string.Equals(saved.Id, display.MonitorId, StringComparison.OrdinalIgnoreCase))
                {
                    return saved;
                }
            }

            foreach (DisplayState saved in states)
            {
                if (!string.IsNullOrEmpty(saved.DeviceName) && !string.IsNullOrEmpty(display.DeviceName) &&
                    string.Equals(saved.DeviceName, display.DeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    return saved;
                }
            }

            foreach (DisplayState saved in states)
            {
                if (!string.IsNullOrEmpty(saved.Name) && !string.IsNullOrEmpty(display.Name) &&
                    string.Equals(saved.Name, display.Name, StringComparison.OrdinalIgnoreCase))
                {
                    return saved;
                }
            }

            return null;
        }

        public static string HardwareId(string pnpDeviceId)
        {
            if (string.IsNullOrWhiteSpace(pnpDeviceId))
            {
                return null;
            }

            string normalized = pnpDeviceId.Trim().ToUpperInvariant().Replace('/', '\\');
            string[] parts = normalized.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string part in parts)
            {
                // "MONITOR" and "DISPLAY" are class prefixes, not hardware IDs.
                if (string.Equals(part, "MONITOR", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(part, "DISPLAY", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (part.Length == 7 && HardwareIdPattern.IsMatch(part))
                {
                    return part.Substring(0, 7);
                }
            }

            return parts.Length > 1 ? parts[1] : null;
        }

        public static string FormatBrightness(DisplayInfo display)
        {
            if (display.NativeSupported && display.NativeBrightness.HasValue)
            {
                return display.NativeBrightness.Value + "%";
            }

            if (display.DdcSupported && display.DdcCurrent.HasValue)
            {
                return display.DdcCurrent.Value.ToString(CultureInfo.InvariantCulture);
            }

            return "недоступна";
        }

        private static DisplayInfo CreateDisplayInfo(IntPtr hMonitor)
        {
            var info = new MONITORINFOEX
            {
                cbSize = Marshal.SizeOf(typeof(MONITORINFOEX))
            };

            if (!GetMonitorInfo(hMonitor, ref info))
            {
                Log.Warn("GetMonitorInfo failed for monitor " + hMonitor + ": " + Marshal.GetLastWin32Error());
                return null;
            }

            string monitorName = null;
            string monitorId = null;
            try
            {
                var device = new DISPLAY_DEVICE
                {
                    cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE))
                };

                if (EnumDisplayDevices(info.szDevice, 0, ref device, 0))
                {
                    monitorName = device.DeviceString;
                    monitorId = device.DeviceID;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("EnumDisplayDevices failed for " + info.szDevice + ": " + ex.Message);
            }

            string name = !string.IsNullOrWhiteSpace(monitorName) ? monitorName.Trim() : info.szDevice;
            return new DisplayInfo
            {
                HMonitor = hMonitor,
                DeviceName = info.szDevice,
                MonitorId = string.IsNullOrWhiteSpace(monitorId) ? info.szDevice : monitorId,
                Name = name,
                Primary = (info.dwFlags & MonitorInfoPrimary) != 0,
                Bounds = info.rcMonitor
            };
        }

        private static void ProbeCapabilities(List<DisplayInfo> displays)
        {
            foreach (DisplayInfo display in displays)
            {
                string gammaBase64;
                string gammaError;
                display.GammaSupported = Gamma.TryCapture(display, out gammaBase64, out gammaError);
                display.GammaError = gammaError;

                DdcCapability capability;
                string ddcError;
                if (Ddc.TryRead(display.HMonitor, out capability, out ddcError))
                {
                    display.DdcSupported = true;
                    display.DdcMin = capability.Min;
                    display.DdcCurrent = capability.Current;
                    display.DdcMax = capability.Max;
                }
                else
                {
                    display.DdcSupported = false;
                    display.DdcError = ddcError;
                }
            }

            WmiBrightnessInfo wmi = WmiBrightness.Probe();
            if (!wmi.Supported)
            {
                Log.Info("native panel brightness unavailable: " + (wmi.Error ?? "no WMI brightness classes"));
                return;
            }

            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DisplayInfo display in displays)
            {
                string hardwareId = HardwareId(display.MonitorId);
                if (string.IsNullOrEmpty(hardwareId))
                {
                    continue;
                }

                foreach (WmiBrightnessEntry entry in wmi.Entries)
                {
                    if (used.Contains(entry.InstanceName))
                    {
                        continue;
                    }

                    if (string.Equals(HardwareId(entry.InstanceName), hardwareId, StringComparison.OrdinalIgnoreCase))
                    {
                        AssignNative(display, entry);
                        used.Add(entry.InstanceName);
                        break;
                    }
                }
            }

            if (used.Count == 0 && wmi.Entries.Count == 1)
            {
                // With a single display it is safe to assume the WMI brightness instance belongs
                // to it. With multiple displays, guessing would dim the wrong screen; fall back
                // to DDC/CI and gamma until the hardware ID can be matched.
                if (displays.Count == 1)
                {
                    AssignNative(displays[0], wmi.Entries[0]);
                    used.Add(wmi.Entries[0].InstanceName);
                    Log.Info("assumed the only display is the internal panel for WMI brightness");
                }
                else
                {
                    Log.Warn("WMI brightness instance could not be matched to a display by hardware ID; " +
                             "native brightness is disabled to avoid dimming the wrong monitor");
                }
            }

            if (used.Count < wmi.Entries.Count)
            {
                Log.Info("some WMI brightness instances could not be matched to a monitor");
            }
        }

        private static void AssignNative(DisplayInfo display, WmiBrightnessEntry entry)
        {
            display.NativeSupported = true;
            display.NativeBrightness = entry.Current;
            display.NativeInstance = entry.InstanceName;
        }
    }
}

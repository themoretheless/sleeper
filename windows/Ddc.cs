using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Sleeper
{
    internal sealed class DdcCapability
    {
        public int Min { get; set; }
        public int Current { get; set; }
        public int Max { get; set; }
        public bool HighLevel { get; set; }
    }

    internal static class Ddc
    {
        private const byte BrightnessVcpCode = 0x10;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szPhysicalMonitorDescription;
        }

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor,
            out uint numberOfPhysicalMonitors);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint arraySize,
            [Out] PHYSICAL_MONITOR[] physicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyPhysicalMonitors(uint arraySize,
            [In] PHYSICAL_MONITOR[] physicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint minimum,
            out uint current, out uint maximum);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint newBrightness);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte vcpCode,
            out int type, out uint current, out uint maximum);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetVCPFeature(IntPtr hMonitor, byte vcpCode, uint newValue);

        public static bool TryRead(IntPtr hMonitor, out DdcCapability capability, out string error)
        {
            capability = null;
            error = null;
            PhysicalMonitors handles = null;
            try
            {
                handles = Open(hMonitor, out error);
                if (handles == null)
                {
                    return false;
                }

                IntPtr handle = handles.First;
                if (TryReadHandle(handle, out capability, out error))
                {
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Warn("DDC read failed: " + ex.Message);
                return false;
            }
            finally
            {
                if (handles != null)
                {
                    handles.Dispose();
                }
            }
        }

        public static bool SetPercent(IntPtr hMonitor, int percent, out string error)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            PhysicalMonitors handles = null;
            try
            {
                handles = Open(hMonitor, out error);
                if (handles == null)
                {
                    return false;
                }

                DdcCapability capability;
                string readError;
                if (!TryReadHandle(handles.First, out capability, out readError))
                {
                    error = readError;
                    return false;
                }

                int target = capability.Min +
                             (int)Math.Round((capability.Max - capability.Min) * (percent / 100.0));
                target = Math.Max(capability.Min, Math.Min(capability.Max, target));
                return SetAbsoluteHandle(handles.First, capability, target, out error);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Warn("DDC set failed: " + ex.Message);
                return false;
            }
            finally
            {
                if (handles != null)
                {
                    handles.Dispose();
                }
            }
        }

        public static bool SetAbsolute(IntPtr hMonitor, int value, out string error)
        {
            PhysicalMonitors handles = null;
            try
            {
                handles = Open(hMonitor, out error);
                if (handles == null)
                {
                    return false;
                }

                DdcCapability capability;
                string readError;
                if (!TryReadHandle(handles.First, out capability, out readError))
                {
                    error = readError;
                    return false;
                }

                int target = Math.Max(capability.Min, Math.Min(capability.Max, value));
                return SetAbsoluteHandle(handles.First, capability, target, out error);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Warn("DDC restore failed: " + ex.Message);
                return false;
            }
            finally
            {
                if (handles != null)
                {
                    handles.Dispose();
                }
            }
        }

        private static bool SetAbsoluteHandle(IntPtr handle, DdcCapability capability, int value,
            out string error)
        {
            error = null;
            bool ok;
            if (capability.HighLevel)
            {
                ok = SetMonitorBrightness(handle, (uint)value);
            }
            else
            {
                ok = SetVCPFeature(handle, BrightnessVcpCode, (uint)value);
            }

            if (!ok)
            {
                error = LastWin32("set brightness");
                Log.Warn("DDC brightness set to " + value + " failed: " + error);
            }

            return ok;
        }

        private static bool TryReadHandle(IntPtr handle, out DdcCapability capability, out string error)
        {
            capability = null;
            error = null;

            uint minimum;
            uint current;
            uint maximum;
            if (GetMonitorBrightness(handle, out minimum, out current, out maximum) && maximum > minimum)
            {
                capability = new DdcCapability
                {
                    Min = (int)minimum,
                    Current = (int)current,
                    Max = (int)maximum,
                    HighLevel = true
                };
                return true;
            }

            int codeType;
            uint vcpCurrent;
            uint vcpMaximum;
            if (GetVCPFeatureAndVCPFeatureReply(handle, BrightnessVcpCode, out codeType, out vcpCurrent,
                    out vcpMaximum) && vcpMaximum > 0)
            {
                capability = new DdcCapability
                {
                    Min = 0,
                    Current = (int)Math.Min(vcpCurrent, vcpMaximum),
                    Max = (int)vcpMaximum,
                    HighLevel = false
                };
                return true;
            }

            error = LastWin32("brightness VCP 0x10 is not supported");
            return false;
        }

        private static PhysicalMonitors Open(IntPtr hMonitor, out string error)
        {
            error = null;
            if (hMonitor == IntPtr.Zero)
            {
                error = "invalid monitor handle";
                return null;
            }

            uint count;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out count))
            {
                error = LastWin32("GetNumberOfPhysicalMonitorsFromHMONITOR");
                return null;
            }

            if (count == 0)
            {
                error = "no physical monitor handles";
                return null;
            }

            var array = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, array))
            {
                error = LastWin32("GetPhysicalMonitorsFromHMONITOR");
                return null;
            }

            return new PhysicalMonitors(count, array);
        }

        private static string LastWin32(string operation)
        {
            int code = Marshal.GetLastWin32Error();
            string message;
            try
            {
                message = new Win32Exception(code).Message;
            }
            catch
            {
                message = "error " + code;
            }

            return operation + " failed (Win32 " + code + ": " + message + ")";
        }

        private sealed class PhysicalMonitors : IDisposable
        {
            private readonly uint _count;
            private readonly PHYSICAL_MONITOR[] _array;

            public PhysicalMonitors(uint count, PHYSICAL_MONITOR[] array)
            {
                _count = count;
                _array = array;
            }

            public IntPtr First
            {
                get { return _array.Length > 0 ? _array[0].hPhysicalMonitor : IntPtr.Zero; }
            }

            public void Dispose()
            {
                try
                {
                    if (_array != null && _array.Length > 0)
                    {
                        if (!DestroyPhysicalMonitors((uint)_array.Length, _array))
                        {
                            Log.Warn("DestroyPhysicalMonitors failed: " + Marshal.GetLastWin32Error());
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn("DestroyPhysicalMonitors threw: " + ex.Message);
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Sleeper
{
    internal static class Gamma
    {
        private const int Entries = 256;
        private const int RampLength = 3 * Entries;
        private const int RampTolerance = 655;

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateDCW")]
        private static extern IntPtr CreateDC(string driver, string device, string port, IntPtr devMode);

        [DllImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetDeviceGammaRamp(IntPtr hdc, [Out] ushort[] ramp);

        [DllImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetDeviceGammaRamp(IntPtr hdc, ushort[] ramp);

        public static bool TryCapture(DisplayInfo display, out string base64, out string error)
        {
            base64 = null;
            error = null;
            IntPtr dc = IntPtr.Zero;
            bool virtualDc = false;
            try
            {
                if (!OpenDc(display, out dc, out virtualDc, out error))
                {
                    return false;
                }

                var ramp = new ushort[RampLength];
                if (!GetDeviceGammaRamp(dc, ramp))
                {
                    error = LastWin32("GetDeviceGammaRamp");
                    return false;
                }

                if (!LooksUsable(ramp))
                {
                    error = "gamma ramp returned by the driver is unusable (all channels are zero)";
                    Log.Warn("gamma capture for " + DisplayLabel(display) + ": " + error);
                    return false;
                }

                base64 = Encode(ramp);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Warn("gamma capture failed: " + ex.Message);
                return false;
            }
            finally
            {
                CloseDc(dc, virtualDc);
            }
        }

        public static bool Apply(DisplayInfo display, double softwareDim, int kelvin, double strength,
            out string error, out string warning)
        {
            error = null;
            warning = null;
            IntPtr dc = IntPtr.Zero;
            bool virtualDc = false;
            try
            {
                if (!OpenDc(display, out dc, out virtualDc, out error))
                {
                    return false;
                }

                ushort[] ramp = BuildRamp(softwareDim, kelvin, strength);
                if (!SetDeviceGammaRamp(dc, ramp))
                {
                    error = LastWin32("SetDeviceGammaRamp");
                    Log.Warn("gamma apply failed for " + DisplayLabel(display) + ": " + error);
                    return false;
                }

                VerifyAppliedRamp(dc, ramp, display, "apply", out warning);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Warn("gamma apply threw for " + DisplayLabel(display) + ": " + ex.Message);
                return false;
            }
            finally
            {
                CloseDc(dc, virtualDc);
            }
        }

        public static bool Restore(DisplayInfo display, string base64, out string error, out string warning)
        {
            error = null;
            warning = null;
            if (string.IsNullOrEmpty(base64))
            {
                error = "no saved gamma ramp";
                return false;
            }

            ushort[] ramp;
            if (!TryDecode(base64, out ramp))
            {
                error = "saved gamma ramp is invalid";
                return false;
            }

            if (!LooksUsable(ramp))
            {
                error = "saved gamma ramp is unusable (all channels are zero)";
                return false;
            }

            IntPtr dc = IntPtr.Zero;
            bool virtualDc = false;
            try
            {
                if (!OpenDc(display, out dc, out virtualDc, out error))
                {
                    return false;
                }

                if (!SetDeviceGammaRamp(dc, ramp))
                {
                    error = LastWin32("SetDeviceGammaRamp (restore)");
                    Log.Warn("gamma restore failed for " + DisplayLabel(display) + ": " + error);
                    return false;
                }

                VerifyAppliedRamp(dc, ramp, display, "restore", out warning);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Warn("gamma restore threw for " + DisplayLabel(display) + ": " + ex.Message);
                return false;
            }
            finally
            {
                CloseDc(dc, virtualDc);
            }
        }

        private static void VerifyAppliedRamp(IntPtr dc, ushort[] expected, DisplayInfo display,
            string stage, out string warning)
        {
            warning = null;
            var actual = new ushort[RampLength];
            if (!GetDeviceGammaRamp(dc, actual))
            {
                warning = "не удалось проверить гамму после установки: " + LastWin32("GetDeviceGammaRamp");
                Log.Warn("gamma " + stage + " readback failed for " + DisplayLabel(display) + ": " +
                         warning);
                return;
            }

            int maxDelta = 0;
            int maxIndex = -1;
            for (int i = 0; i < RampLength; i++)
            {
                int delta = Math.Abs(expected[i] - actual[i]);
                if (delta > maxDelta)
                {
                    maxDelta = delta;
                    maxIndex = i;
                }
            }

            if (maxDelta > RampTolerance)
            {
                warning = "монитор/драйвер проигнорировал гамму (макс. отклонение " + maxDelta +
                          " из 65535)";
                Log.Warn("gamma " + stage + " readback mismatch for " + DisplayLabel(display) +
                         ": max delta " + maxDelta + " at ramp index " + maxIndex);
            }
        }

        public static ushort[] BuildRamp(double softwareDim, int kelvin, double strength)
        {
            double dim = Math.Max(0.05, Math.Min(1.0, softwareDim));
            double[] color = KelvinScale(kelvin, strength);
            var ramp = new ushort[RampLength];
            for (int i = 0; i < Entries; i++)
            {
                double baseValue = i * 257.0;
                ramp[i] = Scale(baseValue * dim * color[0]);
                ramp[Entries + i] = Scale(baseValue * dim * color[1]);
                ramp[2 * Entries + i] = Scale(baseValue * dim * color[2]);
            }

            return ramp;
        }

        /// <summary>
        /// Approximate blackbody RGB scale (max channel = 1). 6500 K is neutral.
        /// The maths follows the widely used Tanner Helland approximation, then strength
        /// blends the result towards identity.
        /// </summary>
        public static double[] KelvinScale(int kelvin, double strength = 1.0)
        {
            if (kelvin >= 6500)
            {
                return new[] { 1.0, 1.0, 1.0 };
            }

            int temperature = Math.Max(1000, Math.Min(6500, kelvin));
            double t = temperature / 100.0;

            double red;
            double green;
            double blue;

            if (t <= 66)
            {
                red = 255.0;
                green = 99.4708025861 * Math.Log(t) - 161.1195681661;
            }
            else
            {
                red = 329.698727446 * Math.Pow(t - 60.0, -0.1332047592);
                green = 288.1221695283 * Math.Pow(t - 60.0, -0.0755148492);
            }

            if (t >= 66)
            {
                blue = 255.0;
            }
            else if (t <= 19)
            {
                blue = 0.0;
            }
            else
            {
                blue = 138.5177312231 * Math.Log(t - 10.0) - 305.0447927307;
            }

            red = ClampColor(red);
            green = ClampColor(green);
            blue = ClampColor(blue);

            double max = Math.Max(red, Math.Max(green, blue));
            if (max <= 0)
            {
                return new[] { 1.0, 1.0, 1.0 };
            }

            red /= max;
            green /= max;
            blue /= max;

            double blend = Math.Max(0.0, Math.Min(1.0, strength));
            double[] result =
            {
                Blend(red, blend),
                Blend(green, blend),
                Blend(blue, blend)
            };
            return result;
        }

        public static string DisplayLabel(DisplayInfo display)
        {
            if (display == null)
            {
                return "display";
            }

            return string.IsNullOrEmpty(display.Name) ? display.DeviceName ?? "display" : display.Name;
        }

        public static bool TryDecode(string base64, out ushort[] ramp)
        {
            ramp = null;
            try
            {
                byte[] bytes = Convert.FromBase64String(base64);
                if (bytes.Length != RampLength * 2)
                {
                    return false;
                }

                var result = new ushort[RampLength];
                for (int i = 0; i < RampLength; i++)
                {
                    result[i] = (ushort)(bytes[i * 2] | (bytes[i * 2 + 1] << 8));
                }

                ramp = result;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool LooksUsable(ushort[] ramp)
        {
            if (ramp == null || ramp.Length != RampLength)
            {
                return false;
            }

            // A driver that does not really implement gamma returns an all-zero ramp.
            // Applying that would turn the display black, so treat it as unsupported.
            return ramp[255] > 0 || ramp[2 * Entries - 1] > 0 || ramp[3 * Entries - 1] > 0;
        }

        private static string Encode(ushort[] ramp)
        {
            var bytes = new byte[RampLength * 2];
            for (int i = 0; i < RampLength; i++)
            {
                bytes[i * 2] = (byte)(ramp[i] & 0xFF);
                bytes[i * 2 + 1] = (byte)(ramp[i] >> 8);
            }

            return Convert.ToBase64String(bytes);
        }

        private static double ClampColor(double value)
        {
            if (double.IsNaN(value) || value < 0)
            {
                return 0;
            }

            return Math.Min(255.0, value);
        }

        private static double Blend(double value, double strength)
        {
            return Math.Max(0.05, Math.Min(1.0, 1.0 + strength * (value - 1.0)));
        }

        private static ushort Scale(double value)
        {
            if (value <= 0)
            {
                return 0;
            }

            if (value >= 65535)
            {
                return 65535;
            }

            return (ushort)Math.Round(value);
        }

        private static bool OpenDc(DisplayInfo display, out IntPtr dc, out bool virtualDc, out string error)
        {
            virtualDc = false;
            error = null;
            dc = IntPtr.Zero;

            if (display != null && !string.IsNullOrEmpty(display.DeviceName))
            {
                dc = CreateDC("DISPLAY", display.DeviceName, null, IntPtr.Zero);
            }

            if (dc == IntPtr.Zero)
            {
                dc = GetDC(IntPtr.Zero);
                virtualDc = true;
                if (dc != IntPtr.Zero)
                {
                    Log.Warn("per-monitor DC unavailable for " + DisplayLabel(display) +
                             "; falling back to the virtual desktop DC");
                }
            }

            if (dc == IntPtr.Zero)
            {
                error = LastWin32("CreateDC/GetDC");
                return false;
            }

            return true;
        }

        private static void CloseDc(IntPtr dc, bool virtualDc)
        {
            if (dc == IntPtr.Zero)
            {
                return;
            }

            try
            {
                if (virtualDc)
                {
                    ReleaseDC(IntPtr.Zero, dc);
                }
                else
                {
                    DeleteDC(dc);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("closing gamma DC failed: " + ex.Message);
            }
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
    }
}

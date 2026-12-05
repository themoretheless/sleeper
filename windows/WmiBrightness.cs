using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;

namespace Sleeper
{
    internal sealed class WmiBrightnessEntry
    {
        public string InstanceName { get; set; }
        public int Current { get; set; }
    }

    internal sealed class WmiBrightnessInfo
    {
        public bool Supported { get; set; }
        public string Error { get; set; }
        public List<WmiBrightnessEntry> Entries { get; set; } = new List<WmiBrightnessEntry>();
    }

    internal static class WmiBrightness
    {
        private const string Namespace = @"root\wmi";
        private const string BrightnessClass = "WmiMonitorBrightness";
        private const string MethodsClass = "WmiMonitorBrightnessMethods";

        public static WmiBrightnessInfo Probe()
        {
            var info = new WmiBrightnessInfo();
            try
            {
                var methodInstances = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var methodSearcher = new ManagementObjectSearcher(new ManagementScope(Namespace),
                           new ObjectQuery("SELECT * FROM " + MethodsClass)))
                using (ManagementObjectCollection methods = methodSearcher.Get())
                {
                    foreach (ManagementBaseObject item in methods)
                    {
                        using (var method = item as ManagementObject)
                        {
                            if (method == null)
                            {
                                continue;
                            }

                            string instance = Convert.ToString(method["InstanceName"], CultureInfo.InvariantCulture);
                            if (!string.IsNullOrEmpty(instance))
                            {
                                methodInstances.Add(instance);
                            }
                        }
                    }
                }

                using (var brightnessSearcher = new ManagementObjectSearcher(new ManagementScope(Namespace),
                           new ObjectQuery("SELECT * FROM " + BrightnessClass)))
                using (ManagementObjectCollection brightness = brightnessSearcher.Get())
                {
                    foreach (ManagementBaseObject item in brightness)
                    {
                        using (var monitor = item as ManagementObject)
                        {
                            if (monitor == null)
                            {
                                continue;
                            }

                            string instance = Convert.ToString(monitor["InstanceName"], CultureInfo.InvariantCulture);
                            if (string.IsNullOrEmpty(instance) || !methodInstances.Contains(instance))
                            {
                                continue;
                            }

                            object currentValue;
                            try
                            {
                                currentValue = monitor["CurrentBrightness"];
                            }
                            catch (Exception ex)
                            {
                                Log.Warn("WMI CurrentBrightness unreadable for " + instance +
                                         "; skipping this brightness instance: " + ex.Message);
                                continue;
                            }

                            if (currentValue == null)
                            {
                                Log.Warn("WMI CurrentBrightness is missing for " + instance +
                                         "; skipping this brightness instance");
                                continue;
                            }

                            int current;
                            try
                            {
                                current = Convert.ToInt32(currentValue, CultureInfo.InvariantCulture);
                            }
                            catch (Exception ex)
                            {
                                Log.Warn("WMI CurrentBrightness unreadable for " + instance +
                                         "; skipping this brightness instance: " + ex.Message);
                                continue;
                            }

                            info.Entries.Add(new WmiBrightnessEntry
                            {
                                InstanceName = instance,
                                Current = Math.Max(0, Math.Min(100, current))
                            });
                        }
                    }
                }

                info.Supported = info.Entries.Count > 0;
                if (!info.Supported)
                {
                    info.Error = "WmiMonitorBrightness is not available on this system";
                }
            }
            catch (Exception ex)
            {
                info.Supported = false;
                info.Error = ex.Message;
                Log.Info("WMI internal-panel brightness unavailable: " + ex.Message);
            }

            return info;
        }

        public static bool Set(string instanceName, int percent, out string error)
        {
            error = null;
            percent = Math.Max(0, Math.Min(100, percent));
            try
            {
                using (var searcher = new ManagementObjectSearcher(new ManagementScope(Namespace),
                           new ObjectQuery("SELECT * FROM " + MethodsClass)))
                using (ManagementObjectCollection methods = searcher.Get())
                {
                    foreach (ManagementBaseObject item in methods)
                    {
                        using (var method = item as ManagementObject)
                        {
                            if (method == null)
                            {
                                continue;
                            }

                            string instance = Convert.ToString(method["InstanceName"], CultureInfo.InvariantCulture);
                            if (!string.IsNullOrEmpty(instanceName) &&
                                !string.Equals(instance, instanceName, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            using (ManagementBaseObject inParameters =
                                   method.GetMethodParameters("WmiSetBrightness"))
                            {
                                inParameters["Timeout"] = (uint)1;
                                inParameters["Brightness"] = (byte)percent;

                                using (ManagementBaseObject outParameters =
                                       method.InvokeMethod("WmiSetBrightness", inParameters, null))
                                {
                                    if (outParameters != null)
                                    {
                                        object returnValue = outParameters["ReturnValue"];
                                        if (returnValue != null)
                                        {
                                            uint code = Convert.ToUInt32(returnValue, CultureInfo.InvariantCulture);
                                            if (code != 0)
                                            {
                                                error = "WmiSetBrightness returned " + code;
                                                Log.Warn("WmiSetBrightness(" + percent + "%) failed: " + error);
                                                return false;
                                            }
                                        }
                                    }
                                }
                            }

                            Log.Info("WMI brightness set to " + percent + "% on " + instance);
                            return true;
                        }
                    }
                }

                error = string.IsNullOrEmpty(instanceName)
                    ? "WmiMonitorBrightnessMethods has no instances"
                    : "WmiMonitorBrightnessMethods instance not found: " + instanceName;
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Warn("WMI brightness set failed: " + ex.Message);
                return false;
            }
        }
    }
}

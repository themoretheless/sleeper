using System;
using System.Runtime.InteropServices;

namespace Sleeper
{
    internal static class Audio
    {
        private const int ERender = 0;
        private const int EMultimedia = 1;
        private const uint ClsCtxAll = 23;

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            void RegisterEndpointNotificationCallback(IntPtr client);
            void UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            void Activate(ref Guid iid, uint clsCtx, IntPtr activationParams,
                out IAudioEndpointVolume volume);

            void OpenPropertyStore(uint access, out IntPtr properties);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            void GetState(out uint state);
        }

        [ComImport]
        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            void RegisterControlChangeNotify(IntPtr notify);
            void UnregisterControlChangeNotify(IntPtr notify);
            void GetChannelCount(out uint channelCount);
            void SetMasterVolumeLevel(float level, ref Guid eventContext);
            void SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
            void GetMasterVolumeLevel(out float level);
            void GetMasterVolumeLevelScalar(out float level);
            void SetChannelVolumeLevel(uint channel, float level, ref Guid eventContext);
            void SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
            void GetChannelVolumeLevel(uint channel, out float level);
            void GetChannelVolumeLevelScalar(uint channel, out float level);
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
            void GetVolumeStepInfo(out uint step, out uint stepCount);
            void VolumeStepUp(ref Guid eventContext);
            void VolumeStepDown(ref Guid eventContext);
            void QueryHardwareSupport(out uint mask);
            void GetVolumeRange(out float minimum, out float maximum, out float increment);
        }

        public static bool IsAvailable()
        {
            string error;
            Endpoint endpoint = OpenEndpoint(out error);
            if (endpoint == null)
            {
                return false;
            }

            endpoint.Dispose();
            return true;
        }

        public static bool TryCapture(out AudioState state, out string error)
        {
            state = null;
            Endpoint endpoint = OpenEndpoint(out error);
            if (endpoint == null)
            {
                return false;
            }

            try
            {
                bool muted;
                try
                {
                    endpoint.Volume.GetMute(out muted);
                }
                catch (Exception ex)
                {
                    error = "не удалось прочитать состояние mute: " + ex.Message;
                    Log.Warn("audio GetMute failed: " + ex.Message);
                    return false;
                }

                double? volume = null;
                try
                {
                    float scalar;
                    endpoint.Volume.GetMasterVolumeLevelScalar(out scalar);
                    if (!float.IsNaN(scalar) && !float.IsInfinity(scalar))
                    {
                        volume = Math.Max(0.0, Math.Min(1.0, scalar));
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn("audio GetMasterVolumeLevelScalar failed: " + ex.Message);
                }

                state = new AudioState { Muted = muted, Volume = volume };
                return true;
            }
            finally
            {
                endpoint.Dispose();
            }
        }

        public static bool ApplyMute(out string error)
        {
            Endpoint endpoint = OpenEndpoint(out error);
            if (endpoint == null)
            {
                return false;
            }

            try
            {
                Guid context = Guid.Empty;
                endpoint.Volume.SetMute(true, ref context);
                Log.Info("audio muted");
                return true;
            }
            catch (Exception ex)
            {
                error = "не удалось выключить звук: " + ex.Message;
                Log.Warn("audio SetMute(true) failed: " + ex.Message);
                return false;
            }
            finally
            {
                endpoint.Dispose();
            }
        }

        public static bool Restore(AudioState state, out string error)
        {
            error = null;
            if (state == null)
            {
                return true;
            }

            Endpoint endpoint = OpenEndpoint(out error);
            if (endpoint == null)
            {
                return false;
            }

            bool ok = true;
            try
            {
                Guid context = Guid.Empty;
                if (state.Volume.HasValue)
                {
                    try
                    {
                        float volume = (float)Math.Max(0.0, Math.Min(1.0, state.Volume.Value));
                        endpoint.Volume.SetMasterVolumeLevelScalar(volume, ref context);
                        Log.Info("audio volume restored to " + volume.ToString("0.00",
                            System.Globalization.CultureInfo.InvariantCulture));
                    }
                    catch (Exception ex)
                    {
                        ok = false;
                        error = "не удалось восстановить громкость: " + ex.Message;
                        Log.Warn("restoring audio volume failed: " + ex.Message);
                    }
                }

                if (state.Muted.HasValue)
                {
                    try
                    {
                        endpoint.Volume.SetMute(state.Muted.Value, ref context);
                        Log.Info("audio mute restored to " + state.Muted.Value);
                    }
                    catch (Exception ex)
                    {
                        ok = false;
                        string muteError = "не удалось восстановить mute: " + ex.Message;
                        error = string.IsNullOrEmpty(error) ? muteError : error + "; " + muteError;
                        Log.Warn("restoring audio mute failed: " + ex.Message);
                    }
                }
            }
            finally
            {
                endpoint.Dispose();
            }

            return ok;
        }

        private static Endpoint OpenEndpoint(out string error)
        {
            error = null;
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            IAudioEndpointVolume volume = null;
            try
            {
                Type type = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), false);
                if (type == null)
                {
                    error = "MMDeviceEnumerator COM class is not registered";
                    return null;
                }

                enumerator = Activator.CreateInstance(type) as IMMDeviceEnumerator;
                if (enumerator == null)
                {
                    error = "MMDeviceEnumerator COM object has an unexpected type";
                    return null;
                }

                enumerator.GetDefaultAudioEndpoint(ERender, EMultimedia, out device);
                if (device == null)
                {
                    error = "устройство воспроизведения по умолчанию не найдено";
                    return null;
                }

                Guid iid = typeof(IAudioEndpointVolume).GUID;
                device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out volume);
                if (volume == null)
                {
                    error = "IAudioEndpointVolume недоступен";
                    return null;
                }

                return new Endpoint(enumerator, device, volume);
            }
            catch (Exception ex)
            {
                error = "аудиоустройство недоступно: " + ex.Message;
                Log.Warn("opening audio endpoint failed: " + ex.Message);
                Release(volume);
                Release(device);
                Release(enumerator);
                return null;
            }
        }

        private static void Release(object target)
        {
            try
            {
                if (target != null && Marshal.IsComObject(target))
                {
                    Marshal.FinalReleaseComObject(target);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("releasing audio COM object failed: " + ex.Message);
            }
        }

        private sealed class Endpoint : IDisposable
        {
            private readonly IMMDeviceEnumerator _enumerator;
            private readonly IMMDevice _device;
            public readonly IAudioEndpointVolume Volume;

            public Endpoint(IMMDeviceEnumerator enumerator, IMMDevice device, IAudioEndpointVolume volume)
            {
                _enumerator = enumerator;
                _device = device;
                Volume = volume;
            }

            public void Dispose()
            {
                Release(Volume);
                Release(_device);
                Release(_enumerator);
            }
        }
    }
}

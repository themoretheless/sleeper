using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace Sleeper
{
    internal sealed class StepResult
    {
        public string Id { get; set; }
        public bool Ok { get; set; }
        public bool Skipped { get; set; }
        public bool Failed { get; set; }
        public string Detail { get; set; }

        public static StepResult Success(string id, string detail)
        {
            return new StepResult { Id = id, Ok = true, Detail = detail };
        }

        public static StepResult Skip(string id, string detail)
        {
            return new StepResult { Id = id, Ok = false, Skipped = true, Detail = detail };
        }

        public static StepResult Warning(string id, string detail)
        {
            return new StepResult { Id = id, Ok = false, Detail = detail };
        }

        public static StepResult Failure(string id, string detail)
        {
            return new StepResult { Id = id, Ok = false, Failed = true, Detail = detail };
        }
    }

    internal sealed class ModeOptions
    {
        public bool DryRun { get; set; }
        public bool Force { get; set; }
        public bool NoHooks { get; set; }
    }

    internal sealed class ModeResult
    {
        public string Mode { get; set; }
        public bool DryRun { get; set; }
        public bool AlreadyQuiet { get; set; }
        public bool Restored { get; set; }
        public bool NothingToRestore { get; set; }
        public bool Partial { get; set; }
        public bool StateRemoved { get; set; }
        public string EnteredAt { get; set; }
        public List<StepResult> Steps { get; set; } = new List<StepResult>();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    internal static class Modes
    {
        private static readonly object Sync = new object();
        private static readonly Mutex GlobalMutex = new Mutex(false, @"Local\Sleeper.Mode");

        public static ModeResult Quiet(Config config, ModeOptions options)
        {
            lock (Sync)
            {
                using (AcquireGlobalMutex())
                {
                    return QuietCore(config, options ?? new ModeOptions());
                }
            }
        }

        public static ModeResult Loud(Config config, ModeOptions options)
        {
            lock (Sync)
            {
                using (AcquireGlobalMutex())
                {
                    return LoudCore(config, options ?? new ModeOptions());
                }
            }
        }

        public static ModeResult Toggle(Config config, ModeOptions options)
        {
            lock (Sync)
            {
                using (AcquireGlobalMutex())
                {
                    options = options ?? new ModeOptions();
                    State existing = State.Load(!options.DryRun);
                    if (existing != null)
                    {
                        return LoudCore(config, options);
                    }

                    return QuietCore(config, options);
                }
            }
        }

        private static IDisposable AcquireGlobalMutex()
        {
            bool acquired;
            try
            {
                acquired = GlobalMutex.WaitOne(TimeSpan.FromSeconds(30));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
                Log.Warn("mode mutex was abandoned by a previous process; continuing");
            }

            if (!acquired)
            {
                throw new StateException("другая операция Sleeper уже выполняется; повторите попытку позже");
            }

            return new ModeMutexReleaser();
        }

        private sealed class ModeMutexReleaser : IDisposable
        {
            public void Dispose()
            {
                try
                {
                    GlobalMutex.ReleaseMutex();
                }
                catch (Exception ex)
                {
                    Log.Warn("releasing the mode mutex failed: " + ex.Message);
                }
            }
        }

        private static ModeResult QuietCore(Config config, ModeOptions options)
        {
            var result = new ModeResult { Mode = "quiet", DryRun = options.DryRun };
            State state = State.Load(!options.DryRun);
            bool existed = state != null;
            result.AlreadyQuiet = existed;

            if (options.DryRun)
            {
                return DryRunQuiet(config, state);
            }

            if (state == null)
            {
                state = new State
                {
                    EnteredAt = TimeUtil.IsoNow(),
                    Platform = AppInfo.Platform
                };
            }

            if (string.IsNullOrEmpty(state.EnteredAt))
            {
                state.EnteredAt = TimeUtil.IsoNow();
            }

            if (options.Force)
            {
                ResetSnapshot(state);
                state.EnteredAt = TimeUtil.IsoNow();
                Log.Info("quiet: --force requested, re-snapshotting current values");
            }

            List<DisplayInfo> displays = Displays.Enumerate(true);
            var warnings = new List<string>();
            if (config.Idle.Enabled)
            {
                warnings.Add("idle.enabled: автоматическое включение по простою не реализовано в Windows-версии");
                Log.Info("idle mode is not implemented on Windows; case is ignored");
            }

            SnapshotDisplays(config, state, displays, warnings);
            SnapshotOther(config, state, displays, warnings);

            // The snapshot must be on disk before any system setting is changed.
            state.Save();

            var steps = new List<StepResult>();
            steps.Add(ApplyBrightness(config, state, displays, warnings));
            steps.Add(ApplyGamma(config, state, displays, warnings));
            steps.Add(ApplyWallpaper(config, displays, warnings));
            steps.Add(ApplyAppearance(config, warnings));
            steps.Add(ApplyAudio(config, state, warnings));
            steps.Add(SkipKeyboard(config));
            steps.Add(ApplyPower(config, state, warnings));
            steps.Add(ApplyQuietHooks(config, options, warnings));

            state.Steps = ToRecords(steps);
            state.Save();

            result.Steps = steps;
            result.Warnings = warnings;
            result.EnteredAt = state.EnteredAt;
            result.Partial = HasFailures(steps);
            Log.Info("quiet completed (partial=" + result.Partial + ")");
            return result;
        }

        private static ModeResult LoudCore(Config config, ModeOptions options)
        {
            var result = new ModeResult { Mode = "loud", DryRun = options.DryRun };
            State state = State.Load(!options.DryRun, out bool wasCorrupt);
            if (state == null)
            {
                if (wasCorrupt)
                {
                    throw new StateException("state.json был повреждён и перемещён в state.json.corrupt; " +
                                             "восстанавливать нечего. Запустите quiet заново.");
                }

                result.NothingToRestore = true;
                Log.Info("loud: no state file, nothing to restore");
                return result;
            }

            result.EnteredAt = state.EnteredAt;

            if (!string.Equals(state.Platform, AppInfo.Platform, StringComparison.OrdinalIgnoreCase))
            {
                result.Warnings.Add("состояние было сохранено на платформе «" + state.Platform +
                                    "», восстановление выполняется по мере возможностей Windows");
                Log.Warn("loud: state platform is " + state.Platform);
            }

            if (options.DryRun)
            {
                return DryRunLoud(config, state, options);
            }

            var warnings = new List<string>();
            var steps = new List<StepResult>();

            HookRunResult beforeHooks = null;
            bool hooksConfigured = CountHooks(config.Quiet.Hooks.Exit) > 0;
            if (!options.NoHooks && hooksConfigured)
            {
                beforeHooks = Hooks.Run(config.Quiet.Hooks.Exit, "loud", "before-restore",
                    config.Quiet.Hooks.TimeoutSeconds, false);
                AddWarnings(warnings, beforeHooks.Warnings);
            }

            List<DisplayInfo> displays = Displays.Enumerate(true);

            steps.Add(RestorePower(state, warnings));
            steps.Add(SkipKeyboard(config));
            steps.Add(RestoreAudio(state, warnings));
            steps.Add(RestoreAppearance(state, warnings));
            steps.Add(RestoreWallpaper(state, warnings));
            steps.Add(RestoreGamma(state, displays, warnings));
            steps.Add(RestoreBrightness(config, state, displays, warnings));

            HookRunResult afterHooks = null;
            if (!options.NoHooks && CountHooks(config.Quiet.Hooks.Exit) > 0)
            {
                afterHooks = Hooks.Run(config.Quiet.Hooks.Exit, "loud", "after-restore",
                    config.Quiet.Hooks.TimeoutSeconds, false);
                AddWarnings(warnings, afterHooks.Warnings);
            }

            steps.Add(BuildLoudHookStep(config, options, beforeHooks, afterHooks, hooksConfigured));

            bool partial = HasFailures(steps);
            bool removeSnapshot = !partial || options.Force;
            Exception deleteError = null;
            if (removeSnapshot)
            {
                try
                {
                    State.Delete();
                    result.StateRemoved = true;
                    Log.Info("loud: state file removed");
                }
                catch (StateException ex)
                {
                    deleteError = ex;
                    warnings.Add(ex.Message);
                    Log.Error("loud: failed to delete state", ex);
                }

                if (partial)
                {
                    Log.Warn("loud: --force requested, state removed despite partial restore");
                }
            }
            else
            {
                Log.Warn("loud: partial restore, keeping state for a retry");
            }

            result.Steps = steps;
            result.Warnings = warnings;
            result.Partial = partial;
            result.Restored = !partial;

            if (deleteError != null)
            {
                throw new StateException(deleteError.Message, deleteError);
            }

            return result;
        }

        private static void ResetSnapshot(State state)
        {
            state.Displays.Clear();
            state.SoftwareDim = null;
            state.Color = new ColorState();
            state.Wallpapers.Clear();
            state.WallpaperPosition = null;
            state.DesktopIcons = null;
            state.Appearance = null;
            state.Audio = null;
            state.Keyboard = null;
            state.Power = null;
            state.Steps.Clear();
        }

        private static void SnapshotDisplays(Config config, State state, IList<DisplayInfo> displays,
            List<string> warnings)
        {
            bool brightnessWanted = config.Quiet.Brightness.Enabled;
            double dim = brightnessWanted
                ? Math.Max(0.05, Math.Min(1.0, config.Quiet.Brightness.SoftwareDim))
                : 1.0;
            int kelvin = config.Quiet.Color.Enabled ? config.Quiet.Color.Kelvin : 6500;
            double strength = Math.Max(0.0, Math.Min(1.0, config.Quiet.Color.Strength));
            bool gammaWanted = dim < 0.999 || (kelvin < 6500 && strength > 0.0001);

            foreach (DisplayInfo display in displays)
            {
                DisplayState saved = Displays.FindState(display, state.Displays);
                if (saved == null)
                {
                    if (!brightnessWanted && !gammaWanted)
                    {
                        continue;
                    }

                    string gamma = null;
                    if (gammaWanted && display.GammaSupported)
                    {
                        string gammaError;
                        if (!Gamma.TryCapture(display, out gamma, out gammaError))
                        {
                            warnings.Add("не удалось сохранить гамма-профиль для " + display.Label + ": " +
                                         gammaError);
                            gamma = null;
                        }
                    }

                    state.Displays.Add(new DisplayState
                    {
                        Id = display.MonitorId,
                        Name = display.Name,
                        DeviceName = display.DeviceName,
                        Method = display.Method,
                        Brightness = brightnessWanted && display.NativeSupported &&
                                     display.NativeBrightness.HasValue
                            ? display.NativeBrightness.Value / 100.0
                            : (double?)null,
                        Ddc = brightnessWanted && display.DdcSupported && display.DdcCurrent.HasValue
                            ? new DdcState
                            {
                                Current = display.DdcCurrent,
                                Min = display.DdcMin,
                                Max = display.DdcMax
                            }
                            : null,
                        GammaRamp = gamma
                    });
                    continue;
                }

                if (string.IsNullOrEmpty(saved.DeviceName))
                {
                    saved.DeviceName = display.DeviceName;
                }

                if (string.IsNullOrEmpty(saved.Id))
                {
                    saved.Id = display.MonitorId;
                }

                if (string.IsNullOrEmpty(saved.Method))
                {
                    saved.Method = display.Method;
                }

                if (brightnessWanted && !saved.Brightness.HasValue && display.NativeSupported &&
                    display.NativeBrightness.HasValue)
                {
                    saved.Brightness = display.NativeBrightness.Value / 100.0;
                }

                if (brightnessWanted && saved.Ddc == null && display.DdcSupported &&
                    display.DdcCurrent.HasValue)
                {
                    saved.Ddc = new DdcState
                    {
                        Current = display.DdcCurrent,
                        Min = display.DdcMin,
                        Max = display.DdcMax
                    };
                }

                if (gammaWanted && string.IsNullOrEmpty(saved.GammaRamp) && display.GammaSupported)
                {
                    string gamma;
                    string gammaError;
                    if (Gamma.TryCapture(display, out gamma, out gammaError))
                    {
                        saved.GammaRamp = gamma;
                    }
                    else
                    {
                        Log.Warn("could not fill missing gamma snapshot for " + display.Label + ": " + gammaError);
                    }
                }
            }

            if (!state.SoftwareDim.HasValue)
            {
                state.SoftwareDim = 1.0;
            }

            if (state.Color == null)
            {
                state.Color = new ColorState();
            }

            if (!state.Color.Kelvin.HasValue)
            {
                state.Color.Kelvin = 6500;
            }
        }

        private static void SnapshotOther(Config config, State state, IList<DisplayInfo> displays,
            List<string> warnings)
        {
            if (config.Quiet.Wallpaper.Enabled)
            {
                if (state.Wallpapers.Count == 0)
                {
                    WallpaperCapture capture = Wallpaper.Capture(displays);
                    state.Wallpapers = capture.Monitors;
                    if (!state.WallpaperPosition.HasValue)
                    {
                        state.WallpaperPosition = capture.Position;
                    }

                    if (!capture.ComAvailable)
                    {
                        warnings.Add("IDesktopWallpaper недоступен, обои будут установлены через SPI " +
                                     "(один фон на все мониторы)");
                    }
                }

                if (config.Quiet.Wallpaper.HideDesktopIcons && !state.DesktopIcons.HasValue)
                {
                    state.DesktopIcons = !Wallpaper.GetHideIcons();
                }
            }

            bool appearanceWanted = config.Quiet.Appearance.DarkMode ||
                                    config.Quiet.Appearance.ReduceTransparency ||
                                    config.Quiet.Appearance.ReduceMotion;
            if (appearanceWanted && state.Appearance == null)
            {
                AppearanceSnapshot snapshot = Appearance.Capture();
                state.Appearance = new AppearanceState
                {
                    AppsLightTheme = snapshot.AppsLightTheme,
                    SystemLightTheme = snapshot.SystemLightTheme,
                    TransparencyEnabled = snapshot.TransparencyEnabled,
                    MinAnimate = snapshot.MinAnimate,
                    DarkMode = snapshot.AppsLightTheme == 0,
                    ReduceTransparency = snapshot.TransparencyEnabled == 0,
                    ReduceMotion = string.Equals(snapshot.MinAnimate, "0", StringComparison.Ordinal)
                };
            }

            if (config.Quiet.Audio.Mute && state.Audio == null)
            {
                AudioState audio;
                string audioError;
                if (Audio.TryCapture(out audio, out audioError))
                {
                    state.Audio = audio;
                }
                else
                {
                    warnings.Add("не удалось сохранить состояние звука: " + audioError);
                }
            }

            if (state.Keyboard == null)
            {
                state.Keyboard = new KeyboardState { Supported = false };
            }

            if (config.Quiet.Power.Enabled && state.Power == null)
            {
                PowerState power;
                string powerError;
                if (Power.TryCapture(out power, out powerError))
                {
                    power.Applied = true;
                    state.Power = power;
                }
                else
                {
                    warnings.Add("не удалось сохранить состояние питания: " + powerError);
                }
            }
            else if (state.Power != null)
            {
                state.Power.Applied = true;
            }
        }

        private static StepResult ApplyBrightness(Config config, State state, IList<DisplayInfo> displays,
            List<string> warnings)
        {
            if (!config.Quiet.Brightness.Enabled)
            {
                return StepResult.Skip("brightness", "отключено в конфигурации");
            }

            if (displays.Count == 0)
            {
                return StepResult.Failure("brightness", "мониторы не найдены");
            }

            int nativePercent = (int)Math.Round(config.Quiet.Brightness.NativeMin * 100.0);
            nativePercent = Math.Max(0, Math.Min(100, nativePercent));
            int ddcPercent = Math.Max(0, Math.Min(100, config.Quiet.Brightness.DdcMinPercent));

            int nativeCount = 0;
            int ddcCount = 0;
            int gammaOnly = 0;
            int failures = 0;
            var errors = new List<string>();

            foreach (DisplayInfo display in displays)
            {
                string error = null;
                switch (display.Method)
                {
                    case "native":
                        bool nativeOk = !string.IsNullOrEmpty(display.NativeInstance) &&
                                        WmiBrightness.Set(display.NativeInstance, nativePercent, out error);
                        if (nativeOk)
                        {
                            nativeCount++;
                            Log.Info("brightness: " + display.Label + " native " + nativePercent + "%");
                            break;
                        }

                        string nativeError = string.IsNullOrEmpty(display.NativeInstance)
                            ? "WMI brightness instance is missing"
                            : "WMI brightness set failed";
                        if (display.DdcSupported)
                        {
                            DisplayState savedDisplay = Displays.FindState(display, state.Displays);
                            if (savedDisplay != null)
                            {
                                savedDisplay.DdcFallback = true;
                                try
                                {
                                    // Persist the fallback marker before changing DDC so a
                                    // crash still leaves a restorable snapshot.
                                    state.Save();
                                }
                                catch (Exception saveError)
                                {
                                    Log.Warn("could not persist DDC fallback marker: " + saveError.Message);
                                }
                            }

                            if (Ddc.SetPercent(display.HMonitor, ddcPercent, out error))
                            {
                                ddcCount++;
                                warnings.Add("не удалось изменить яркость встроенной панели " + display.Label +
                                             " через WMI (" + nativeError + "); использован DDC/CI");
                                break;
                            }
                        }

                        failures++;
                        errors.Add(display.Label + ": WMI: " + nativeError + "; DDC: " + error);
                        break;

                    case "ddc":
                        if (Ddc.SetPercent(display.HMonitor, ddcPercent, out error))
                        {
                            ddcCount++;
                            Log.Info("brightness: " + display.Label + " DDC " + ddcPercent + "%");
                        }
                        else
                        {
                            failures++;
                            errors.Add(display.Label + ": DDC: " + error);
                        }

                        break;

                    case "gamma-only":
                        gammaOnly++;
                        break;

                    default:
                        failures++;
                        errors.Add(display.Label + ": нет поддержки яркости (яркость и DDC/CI недоступны)");
                        break;
                }
            }

            if ((nativeCount + ddcCount) > 0 && config.Quiet.Brightness.RestoreDelayMs > 0)
            {
                Thread.Sleep(Math.Min(5000, config.Quiet.Brightness.RestoreDelayMs));
            }

            string detail = "яркость: " + nativeCount + " встроенных, " + ddcCount + " DDC/CI, " +
                            gammaOnly + " только гамма";
            if (failures > 0)
            {
                AddWarnings(warnings, errors);
                return StepResult.Failure("brightness",
                    detail + "; ошибок: " + failures + " (" + Text.Trim(string.Join("; ", errors), 300) + ")");
            }

            return StepResult.Success("brightness", detail);
        }

        private static StepResult ApplyGamma(Config config, State state, IList<DisplayInfo> displays,
            List<string> warnings)
        {
            double dim = config.Quiet.Brightness.Enabled
                ? Math.Max(0.05, Math.Min(1.0, config.Quiet.Brightness.SoftwareDim))
                : 1.0;
            int kelvin = config.Quiet.Color.Enabled ? config.Quiet.Color.Kelvin : 6500;
            double strength = Math.Max(0.0, Math.Min(1.0, config.Quiet.Color.Strength));

            if (dim >= 0.999 && (kelvin >= 6500 || strength <= 0.0001))
            {
                return StepResult.Skip("color", "дополнительное затемнение и тёплый фильтр не требуются");
            }

            if (displays.Count == 0)
            {
                return StepResult.Failure("color", "мониторы не найдены");
            }

            int applied = 0;
            int failed = 0;
            var errors = new List<string>();
            var gammaWarnings = new List<string>();

            foreach (DisplayInfo display in displays)
            {
                DisplayState saved = Displays.FindState(display, state.Displays);
                bool hasSavedRamp = saved != null && !string.IsNullOrEmpty(saved.GammaRamp);
                if (!hasSavedRamp)
                {
                    failed++;
                    errors.Add(display.Label + (display.GammaSupported
                        ? ": не удалось сохранить гамма-профиль перед изменением"
                        : ": гамма-коррекция недоступна"));
                    Log.Warn("gamma: no saved ramp for " + display.Label +
                             (display.GammaSupported
                                 ? " although gamma is supported; counting as a failure"
                                 : "; gamma is unsupported on this display"));
                    continue;
                }

                string error;
                string gammaWarning;
                if (Gamma.Apply(display, dim, kelvin, strength, out error, out gammaWarning))
                {
                    applied++;
                    if (!string.IsNullOrEmpty(gammaWarning))
                    {
                        string message = display.Label + ": " + gammaWarning;
                        gammaWarnings.Add(message);
                        warnings.Add(message);
                    }
                }
                else
                {
                    failed++;
                    errors.Add(display.Label + ": " + error);
                }
            }

            string detail = "гамма: " + Math.Round(dim * 100) + "%, " + kelvin + "K, применено на " +
                            applied + " из " + displays.Count;
            if (gammaWarnings.Count > 0)
            {
                detail += "; предупреждения: " + Text.Trim(string.Join("; ", gammaWarnings), 300);
            }

            if (failed > 0)
            {
                AddWarnings(warnings, errors);
                return StepResult.Failure("color", detail + "; ошибок: " + failed + " (" +
                                                       Text.Trim(string.Join("; ", errors), 300) + ")");
            }

            if (applied == 0)
            {
                return StepResult.Failure("color", detail + "; гамма недоступна ни на одном мониторе");
            }

            return StepResult.Success("color", detail);
        }

        private static StepResult ApplyWallpaper(Config config, IList<DisplayInfo> displays,
            List<string> warnings)
        {
            if (!config.Quiet.Wallpaper.Enabled)
            {
                return StepResult.Skip("wallpaper", "отключено в конфигурации");
            }

            WallpaperApplyInfo info = Wallpaper.Apply(config.Quiet.Wallpaper, displays);
            var errors = new List<string>(info.Errors);
            bool ok = info.Ok && info.Failed == 0;
            if (errors.Count > 0)
            {
                AddWarnings(warnings, errors);
            }
            string detail = "обои: " + (info.Path ?? "не заданы");
            if (info.Applied > 0)
            {
                detail += "; установлено на " + info.Applied + " " +
                          Text.Plural(info.Applied, "монитор", "монитора", "мониторов");
            }

            if (info.UsedFallback)
            {
                detail += "; использован SPI";
            }

            if (config.Quiet.Wallpaper.HideDesktopIcons)
            {
                string iconError;
                string iconNote;
                if (Wallpaper.SetHideIcons(true, out iconError, out iconNote))
                {
                    detail += "; значки рабочего стола: " +
                              (string.IsNullOrEmpty(iconNote) ? "скрыты" : iconNote);
                }
                else
                {
                    ok = false;
                    errors.Add(iconError);
                }
            }

            if (!ok)
            {
                return StepResult.Failure("wallpaper", detail + "; ошибки: " +
                                                       Text.Trim(string.Join("; ", errors), 400));
            }

            return StepResult.Success("wallpaper", detail);
        }

        private static StepResult ApplyAppearance(Config config, List<string> warnings)
        {
            QuietConfig quiet = config.Quiet;
            if (!quiet.Appearance.DarkMode && !quiet.Appearance.ReduceTransparency &&
                !quiet.Appearance.ReduceMotion)
            {
                return StepResult.Skip("appearance", "отключено в конфигурации");
            }

            AppearanceApplyResult applied = Appearance.Apply(quiet);
            var parts = new List<string>();
            var errors = new List<string>();
            if (quiet.Appearance.DarkMode)
            {
                parts.Add("тёмная тема");
                if (!applied.DarkModeOk)
                {
                    errors.Add("не удалось включить тёмную тему");
                }
            }

            if (quiet.Appearance.ReduceTransparency)
            {
                parts.Add("без прозрачности");
                if (!applied.TransparencyOk)
                {
                    errors.Add("не удалось отключить прозрачность");
                }
            }

            if (quiet.Appearance.ReduceMotion)
            {
                parts.Add("без анимации");
                if (!applied.MotionOk)
                {
                    errors.Add("не удалось отключить анимацию");
                }
            }

            string detail = "оформление: " + string.Join(", ", parts) +
                            " (часть приложений применит изменения после перезапуска)";
            if (errors.Count > 0)
            {
                if (!string.IsNullOrEmpty(applied.Error))
                {
                    errors.Add(applied.Error);
                }

                AddWarnings(warnings, errors);
                return StepResult.Failure("appearance", detail + "; " +
                                                        Text.Trim(string.Join("; ", errors), 400));
            }

            return StepResult.Success("appearance", detail);
        }

        private static StepResult ApplyAudio(Config config, State state, List<string> warnings)
        {
            if (!config.Quiet.Audio.Mute)
            {
                return StepResult.Skip("audio", "отключено в конфигурации");
            }

            if (state.Audio == null)
            {
                return StepResult.Skip("audio",
                    "пропущено: не удалось сохранить исходное состояние звука (см. sleeper.log)");
            }

            string error;
            if (Audio.ApplyMute(out error))
            {
                return StepResult.Success("audio", "звук выключен (прежняя громкость сохранена)");
            }

            warnings.Add(error);
            return StepResult.Failure("audio", "не удалось выключить звук: " + error);
        }

        private static StepResult SkipKeyboard(Config config)
        {
            if (!config.Quiet.Keyboard.BacklightOff)
            {
                return StepResult.Skip("keyboard", "отключено в конфигурации");
            }

            string error;
            KeyboardBacklight.TryApply(out error);
            return StepResult.Skip("keyboard", "пропущено: " + error);
        }

        private static StepResult ApplyPower(Config config, State state, List<string> warnings)
        {
            if (!config.Quiet.Power.Enabled)
            {
                return StepResult.Skip("power", "пропущено: power.enabled = false");
            }

            if (state.Power == null)
            {
                return StepResult.Failure("power",
                    "не удалось сохранить текущую схему питания, изменения не применены (см. sleeper.log)");
            }

            bool allowTimeout = state.Power.AcTimeoutSeconds.HasValue;
            PowerApplyResult applied = Power.Apply(config.Quiet.Power, allowTimeout);
            var parts = new List<string>();
            if (config.Quiet.Power.LowPowerMode)
            {
                parts.Add("схема «Экономия энергии»");
            }

            if (allowTimeout)
            {
                parts.Add("отключение экрана через " + config.Quiet.Power.DisplaySleepMinutes + " мин");
            }
            else
            {
                parts.Add("таймаут экрана не изменён: не удалось сохранить предыдущее значение");
                warnings.Add("питание: таймаут экрана не изменён, чтобы его нельзя было восстановить");
            }

            string detail = "питание: " + string.Join(", ", parts);
            if (!applied.Ok)
            {
                AddWarnings(warnings, applied.Errors);
                return StepResult.Failure("power", detail + "; " +
                                                     Text.Trim(string.Join("; ", applied.Errors), 400));
            }

            if (!allowTimeout)
            {
                // Nothing was changed when the timeout was the only requested action.
                if (!config.Quiet.Power.LowPowerMode)
                {
                    return StepResult.Failure("power", detail);
                }

                return StepResult.Warning("power", detail);
            }

            return StepResult.Success("power", detail);
        }

        private static StepResult ApplyQuietHooks(Config config, ModeOptions options, List<string> warnings)
        {
            bool configured = CountHooks(config.Quiet.Hooks.Enter) > 0;
            if (!configured)
            {
                return StepResult.Skip("hooks", "хуки не настроены");
            }

            if (options.NoHooks)
            {
                return StepResult.Skip("hooks", "пропущено (--no-hooks)");
            }

            HookRunResult hooks = Hooks.Run(config.Quiet.Hooks.Enter, "quiet", "enter",
                config.Quiet.Hooks.TimeoutSeconds, false);
            AddWarnings(warnings, hooks.Warnings);
            string detail = "хуки enter: " + hooks.Total + ", ошибок: " + hooks.Failed;
            return hooks.Failed == 0
                ? StepResult.Success("hooks", detail)
                : StepResult.Warning("hooks", detail);
        }

        private static StepResult BuildLoudHookStep(Config config, ModeOptions options, HookRunResult before,
            HookRunResult after, bool configured)
        {
            if (!configured)
            {
                return StepResult.Skip("hooks", "хуки не настроены");
            }

            if (options.NoHooks)
            {
                return StepResult.Skip("hooks", "пропущено (--no-hooks)");
            }

            int total = (before != null ? before.Total : 0) + (after != null ? after.Total : 0);
            int failed = (before != null ? before.Failed : 0) + (after != null ? after.Failed : 0);
            string detail = "хуки exit: " + total + ", ошибок: " + failed;
            return failed == 0 ? StepResult.Success("hooks", detail) : StepResult.Warning("hooks", detail);
        }

        private static StepResult RestorePower(State state, List<string> warnings)
        {
            if (state.Power == null)
            {
                return StepResult.Skip("power", "нет сохранённого состояния питания");
            }

            string error;
            if (Power.Restore(state.Power, out error))
            {
                return StepResult.Success("power", "схема питания и таймаут экрана восстановлены");
            }

            warnings.Add(error);
            return StepResult.Failure("power", "не удалось восстановить питание: " + error);
        }

        private static StepResult RestoreAudio(State state, List<string> warnings)
        {
            if (state.Audio == null)
            {
                return StepResult.Skip("audio", "нет сохранённого состояния звука");
            }

            string error;
            if (Audio.Restore(state.Audio, out error))
            {
                return StepResult.Success("audio", "громкость и mute восстановлены");
            }

            warnings.Add(error);
            return StepResult.Failure("audio", "не удалось восстановить звук: " + error);
        }

        private static StepResult RestoreAppearance(State state, List<string> warnings)
        {
            if (state.Appearance == null)
            {
                return StepResult.Skip("appearance", "нет сохранённого состояния оформления");
            }

            string error;
            if (Appearance.Restore(state.Appearance, out error))
            {
                return StepResult.Success("appearance", "тёмная тема, прозрачность и анимация восстановлены");
            }

            warnings.Add(error);
            return StepResult.Failure("appearance", "не удалось восстановить оформление: " + error);
        }

        private static StepResult RestoreWallpaper(State state, List<string> warnings)
        {
            bool hasWallpapers = state.Wallpapers.Count > 0;
            bool hasIcons = state.DesktopIcons.HasValue;
            if (!hasWallpapers && !hasIcons && !state.WallpaperPosition.HasValue)
            {
                return StepResult.Skip("wallpaper", "нет сохранённых обоев");
            }

            var errors = new List<string>();
            bool failed = false;
            var parts = new List<string>();

            if (hasWallpapers || state.WallpaperPosition.HasValue)
            {
                WallpaperRestoreInfo info = Wallpaper.Restore(state.Wallpapers, state.WallpaperPosition);
                if (info.Restored > 0)
                {
                    parts.Add("обои восстановлены на " + info.Restored + " " +
                              Text.Plural(info.Restored, "мониторе", "мониторах", "мониторах"));
                }

                if (info.Skipped > 0)
                {
                    parts.Add("пропущено отключённых мониторов: " + info.Skipped);
                }

                if (info.Failed > 0)
                {
                    failed = true;
                    errors.AddRange(info.Errors);
                }
                else if (info.WarningCount > 0)
                {
                    errors.AddRange(info.Errors);
                }
            }

            if (hasIcons)
            {
                string iconError;
                string iconNote;
                if (Wallpaper.SetHideIcons(!state.DesktopIcons.Value, out iconError, out iconNote))
                {
                    parts.Add("значки рабочего стола: " +
                              (string.IsNullOrEmpty(iconNote)
                                  ? (state.DesktopIcons.Value ? "показаны" : "скрыты")
                                  : iconNote));
                }
                else
                {
                    failed = true;
                    errors.Add(iconError);
                }
            }

            if (parts.Count == 0)
            {
                parts.Add("изменения не требовались");
            }

            string detail = string.Join("; ", parts);
            if (errors.Count > 0)
            {
                AddWarnings(warnings, errors);
            }

            if (failed)
            {
                return StepResult.Failure("wallpaper", detail + "; ошибки: " +
                                                        Text.Trim(string.Join("; ", errors), 400));
            }

            if (errors.Count > 0)
            {
                return StepResult.Warning("wallpaper", detail + "; предупреждения: " +
                                                         Text.Trim(string.Join("; ", errors), 400));
            }

            return StepResult.Success("wallpaper", detail);
        }

        private static StepResult RestoreGamma(State state, IList<DisplayInfo> displays, List<string> warnings)
        {
            int savedCount = 0;
            foreach (DisplayState displayState in state.Displays)
            {
                if (!string.IsNullOrEmpty(displayState.GammaRamp))
                {
                    savedCount++;
                }
            }

            if (savedCount == 0)
            {
                return StepResult.Skip("color", "нет сохранённых гамма-профилей");
            }

            int restored = 0;
            int failed = 0;
            int skipped = 0;
            var errors = new List<string>();
            var gammaWarnings = new List<string>();

            foreach (DisplayState saved in state.Displays)
            {
                if (string.IsNullOrEmpty(saved.GammaRamp))
                {
                    continue;
                }

                DisplayInfo display = Displays.Match(saved, displays);
                if (display == null)
                {
                    skipped++;
                    Log.Info("gamma restore: display no longer connected: " + (saved.Name ?? saved.DeviceName));
                    continue;
                }

                string error;
                string gammaWarning;
                if (Gamma.Restore(display, saved.GammaRamp, out error, out gammaWarning))
                {
                    restored++;
                    if (!string.IsNullOrEmpty(gammaWarning))
                    {
                        string message = display.Label + ": " + gammaWarning;
                        gammaWarnings.Add(message);
                        warnings.Add(message);
                    }
                }
                else
                {
                    failed++;
                    errors.Add(display.Label + ": " + error);
                }
            }

            string detail = "гамма восстановлена на " + restored + " из " + savedCount;
            if (skipped > 0)
            {
                detail += " (отключено мониторов: " + skipped + ")";
            }

            if (gammaWarnings.Count > 0)
            {
                detail += "; предупреждения: " + Text.Trim(string.Join("; ", gammaWarnings), 300);
            }

            if (failed > 0)
            {
                AddWarnings(warnings, errors);
                return StepResult.Failure("color", detail + "; ошибок: " + failed + " (" +
                                                       Text.Trim(string.Join("; ", errors), 300) + ")");
            }

            return StepResult.Success("color", detail);
        }

        private static StepResult RestoreBrightness(Config config, State state, IList<DisplayInfo> displays,
            List<string> warnings)
        {
            if (state.Displays.Count == 0)
            {
                return StepResult.Skip("brightness", "нет сохранённой яркости");
            }

            int restored = 0;
            int skipped = 0;
            int failed = 0;
            var errors = new List<string>();

            foreach (DisplayState saved in state.Displays)
            {
                bool hasNativeValue = saved.Brightness.HasValue;
                bool hasDdcValue = saved.Ddc != null && saved.Ddc.Current.HasValue;
                bool hasSavedValue = hasNativeValue || hasDdcValue;

                DisplayInfo display = Displays.Match(saved, displays);
                if (display == null)
                {
                    if (hasSavedValue)
                    {
                        failed++;
                        string label = !string.IsNullOrEmpty(saved.Name)
                            ? saved.Name
                            : (saved.DeviceName ?? saved.Id ?? "монитор");
                        errors.Add(label + ": монитор не подключён; подключите его и повторите «sleeper loud»");
                        Log.Warn("brightness restore: saved display is not connected: " + label);
                    }
                    else
                    {
                        skipped++;
                        Log.Info("brightness restore: display no longer connected: " +
                                 (saved.Name ?? saved.DeviceName));
                    }

                    continue;
                }

                string method = saved.Method ?? "none";
                string error = null;
                if (string.Equals(method, "native", StringComparison.OrdinalIgnoreCase))
                {
                    bool ddcNeeded = saved.DdcFallback.HasValue && saved.DdcFallback.Value && hasDdcValue;
                    if (!hasNativeValue && !ddcNeeded)
                    {
                        skipped++;
                        Log.Info("brightness restore: no saved brightness value for " + display.Label);
                        continue;
                    }

                    bool nativeRestored = false;
                    int percent = hasNativeValue
                        ? (int)Math.Round(Math.Max(0.0, Math.Min(1.0, saved.Brightness.Value)) * 100.0)
                        : 100;
                    if (hasNativeValue && display.NativeSupported &&
                        !string.IsNullOrEmpty(display.NativeInstance))
                    {
                        nativeRestored = WmiBrightness.Set(display.NativeInstance, percent, out error);
                    }

                    bool ddcRestored = false;
                    if (ddcNeeded && display.DdcSupported)
                    {
                        string ddcError;
                        ddcRestored = Ddc.SetAbsolute(display.HMonitor, saved.Ddc.Current.Value, out ddcError);
                        if (!ddcRestored && string.IsNullOrEmpty(error))
                        {
                            error = ddcError;
                        }
                    }

                    if (ddcNeeded && !ddcRestored)
                    {
                        failed++;
                        errors.Add(display.Label + ": DDC/CI fallback не восстановлен" +
                                   (string.IsNullOrEmpty(error) ? string.Empty : " (" + error + ")"));
                    }
                    else if (nativeRestored || ddcRestored)
                    {
                        restored++;
                    }
                    else
                    {
                        failed++;
                        errors.Add(display.Label + ": " + (error ?? "WMI/DDC восстановление недоступно"));
                    }
                }
                else if (string.Equals(method, "ddc", StringComparison.OrdinalIgnoreCase))
                {
                    if (!hasDdcValue)
                    {
                        skipped++;
                        Log.Info("brightness restore: no saved DDC value for " + display.Label);
                        continue;
                    }

                    if (display.DdcSupported &&
                        Ddc.SetAbsolute(display.HMonitor, saved.Ddc.Current.Value, out error))
                    {
                        restored++;
                    }
                    else
                    {
                        failed++;
                        errors.Add(display.Label + ": " +
                                   (error ?? "DDC/CI больше не поддерживается"));
                    }
                }
                else
                {
                    skipped++;
                }
            }

            if (restored > 0 && config.Quiet.Brightness.RestoreDelayMs > 0)
            {
                Thread.Sleep(Math.Min(5000, config.Quiet.Brightness.RestoreDelayMs));
            }

            string detail = "яркость восстановлена на " + restored + " из " + state.Displays.Count;
            if (skipped > 0)
            {
                detail += " (пропущено: " + skipped + ")";
            }

            if (failed > 0)
            {
                AddWarnings(warnings, errors);
                return StepResult.Failure("brightness", detail + "; ошибок: " + failed + " (" +
                                                          Text.Trim(string.Join("; ", errors), 300) + ")");
            }

            return StepResult.Success("brightness", detail);
        }

        private static ModeResult DryRunQuiet(Config config, State state)
        {
            var result = new ModeResult
            {
                Mode = "quiet",
                DryRun = true,
                AlreadyQuiet = state != null,
                EnteredAt = state != null ? state.EnteredAt : null
            };

            List<DisplayInfo> displays = Displays.Enumerate(false);
            int count = displays.Count;

            if (!config.Quiet.Brightness.Enabled)
            {
                result.Steps.Add(StepResult.Skip("brightness", "план: отключено в конфигурации"));
            }
            else
            {
                result.Steps.Add(StepResult.Success("brightness",
                    "план: встроенные панели " + Math.Round(config.Quiet.Brightness.NativeMin * 100) +
                    "%, DDC/CI " + config.Quiet.Brightness.DdcMinPercent + "%, мониторов: " + count));
            }

            if (!config.Quiet.Color.Enabled ||
                (config.Quiet.Brightness.SoftwareDim >= 0.999 && config.Quiet.Color.Kelvin >= 6500))
            {
                result.Steps.Add(StepResult.Skip("color", "план: изменения не требуются"));
            }
            else
            {
                result.Steps.Add(StepResult.Success("color",
                    "план: гамма " + Math.Round(config.Quiet.Brightness.SoftwareDim * 100) + "%, " +
                    config.Quiet.Color.Kelvin + "K на " + count + " " +
                    Text.Plural(count, "мониторе", "мониторах", "мониторах")));
            }

            if (!config.Quiet.Wallpaper.Enabled)
            {
                result.Steps.Add(StepResult.Skip("wallpaper", "план: отключено в конфигурации"));
            }
            else
            {
                string path;
                bool generated;
                string resolveError;
                Wallpaper.TryResolveTarget(config.Quiet.Wallpaper, false, out path, out generated,
                    out resolveError);
                if (!string.IsNullOrEmpty(resolveError))
                {
                    result.Warnings.Add(resolveError);
                }

                result.Steps.Add(StepResult.Success("wallpaper",
                    "план: " + (path ?? "обои из конфигурации") +
                    (config.Quiet.Wallpaper.HideDesktopIcons ? "; значки будут скрыты" : "")));
            }

            bool appearance = config.Quiet.Appearance.DarkMode ||
                              config.Quiet.Appearance.ReduceTransparency ||
                              config.Quiet.Appearance.ReduceMotion;
            result.Steps.Add(appearance
                ? StepResult.Success("appearance", "план: тёмная тема/прозрачность/анимация по конфигурации")
                : StepResult.Skip("appearance", "план: отключено в конфигурации"));

            result.Steps.Add(config.Quiet.Audio.Mute
                ? StepResult.Success("audio", "план: выключить звук с сохранением громкости")
                : StepResult.Skip("audio", "план: отключено в конфигурации"));

            result.Steps.Add(StepResult.Skip("keyboard",
                "план: пропуск — в Windows нет документированного API подсветки"));

            result.Steps.Add(config.Quiet.Power.Enabled
                ? StepResult.Success("power", "план: схема «Экономия энергии» и таймаут экрана " +
                                               config.Quiet.Power.DisplaySleepMinutes + " мин")
                : StepResult.Skip("power", "план: пропущено, power.enabled = false"));

            int hooks = CountHooks(config.Quiet.Hooks.Enter);
            result.Steps.Add(hooks > 0
                ? StepResult.Success("hooks", "план: выполнить " + hooks + " " +
                                              Text.Plural(hooks, "хук", "хука", "хуков") + " enter")
                : StepResult.Skip("hooks", "план: хуки не настроены"));

            return result;
        }

        private static ModeResult DryRunLoud(Config config, State state, ModeOptions options)
        {
            var result = new ModeResult
            {
                Mode = "loud",
                DryRun = true,
                EnteredAt = state.EnteredAt
            };

            result.Steps.Add(state.Power != null
                ? StepResult.Success("power", "план: восстановить схему питания и таймаут экрана")
                : StepResult.Skip("power", "план: нет сохранённого питания"));
            result.Steps.Add(StepResult.Skip("keyboard", "план: подсветка клавиатуры не поддерживается"));
            result.Steps.Add(state.Audio != null
                ? StepResult.Success("audio", "план: восстановить громкость и mute")
                : StepResult.Skip("audio", "план: нет сохранённого звука"));
            result.Steps.Add(state.Appearance != null
                ? StepResult.Success("appearance", "план: восстановить тёмную тему/прозрачность/анимацию")
                : StepResult.Skip("appearance", "план: нет сохранённого оформления"));
            result.Steps.Add(state.Wallpapers.Count > 0 || state.DesktopIcons.HasValue
                ? StepResult.Success("wallpaper", "план: восстановить обои и значки рабочего стола")
                : StepResult.Skip("wallpaper", "план: нет сохранённых обоев"));

            bool gamma = false;
            foreach (DisplayState display in state.Displays)
            {
                if (!string.IsNullOrEmpty(display.GammaRamp))
                {
                    gamma = true;
                    break;
                }
            }

            result.Steps.Add(gamma
                ? StepResult.Success("color", "план: восстановить гамма-профили")
                : StepResult.Skip("color", "план: нет сохранённых гамма-профилей"));
            result.Steps.Add(state.Displays.Count > 0
                ? StepResult.Success("brightness", "план: восстановить яркость " + state.Displays.Count + " " +
                                                    Text.Plural(state.Displays.Count, "монитора", "мониторов",
                                                        "мониторов"))
                : StepResult.Skip("brightness", "план: нет сохранённой яркости"));

            int hooks = CountHooks(config.Quiet.Hooks.Exit);
            if (options.NoHooks)
            {
                result.Steps.Add(StepResult.Skip("hooks", "план: пропущено (--no-hooks)"));
            }
            else
            {
                result.Steps.Add(hooks > 0
                    ? StepResult.Success("hooks", "план: выполнить " + hooks + " " +
                                                  Text.Plural(hooks, "хук", "хука", "хуков") +
                                                  " exit до и после восстановления")
                    : StepResult.Skip("hooks", "план: хуки не настроены"));
            }

            return result;
        }

        private static List<StepRecord> ToRecords(IList<StepResult> steps)
        {
            var records = new List<StepRecord>();
            foreach (StepResult step in steps)
            {
                records.Add(new StepRecord { Id = step.Id, Ok = step.Ok, Detail = step.Detail });
            }

            return records;
        }

        private static bool HasFailures(IList<StepResult> steps)
        {
            foreach (StepResult step in steps)
            {
                if (step.Failed)
                {
                    return true;
                }
            }

            return false;
        }

        private static void AddWarnings(List<string> warnings, IList<string> additions)
        {
            if (additions == null)
            {
                return;
            }

            foreach (string addition in additions)
            {
                if (!string.IsNullOrWhiteSpace(addition))
                {
                    warnings.Add(addition);
                }
            }
        }

        private static int CountHooks(IList<string> hooks)
        {
            if (hooks == null)
            {
                return 0;
            }

            int count = 0;
            foreach (string hook in hooks)
            {
                if (!string.IsNullOrWhiteSpace(hook))
                {
                    count++;
                }
            }

            return count;
        }
    }
}

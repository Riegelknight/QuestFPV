using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR.Features.Meta;

namespace FPVSim
{
    /// <summary>
    /// Quest performance knobs: render rate, display refresh rate (Meta Display Utilities),
    /// foveated rendering, eye-buffer scale, shadows.
    ///
    /// Two things are intentionally different from a plain "set once" setup (both learned
    /// from QuestSaber's MetaPerformance):
    ///  - The frame rate / resolution / foveation values are re-asserted periodically. AR
    ///    Foundation and the XR loader restore cached values when the session restarts, and
    ///    Unity on Android renders at 30 fps when vSyncCount is 0 and targetFrameRate stays -1.
    ///  - The resolution is applied through XRSettings.eyeTextureResolutionScale, not through
    ///    URP's render scale. Eye-texture scaling happens in the XR compositor (no extra
    ///    fullscreen blit at 90/120 Hz) and it keeps the eye-buffer alpha intact, which is what
    ///    passthrough blends against.
    /// </summary>
    public static class QuestPerformance
    {
        public static string LastStatus = "";
        /// <summary>Last frame rate actually handed to Application.targetFrameRate.</summary>
        public static int LastRenderHz { get; private set; }

        static XRDisplaySubsystem display;
        static int desiredHz = 90;
        static float desiredScale = 1f;
        static bool desiredFoveation = true;
        static float nextCheck;
        static float nextRefreshAttempt;
        static int refreshAttempts;
        const int MaxRefreshAttempts = 8;
        const float RefreshRetrySeconds = 5f;

        static XRDisplaySubsystem Display()
        {
            var list = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(list);
            foreach (var d in list) if (d.running) return d;
            return null;
        }

        public static void Apply(AppSettings s)
        {
            desiredHz = Mathf.RoundToInt(Mathf.Clamp(s.refreshRate, 60f, 120f));
            desiredScale = Mathf.Clamp(s.renderScale, 0.6f, 1.4f);
            desiredFoveation = s.foveation;

            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset != null)
            {
                // Keep the pipeline at native size; the eye texture scale below does the work.
                if (!Mathf.Approximately(asset.renderScale, 1f)) asset.renderScale = 1f;
                asset.shadowDistance = s.shadows ? (s.world == "room" ? 8f : 40f) : 0f;
            }
            ApplyScale();
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            Time.fixedDeltaTime = 1f / 120f;   // PhysX 120 Hz whatever the display rate; flight loop 480 Hz (sub-steps)

            display = Display();
            refreshAttempts = 0;
            nextRefreshAttempt = 0f;
            if (display == null)
            {
                ApplyFrameRate(desiredHz);
                LastStatus = "(kein XR-Display) - Renderrate " + desiredHz + " Hz";
                return;
            }
            ApplyFoveation();
            int hz = PanelHz(display, desiredHz);
            ApplyFrameRate(hz);
            if (hz == desiredHz) LastStatus = "Rate " + hz + " Hz aktiv";
            else RequestRefreshRationed();
        }

        /// <summary>
        /// Called once per frame from FpvGame: repairs frame pacing after focus changes.
        ///
        /// Display-rate writes are rationed (QuestSaber lesson): every request makes the
        /// compositor reconfigure its output, so asking on every tick is itself a jitter source.
        /// Only request while the app has focus, only while the panel really differs, at most
        /// every 5 s and at most 8 times per session.
        /// </summary>
        public static void Tick()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 0.5f;

            Screen.sleepTimeout = SleepTimeout.NeverSleep;   // the OS resets it on resume
            if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
            ApplyScale();

            if (display == null)
            {
                display = Display();
                if (display == null) { ApplyFrameRate(desiredHz); return; }
                refreshAttempts = 0;
                nextRefreshAttempt = 0f;
            }

            int hz = PanelHz(display, desiredHz);
            ApplyFrameRate(hz);
            ApplyFoveation();

            if (hz == desiredHz)
            {
                if (refreshAttempts > 0)
                {
                    refreshAttempts = 0;
                    LastStatus = "Rate " + hz + " Hz aktiv";
                }
            }
            else RequestRefreshRationed();
        }

        static void RequestRefreshRationed()
        {
            if (display == null) return;
            if (refreshAttempts >= MaxRefreshAttempts) return;
            if (!Application.isFocused) return;           // runtime answers Failure_OperationFailed
            float now = Time.unscaledTime;
            if (now < nextRefreshAttempt) return;
            nextRefreshAttempt = now + RefreshRetrySeconds;
            refreshAttempts++;

            bool ok = RequestRefresh(display, desiredHz);
            int hz = PanelHz(display, desiredHz);
            ApplyFrameRate(hz);
            LastStatus = (ok ? "Rate " + desiredHz + " Hz angefragt" : "Rate-Wechsel verweigert") +
                         ", Panel/Render " + hz + " Hz (Versuch " + refreshAttempts + ")";
        }

        static void ApplyFoveation()
        {
            try
            {
                // Fixed foveation only: Quest 3 has no eye tracking, so gaze-allowed would do nothing.
                if (display.foveatedRenderingFlags != XRDisplaySubsystem.FoveatedRenderingFlags.None)
                    display.foveatedRenderingFlags = XRDisplaySubsystem.FoveatedRenderingFlags.None;
                float want = desiredFoveation ? 0.6f : 0f;
                if (!Mathf.Approximately(display.foveatedRenderingLevel, want))
                    display.foveatedRenderingLevel = want;
            }
            catch (Exception e) { Debug.Log("[FPV] foveation: " + e.Message); }
        }

        static void ApplyScale()
        {
            try
            {
                if (!Mathf.Approximately(XRSettings.eyeTextureResolutionScale, desiredScale))
                    XRSettings.eyeTextureResolutionScale = desiredScale;
            }
            catch (Exception e) { Debug.Log("[FPV] eye scale: " + e.Message); }
        }

        static int PanelHz(XRDisplaySubsystem d, int fallback)
        {
            try
            {
                if (d.TryGetDisplayRefreshRate(out float hz) && hz >= 30f)
                    return Mathf.RoundToInt(hz);
            }
            catch (Exception e) { Debug.Log("[FPV] refresh read: " + e.Message); }
            return fallback;
        }

        static void ApplyFrameRate(int hz)
        {
            QualitySettings.vSyncCount = 0;
            if (Application.targetFrameRate != hz) Application.targetFrameRate = hz;
            LastRenderHz = hz;
        }

        static bool RequestRefresh(XRDisplaySubsystem d, float hz)
        {
            try { return d.TryRequestDisplayRefreshRate(hz); }
            catch (Exception e)
            {
                Debug.Log("[FPV] refresh rate: " + e.Message);
                return false;
            }
        }
    }
}

using System.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Meta;

namespace FPVSim
{
    /// <summary>
    /// Headset test log without ADB: Android/media/&lt;pkg&gt;/logs/questfpv_log.txt (no permission,
    /// reachable via USB/MTP) plus a MediaStore copy in Download/QuestFPV (FpvLogExport.java).
    /// Captures Unity logs, unhandled exceptions, focus/memory events and a heartbeat; a clean-exit
    /// marker reveals crashes on the next start. Never throws, thread safe.
    /// </summary>
    public static class QuestLog
    {
        public const string FileName = "questfpv_log.txt";
        const string PreviousFileName = "questfpv_log_prev.txt";
        const string CleanEndMarker = "=== SESSION ENDED CLEANLY ===";
        const long RotateAboveBytes = 512L * 1024;   // small logs: one or two sessions, quick to fetch
        public const float HeartbeatInterval = 10f;

        static readonly object Gate = new object();
        static string path;
        static StreamWriter writer;
        static bool installed;
        static float lastBeat = -999f;
        static float lastFlush;
        static int lastBeatFrame;
        static float lastExport = -999f;
        const float ExportInterval = 12f;
        public const string DownloadFolder = "QuestFPV";

        public static string DownloadCopy => "Download/" + DownloadFolder + "/" + FileName;
        public static string ExportStatus { get; private set; } = "-";

        public static string Path { get { lock (Gate) { return path ?? "<nicht initialisiert>"; } } }

        // Installed before the first scene so boot errors are captured too.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void AutoInstall() { Install(); }

        public static void Install()
        {
            lock (Gate)
            {
                if (installed) return;
                installed = true;

                try
                {
                    string dir = MediaLogDir();
                    string file = TryCreate(dir);
                    if (file == null)
                        file = TryCreate(System.IO.Path.Combine(Application.persistentDataPath, "logs"));
                    if (file == null)
                        file = System.IO.Path.Combine(Application.persistentDataPath, FileName);

                    path = file;
                    bool previousDirty = RotateAndInspect(file);

                    var stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    // AutoFlush: every line reaches the file at once, even if the main loop never runs
                    writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                    WriteHeader(previousDirty);
                    Flush();
                    StartJavaExport();

                    lastBeat = Time.realtimeSinceStartup;
                    lastBeatFrame = Time.frameCount;
                }
                catch (Exception ex)
                {
                    writer = null;
                    path = null;
                    Debug.LogError("[FPV] QuestLog konnte nicht angelegt werden: " + ex);
                }

                try
                {
                    Application.logMessageReceivedThreaded += OnLogMessage;
                    Application.quitting += OnQuitting;
                    Application.lowMemory += OnLowMemory;
                    Application.focusChanged += OnFocusChanged;
                    AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
                    TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
                }
                catch { /* hooks are best effort */ }
            }
        }

        // ------------------------------------------------------------------ location

        /// <summary>.../Android/media/&lt;pkg&gt;/logs - public, no permission required.</summary>
        static string MediaLogDir()
        {
            // Ask Android for the app's media dir first: getExternalMediaDirs() also CREATES it,
            // which a plain mkdir under Android/media is not always allowed to do.
            string viaJni = AndroidMediaDir();
            if (!string.IsNullOrEmpty(viaJni)) return System.IO.Path.Combine(viaJni, "logs");
            try
            {
                string p = Application.persistentDataPath.Replace('\\', '/');
                const string marker = "/Android/data/";
                int i = p.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (i < 0) return null;
                int j = p.IndexOf('/', i + marker.Length);
                if (j < 0) return null;
                string pkg = p.Substring(i + marker.Length, j - i - marker.Length);
                return p.Substring(0, i) + "/Android/media/" + pkg + "/logs";
            }
            catch { return null; }
        }

        /// <summary>Creates the folder and proves a write works; returns the log path or null.</summary>
        static string TryCreate(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir)) return null;
                Directory.CreateDirectory(dir);
                string file = System.IO.Path.Combine(dir, FileName);
                using (var probe = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    probe.Flush();
                return file;
            }
            catch { return null; }
        }

        static bool RotateAndInspect(string file)
        {
            bool previousDirty = false;
            try
            {
                if (File.Exists(file))
                {
                    previousDirty = !TailContainsCleanMarker(file, 4096);
                    var fi = new FileInfo(file);
                    if (fi.Length > RotateAboveBytes)
                    {
                        string prev = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file) ?? "", PreviousFileName);
                        try { if (File.Exists(prev)) File.Delete(prev); } catch { }
                        try { File.Move(file, prev); } catch { }
                    }
                }
            }
            catch { }
            return previousDirty;
        }

        static bool TailContainsCleanMarker(string file, int tailBytes)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long start = Math.Max(0, fs.Length - tailBytes);
                    fs.Seek(start, SeekOrigin.Begin);
                    byte[] buf = new byte[fs.Length - start];
                    int read = fs.Read(buf, 0, buf.Length);
                    return Encoding.UTF8.GetString(buf, 0, read).Contains(CleanEndMarker);
                }
            }
            catch { return true; }
        }

        // ------------------------------------------------------------------ header / state

        static string QualityLevelName()
        {
            try
            {
                int level = QualitySettings.GetQualityLevel();
                string[] names = QualitySettings.names;
                return names != null && level >= 0 && level < names.Length ? names[level] : "?";
            }
            catch { return "?"; }
        }

        static string RenderSummary()
        {
            var sb = new StringBuilder();
            try
            {
                sb.Append("colorSpace=").Append(QualitySettings.activeColorSpace)
                  .Append(" quality=").Append(QualityLevelName())
                  .Append(" antiAliasing=").Append(QualitySettings.antiAliasing)
                  .Append(" vSync=").Append(QualitySettings.vSyncCount);
            }
            catch { sb.Append("quality=<n/a>"); }

            try
            {
                var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                if (urp == null) sb.Append(" | URP=<missing>");
                else sb.Append(" | URP hdr=").Append(urp.supportsHDR ? 1 : 0)
                        .Append(" msaa=").Append(urp.msaaSampleCount)
                        .Append(" renderScale=").Append(urp.renderScale.ToString("0.00"))
                        .Append(" mainShadows=").Append(urp.supportsMainLightShadows ? 1 : 0)
                        .Append(" shadowDist=").Append(urp.shadowDistance.ToString("0.0"));
            }
            catch { sb.Append(" | URP=<n/a>"); }
            return sb.ToString();
        }

        static void WriteHeader(bool previousDirty)
        {
            var sb = new StringBuilder();
            sb.Append('\n');
            sb.Append("================================================================\n");
            sb.Append(" QuestFPV Log - Sitzung ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append('\n');
            sb.Append("================================================================\n");
            sb.Append(" Datei       : ").Append(path).Append('\n');
            sb.Append(" App         : ").Append(Application.version)
              .Append("  (build ").Append(Application.buildGUID).Append(')').Append('\n');
            sb.Append(" Unity       : ").Append(Application.unityVersion).Append('\n');
            sb.Append(" Geraet      : ").Append(SystemInfo.deviceModel)
              .Append("  OS=").Append(SystemInfo.operatingSystem).Append('\n');
            sb.Append(" CPU/GPU     : ").Append(SystemInfo.processorType)
              .Append(" | ").Append(SystemInfo.graphicsDeviceName)
              .Append(" (").Append(SystemInfo.graphicsDeviceVersion).Append(')').Append('\n');
            sb.Append(" RAM         : ").Append(SystemInfo.systemMemorySize).Append(" MB\n");
            sb.Append(" Persist     : ").Append(Application.persistentDataPath).Append('\n');
            sb.Append(" Kopie       : ").Append(DownloadCopy).Append(" (ohne Berechtigung, alle 12 s aktualisiert)\n");
            sb.Append(" Render      : ").Append(RenderSummary()).Append('\n');
            sb.Append(" Letzte Sitzung: ").Append(previousDirty
                ? "NICHT sauber beendet (Crash / Force-Kill) - siehe letzte HB-Zeilen"
                : "sauber beendet").Append('\n');
            sb.Append("----------------------------------------------------------------\n");
            WriteLine(sb.ToString());
        }

        /// <summary>Runtime / XR state, once XR is up.</summary>
        public static void XrState()
        {
            var sb = new StringBuilder();
            sb.Append(Stamp()).Append(" XR: ");
            try { sb.Append("device='").Append(XRSettings.loadedDeviceName).Append("' enabled=").Append(XRSettings.isDeviceActive ? 1 : 0); }
            catch { sb.Append("device=<n/a>"); }
            try { sb.Append(" stereo=").Append(XRSettings.stereoRenderingMode).Append(" eyeScale=").Append(XRSettings.eyeTextureResolutionScale.ToString("0.00")).Append(" eye=").Append(XRSettings.eyeTextureWidth).Append('x').Append(XRSettings.eyeTextureHeight); }
            catch { sb.Append(" stereo=<n/a>"); }
            try { sb.Append(" targetFps=").Append(Application.targetFrameRate); } catch { }
            sb.Append('\n');

            sb.Append(Stamp()).Append(" OpenXR: ");
            try { sb.Append("runtime='").Append(OpenXRRuntime.name).Append("' version=").Append(OpenXRRuntime.version); }
            catch { sb.Append("runtime=<n/a>"); }
            try
            {
                var list = new List<XRDisplaySubsystem>();
                SubsystemManager.GetSubsystems(list);
                foreach (var d in list)
                {
                    if (!d.running) continue;
                    sb.Append(" display=running");
                    if (d.TryGetDisplayRefreshRate(out float hz)) sb.Append(" refresh=").Append(hz.ToString("0")).Append("Hz");
                    sb.Append(" foveationFlags=").Append(d.foveatedRenderingFlags)
                      .Append(" foveationLevel=").Append(d.foveatedRenderingLevel.ToString("0.00"));
                    break;
                }
            }
            catch (Exception e) { sb.Append(" display=<").Append(e.GetType().Name).Append('>'); }
            sb.Append('\n');
            WriteLine(sb.ToString());
        }

        // ------------------------------------------------------------------ capture

        static readonly object repeatLock = new object();
        static string lastProblem;
        static double lastProblemTime;
        static int repeatCount;

        static void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            string level;
            bool problem;
            switch (type)
            {
                case LogType.Error: level = "ERROR"; problem = true; break;
                case LogType.Exception: level = "EXCEPTION"; problem = true; break;
                case LogType.Assert: level = "ASSERT"; problem = true; break;
                case LogType.Warning: level = "WARN"; problem = false; break;
                default: level = "LOG"; problem = false; break;
            }

            // the same error every frame would flood the log (4.7 MB seen): write it once, then a count
            if (problem)
            {
                lock (repeatLock)
                {
                    double now = DateTime.UtcNow.Subtract(DateTime.MinValue).TotalSeconds;
                    if (condition == lastProblem && now - lastProblemTime < 30.0)
                    {
                        repeatCount++;
                        if (repeatCount == 10 || repeatCount == 100 || repeatCount % 1000 == 0)
                            WriteLine(Stamp() + " " + level + " (" + repeatCount + "x wiederholt): " + condition);
                        return;
                    }
                    lastProblem = condition; lastProblemTime = now; repeatCount = 0;
                }
            }
            var sb = new StringBuilder();
            sb.Append(Stamp()).Append(' ').Append(level).Append(": ").Append(condition);
            if (problem && !string.IsNullOrEmpty(stackTrace)) sb.Append('\n').Append(stackTrace);
            WriteLine(sb.ToString());
        }

        static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
            => WriteLine(Stamp() + " FATAL: unbehandelte Exception: " + e.ExceptionObject);

        static void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
            => WriteLine(Stamp() + " TASK: unbeobachtete Exception: " + e.Exception);

        static void OnLowMemory() => WriteLine(Stamp() + " SYSTEM: low memory");

        static void OnFocusChanged(bool hasFocus)
        {
            WriteLine(Stamp() + " APP: focus=" + hasFocus);
            // focus loss = headset taken off / system menu / app about to be killed: save now
            if (!hasFocus) ExportToDownload(false);
        }

        static void OnQuitting()
        {
            WriteLine(Stamp() + " APP: quit");
            WriteLine(CleanEndMarker);
            Flush();
            ExportToDownload(true);
        }

        // ------------------------------------------------------------------ public API

        public static void Mark(string message) => WriteLine(Stamp() + " MARK: " + message);

        /// <summary>GPU frame time + compositor drops.</summary>
        static string GpuStats()
        {
            try
            {
                var list = new System.Collections.Generic.List<UnityEngine.XR.XRDisplaySubsystem>();
                SubsystemManager.GetSubsystems(list);
                foreach (var d in list)
                {
                    if (!d.running) continue;
                    string r = "";
                    // stat names differ per provider: try the usual ones, log whatever exists
                    foreach (var tag in new[] { "GPUAppLastFrameTime", "GPUCompositorLastFrameTime", "droppedFrameCount", "framePresentCount" })
                        if (UnityEngine.XR.Provider.XRStats.TryGetStat(d, tag, out float v)) r += " " + tag + "=" + v.ToString("0.###");
                    return r;
                }
            }
            catch { }
            return "";
        }

        /// <summary>A heartbeat line is due: only then build its text (no string garbage every frame).</summary>
        public static bool HeartbeatDue => Time.realtimeSinceStartup - lastBeat >= HeartbeatInterval;

        public static void Heartbeat(string state, bool force = false)
        {
            float now = Time.realtimeSinceStartup;

            // Buffered writes (no per-line sync flush -> no frame hitches), but the file is
            // pushed to disk at least every 2 s so a crash loses at most a couple of lines.
            if (now - lastFlush >= 2f) { lastFlush = now; Flush(); }
            if (now - lastExport >= ExportInterval) ExportToDownload(false);

            if (!force && now - lastBeat < HeartbeatInterval) return;

            float elapsed = now - lastBeat;
            int frames = Time.frameCount - lastBeatFrame;
            lastBeat = now;
            lastBeatFrame = Time.frameCount;

            float fps = elapsed > 0.001f
                ? frames / elapsed
                : (Time.unscaledDeltaTime > 0f ? 1f / Time.unscaledDeltaTime : 0f);

            int refresh = 0;
            try { refresh = Mathf.RoundToInt(QuestPerformance.LastRenderHz); } catch { }

            WriteLine(Stamp() + " HB: frame=" + Time.frameCount +
                      " t=" + now.ToString("0.0") + "s fps=" + fps.ToString("0") +
                      " target=" + Application.targetFrameRate + "Hz" +
                      " vSync=" + QualitySettings.vSyncCount +
                      " refresh=" + refresh + "Hz" +
                      " eyeScale=" + SafeEyeScale() +
                      GpuStats() +
                      " gc=" + (GC.GetTotalMemory(false) / (1024 * 1024)) + "MB " + state +
                      " | dl=" + ExportStatus);
        }

        static string SafeEyeScale()
        {
            try { return XRSettings.eyeTextureResolutionScale.ToString("0.00"); }
            catch { return "?"; }
        }

        // ------------------------------------------------------------------ Android bridge

#if UNITY_ANDROID && !UNITY_EDITOR
        static AndroidJavaObject Activity()
        {
            try
            {
                using (var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                {
                    var a = up.GetStatic<AndroidJavaObject>("currentActivity");
                    if (a != null) return a;
                }
            }
            catch { }
            // very early (SubsystemRegistration) the activity may not be published yet:
            // the Application context is enough for files and MediaStore
            try
            {
                using (var at = new AndroidJavaClass("android.app.ActivityThread"))
                    return at.CallStatic<AndroidJavaObject>("currentApplication");
            }
            catch { return null; }
        }
#endif

        static string AndroidMediaDir()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var act = Activity())
                {
                    if (act == null) return null;
                    using (var cls = new AndroidJavaClass("com.fpvsim.FpvLogExport"))
                        return cls.CallStatic<string>("ensureMediaDir", act);
                }
            }
            catch { return null; }
#else
            return null;
#endif
        }

        /// <summary>First copy right now + a Java thread that refreshes it every 3 s.</summary>
        static void StartJavaExport()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var act = Activity())
                {
                    if (act == null) { ExportStatus = "keine Activity beim Start"; return; }
                    using (var cls = new AndroidJavaClass("com.fpvsim.FpvLogExport"))
                    {
                        ExportStatus = cls.CallStatic<string>("exportNow", act, path, DownloadFolder, FileName);
                        cls.CallStatic<string>("startAutoExport", act, path, DownloadFolder, FileName, 3000L);
                    }
                }
            }
            catch (Exception e) { ExportStatus = "JNI " + e.GetType().Name; }
#endif
        }

        /// <summary>Startup milestone (written immediately, also visible if the app hangs later).</summary>
        public static void Step(string what) => WriteLine(Stamp() + " BOOT: " + what);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void BootBeforeScene() { Step("BeforeSceneLoad (XR-Loader startet jetzt)"); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void BootAfterScene()
        {
            Step("AfterSceneLoad, XR aktiv=" + SafeXrActive());
            var go = new GameObject("QuestLogFrameProbe");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<QuestLogFrameProbe>();
        }

        internal static string SafeXrActive()
        {
            try { return XRSettings.isDeviceActive + " device='" + XRSettings.loadedDeviceName + "'"; }
            catch { return "?"; }
        }

        /// <summary>MediaStore copy to Download/QuestFPV. Main thread only (JNI); sync only on quit.</summary>
        public static void ExportToDownload(bool sync)
        {
            lastExport = Time.realtimeSinceStartup;
#if UNITY_ANDROID && !UNITY_EDITOR
            string src;
            lock (Gate) { src = path; }
            if (string.IsNullOrEmpty(src)) return;
            Flush();
            try
            {
                using (var act = Activity())
                {
                    if (act == null) { ExportStatus = "keine Activity"; return; }
                    using (var cls = new AndroidJavaClass("com.fpvsim.FpvLogExport"))
                    {
                        string previous = cls.CallStatic<string>("lastStatus");
                        cls.CallStatic<string>(sync ? "exportNow" : "exportAsync", act, src, DownloadFolder, FileName);
                        ExportStatus = previous != null && previous.StartsWith("ok") ? "ok" : previous;
                    }
                }
            }
            catch (Exception e) { ExportStatus = "JNI " + e.GetType().Name; }
#else
            ExportStatus = "nur auf der Quest";
#endif
        }

        public static void Flush()
        {
            lock (Gate) { try { writer?.Flush(); } catch { } }
        }

        static string Stamp() => "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "]";

        static void WriteLine(string line)
        {
            lock (Gate)
            {
                if (writer == null) return;
                try { writer.WriteLine(line); } catch { }
            }
        }
    }

    /// <summary>Logs the first frames (proves that the main loop and rendering run).</summary>
    public class QuestLogFrameProbe : MonoBehaviour
    {
        int n;
        void Update()
        {
            n++;
            if (n == 1 || n == 10 || n == 100)
                QuestLog.Step("Frame " + n + " (t=" + Time.realtimeSinceStartup.ToString("0.0") + "s, XR aktiv=" + QuestLog.SafeXrActive() + ")");
            if (n > 100) enabled = false;
        }
    }
}

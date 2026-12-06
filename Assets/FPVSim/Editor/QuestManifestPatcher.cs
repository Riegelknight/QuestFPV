using System.IO;
using UnityEditor.Android;
using UnityEngine;

namespace FPVSim.EditorTools
{
    /// <summary>
    /// Adds Quest permissions/features to the generated Android manifest: scene (room scan),
    /// hand tracking and USB host (RC transmitter via OTG). Passthrough is added by the
    /// Meta Quest OpenXR camera feature itself. Idempotent.
    /// </summary>
    public class QuestManifestPatcher : IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => 100000;   // after Meta XR Core (99999), which rewrites the manifest

        static readonly string[] Lines =
        {
            "<uses-permission android:name=\"com.oculus.permission.USE_SCENE\" />",
            "<uses-feature android:name=\"android.hardware.usb.host\" android:required=\"false\" />",
            "<uses-permission android:name=\"com.oculus.permission.HAND_TRACKING\" />",
            "<uses-feature android:name=\"oculus.software.handtracking\" android:required=\"false\" />",
            // the system keyboard (player name in multiplayer): TouchScreenKeyboard opens Meta's overlay keyboard
            "<uses-feature android:name=\"oculus.software.overlay_keyboard\" android:required=\"false\" />",
            // multiplayer (only used once "Mehrspieler" is opened): UDP between the headsets, LAN discovery
            "<uses-permission android:name=\"android.permission.INTERNET\" />",
            "<uses-permission android:name=\"android.permission.ACCESS_NETWORK_STATE\" />",
            "<uses-permission android:name=\"android.permission.ACCESS_WIFI_STATE\" />",
            "<uses-permission android:name=\"android.permission.CHANGE_WIFI_MULTICAST_STATE\" />",
        };

        // Inside <application>. The black splash is what QuestSaber pins explicitly: Meta's
        // Project Validation likes to rewrite it to "passthrough-contextual", which shows the
        // room for a second before the app draws anything.
        static readonly string[] AppLines =
        {
            "<meta-data android:name=\"com.oculus.ossplash.background\" android:value=\"black\" />",
            // boot logger (Assets/Plugins/Android/FpvBootLog.java): starts with the process, before Unity
            "<provider android:name=\"com.fpvsim.FpvBootLog\" android:authorities=\"com.fpvsim.quest.bootlog\" android:exported=\"false\" />",
        };

        /// <summary>
        /// BOUNDARYLESS_APP switches the boundary off for the whole app (fly anywhere, also outdoors).
        /// Tested fpv42-45 without it: the room scan stays just as empty, so the boundary is not the cause.
        /// </summary>
        static readonly bool Boundaryless = true;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string manifest = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            if (!File.Exists(manifest)) { Debug.LogWarning("[FPV] Manifest nicht gefunden: " + manifest); return; }
            string xml = File.ReadAllText(manifest);
            if (!xml.Contains("xmlns:android")) return;
            int app = xml.IndexOf("<application", System.StringComparison.Ordinal);
            if (app < 0) return;
            var insert = new System.Text.StringBuilder();
            var lines = new System.Collections.Generic.List<string>(Lines);
            if (Boundaryless) lines.Add("<uses-feature android:name=\"com.oculus.feature.BOUNDARYLESS_APP\" android:required=\"true\" />");
            foreach (var l in lines)
            {
                // match on the android:name value to avoid duplicates
                int q1 = l.IndexOf('"'); int q2 = l.IndexOf('"', q1 + 1);
                string name = l.Substring(q1 + 1, q2 - q1 - 1);
                if (xml.Contains("\"" + name + "\"")) continue;
                insert.Append("  ").Append(l).Append('\n');
            }
            if (insert.Length > 0)
            {
                xml = xml.Insert(app, insert.ToString());
                Debug.Log("[FPV] Manifest ergänzt:\n" + insert);
            }

            // meta-data must sit inside <application>, i.e. after its opening tag.
            // (Re-locate the tag: the insert above shifted it.)
            app = xml.IndexOf("<application", System.StringComparison.Ordinal);
            int appTagEnd = app < 0 ? -1 : xml.IndexOf('>', app);
            if (appTagEnd > 0)
            {
                var appInsert = new System.Text.StringBuilder();
                foreach (var l in AppLines)
                {
                    int q1 = l.IndexOf('"'); int q2 = l.IndexOf('"', q1 + 1);
                    string name = l.Substring(q1 + 1, q2 - q1 - 1);
                    if (xml.Contains("\"" + name + "\"")) continue;
                    appInsert.Append("    ").Append(l).Append('\n');
                }
                if (appInsert.Length > 0)
                {
                    xml = xml.Insert(appTagEnd + 1, "\n" + appInsert);
                    Debug.Log("[FPV] Manifest (application) ergänzt:\n" + appInsert);
                }
            }

            // INTERNET stays (multiplayer between the headsets); telemetry and microphone still go
            File.WriteAllText(manifest, xml);
            StripInternetFromLauncher(path);
        }

        // No telemetry GUID, no microphone from Meta's voice libs. (INTERNET is kept since multiplayer: the app itself
        // only opens a network socket once "Mehrspieler" is used.)
        // Library manifests can't remove what other libraries add, so the markers go into the launcher.
        static void StripInternetFromLauncher(string libPath)
        {
            string launcher = Path.Combine(libPath, "..", "launcher", "src", "main", "AndroidManifest.xml");
            if (!File.Exists(launcher)) return;
            string xml = File.ReadAllText(launcher);
            if (xml.Contains("android.permission.RECORD_AUDIO")) return;
            int m = xml.IndexOf("<manifest", System.StringComparison.Ordinal);
            if (m < 0) return;
            if (!xml.Contains("xmlns:tools"))
                xml = xml.Insert(m + "<manifest".Length, " xmlns:tools=\"http://schemas.android.com/tools\"");
            int app = xml.IndexOf("<application", System.StringComparison.Ordinal);
            if (app < 0) return;
            int end = xml.IndexOf('>', app);
            const string guid = "<meta-data android:name=\"com.oculus.telemetry.project_guid\" tools:node=\"remove\" />";
            if (xml[end - 1] == '/')   // <application ... />  ->  <application ...>guid</application>
                xml = xml.Substring(0, end - 1).TrimEnd() + ">\n    " + guid + "\n  </application>" + xml.Substring(end + 1);
            else
                xml = xml.Insert(end + 1, "\n    " + guid);
            xml = xml.Insert(app,
                "<uses-permission android:name=\"android.permission.RECORD_AUDIO\" tools:node=\"remove\" />\n  ");
            File.WriteAllText(launcher, xml);
            Debug.Log("[FPV] Mikrofon und Telemetrie entfernt");
        }
    }
}

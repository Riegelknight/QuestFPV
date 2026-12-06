using FPVSim.Core;
using UnityEngine;
using TMPro;
using UnityEngine.UI;

namespace FPVSim
{
    /// <summary>Betaflight-style OSD drawn on a world canvas that is re-parented per view mode.</summary>
    public class Osd : MonoBehaviour
    {
        Canvas canvas;
        TMP_Text tl, tr, bl, br, center, bottom, top, warn, board;
        /// <summary>Multiplayer only: the times list at the left edge (null in single player).</summary>
        public static System.Func<string> Board;
        /// <summary>Combat: what to show while your quad is down (respawn countdown); null = the usual text.</summary>
        public static System.Func<string> Dead;
        public DroneController drone;
        public RaceManager race;
        public InputRouter input;
        float armedTime, accum;
        int lastMode = -1;
        RectTransform rt;
        const float W = 1600f, H = 900f;   // 16:9, elements sit right at the edges

        public static Osd Create(DroneController d, RaceManager r, InputRouter i)
        {
            var go = new GameObject("OSD");
            var o = go.AddComponent<Osd>();
            o.drone = d; o.race = r; o.input = i;
            o.Build();
            return o;
        }

        void Build()
        {
            canvas = UiFactory.CreateWorldCanvas("OSDCanvas", transform, new Vector2(W, H), 0.001f, Layers.World, true);
            canvas.sortingOrder = 50;
            rt = (RectTransform)canvas.transform;
            Color w = Color.white;
            int fs = 44;
            const float e = 14f;   // edge margin
            tl = UiFactory.Label(rt, "", fs, TextAnchor.UpperLeft, w, new Vector2(0, 1), new Vector2(0.3f, 1), new Vector2(e, -120), new Vector2(0, -e));
            tr = UiFactory.Label(rt, "", fs + 10, TextAnchor.UpperRight, w, new Vector2(0.7f, 1), new Vector2(1, 1), new Vector2(0, -120), new Vector2(-e, -e));
            top = UiFactory.Label(rt, "", fs - 4, TextAnchor.UpperCenter, new Color(1f, 0.85f, 0.3f), new Vector2(0.3f, 1), new Vector2(0.7f, 1), new Vector2(0, -120), new Vector2(0, -e));
            bl = UiFactory.Label(rt, "", fs, TextAnchor.LowerLeft, w, new Vector2(0, 0), new Vector2(0.3f, 0), new Vector2(e, e), new Vector2(0, 120));
            br = UiFactory.Label(rt, "", fs, TextAnchor.LowerRight, w, new Vector2(0.7f, 0), new Vector2(1, 0), new Vector2(0, e), new Vector2(-e, 120));
            bottom = UiFactory.Label(rt, "", fs - 6, TextAnchor.LowerCenter, w, new Vector2(0.3f, 0), new Vector2(0.7f, 0), new Vector2(0, e), new Vector2(0, 100));
            center = UiFactory.Label(rt, "", fs + 14, TextAnchor.MiddleCenter, new Color(1f, 0.3f, 0.2f), new Vector2(0.1f, 0.3f), new Vector2(0.9f, 0.7f), Vector2.zero, Vector2.zero);
            warn = UiFactory.Label(rt, "", fs, TextAnchor.MiddleCenter, new Color(1f, 0.85f, 0.2f), new Vector2(0.1f, 0.62f), new Vector2(0.9f, 0.8f), Vector2.zero, Vector2.zero);
            board = UiFactory.Label(rt, "", fs - 10, TextAnchor.UpperLeft, w, new Vector2(0, 0.35f), new Vector2(0.3f, 0.8f), new Vector2(e, 0), new Vector2(0, 0));
            BuildSticks();
            foreach (var t in new[] { tl, tr, bl, br, center, bottom, top, warn, board }) UiFactory.Outline(t);
        }

        /// <summary>Place the OSD in front of an anchor so that it spans roughly fovDeg horizontally.</summary>
        public void Attach(Transform anchor, float distance, float fovDeg, int layer)
        {
            transform.SetParent(anchor, false);
            transform.localPosition = new Vector3(0, 0, distance);
            transform.localRotation = Quaternion.identity;
            float width = 2f * distance * Mathf.Tan(fovDeg * 0.5f * Mathf.Deg2Rad);
            rt.localScale = Vector3.one * (width / W);
            Prims.SetLayerRecursive(gameObject, layer);
        }

        // ---- sight / screen view: info board anchored above the launch pad ----
        Canvas tagCanvas;
        Transform pad, padCollider;
        Renderer padPlate;
        Material padMat, padHot;
        bool padHighlight;

        /// <summary>The pad lights up while a hand can grab (or holds) it.</summary>
        /// <summary>A flat arrow (shaft + a proper pointed head) on the pad, 1 m pad units, pointing to +z.</summary>
        static Mesh ArrowMesh()
        {
            // outline, counter-clockwise seen from above: shaft from the back, head with a sharp tip
            var outline = new[]
            {
                new Vector2(-0.07f, -0.34f), new Vector2(0.07f, -0.34f), new Vector2(0.07f, 0.06f), new Vector2(0.2f, 0.06f),
                new Vector2(0f, 0.38f), new Vector2(-0.2f, 0.06f), new Vector2(-0.07f, 0.06f)
            };
            var verts = new Vector3[outline.Length];
            for (int i = 0; i < outline.Length; i++) verts[i] = new Vector3(outline[i].x, 0f, outline[i].y);
            // shaft (two triangles) + head (one triangle), wound so the top faces up
            var tris = new[] { 0, 2, 1, 0, 6, 2, 3, 5, 4 };
            var m = new Mesh { name = "PadArrow", vertices = verts, triangles = tris };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        public void SetPadHighlight(bool on)
        {
            if (padHighlight == on || padPlate == null) return;
            padHighlight = on;
            padPlate.sharedMaterial = on ? padHot : padMat;
        }
        TMP_Text tagText;
        bool tagMode, visible = true;

        void BuildTag()
        {
            var go = new GameObject("OSD Tag");
            tagCanvas = UiFactory.CreateWorldCanvas("TagCanvas", go.transform, new Vector2(700, 260), 0.001f, Layers.World, true);
            tagCanvas.sortingOrder = 55;
            tagText = UiFactory.Label(tagCanvas.transform, "", 46, TextAnchor.LowerCenter, Color.white,
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            UiFactory.Outline(tagText);
            go.SetActive(false);
            // launch pad: a small flat plate on the floor with an arrow where the quad faces
            // (built 1 m wide, scaled to the world: whoop in the room, 5" elsewhere)
            pad = new GameObject("Launch Pad").transform;
            // plain orange plate (yellow while it can be grabbed) with one white arrow pointing where the quad faces
            padMat = MaterialLib.LitColor(new Color(1f, 0.5f, 0.06f));
            padHot = MaterialLib.LitColor(new Color(1f, 0.9f, 0.15f));
            padPlate = Prims.Make(PrimitiveType.Cube, pad, new Vector3(0, 0.01f, 0), new Vector3(1f, 0.02f, 1f), padMat, false, "Plate").GetComponent<Renderer>();
            var arrow = new GameObject("Arrow");
            arrow.transform.SetParent(pad, false);
            arrow.transform.localPosition = new Vector3(0, 0.0205f, 0);
            arrow.AddComponent<MeshFilter>().sharedMesh = ArrowMesh();
            arrow.AddComponent<MeshRenderer>().sharedMaterial = MaterialLib.LitColor(new Color(0.97f, 0.97f, 0.97f));
            Prims.SetShadows(pad.gameObject, false, true);
            pad.gameObject.SetActive(false);
            // the pad floats in the air: the quad has to sit on something, also in FPV (pad hidden there)
            padCollider = new GameObject("Launch Pad Collider").transform;
            var box = padCollider.gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0, 0.01f, 0); box.size = new Vector3(1f, 0.02f, 1f);
        }

        public void SetTagMode(bool on)
        {
            tagMode = on;
            if (tagCanvas == null) BuildTag();
            Apply();
        }

        public void SetVisible(bool v) { if (visible == v) return; visible = v; Apply(); }

        bool padShown = true;
        /// <summary>Whether the launch pad is drawn in this view (set by the view: always outside FPV; in FPV only in your
        /// room, where it is the start like the gates). Independent of the OSD switch: the pad is part of the track, and
        /// its collider and grab zone are there either way - a hidden pad you can still grab must never happen.</summary>
        public void SetPadShown(bool on) { if (padShown == on) return; padShown = on; Apply(); }

        void Apply()
        {
            bool main = visible && !tagMode;
            if (canvas.enabled != main) canvas.enabled = main;
            if (tagCanvas != null)
            {
                bool t = visible && tagMode;
                var go = tagCanvas.transform.parent.gameObject;
                if (go.activeSelf != t) go.SetActive(t);
            }
            if (pad != null)
            {
                bool p = padShown;
                if (pad.gameObject.activeSelf != p) pad.gameObject.SetActive(p);
            }
        }

        Camera headCam;

        /// <summary>Set by the view: in your room the 5" pad is drone-sized, in the virtual worlds it is a big landing plate.</summary>
        public static bool InRoom;
        /// <summary>Width of the launch pad for this quad.</summary>
        public static float PadSize(QuadPreset p) => p.id == "whoop65" ? 0.12f : InRoom ? 0.36f : 1.2f;
        /// <summary>A hand at p can grab the pad: inside its footprint plus a margin (a little larger than what you see).</summary>
        public static bool InPadGrab(QuadPreset q, Vector3 spawn, Quaternion spawnRot, Vector3 p, float margin)
        {
            Vector3 l = Quaternion.Inverse(Quaternion.Euler(0f, spawnRot.eulerAngles.y, 0f)) * (p - spawn);
            float half = PadSize(q) * 0.5f * 1.1f + margin;
            return Mathf.Abs(l.x) < half && Mathf.Abs(l.z) < half && l.y > -0.06f - margin && l.y < 0.1f + margin;
        }

        /// <summary>How far the pad (its pivot) sits below the spawn point: its top surface meets the quad's underside.</summary>
        static float PadDrop(QuadPreset p) => -DroneController.BottomOf(p) + 0.02f * PadSize(p);

        void LateUpdate()
        {
            LateUpdateSticks();
            if (padCollider != null && drone != null)
            {
                Vector3 pp = drone.SpawnPosition - Vector3.up * PadDrop(drone.Preset);
                Quaternion pr = Quaternion.Euler(0f, drone.SpawnRotation.eulerAngles.y, 0f);
                Vector3 ps = Vector3.one * PadSize(drone.Preset);
                if (padCollider.position != pp || padCollider.rotation != pr) padCollider.SetPositionAndRotation(pp, pr);
                if (padCollider.localScale != ps) padCollider.localScale = ps;
            }
            // the visible pad sits exactly where its collider is, in every view (before, it only moved in the LOS view
            // and stayed behind in FPV / screen: a pad shown in one place and grabbed / landed on in another)
            if (pad != null && drone != null)
            {
                pad.SetPositionAndRotation(drone.SpawnPosition - Vector3.up * PadDrop(drone.Preset), Quaternion.Euler(0f, drone.SpawnRotation.eulerAngles.y, 0f));
                pad.localScale = Vector3.one * PadSize(drone.Preset);
            }
            if (!tagMode || tagCanvas == null || drone == null) return;
            if (headCam == null) headCam = Camera.main;   // cached: a scene lookup per frame is not free
            var cam = headCam;
            if (cam == null) return;
            var t = tagCanvas.transform.parent;
            Vector3 head = cam.transform.position;
            Vector3 sp = drone.SpawnPosition;
            float viewerScale = cam.transform.lossyScale.x;   // giant in the virtual worlds
            Vector3 p = sp + Vector3.up * 0.28f * Mathf.Max(viewerScale, 1f);   // stays at the start area while the quad flies around
            float dist = Mathf.Max(Vector3.Distance(head, p), 0.2f);
            t.position = p;
            t.rotation = Quaternion.LookRotation(p - head, Vector3.up);
            // constant angular size: about the size of a phone notification at any distance
            t.localScale = Vector3.one * dist * 0.5f;
        }

        void Update()
        {
            if (drone == null) return;
            if (drone.FC.Armed) armedTime += Time.deltaTime;
            accum += Time.deltaTime;
            if (accum < 1f / 15f) return; // 15 Hz text updates are plenty
            accum = 0f;

            var fc = drone.FC;
            int min = (int)(armedTime / 60f);
            tl.text = min.ToString("00") + ":" + (armedTime % 60f).ToString("00.0");
            tr.text = Mathf.RoundToInt(drone.SpeedKmh) + " km/h";
            bl.text = "ALT " + drone.Altitude.ToString("0.0") + " m";
            br.text = "THR " + Mathf.RoundToInt(fc.ThrottleOut * 100f) + "%";
            // flight mode: only for a moment when it changes (it is in the menu and on the switch the rest of the time)
            if (lastMode != (int)fc.Mode)
            {
                if (lastMode >= 0 && race != null) race.Flash(fc.Mode == FlightMode.Acro ? "ACRO" : "ANGLE", new Color(0.45f, 0.85f, 1f));
                lastMode = (int)fc.Mode;
            }
            string weapon = Arsenal.Hud;
            string life = "";
            if (drone.Health.hp < drone.Health.max && !drone.Destroyed)
            {
                float f = drone.Health.hp / drone.Health.max;
                int n = Mathf.Clamp(Mathf.CeilToInt(f * 10f), 0, 10);
                string col = f > 0.5f ? "#7CFF8A" : f > 0.25f ? "#FFC040" : "#FF5040";
                life = "<color=" + col + ">LEBEN " + new string('|', n) + "</color><color=#555555>" + new string('|', 10 - n) + "</color>";
            }
            // not armed yet: a calm yellow hint at the bottom, not a red alarm in the middle of the view
            string arm = !fc.Armed && !drone.Destroyed && fc.ArmBlockReason == "THROTTLE" ? "<color=#FFD940>Lower gas to arm</color>" : "";
            string gear = weapon + (weapon.Length > 0 && life.Length > 0 ? "   " : "") + life;
            bottom.text = arm + (arm.Length > 0 && gear.Length > 0 ? "\n" : "") + gear;

            string c = "";
            if (!fc.Armed) { if (drone.Destroyed) c = Dead?.Invoke() ?? "ZERSTÖRT"; }
            else if (drone.Crashed) c = "CRASH";
            center.text = c;

            string w = "";
            Color wc = new Color(1f, 0.85f, 0.2f);
            if (race != null && Time.time - race.MessageTime < 3f) { w = race.LastMessage; wc = race.MessageColor; }
            warn.text = w;
            warn.color = wc;

            top.text = race != null ? race.HudLine : "";
            string b = Board != null ? Board() : "";
            if (board.text != b) board.text = b;

            if (tagMode && tagText != null)
            {
                // the board at the pad (line of sight): what matters now first, then the race, then a short flight line
                var sb = new System.Text.StringBuilder();
                if (c.Length > 0) sb.Append("<color=#FF5A4A>").Append(c.Replace("\n", "  ")).Append("</color>\n");
                if (arm.Length > 0) sb.Append(arm).Append('\n');
                if (!string.IsNullOrEmpty(w)) sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(wc)).Append('>').Append(w).Append("</color>\n");
                if (race != null && race.gates.Count > 0 && !string.IsNullOrEmpty(race.HudLine)) sb.Append("<b>").Append(race.HudLine).Append("</b>\n");
                if (fc.Armed) sb.Append("<size=80%>").Append(Mathf.RoundToInt(drone.SpeedKmh)).Append(" km/h   ").Append(drone.Altitude.ToString("0.0")).Append(" m</size>");
                if (weapon.Length > 0) sb.Append('\n').Append(weapon);
                if (life.Length > 0) sb.Append('\n').Append(life);
                if (b.Length > 0) sb.Append("\n\n<size=75%>").Append(b).Append("</size>");
                tagText.text = sb.ToString().TrimEnd('\n');
            }
        }

        public void ResetTimer() { armedTime = 0f; }

        // ---- live stick overlay (like Velocidrone's stick display): two small gimbals bottom centre ----
        public bool showSticks;
        RectTransform stickRoot, dotL, dotR;

        void BuildSticks()
        {
            stickRoot = UiFactory.Rect("Sticks", rt, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), Vector2.zero, Vector2.zero);
            stickRoot.sizeDelta = new Vector2(260, 120);
            stickRoot.anchoredPosition = new Vector2(0, 150);
            RectTransform Box(float x)
            {
                var b = UiFactory.Rect("Gimbal", stickRoot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                b.sizeDelta = new Vector2(110, 110);
                b.anchoredPosition = new Vector2(x, 0);
                var im = b.gameObject.AddComponent<Image>(); im.color = new Color(1f, 1f, 1f, 0.18f); im.material = MaterialLib.UIOverlay;
                var d = UiFactory.Rect("Dot", b, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                d.sizeDelta = new Vector2(20, 20);
                var di = d.gameObject.AddComponent<Image>(); di.color = new Color(0.3f, 1f, 0.45f, 0.95f); di.material = MaterialLib.UIOverlay;
                return d;
            }
            dotL = Box(-65f);
            dotR = Box(65f);
            stickRoot.gameObject.SetActive(false);
        }

        void LateUpdateSticks()
        {
            if (stickRoot == null) return;
            bool on = showSticks && !tagMode && input != null;
            if (stickRoot.gameObject.activeSelf != on) stickRoot.gameObject.SetActive(on);
            if (!on) return;
            var c = input.Current;
            Vector2 l = new Vector2(c.yaw, c.throttle * 2f - 1f) * 45f, r = new Vector2(c.roll, c.pitch) * 45f;
            if ((dotL.anchoredPosition - l).sqrMagnitude > 1f) dotL.anchoredPosition = l;
            if ((dotR.anchoredPosition - r).sqrMagnitude > 1f) dotR.anchoredPosition = r;
        }
    }
}

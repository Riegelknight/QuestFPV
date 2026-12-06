using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace FPVSim
{
    /// <summary>
    /// Touch Plus controller models (QuestSaber prefabs + headset-verified alignment) or Meta's skinned
    /// hand mesh on the tracked joints (capsule ghost hand as fallback). Under the Camera Offset, layer UI.
    /// With the menu open every controller button gets a callout label with its function.
    /// </summary>
    public class HandsAndControllers : MonoBehaviour
    {
        XRRig rig;
        InputRouter input;
        public static bool LabelsVisible;
        /// <summary>Callout labels at the controller buttons: only on the menu's Steuerung page.</summary>
        public static bool ButtonLabels;
        /// <summary>First start: the controller models stay visible until the first reset or the first menu close.</summary>
        public static bool ShowIntro = true;
        /// <summary>FPV: the models would float in front of the drone camera (shown with the menu only).</summary>
        public static bool HideControllers;
        /// <summary>Set by the view: you are in your real room (mixed reality). Only there do your hands also exist at
        /// your real place for the drone camera; in a virtual world you are not standing anywhere in it.</summary>
        public static bool InRoom = true;
        /// <summary>The system keyboard is up: it owns the hands and the pointing - ours step aside completely.</summary>
        public static bool SystemOverlay;

        /// <summary>One label per button (two functions: two lines, one above the other) with its line to the button.</summary>
        class Callout { public string key; public Transform node, canvas; public TMP_Text text; public LineRenderer line; }
        /// <summary>Middle of each controller model (label root space): label lines first go out from it, away from the body.</summary>
        readonly Vector3[] ctrlCentre = new Vector3[2];
        readonly List<Callout>[] callouts = { new List<Callout>(), new List<Callout>() };
        readonly Transform[] labelRoot = new Transform[2];
        readonly TMP_Text[] fingerLabel = new TMP_Text[6];   // per hand: index, middle, palm
        readonly Transform[] ctrl = new Transform[2];
        readonly HandView[] hands = new HandView[2];
        /// <summary>Same hands and controller models, drawn only in the drone camera / FPV (FpvOnly layer).</summary>
        readonly HandView[] fpvHands = new HandView[2];
        readonly Transform[] fpvCtrl = new Transform[2];

        // QuestSaber GameConfig (headset-verified 2026-10-18): the model origin IS the aim point.
        static readonly Vector3 ModelOffset = new Vector3(-0.008f, 0.000f, 0.001f);   // X mirrored per side
        static readonly Vector3 ModelEuler = new Vector3(0f, -2.5f, 0f);
        const float ModelScale = 0.99f;

        public static HandsAndControllers Create(XRRig r, InputRouter input)
        {
            var go = new GameObject("Hands & Controllers");
            var v = go.AddComponent<HandsAndControllers>();
            v.rig = r;
            v.input = input;
            go.transform.SetParent(r.CameraOffset, false);
            v.Build();
            return v;
        }

        void Build()
        {
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                var root = new GameObject(left ? "Controller L" : "Controller R").transform;
                root.SetParent(transform, false);
                var model = new GameObject("Model").transform;
                model.SetParent(root, false);
                model.localPosition = new Vector3(ModelOffset.x * (left ? 1f : -1f), ModelOffset.y, ModelOffset.z);
                model.localRotation = Quaternion.Euler(ModelEuler);
                model.localScale = Vector3.one * ModelScale;
                var prefab = Resources.Load<GameObject>(left ? "QuestControllers/LeftControllerModel" : "QuestControllers/RightControllerModel");
                if (prefab != null)
                {
                    var inst = Instantiate(prefab, model, false);
                    foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Destroy(c);
                    foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                    {
                        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        DrawAboveMenu(r);
                    }
                    BuildCallouts(i, root, inst.transform, left);
                }
                else
                {
                    QuestLog.Mark("Controller-Modell fehlt - Ersatzform");
                    var m = MaterialLib.UnlitColor(new Color(0.15f, 0.15f, 0.17f));
                    Prims.Make(PrimitiveType.Cube, model, new Vector3(0f, -0.03f, -0.04f), new Vector3(0.035f, 0.08f, 0.04f), m);
                    Prims.Make(PrimitiveType.Cylinder, model, Vector3.zero, new Vector3(0.07f, 0.004f, 0.07f), m);
                }
                SetLayer(root.gameObject, Layers.UI);
                root.gameObject.SetActive(false);
                ctrl[i] = root;
                hands[i] = NewHand(left, Layers.UI);
                fpvHands[i] = NewHand(left, Layers.FpvOnly, rig.RoomSpace);   // seen from the drone: in the room
                fpvCtrl[i] = new GameObject("FPV " + (left ? "L" : "R")).transform;
                fpvCtrl[i].SetParent(rig.RoomSpace, false);
                var mirror = Instantiate(model.gameObject, fpvCtrl[i], false);
                SetLayer(mirror, Layers.FpvOnly);
                fpvCtrl[i].gameObject.SetActive(false);
            }
        }

        static HandView Ghost(bool left, int layer, Transform parent)
        {
            var g = new GhostHand(parent, left);
            g.SetDrawLayer(layer);
            return g;
        }

        HandView NewHand(bool left, int layer, Transform parent = null)
        {
            var p = parent != null ? parent : transform;
            var h = MeshHand.TryCreate(p, left) ?? (HandView)new GhostHand(p, left);
            h.SetDrawLayer(layer);
            return h;
        }

        /// <summary>The menu is drawn on top of everything (overlay, no depth test). What you hold in
        /// your hands is nearer, so it is drawn after the menu (still depth tested against the world).</summary>
        const int AboveMenuQueue = 4050;
        static void DrawAboveMenu(Renderer r)
        {
            var mats = r.materials;   // instances
            foreach (var m in mats) if (m != null) m.renderQueue = AboveMenuQueue;
            r.materials = mats;
        }

        static void SetLayer(GameObject g, int layer)
        {
            g.layer = layer;
            foreach (Transform t in g.transform) SetLayer(t.gameObject, layer);
        }

        int sortCheck;
        readonly System.Collections.Generic.List<Renderer> rendTmp = new System.Collections.Generic.List<Renderer>();

        void LateUpdate()
        {
            // the menu canvas has sorting order 100: everything of the hands must sort after it, also
            // models that load later. Cheap enough once a second.
            if (--sortCheck <= 0)
            {
                sortCheck = 60;
                GetComponentsInChildren(true, rendTmp);   // into a reused list: no new array every second
                foreach (var r in rendTmp)
                    if (r.sortingOrder != VRMenu.AboveMenu) r.sortingOrder = VRMenu.AboveMenu;
            }
            if (rig == null || !rig.XrActive)
            {
                for (int i = 0; i < 2; i++) { ctrl[i].gameObject.SetActive(false); hands[i].Hide(); fpvCtrl[i].gameObject.SetActive(false); fpvHands[i].Hide(); }
                return;
            }
            var sub = HandStickInput.Sub;
            bool ours = Application.isFocused && !SystemOverlay;
            // in front of you: always, except flying FPV in your room (there you see the room, not your hands) - unless
            // the menu is open (you point with them). At your real place in the room (seen by the drone camera): only in
            // mixed reality - in a virtual world you are not standing anywhere in it.
            bool front = !(HideControllers && InRoom) || LabelsVisible;
            bool inRoom = InRoom;
            for (int i = 0; i < 2; i++)
            {
                var h = i == 0 ? rig.Left : rig.Right;
                bool on = h.Tracked && ours && (!HideControllers || LabelsVisible || ShowIntro);
                bool onFront = on && front, onRoom = on && inRoom;
                if (ctrl[i].gameObject.activeSelf != onFront) ctrl[i].gameObject.SetActive(onFront);
                if (onFront) ctrl[i].SetLocalPositionAndRotation(h.AimLocalPos, h.AimLocalRot);
                if (fpvCtrl[i].gameObject.activeSelf != onRoom) fpvCtrl[i].gameObject.SetActive(onRoom);
                if (onRoom) fpvCtrl[i].SetLocalPositionAndRotation(h.AimLocalPos, h.AimLocalRot);
                UpdateCallouts(i, onFront && ButtonLabels, i == 0);

                XRHand hand = default;
                bool handOn = !h.Tracked && sub != null && ours;
                if (handOn) { hand = i == 0 ? sub.leftHand : sub.rightHand; handOn = hand.isTracked; }
                // a mesh hand that lost its skinning falls back to the ghost hand (on the same layer and parent)
                if (handOn && hands[i] is MeshHand mh && mh.Broken) { mh.Hide(); hands[i] = Ghost(i == 0, Layers.UI, transform); }
                if (handOn && fpvHands[i] is MeshHand fm && fm.Broken) { fm.Hide(); fpvHands[i] = Ghost(i == 0, Layers.FpvOnly, rig.RoomSpace); }
                if (handOn && front) hands[i].Update(hand); else hands[i].Hide();
                if (handOn && inRoom) fpvHands[i].Update(hand); else fpvHands[i].Hide();
            }
            UpdateFingerLabels();
        }

        /// <summary>
        /// Hand tracking: a tiny label floats at every finger tip that does something right now
        /// (index / middle, both hands; text from HandGestures, so it follows the game state).
        /// Nothing shown = that pinch is free.
        /// </summary>
        void UpdateFingerLabels()
        {
            Vector3 head = rig.Cam.transform.position;
            for (int hi = 0; hi < 2; hi++)
            {
                bool left = hi == 0;
                var h = left ? rig.Left : rig.Right;
                Vector3 idx = default, mid = default, palm = default;
                bool tracked = !h.Tracked && Application.isFocused && !SystemOverlay && (!(HideControllers && InRoom) || LabelsVisible)
                               && HandStickInput.TryFingertips(left, out idx, out mid);   // only where the hands in front are shown
                if (tracked) tracked = HandStickInput.TryJoint(left, XRHandJointID.Palm, out palm);
                for (int fi = 0; fi < 3; fi++)
                {
                    int k = hi * 3 + fi;
                    string text = !tracked ? "" : fi == 2 ? HandGestures.PalmLabel(left) : HandGestures.Label(left, fi == 1);
                    bool show = text.Length > 0;
                    if (fingerLabel[k] == null) { if (!show) continue; fingerLabel[k] = MakeFingerLabel(text); }
                    var t = fingerLabel[k];
                    var cv = t.transform.parent.gameObject;
                    if (cv.activeSelf != show) cv.SetActive(show);
                    if (!show) continue;
                    if (t.text != text) t.text = text;
                    // the two tips are 2 cm apart: index label higher, middle label lower, no overlap
                    Vector3 tip = fi == 0 ? idx : fi == 1 ? mid : palm;
                    Place(t, rig.CameraOffset.TransformPoint(tip), head, fi == 0 ? 0.055f : fi == 1 ? 0.025f : 0.07f);
                }
            }
        }

        void Place(TMP_Text t, Vector3 tip, Vector3 head, float lift)
        {
            var c = t.transform.parent;
            c.position = tip + rig.CameraOffset.up * lift * rig.Origin.lossyScale.x;
            Vector3 d = c.position - head;
            if (d.sqrMagnitude > 1e-8f) c.rotation = Quaternion.LookRotation(d, rig.CameraOffset.up);
        }

        TMP_Text MakeFingerLabel(string text)
        {
            var cv = UiFactory.CreateWorldCanvas("Finger " + text, transform, new Vector2(300, 60), 0.0004f, Layers.UI, true);
            var t = UiFactory.Label(cv.transform, text, 34, TextAnchor.MiddleCenter, Color.white,
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var om = UiFactory.TextMaterial(true, true);
            if (om != null) t.fontSharedMaterial = om;
            return t;
        }

        // ------------------------------------------------------------------ button labels
        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { var r = FindDeep(c, name); if (r != null) return r; }
            return null;
        }

        void BuildCallouts(int i, Transform root, Transform model, bool left)
        {
            string p = left ? "left_" : "right_";
            var nodes = left
                ? new[] { ("b_button_y", "Y"), ("b_button_x", "X"), (p + "b_button_oculus", "MENU"), (p + "b_thumbstick", "STICK"), (p + "b_trigger_front", "TRIGGER"), (p + "b_trigger_grip", "GRIP") }
                : new[] { ("b_button_b", "B"), ("b_button_a", "A"), (p + "b_thumbstick", "STICK"), (p + "b_trigger_front", "TRIGGER"), (p + "b_trigger_grip", "GRIP") };
            var lr = new GameObject("Labels").transform;
            lr.SetParent(root, false);
            labelRoot[i] = lr;
            var found = new List<(Transform node, string key)>();
            var smr = model.GetComponentInChildren<SkinnedMeshRenderer>(true);
            foreach (var (n, k) in nodes)
            {
                var t = FindDeep(model, n);
                if (t != null) found.Add((SurfaceAnchor(smr, t), k));
            }
            // top to bottom on the controller -> top to bottom in the label column (no crossing lines)
            found.Sort((x, y) => root.InverseTransformPoint(y.node.position).y.CompareTo(root.InverseTransformPoint(x.node.position).y));
            var lineMat = MaterialLib.OnTop(new Material(MaterialLib.AdditiveColor(new Color(1f, 0.55f, 0.1f, 0.9f))) { renderQueue = AboveMenuQueue + 10 });
            // the middle of the controller: a line leaves its button away from it, so it never runs through the body
            var rends = model.GetComponentsInChildren<Renderer>(true);
            if (rends.Length > 0)
            {
                var b = rends[0].bounds;
                foreach (var r in rends) b.Encapsulate(r.bounds);
                ctrlCentre[i] = lr.InverseTransformPoint(b.center);
            }
            // one label per button: two functions on it stand directly one above the other
            for (int k = 0; k < found.Count; k++)
            {
                var c = new Callout { key = found[k].key, node = found[k].node };
                var cv = UiFactory.CreateWorldCanvas("Label " + c.key, lr, new Vector2(520, 120), 0.00036f, Layers.UI, true);
                var rt = (RectTransform)cv.transform;
                rt.pivot = new Vector2(left ? 1f : 0f, 0.5f);

                c.canvas = rt;
                c.text = UiFactory.Label(rt, "", 30, left ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft, Color.white,
                    Vector2.zero, Vector2.one, new Vector2(8, 0), new Vector2(-8, 0));
                var om = UiFactory.TextMaterial(true, true);
                if (om != null) c.text.fontSharedMaterial = om;
                c.line = new GameObject("Line").AddComponent<LineRenderer>();
                c.line.transform.SetParent(lr, false);
                c.line.gameObject.layer = Layers.UI;
                c.line.positionCount = 3;
                c.line.useWorldSpace = true;
                c.line.sharedMaterial = lineMat;
                c.line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                callouts[i].Add(c);
            }
            lr.gameObject.SetActive(false);
        }

        /// <summary>
        /// A child of the button bone at the middle of the vertices that bone moves: the bone itself
        /// is the hinge (for trigger and grip it sits deep inside the controller), the vertices are
        /// the visible button.
        /// </summary>
        static Transform SurfaceAnchor(SkinnedMeshRenderer smr, Transform bone)
        {
            var a = new GameObject("Anchor").transform;
            a.SetParent(bone, false);
            try
            {
                if (smr == null || smr.sharedMesh == null || !smr.sharedMesh.isReadable) return a;
                var bones = smr.bones;
                int bi = System.Array.IndexOf(bones, bone);
                if (bi < 0) return a;
                var mesh = smr.sharedMesh;
                var w = mesh.boneWeights;
                var v = mesh.vertices;
                var bind = mesh.bindposes;
                Vector3 sum = Vector3.zero; int cnt = 0;
                for (int i = 0; i < w.Length && i < v.Length; i++)
                    if (w[i].boneIndex0 == bi && w[i].weight0 > 0.5f) { sum += v[i]; cnt++; }
                if (cnt > 0) a.localPosition = bind[bi].MultiplyPoint3x4(sum / cnt);
            }
            catch (System.Exception e) { QuestLog.Mark("Controller-Beschriftung: " + e.Message); }
            return a;
        }

        /// <summary>What a button does, one function per line (null = nothing).</summary>
        string LabelText(string key, bool left)
        {
            bool tilt = input != null && input.Active == input.Sticks && input.settings.questTilt;
            if (left)
                switch (key)
                {
                    case "Y": return "Kamera hoch";
                    case "X": return "Kamera runter";
                    case "MENU": return "Menü\n2 s halten: Beenden";
                    case "STICK": return tilt ? "Drücken: Neigung nullen" : "Gas / Yaw";
                    case "TRIGGER":
                        if (NetworkManager.HostRespawns) return "Wand (halten)";   // combat: nobody builds, the left trigger is the wall
                        if (NetworkManager.LocksBuilding) return null;            // a race: no building
                        return "Tor setzen / löschen\nIm Flug: Tor spawnen / löschen";
                    case "GRIP": return "Greifen (gerade)";
                }
            else
                switch (key)
                {
                    case "A": return "Neustart";
                    case "B": return "Ansicht";
                    case "STICK": return tilt ? "Drücken: Ansicht zentrieren" : "Pitch / Roll\nDrücken: Ansicht zentrieren";
                    case "TRIGGER": return "Schuss\nhalten: Rakete";
                    case "GRIP": return "Greifen (frei)";
                }
            return null;
        }

        void UpdateCallouts(int i, bool show, bool left)
        {
            var lr = labelRoot[i];
            if (lr == null) return;
            if (lr.gameObject.activeSelf != show) lr.gameObject.SetActive(show);
            if (!show) return;
            Vector3 head = rig.Cam.transform.position;
            float scale = transform.lossyScale.x;
            float side = left ? -1f : 1f;
            float top = 0.03f;
            foreach (var c in callouts[i])
            {
                string t = LabelText(c.key, left);
                bool on = !string.IsNullOrEmpty(t);
                if (c.canvas.gameObject.activeSelf != on) { c.canvas.gameObject.SetActive(on); c.line.gameObject.SetActive(on); }
                if (!on) continue;
                // packed column, top to bottom; a two-line label takes two rows
                int lines = 1;
                foreach (char ch in t) if (ch == '\n') lines++;
                float h = 0.0105f * lines + 0.006f;
                c.canvas.localPosition = new Vector3(side * 0.07f, top - h * 0.5f, -0.03f);
                top -= h;
                if (c.text.text != t) c.text.text = t;
                Vector3 d = c.canvas.position - head;
                if (d.sqrMagnitude > 1e-8f) c.canvas.rotation = Quaternion.LookRotation(d, rig.CameraOffset.up);
                c.line.widthMultiplier = 0.0012f * scale;
                // from the button straight out of the controller (away from its middle), then to the label: the line
                // starts visibly at the button - for the trigger under the front and the grip at the side too
                Vector3 nl = lr.InverseTransformPoint(c.node.position);
                Vector3 outDir = nl - ctrlCentre[i];
                outDir = outDir.sqrMagnitude > 1e-8f ? outDir.normalized : Vector3.right * side;
                c.line.SetPosition(0, c.node.position);
                c.line.SetPosition(1, lr.TransformPoint(nl + outDir * 0.025f));
                c.line.SetPosition(2, c.canvas.position);
            }
        }

        /// <summary>What both hand models share: one root, shown / hidden, drawn on a layer.</summary>
        abstract class HandView
        {
            protected Transform root;
            protected bool visible = true;
            /// <summary>The layer it is drawn on. Your own hands in front of you (UI layer) are never hidden by the map
            /// (hands below the map, head above it: you still see them pointing); the room copy is depth tested.</summary>
            public void SetDrawLayer(int layer)
            {
                HandsAndControllers.SetLayer(root.gameObject, layer);
                float zt = layer == Layers.UI ? (float)UnityEngine.Rendering.CompareFunction.Always : (float)UnityEngine.Rendering.CompareFunction.LessEqual;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    if (r.sharedMaterial != null && r.sharedMaterial.HasProperty("_ZTest")) r.sharedMaterial.SetFloat("_ZTest", zt);
            }
            public void Hide() { if (!visible) return; visible = false; root.gameObject.SetActive(false); }
            protected void Show() { if (!visible) { visible = true; root.gameObject.SetActive(true); } }
            public abstract void Update(XRHand hand);
        }

        /// <summary>
        /// Meta's hand mesh (the shape the Quest system shows), skinned to the live joints: every
        /// bone is called XRHand_&lt;joint id&gt;, so each joint pose goes straight onto its bone.
        /// </summary>
        class MeshHand : HandView
        {
            readonly Transform parent;
            readonly Transform[] bones = new Transform[XRHandJointID.EndMarker.ToIndex()];

            public static MeshHand TryCreate(Transform parent, bool left)
            {
                var prefab = Resources.Load<GameObject>(left ? "QuestHands/LeftHand" : "QuestHands/RightHand");
                if (prefab == null) { QuestLog.Mark("Hand-Modell fehlt - Geisterhand"); return null; }
                var h = new MeshHand(parent, prefab, left);
                int n = 0;
                foreach (var b in h.bones) if (b != null) n++;
                if (n < 20) { QuestLog.Mark("Hand-Modell: nur " + n + " Knochen - Geisterhand"); Object.Destroy(h.root.gameObject); return null; }
                return h;
            }

            MeshHand(Transform parent, GameObject prefab, bool left)
            {
                this.parent = parent;
                root = Object.Instantiate(prefab, parent, false).transform;
                root.name = left ? "Hand L" : "Hand R";
                var mat = new Material(MaterialLib.TransparentColor(new Color(0.86f, 0.88f, 0.92f, 0.28f))) { renderQueue = AboveMenuQueue };
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    r.sharedMaterial = mat;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    if (r is SkinnedMeshRenderer sk) sk.updateWhenOffscreen = true;
                }
                SetLayer(root.gameObject, Layers.UI);
                for (int i = 0; i < bones.Length; i++)
                    bones[i] = FindDeep(root, "XRHand_" + XRHandJointIDUtility.FromIndex(i));
                // the FBX is in centimetres without unit conversion (~100x too big): fitted against the real
                // hand. Measured along the middle-finger bone chain, which does not change when the hand bends.
                bindLen = 0f;
                for (int k = 0; k + 1 < SizeChain.Length; k++)
                {
                    var a = bones[SizeChain[k].ToIndex()]; var b = bones[SizeChain[k + 1].ToIndex()];
                    if (a == null || b == null) { bindLen = 0f; break; }
                    bindLen += parent.InverseTransformVector(b.position - a.position).magnitude;
                }
                baseScale = root.localScale;
                // every bone straight under the root: placing one never drags another along
                foreach (var b in bones) if (b != null && b != root) b.SetParent(root, true);
                Hide();
            }

            static readonly XRHandJointID[] SizeChain =
            {
                XRHandJointID.Wrist, XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal,
                XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip
            };
            float bindLen, fit;
            int fitFrames;
            Vector3 baseScale;
            bool scaled;
            public bool Broken { get; private set; }

            // averaged over the first second: the first tracked frames often carry a default-sized hand
            void FitScale(XRHand hand)
            {
                if (bindLen < 1e-5f) { Broken = true; QuestLog.Mark("Hand-Modell ohne Knochenkette - Geisterhand"); return; }
                float real = 0f;
                for (int k = 0; k + 1 < SizeChain.Length; k++)
                {
                    if (!hand.GetJoint(SizeChain[k]).TryGetPose(out var a) || !hand.GetJoint(SizeChain[k + 1]).TryGetPose(out var b)) return;
                    real += (b.position - a.position).magnitude;
                }
                float k2 = real / bindLen;
                if (k2 < 1e-4f || k2 > 100f) return;
                fitFrames++;
                fit = fitFrames == 1 ? k2 : Mathf.Lerp(fit, k2, 1f / Mathf.Min(fitFrames, 30));
                root.localScale = baseScale * fit;
                scaled = true;
                if (fitFrames == 90)
                    QuestLog.Mark("Hand-Modell: Massstab x" + fit.ToString("0.0000") + " (Modell " + bindLen.ToString("0.000") + ", Hand " + real.ToString("0.000") + " m)");
            }

            public override void Update(XRHand hand)
            {
                if (fitFrames < 90) FitScale(hand);
                if (Broken || !scaled) { Hide(); return; }
                Show();
                for (int i = 0; i < bones.Length; i++)
                {
                    var b = bones[i];
                    if (b == null) continue;
                    if (!hand.GetJoint(XRHandJointIDUtility.FromIndex(i)).TryGetPose(out var p)) continue;
                    b.SetPositionAndRotation(parent.TransformPoint(p.position), parent.rotation * p.rotation);
                }
            }
        }

        /// <summary>Bone chains of one hand (wrist to tip per finger): used by the ghost hand and the body colliders.</summary>
        public static readonly XRHandJointID[][] HandChains =
        {
            new[] { XRHandJointID.Wrist, XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip },
            new[] { XRHandJointID.IndexMetacarpal, XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip },
            new[] { XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip },
            new[] { XRHandJointID.RingMetacarpal, XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip },
            new[] { XRHandJointID.LittleMetacarpal, XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip },
        };

        /// <summary>Fallback hand: capsules for the bones, a flat ellipsoid for the palm.</summary>
        class GhostHand : HandView
        {
            readonly List<(XRHandJointID a, XRHandJointID b, Transform t)> bones = new List<(XRHandJointID, XRHandJointID, Transform)>();
            readonly Transform palm;

            public GhostHand(Transform parent, bool left)
            {
                root = new GameObject(left ? "Ghost Hand L" : "Ghost Hand R").transform;
                root.SetParent(parent, false);
                var mat = new Material(MaterialLib.AdditiveColor(new Color(0.35f, 0.7f, 1f, 0.45f))) { renderQueue = AboveMenuQueue };
                foreach (var chain in HandChains)
                    for (int k = 0; k + 1 < chain.Length; k++)
                    {
                        var t = Prims.Make(PrimitiveType.Capsule, root, Vector3.zero, Vector3.one * 0.01f, mat, false, "Bone").transform;
                        bones.Add((chain[k], chain[k + 1], t));
                    }
                palm = Prims.Make(PrimitiveType.Sphere, root, Vector3.zero, Vector3.one * 0.01f, mat, false, "Palm").transform;
                SetLayer(root.gameObject, Layers.UI);
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
                Hide();
            }

            public override void Update(XRHand hand)
            {
                Show();
                foreach (var (a, b, t) in bones)
                {
                    var ja = hand.GetJoint(a); var jb = hand.GetJoint(b);
                    if (!ja.TryGetPose(out var pa) || !jb.TryGetPose(out var pb)) { t.gameObject.SetActive(false); continue; }
                    Vector3 d = pb.position - pa.position;
                    float len = d.magnitude;
                    if (len < 1e-4f) { t.gameObject.SetActive(false); continue; }
                    if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                    float r = ja.TryGetRadius(out var ra) ? ra : 0.008f;
                    r = Mathf.Clamp(r * 0.85f, 0.004f, 0.012f);
                    // capsule primitive: height 2, radius 0.5, along Y
                    t.SetLocalPositionAndRotation((pa.position + pb.position) * 0.5f, Quaternion.FromToRotation(Vector3.up, d / len));
                    t.localScale = new Vector3(r * 2f, (len + r * 2f) * 0.5f, r * 2f);
                }
                if (hand.GetJoint(XRHandJointID.Palm).TryGetPose(out var pp))
                {
                    palm.gameObject.SetActive(true);
                    palm.SetLocalPositionAndRotation(pp.position, pp.rotation);
                    palm.localScale = new Vector3(0.07f, 0.022f, 0.08f);
                }
                else palm.gameObject.SetActive(false);
            }
        }
    }
}

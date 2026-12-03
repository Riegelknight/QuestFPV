using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Shows the two hand-tracking stick pads (flat frames, low in front of the body) and their
    /// balls (the hands themselves are drawn by HandsAndControllers). Lives in tracking space (child of the Camera Offset), so it stays
    /// with the pilot in every view mode. Look down to check the input; it is out of the way while
    /// looking forward. Layer UI: only the headset camera sees it, never the drone camera.
    /// </summary>
    public class HandPadVisual : MonoBehaviour
    {
        InputRouter input;
        XRRig rig;
        Transform[] pad = new Transform[2], ball = new Transform[2], cross = new Transform[4];
        Material padMat, padMoveMat, ballMat, ballHeldMat;
        Renderer[] padR = new Renderer[2], ballR = new Renderer[2];

        public static HandPadVisual Create(InputRouter r, XRRig rig)
        {
            var go = new GameObject("Hand Pads");
            go.transform.SetParent(rig.CameraOffset, false);
            var v = go.AddComponent<HandPadVisual>();
            v.input = r; v.rig = rig;
            v.Build();
            return v;
        }

        void Build()
        {
            padMat = MaterialLib.AdditiveColor(new Color(0.15f, 0.5f, 0.9f, 1f));
            padMoveMat = MaterialLib.AdditiveColor(new Color(1f, 0.8f, 0.1f, 1f));
            ballMat = MaterialLib.UnlitColor(new Color(1f, 0.55f, 0.1f));
            ballHeldMat = MaterialLib.UnlitColor(new Color(0.2f, 1f, 0.4f));
            for (int i = 0; i < 2; i++)
            {
                var p = new GameObject(i == 0 ? "PadL" : "PadR").transform;
                p.SetParent(transform, false);
                pad[i] = p;
                padR[i] = Prims.Make(PrimitiveType.Cube, p, Vector3.zero, new Vector3(1f, 0.002f, 1f), padMat).GetComponent<Renderer>();
                cross[i * 2] = Prims.Make(PrimitiveType.Cube, p, Vector3.zero, new Vector3(1f, 0.003f, 0.004f), padMat).transform;
                cross[i * 2 + 1] = Prims.Make(PrimitiveType.Cube, p, Vector3.zero, new Vector3(0.004f, 0.003f, 1f), padMat).transform;
                ball[i] = Prims.Make(PrimitiveType.Sphere, p, Vector3.zero, Vector3.one * 0.035f, ballMat).transform;
                ballR[i] = ball[i].GetComponent<Renderer>();
            }
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                var c = r.GetComponent<Collider>(); if (c) Destroy(c);
                r.gameObject.layer = Layers.UI;
            }
            gameObject.layer = Layers.UI;
            foreach (var t in pad) t.gameObject.layer = Layers.UI;
        }

        void SetVisible(bool on)
        {
            for (int i = 0; i < 2; i++) pad[i].gameObject.SetActive(on);
        }

        void LateUpdate()
        {
            var h = input.Hands;
            bool show = h != null && input.Active == h;
            if (!show) { SetVisible(false); return; }
            SetVisible(true);
            var s = input.settings;
            HandStickInput.EnsureDefaultPads(s, rig);
            var rot = HandStickInput.PadRot(s);
            Vector4 st = h.Sticks;
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                float rx = Mathf.Max(left ? s.handRange.x : s.handRange.z, 0.02f);
                float rz = Mathf.Max(left ? s.handRange.y : s.handRange.w, 0.02f);
                pad[i].localPosition = left ? s.handPadLeft : s.handPadRight;
                pad[i].localRotation = rot;
                var plate = padR[i].transform;
                plate.localScale = new Vector3(rx * 2f, 0.002f, rz * 2f);
                cross[i * 2].localScale = new Vector3(rx * 2f, 0.003f, 0.004f);
                cross[i * 2 + 1].localScale = new Vector3(0.004f, 0.003f, rz * 2f);
                padR[i].sharedMaterial = h.JustMoved ? padMoveMat : padMat;
                Vector2 v = left ? new Vector2(st.x, st.y) : new Vector2(st.z, st.w);
                ball[i].localPosition = new Vector3(v.x * rx, 0f, v.y * rz);
                bool held = left ? h.HoldingLeft : h.HoldingRight;
                ballR[i].sharedMaterial = held ? ballHeldMat : ballMat;
            }
        }
    }
}

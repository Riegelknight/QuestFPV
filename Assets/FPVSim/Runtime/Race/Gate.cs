using FPVSim.Core;
using UnityEngine;
using TMPro;

namespace FPVSim
{
    /// <summary>Square race gate. Local +Z is the flight direction through the opening.</summary>
    public class Gate : MonoBehaviour
    {
        public int index;
        public float size = 1.5f;      // inner opening
        public GateData data;
        Renderer[] bars;
        TMP_Text label;
        /// <summary>Normal = orange (still to fly / the next one), Passed = green (flown), Finish = red (the goal).</summary>
        public enum State { Normal, Passed, Finish }
        bool grabbed;
        State state = State.Normal;

        // orange = to fly (building: not flown yet; racing: the next gate), green = flown, red = the goal,
        // yellow = can be grabbed / held (wins over everything)
        static readonly Color cNormal = new Color(1f, 0.55f, 0.08f);
        static readonly Color cPassed = new Color(0.12f, 0.85f, 0.2f);
        static readonly Color cFinish = new Color(0.95f, 0.1f, 0.08f);
        static readonly Color cGrab = new Color(1f, 0.92f, 0.3f);

        public static Gate Create(Transform parent, GateData d, int index)
        {
            var go = new GameObject("Gate " + index);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(d.position, d.rotation);
            var g = go.AddComponent<Gate>();
            g.data = d; g.index = index; g.size = d.size;
            g.Build();
            return g;
        }

        void Build()
        {
            float s = size, t = Mathf.Max(0.02f, s * 0.08f), depth = Mathf.Max(0.02f, s * 0.06f);
            float half = s * 0.5f + t * 0.5f;
            var m = MaterialLib.LitColor(cNormal);
            bars = new Renderer[4];
            bars[0] = Prims.Make(PrimitiveType.Cube, transform, new Vector3(0, half, 0), new Vector3(s + 2 * t, t, depth), m, true, "Top").GetComponent<Renderer>();
            bars[1] = Prims.Make(PrimitiveType.Cube, transform, new Vector3(0, -half, 0), new Vector3(s + 2 * t, t, depth), m, true, "Bottom").GetComponent<Renderer>();
            bars[2] = Prims.Make(PrimitiveType.Cube, transform, new Vector3(-half, 0, 0), new Vector3(t, s, depth), m, true, "Left").GetComponent<Renderer>();
            bars[3] = Prims.Make(PrimitiveType.Cube, transform, new Vector3(half, 0, 0), new Vector3(t, s, depth), m, true, "Right").GetComponent<Renderer>();
            // feet
            var foot = MaterialLib.LitColor(new Color(0.2f, 0.2f, 0.2f));
            float footY = -half - t * 0.5f;
            Prims.Make(PrimitiveType.Cube, transform, new Vector3(-half, footY - t * 0.25f, 0), new Vector3(t * 1.2f, t * 0.5f, s * 0.5f), foot, true);
            Prims.Make(PrimitiveType.Cube, transform, new Vector3(half, footY - t * 0.25f, 0), new Vector3(t * 1.2f, t * 0.5f, s * 0.5f), foot, true);

            var c = UiFactory.CreateWorldCanvas("Num", transform, new Vector2(500, 100), s * 0.004f, Layers.World, false);
            c.transform.localPosition = new Vector3(0, half + t + s * 0.18f, 0);
            label = UiFactory.Label(c.transform, "", 80, TextAnchor.MiddleCenter, Color.white,
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            Prims.SetShadows(gameObject, true, true);
        }

        /// <summary>START / ZIEL and one "/" per extra pass still to come this lap; no numbers (colour shows the next gate).</summary>
        public void SetLabel(string text)
        {
            if (label && label.text != text) label.text = text;
        }

        public void SetState(State st)
        {
            if (st == state && bars[0].sharedMaterial != null) return;
            state = st;
            ApplyColor();
        }

        /// <summary>Highlight while a hand holds (or is about to grab) the gate.</summary>
        public void SetGrabbed(bool g)
        {
            if (grabbed == g) return;
            grabbed = g;
            ApplyColor();
        }

        void ApplyColor()
        {
            var st = state;
            Color c = grabbed ? cGrab : st == State.Finish ? cFinish : st == State.Passed ? cPassed : cNormal;
            var m = MaterialLib.LitColor(c);
            foreach (var b in bars) b.sharedMaterial = m;
        }

        /// <summary>Distance from a point to the gate frame (for grabbing).</summary>
        public float GrabDistance(Vector3 world)
        {
            Vector3 l = transform.InverseTransformPoint(world);
            float h = size * 0.5f;
            // distance to the square ring of the frame (in the gate plane), plus the depth offset
            float dx = Mathf.Abs(l.x), dy = Mathf.Abs(l.y);
            float ring = Mathf.Max(dx, dy) <= h ? h - Mathf.Max(dx, dy) : Mathf.Sqrt(Mathf.Pow(Mathf.Max(dx - h, 0f), 2) + Mathf.Pow(Mathf.Max(dy - h, 0f), 2));
            return new Vector2(ring, l.z).magnitude * transform.lossyScale.x;
        }

        /// <summary>+1 / -1 if the segment a->b passes through the opening (either direction), else 0.</summary>
        public int CrossedAny(Vector3 a, Vector3 b)
        {
            Vector3 la = transform.InverseTransformPoint(a);
            Vector3 lb = transform.InverseTransformPoint(b);
            if (Mathf.Sign(la.z) == Mathf.Sign(lb.z) || la.z == lb.z) return 0;
            float u = -la.z / (lb.z - la.z);
            Vector3 p = Vector3.Lerp(la, lb, u);
            float h = size * 0.5f;
            if (Mathf.Abs(p.x) > h || Mathf.Abs(p.y) > h) return 0;
            return lb.z > la.z ? 1 : -1;
        }

        public void SyncData()
        {
            data.position = transform.position;
            data.rotation = transform.rotation;
            data.size = size;
        }
    }
}

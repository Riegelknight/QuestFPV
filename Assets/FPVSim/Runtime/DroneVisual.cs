using FPVSim.Core;
using UnityEngine;

namespace FPVSim
{
    /// <summary>A quad model (built by DroneModels): breakable assemblies, spinning props with motion-blur discs, status LED.</summary>
    public class DroneVisual : MonoBehaviour
    {
        internal Transform[] props = new Transform[4];
        internal GameObject[] blades = new GameObject[4];
        internal GameObject[] discs = new GameObject[4];
        float[] angle = new float[4];
        float[] spin = { 1, -1, -1, 1 };
        public DroneController source;     // optional: rpm source
        public float ghostRpm;              // used when no source (ghost / remote)
        internal Renderer status;                    // whoop: green = live (armed), amber = waiting for zero throttle
        Material statusOn, statusOff;
        readonly System.Collections.Generic.List<GameObject> fpvHidden = new System.Collections.Generic.List<GameObject>();
        internal System.Collections.Generic.List<GameObject> FpvHidden => fpvHidden;

        /// <summary>
        /// FPV view: the whole centre assembly goes (camera, canopy, plates, battery: right at or in front
        /// of the eyes); arms, motors, props / ducts stay and show at the lower edge like on a real quad.
        /// </summary>
        public void SetFpvView(bool fpv)
        {
            foreach (var g in fpvHidden) if (g) g.SetActive(!fpv);
            if (core) core.gameObject.SetActive(!fpv);
        }

        public Transform core;
        public readonly Transform[] arms = new Transform[4];

        static Transform Group(Transform root, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(root, false);
            return t;
        }

        public static DroneVisual Build(Transform parent, QuadPreset p, bool ghost)
        {
            var root = new GameObject(ghost ? "GhostVisual" : "Visual").transform;
            root.SetParent(parent, false);
            var v = root.gameObject.AddComponent<DroneVisual>();
            v.source = ghost ? null : parent.GetComponent<DroneController>();
            // assemblies the crash can break apart: the centre (frame, canopy, battery, camera) and one per motor
            v.core = Group(root, "Core");
            for (int i = 0; i < 4; i++) v.arms[i] = Group(root, "Arm" + i);

            bool whoop = p.id == "whoop65";
            Material g = ghost ? MaterialLib.TransparentColor(new Color(0.3f, 0.8f, 1f, 0.35f)) : null;
            DroneModels.Build(v, p, whoop, g);
            Prims.SetShadows(root.gameObject, !ghost, false);
            return v;
        }

        Renderer[] seeRenderers;
        Material[][] seeOriginal;
        bool seeThrough;

        /// <summary>Spawn protection: every part in its own colour, but see-through; off = the normal materials again.</summary>
        public void SetSeeThrough(bool on)
        {
            if (on == seeThrough) return;
            seeThrough = on;
            if (!on)
            {
                for (int i = 0; i < seeRenderers.Length; i++) if (seeRenderers[i]) seeRenderers[i].sharedMaterials = seeOriginal[i];
                return;
            }
            seeRenderers = GetComponentsInChildren<Renderer>(true);
            seeOriginal = new Material[seeRenderers.Length][];
            for (int i = 0; i < seeRenderers.Length; i++)
            {
                var orig = seeRenderers[i].sharedMaterials;
                seeOriginal[i] = orig;
                var glass = new Material[orig.Length];
                for (int k = 0; k < orig.Length; k++)
                {
                    var m = orig[k];
                    Color c = m == null ? Color.white : m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
                    c.a = 0.3f;
                    glass[k] = MaterialLib.TransparentColor(c);
                }
                seeRenderers[i].sharedMaterials = glass;
            }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (status != null && source != null && source.FC != null && !seeThrough)
            {
                if (statusOn == null) { statusOn = MaterialLib.UnlitColor(new Color(0.2f, 1f, 0.3f)); statusOff = MaterialLib.UnlitColor(new Color(1f, 0.6f, 0.05f)); }
                var want = source.FC.Armed ? statusOn : statusOff;
                if (status.sharedMaterial != want) status.sharedMaterial = want;
            }
            for (int i = 0; i < 4; i++)
            {
                float rpm = source != null ? source.Physics.rpm[i] : ghostRpm;
                bool fast = rpm > 2500f;
                if (blades[i].activeSelf == fast) blades[i].SetActive(!fast);
                if (discs[i].activeSelf != fast) discs[i].SetActive(fast);
                // visual rotation is clamped to avoid wagon-wheel aliasing looking static
                float degPerSec = Mathf.Min(rpm, 1500f) * 6f;
                angle[i] = (angle[i] + degPerSec * dt * spin[i]) % 360f;
                props[i].localRotation = Quaternion.Euler(0, angle[i], 0);
            }
        }
    }
}

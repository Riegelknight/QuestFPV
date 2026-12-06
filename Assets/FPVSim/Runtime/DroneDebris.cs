using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FPVSim
{
    /// <summary>
    /// The quad breaks apart along its assemblies (DroneVisual.core / arms): a hit just over the break speed knocks off
    /// the arm that took it, harder hits tear off more arms and the battery and shatter some arms into single parts, a
    /// very hard one bursts into single parts. Every piece is ONE object: its parts merged into one mesh (one sub-mesh
    /// per material), one box collider, one rigidbody - so even a burst costs a few dozen objects, not hundreds, no hitch.
    /// Every piece keeps the flight momentum and bounces off the surface. Gone after 20 s, or at once when it falls
    /// far below where it broke (nothing under it). A pile of wrecks is capped.
    /// </summary>
    public class DroneDebris : MonoBehaviour
    {
        /// <summary>All wreckage pieces together: above this the oldest wrecks go first.</summary>
        const int MaxPiecesTotal = 120;
        const int MaxPieces = 28;      // per crash: the rest stays together as one lump
        const float Life = 20f;
        const float FallLimit = 30f;   // m below the crash: fallen into the void
        static readonly LinkedList<DroneDebris> live = new LinkedList<DroneDebris>();
        static int piecesTotal;
        static Collider[] passing;   // a quad in its spawn protection: no collisions with any wreck part

        /// <summary>These colliders (a protected quad) go through all wreck parts, also new ones; null = normal again.</summary>
        public static void PassThrough(Collider[] cols)
        {
            var old = passing;
            passing = cols;
            foreach (var d in live)
                foreach (var p in d.parts)
                {
                    if (p == null) continue;
                    var c = p.GetComponent<Collider>();
                    if (old != null) foreach (var o in old) if (o) Physics.IgnoreCollision(c, o, false);
                    if (cols != null) foreach (var o in cols) if (o) Physics.IgnoreCollision(c, o, true);
                }
        }
        float life = Life, killY;
        readonly List<Rigidbody> parts = new List<Rigidbody>();
        readonly List<Mesh> meshes = new List<Mesh>();
        Vector3 vel, normal, bounce, spin;
        float massPerPart, minSize;

        /// <param name="severity">impact / break speed: 1 = just broke, 2+ = very hard</param>
        public static DroneDebris Spawn(DroneVisual v, Vector3 velocity, Vector3 normal, Vector3 angular, float severity, float quadMass)
        {
            var d = new GameObject("Debris").AddComponent<DroneDebris>();
            if (normal.sqrMagnitude < 1e-4f) normal = velocity.sqrMagnitude > 1e-6f ? -velocity.normalized : Vector3.up;
            d.vel = velocity; d.normal = normal; d.spin = angular;
            d.bounce = velocity - 1.4f * Vector3.Dot(velocity, normal) * normal;   // reflected, slightly damped
            d.killY = v.transform.position.y - FallLimit;
            float s = Mathf.Clamp(severity - 1f, 0f, 2f);

            var core = Visible(v.core);
            int total = core.Count;
            var arms = new List<MeshRenderer>[4];
            for (int i = 0; i < 4; i++) { arms[i] = Visible(v.arms[i]); total += arms[i].Count; }
            d.massPerPart = quadMass / Mathf.Max(total, 1);
            d.minSize = v.source != null && v.source.Preset.id == "whoop65" ? 0.004f : 0.01f;

            // the arm that took the hit always goes: the one pointing most into the surface
            int hitArm = 0; float best = -2f;
            for (int i = 0; i < 4; i++)
            {
                float dot = Vector3.Dot(v.arms[i].TransformDirection(ArmDir(arms[i], v.arms[i])), -normal);
                if (dot > best) { best = dot; hitArm = i; }
            }
            var groups = new List<List<MeshRenderer>>();
            if (s > 1.6f || Random.value < s * 0.15f)
            {
                // a burst: every part flies on its own
                foreach (var r in core) groups.Add(new List<MeshRenderer> { r });
                foreach (var a in arms) foreach (var r in a) groups.Add(new List<MeshRenderer> { r });
            }
            else
            {
                var body = core.FindAll(r => r.name != "Battery" && r.name != "Strap");
                var battery = core.FindAll(r => r.name == "Battery" || r.name == "Strap");
                if (battery.Count > 0 && Random.value < 0.2f + 0.35f * s) groups.Add(battery);
                else body.AddRange(battery);
                for (int i = 0; i < 4; i++)
                {
                    if (i != hitArm && Random.value >= 0.15f + 0.4f * s) { body.AddRange(arms[i]); continue; }
                    if (Random.value < 0.1f + 0.45f * s) foreach (var r in arms[i]) groups.Add(new List<MeshRenderer> { r });   // the arm shatters
                    else groups.Add(arms[i]);
                }
                groups.Insert(0, body);
            }
            if (groups.Count > MaxPieces)
            {
                var rest = new List<MeshRenderer>();
                for (int i = MaxPieces - 1; i < groups.Count; i++) rest.AddRange(groups[i]);
                groups.RemoveRange(MaxPieces - 1, groups.Count - (MaxPieces - 1));
                groups.Add(rest);
            }

            foreach (var g in groups) if (g.Count > 0) d.MakePiece(g);
            live.AddLast(d);
            piecesTotal += d.parts.Count;
            while (piecesTotal > MaxPiecesTotal && live.Count > 1)
            {
                var oldest = live.First.Value;
                oldest.Remove();
                Destroy(oldest.gameObject);
            }
            return d;
        }

        static List<MeshRenderer> Visible(Transform t)
        {
            var list = new List<MeshRenderer>();
            if (t == null) return list;
            foreach (var mr in t.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!mr.enabled || mr.name == "Disc") continue;   // motion-blur disc of a spinning prop
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                Vector3 sc = mr.transform.lossyScale;
                if (sc.x * sc.y * sc.z < 1e-12f) continue;
                list.Add(mr);
            }
            return list;
        }

        static Vector3 ArmDir(List<MeshRenderer> parts, Transform group)
        {
            Vector3 c = Vector3.zero;
            foreach (var r in parts) c += group.InverseTransformPoint(r.transform.position);
            c.y = 0f;
            return c.sqrMagnitude > 1e-10f ? c.normalized : Vector3.forward;
        }

        static readonly List<Material> mats = new List<Material>();
        static readonly List<List<CombineInstance>> byMat = new List<List<CombineInstance>>();

        /// <summary>One piece: its parts merged into one mesh (a sub-mesh per material), one collider, one body.</summary>
        void MakePiece(List<MeshRenderer> renderers)
        {
            Vector3 centre = Vector3.zero;
            foreach (var r in renderers) centre += r.transform.position;
            centre /= renderers.Count;
            var go = new GameObject("Piece");
            go.layer = Layers.World;
            go.transform.SetParent(transform, false);
            go.transform.SetPositionAndRotation(centre, renderers[0].transform.rotation);
            var toLocal = go.transform.worldToLocalMatrix;

            mats.Clear();
            foreach (var l in byMat) l.Clear();
            int verts = 0;
            var bounds = new Bounds(); bool any = false;
            foreach (var mr in renderers)
            {
                var mesh = mr.GetComponent<MeshFilter>().sharedMesh;
                var m = toLocal * mr.transform.localToWorldMatrix;
                var lb = TransformBounds(m, mesh.bounds);
                if (any) bounds.Encapsulate(lb); else { bounds = lb; any = true; }
                if (!mesh.isReadable) { Copy(mr, go.transform); continue; }   // cannot be merged: rides along as it is
                var ms = mr.sharedMaterials;
                for (int sm = 0; sm < mesh.subMeshCount && sm < ms.Length; sm++)
                {
                    int k = mats.IndexOf(ms[sm]);
                    if (k < 0) { k = mats.Count; mats.Add(ms[sm]); if (byMat.Count <= k) byMat.Add(new List<CombineInstance>()); }
                    byMat[k].Add(new CombineInstance { mesh = mesh, subMeshIndex = sm, transform = m });
                }
                verts += mesh.vertexCount;
            }

            if (mats.Count > 0)
            {
                var fmt = verts > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                var subs = new CombineInstance[mats.Count];
                for (int k = 0; k < mats.Count; k++)
                {
                    var sub = new Mesh { indexFormat = fmt };
                    sub.CombineMeshes(byMat[k].ToArray(), true, true);
                    subs[k] = new CombineInstance { mesh = sub, transform = Matrix4x4.identity };
                }
                var merged = new Mesh { name = "piece", indexFormat = fmt };
                merged.CombineMeshes(subs, false, false);
                foreach (var c in subs) Destroy(c.mesh);
                meshes.Add(merged);
                go.AddComponent<MeshFilter>().sharedMesh = merged;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = mats.ToArray();
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            var col = go.AddComponent<BoxCollider>();
            col.center = bounds.center;
            col.size = Vector3.Max(bounds.size, Vector3.one * minSize);   // thin plates would tunnel
            if (passing != null) foreach (var o in passing) if (o) Physics.IgnoreCollision(col, o, true);

            var rb = go.AddComponent<Rigidbody>();
            bool lump = renderers.Count > 3;
            rb.mass = Mathf.Max(massPerPart * renderers.Count, 1e-3f);
            rb.linearDamping = 0.3f;
            rb.angularDamping = 0.4f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            // smaller pieces scatter more, assemblies keep more of the quad's motion
            float k2 = lump ? Random.Range(0.45f, 0.75f) : Random.Range(0.3f, 0.6f);
            float scatter = Mathf.Clamp(vel.magnitude * (lump ? 0.12f : 0.2f), 0.3f, 3f);
            rb.linearVelocity = bounce * k2 + normal * Random.Range(0.3f, 1.5f) + Random.insideUnitSphere * scatter;
            rb.angularVelocity = spin * 0.5f + Random.insideUnitSphere * (lump ? 10f : 18f);
            parts.Add(rb);
        }

        static Bounds TransformBounds(Matrix4x4 m, Bounds b)
        {
            Vector3 c = m.MultiplyPoint3x4(b.center), e = b.extents;
            Vector3 ext = new Vector3(
                Mathf.Abs(m.m00) * e.x + Mathf.Abs(m.m01) * e.y + Mathf.Abs(m.m02) * e.z,
                Mathf.Abs(m.m10) * e.x + Mathf.Abs(m.m11) * e.y + Mathf.Abs(m.m12) * e.z,
                Mathf.Abs(m.m20) * e.x + Mathf.Abs(m.m21) * e.y + Mathf.Abs(m.m22) * e.z);
            return new Bounds(c, ext * 2f);
        }

        static void Copy(MeshRenderer mr, Transform parent)
        {
            var c = new GameObject(mr.name) { layer = Layers.World };
            c.transform.SetParent(parent, false);
            c.transform.SetPositionAndRotation(mr.transform.position, mr.transform.rotation);
            c.transform.localScale = mr.transform.lossyScale;
            c.AddComponent<MeshFilter>().sharedMesh = mr.GetComponent<MeshFilter>().sharedMesh;
            var r = c.AddComponent<MeshRenderer>();
            r.sharedMaterials = mr.sharedMaterials;
            r.shadowCastingMode = ShadowCastingMode.Off;
        }

        bool removed;

        void Remove()
        {
            if (removed) return;
            removed = true;
            live.Remove(this);
            piecesTotal -= parts.Count;
        }

        void OnDestroy()
        {
            Remove();
            foreach (var m in meshes) if (m) Destroy(m);
        }

        void Update()
        {
            life -= Time.deltaTime;
            for (int i = parts.Count - 1; i >= 0; i--)
            {
                var p = parts[i];
                if (p == null) continue;
                if (p.position.y < killY) { Destroy(p.gameObject); parts[i] = null; continue; }   // fell into the void
                if (life < 1f) p.transform.localScale *= Mathf.Lerp(1f, Mathf.Max(life, 0f), Time.deltaTime * 4f);
            }
            if (life <= 0f) Destroy(gameObject);
        }
    }
}

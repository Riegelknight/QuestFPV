using System.Collections.Generic;
using Unity.Jobs;
using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Sparse voxel occupancy of the real room (10 cm voxels), built live from depth readings - no stored scene scan.
    /// Full 3D (tunnels, tables, ceilings). One resolution everywhere; how far a reading may change things depends
    /// on how good it is - the stereo depth gets coarse with distance (Meta: accuracy drops beyond ~4 m):
    /// - Counter per voxel: a hit adds 3 near / 2 mid / 1 far, a ray passing through takes 1 - each counted at most once
    ///   per depth image (Slot); within one image a hit wins over a pass (that is the surface itself). Solid from 9
    ///   (3 near images, more from afar), free again below 3.
    /// - Free space is cleared only up to a margin before the measured surface, growing with distance: a noisy far
    ///   reading never eats into the surface it ends on.
    /// - Each voxel remembers the closest distance it was seen from. A reading from much farther away no longer
    ///   changes it: detail scanned up close stays when you look at it again from across the room; a voxel nobody
    ///   saw closer is still filled in from afar.
    /// Only what a ray sees changes: voxels behind a surface (occluded) or outside the view stay as they are.
    /// One mesh per chunk: a blueprint renderer on FpvOnly (seen only through the drone camera) and a collider on
    /// the World layer (the quad crashes into it by normal physics). Meshes are rebuilt on a time budget, only when
    /// the chunk changed; the collider is cooked on a worker thread (no hitch on the main thread).
    /// </summary>
    public class VoxelField : MonoBehaviour
    {
        public const float V = 0.1f;            // voxel edge (m)
        const int C = 16;                       // voxels per chunk edge
        const int N = C * C * C;
        const int Words = (N + 63) / 64;

        const int Max = 12, On = 9, Off = 3;   // a solid voxel clears after ~10 images that see through it
        /// <summary>Readings count up to here (m); beyond, only free space is cleared.</summary>
        public const float MaxRange = 8f;
        const float NearRange = 3f, MidRange = 5f;     // hit weight 3 / 2 / 1
        const float RebuildMs = 1f;                    // mesh rebuilds per frame (at least one)
        const MeshColliderCookingOptions Cook = MeshColliderCookingOptions.CookForFasterSimulation | MeshColliderCookingOptions.EnableMeshCleaning
            | MeshColliderCookingOptions.WeldColocatedVertices | MeshColliderCookingOptions.UseFastMidphase;

        /// <summary>How much of the way before the surface stays untouched (m): depth noise grows with the square of the distance.</summary>
        public static float Margin(float dist) => 0.1f + 0.015f * dist * dist;
        static int HitWeight(float dist) => dist <= NearRange ? 3 : dist <= MidRange ? 2 : 1;
        static byte Dm(float dist) => (byte)Mathf.Clamp(Mathf.RoundToInt(dist * 10f), 0, 254);
        /// <summary>
        /// A reading from dist (dm) may change a voxel best seen from q (dm). Hits: not much worse than that (far noise
        /// must not blur close-up detail). Seeing through: much more lenient - the noise margin before the surface
        /// already protects, and a thing taken away must also clear when you look from a few steps back.
        /// </summary>
        static bool Counts(bool hit, int d, int q) => hit ? d <= q + (q >> 1) + 10 : d <= 2 * q + 20;

        class Chunk
        {
            public ulong[] b = new ulong[Words];                // solid
            public byte[] n = new byte[N];                      // counter
            public byte[] q = new byte[N];                      // closest distance seen from (dm), 255 = never
            public int[] hitS = new int[N], missS = new int[N]; // depth image of the last counted hit / pass
            public bool dirty; public MeshFilter mf; public MeshCollider col; public Mesh mesh; public Vector3Int cc;
            public Mesh[] colMesh = new Mesh[2]; public int colNext; public JobHandle bake; public bool baking, colStale;   // collider: two meshes, one in use, one cooking
        }

        struct BakeJob : IJob
        {
            public EntityId id;
            public void Execute() { Physics.BakeMesh(id, false, Cook); }
        }

        readonly Dictionary<Vector3Int, Chunk> chunks = new Dictionary<Vector3Int, Chunk>();
        readonly List<Chunk> dirty = new List<Chunk>();
        readonly List<Chunk> baking = new List<Chunk>();
        Chunk cached; Vector3Int cachedCc;   // consecutive steps of a ray stay in one chunk: no dictionary lookup
        Material blueMat;
        public int Occupied { get; private set; }
        /// <summary>The current depth image, set by the scanner (each voxel counts one hit and one pass per image).</summary>
        public int Slot = 1;

        public static VoxelField Create(Transform parent)
        {
            var go = new GameObject("Voxel Room");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<VoxelField>();
            v.blueMat = MaterialLib.Blueprint;
            return v;
        }

        static int FloorDiv(int a, int b) => a >= 0 ? a / b : -(((-a) + b - 1) / b);
        public Vector3Int ToVoxel(Vector3 w) => new Vector3Int(Mathf.FloorToInt(w.x / V), Mathf.FloorToInt(w.y / V), Mathf.FloorToInt(w.z / V));
        static int Idx(int lx, int ly, int lz) => (lx * C + ly) * C + lz;
        static Vector3Int ChunkOf(Vector3Int v) => new Vector3Int(FloorDiv(v.x, C), FloorDiv(v.y, C), FloorDiv(v.z, C));
        static bool Bit(Chunk ch, int i) => (ch.b[i >> 6] & (1UL << (i & 63))) != 0;

        Chunk Find(Vector3Int cc)
        {
            if (cached != null && cachedCc == cc) return cached;
            if (!chunks.TryGetValue(cc, out var ch)) return null;
            cached = ch; cachedCc = cc;
            return ch;
        }

        bool Solid(Vector3Int v)
        {
            var ch = Find(ChunkOf(v));
            return ch != null && Bit(ch, Idx(v.x - ch.cc.x * C, v.y - ch.cc.y * C, v.z - ch.cc.z * C));
        }

        /// <summary>Launch zone (local space): no solid voxels there (the sensor sees your hand or the pad there).</summary>
        public Bounds KeepOut;
        public bool HasKeepOut;

        bool InKeepOut(Vector3Int v) => HasKeepOut && KeepOut.Contains(new Vector3((v.x + 0.5f) * V, (v.y + 0.5f) * V, (v.z + 0.5f) * V));

        /// <summary>Removes every voxel whose centre lies within r of c (local space) - at once, no counting.</summary>
        public void EraseSphere(Vector3 c, float r)
        {
            Vector3Int a = ToVoxel(c - Vector3.one * r), e = ToVoxel(c + Vector3.one * r);
            float r2 = r * r;
            for (int x = a.x; x <= e.x; x++)
                for (int y = a.y; y <= e.y; y++)
                    for (int z = a.z; z <= e.z; z++)
                    {
                        if ((new Vector3((x + 0.5f) * V, (y + 0.5f) * V, (z + 0.5f) * V) - c).sqrMagnitude > r2) continue;
                        var ch = Find(ChunkOf(new Vector3Int(x, y, z)));
                        if (ch == null) continue;
                        int lx = x - ch.cc.x * C, ly = y - ch.cc.y * C, lz = z - ch.cc.z * C;
                        int i = Idx(lx, ly, lz);
                        if (ch.n[i] == 0) continue;
                        ch.n[i] = 0;
                        if (Bit(ch, i)) SetSolid(ch, i, lx, ly, lz, false);
                    }
        }

        void TouchNeighbours(Vector3Int cc, int lx, int ly, int lz)
        {
            if (lx == 0) Touch(cc + Vector3Int.left);
            if (lx == C - 1) Touch(cc + Vector3Int.right);
            if (ly == 0) Touch(cc + Vector3Int.down);
            if (ly == C - 1) Touch(cc + Vector3Int.up);
            if (lz == 0) Touch(cc + new Vector3Int(0, 0, -1));
            if (lz == C - 1) Touch(cc + new Vector3Int(0, 0, 1));
        }

        /// <summary>Every voxel touching the box (local space) is cleared now.</summary>
        public void ClearBox(Bounds b)
        {
            Vector3Int a = ToVoxel(b.min), e = ToVoxel(b.max);
            for (int x = a.x; x <= e.x; x++)
                for (int y = a.y; y <= e.y; y++)
                    for (int z = a.z; z <= e.z; z++)
                    {
                        var ch = Find(ChunkOf(new Vector3Int(x, y, z)));
                        if (ch == null) continue;
                        int lx = x - ch.cc.x * C, ly = y - ch.cc.y * C, lz = z - ch.cc.z * C;
                        int i = Idx(lx, ly, lz);
                        ch.n[i] = 0;
                        if (Bit(ch, i)) SetSolid(ch, i, lx, ly, lz, false);
                    }
        }

        void SetSolid(Chunk ch, int i, int lx, int ly, int lz, bool on)
        {
            if (on) { ch.b[i >> 6] |= 1UL << (i & 63); Occupied++; }
            else { ch.b[i >> 6] &= ~(1UL << (i & 63)); Occupied--; }
            MarkDirty(ch);
            TouchNeighbours(ch.cc, lx, ly, lz);
        }

        /// <summary>
        /// One observation of voxel v by a reading from dist away: hit (weight by distance) or seen through.
        /// At most one hit and one pass per depth image; a hit in the same image wins. Readings much farther than
        /// the closest one that saw this voxel do not change it.
        /// </summary>
        void Observe(Vector3Int v, bool hit, float dist)
        {
            if (hit && InKeepOut(v)) hit = false;
            var cc = ChunkOf(v);
            var ch = Find(cc);
            if (ch == null)
            {
                if (!hit) return;
                ch = NewChunk(cc);
            }
            int lx = v.x - cc.x * C, ly = v.y - cc.y * C, lz = v.z - cc.z * C;
            int i = Idx(lx, ly, lz);
            int d = Dm(dist);
            if (!Counts(hit, d, ch.q[i])) return;   // seen better before: keep that
            if (hit) { if (ch.hitS[i] == Slot) return; ch.hitS[i] = Slot; }
            else { if (ch.missS[i] == Slot || ch.hitS[i] == Slot) return; ch.missS[i] = Slot; }
            if (d < ch.q[i]) ch.q[i] = (byte)d;
            int c = ch.n[i];
            c = hit ? Mathf.Min(Max, c + HitWeight(dist)) : Mathf.Max(0, c - 1);
            ch.n[i] = (byte)c;
            bool cur = Bit(ch, i);
            bool occ = cur ? c >= Off : c >= On;
            if (cur != occ) SetSolid(ch, i, lx, ly, lz, occ);
        }

        void Touch(Vector3Int cc) { if (chunks.TryGetValue(cc, out var ch)) MarkDirty(ch); }
        void MarkDirty(Chunk ch) { if (!ch.dirty) { ch.dirty = true; dirty.Add(ch); } }

        Chunk NewChunk(Vector3Int cc)
        {
            var ch = new Chunk { cc = cc, mesh = new Mesh { name = "vox" } };
            for (int i = 0; i < N; i++) ch.q[i] = 255;
            var r = new GameObject("chunkR") { layer = Layers.FpvOnly };
            r.transform.SetParent(transform, false);
            ch.mf = r.AddComponent<MeshFilter>(); ch.mf.sharedMesh = ch.mesh;
            var mr = r.AddComponent<MeshRenderer>();
            mr.sharedMaterial = blueMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
            var c = new GameObject("chunkC") { layer = Layers.World };
            c.transform.SetParent(transform, false);
            ch.col = c.AddComponent<MeshCollider>();
            ch.col.cookingOptions = Cook;
            ch.colMesh[0] = new Mesh { name = "voxCol" };
            ch.colMesh[1] = new Mesh { name = "voxCol" };
            chunks[cc] = ch;
            cached = ch; cachedCc = cc;
            return ch;
        }

        static readonly Vector3Int[] Dir6 = { Vector3Int.right, Vector3Int.left, Vector3Int.up, Vector3Int.down, new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1) };

        /// <summary>
        /// One depth reading from origin along dir (normalized): a surface at dist (hit) or free space up to dist.
        /// Free space is cleared up to the noise margin before the surface; minDist: nothing closer counts (lens, hand).
        /// Beyond MaxRange a reading only clears free space.
        /// </summary>
        public void Integrate(Vector3 origin, Vector3 dir, float dist, bool hit, float minDist)
        {
            Free(origin, dir, dist, minDist);
            if (hit && dist > minDist) Surface(origin + dir * (dist + V * 0.5f), dist);   // half a voxel into the surface
        }

        /// <summary>The surface point alone (the scanner adds all surfaces of an image first, then the free space).</summary>
        public void Surface(Vector3 p, float dist)
        {
            if (dist <= MaxRange) Observe(ToVoxel(p), true, dist);
        }

        /// <summary>The free space of a reading alone (see Integrate).</summary>
        public void Free(Vector3 origin, Vector3 dir, float dist, float minDist)
        {
            float d = Mathf.Min(dist, MaxRange);
            Walk(origin, dir, d - Margin(d), minDist, dist);
        }

        /// <summary>Marks the voxels a ray crosses as seen through, from minDist up to dist. quality: the reading's distance.</summary>
        void Walk(Vector3 origin, Vector3 dir, float dist, float minDist, float quality)
        {
            if (dist <= minDist) return;
            var v = ToVoxel(origin);
            var step = new Vector3Int(dir.x >= 0 ? 1 : -1, dir.y >= 0 ? 1 : -1, dir.z >= 0 ? 1 : -1);
            Vector3 next, delta;
            next.x = dir.x != 0 ? ((step.x > 0 ? (v.x + 1) * V : v.x * V) - origin.x) / dir.x : 1e30f;
            next.y = dir.y != 0 ? ((step.y > 0 ? (v.y + 1) * V : v.y * V) - origin.y) / dir.y : 1e30f;
            next.z = dir.z != 0 ? ((step.z > 0 ? (v.z + 1) * V : v.z * V) - origin.z) / dir.z : 1e30f;
            delta.x = dir.x != 0 ? V / Mathf.Abs(dir.x) : 1e30f;
            delta.y = dir.y != 0 ? V / Mathf.Abs(dir.y) : 1e30f;
            delta.z = dir.z != 0 ? V / Mathf.Abs(dir.z) : 1e30f;
            int maxSteps = Mathf.CeilToInt(dist / V * 1.8f) + 4;   // a diagonal ray crosses more cells
            for (int s = 0; s < maxSteps; s++)
            {
                float exit = Mathf.Min(next.x, Mathf.Min(next.y, next.z));
                if (exit > dist) break;                                // only cells the ray fully crossed before the margin
                if (exit > minDist) Observe(v, false, quality);
                if (next.x < next.y && next.x < next.z) { v.x += step.x; next.x += delta.x; }
                else if (next.y < next.z) { v.y += step.y; next.y += delta.y; }
                else { v.z += step.z; next.z += delta.z; }
            }
        }

        /// <summary>Removes all voxels (and their meshes).</summary>
        public void Clear()
        {
            foreach (var ch in chunks.Values)
            {
                if (ch.baking) ch.bake.Complete();
                if (ch.mf) Destroy(ch.mf.gameObject);
                if (ch.col) Destroy(ch.col.gameObject);
                Destroy(ch.mesh); Destroy(ch.colMesh[0]); Destroy(ch.colMesh[1]);
            }
            chunks.Clear();
            dirty.Clear();
            baking.Clear();
            cached = null;
            Occupied = 0;
        }

        /// <summary>The solid voxels as bytes: count, then x, y, z per voxel (int32).</summary>
        public byte[] Export()
        {
            var ms = new System.IO.MemoryStream();
            var list = new List<Vector3Int>();
            foreach (var ch in chunks.Values)
            {
                var cc = ch.cc;
                for (int lx = 0; lx < C; lx++)
                    for (int ly = 0; ly < C; ly++)
                        for (int lz = 0; lz < C; lz++)
                            if (Bit(ch, Idx(lx, ly, lz))) list.Add(new Vector3Int(cc.x * C + lx, cc.y * C + ly, cc.z * C + lz));
            }
            using (var w = new System.IO.BinaryWriter(ms))
            {
                w.Write(list.Count);
                foreach (var v in list) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
            }
            return ms.ToArray();
        }

        /// <summary>Replaces all voxels with the exported ones (solid right away, as if seen up close). Null = empty.</summary>
        public void Import(byte[] data)
        {
            Clear();
            if (data == null || data.Length < 4) return;
            using (var r = new System.IO.BinaryReader(new System.IO.MemoryStream(data)))
            {
                int n = r.ReadInt32();
                for (int k = 0; k < n; k++)
                {
                    var v = new Vector3Int(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
                    var cc = ChunkOf(v);
                    var ch = Find(cc) ?? NewChunk(cc);
                    int lx = v.x - cc.x * C, ly = v.y - cc.y * C, lz = v.z - cc.z * C;
                    int idx = Idx(lx, ly, lz);
                    ch.n[idx] = Max; ch.q[idx] = 20;   // as if seen from 2 m
                    if (!Bit(ch, idx)) SetSolid(ch, idx, lx, ly, lz, true);
                }
            }
        }

        readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();

        void Update()
        {
            // colliders cooked on a worker thread: swap them in when done
            for (int i = baking.Count - 1; i >= 0; i--)
            {
                var ch = baking[i];
                if (!ch.bake.IsCompleted) continue;
                ch.bake.Complete();
                ch.baking = false;
                baking.RemoveAt(i);
                ch.col.sharedMesh = ch.colMesh[ch.colNext];   // already cooked: cheap
                ch.colNext ^= 1;
            }

            watch.Restart();
            for (int n = 0; dirty.Count > 0 && (n == 0 || watch.Elapsed.TotalMilliseconds < RebuildMs); n++)
            {
                var ch = dirty[dirty.Count - 1];
                dirty.RemoveAt(dirty.Count - 1);
                ch.dirty = false;
                Rebuild(ch);
            }

            foreach (var ch in chunks.Values)
                if (ch.colStale && !ch.baking) StartBake(ch);
            if (baking.Count > 0) JobHandle.ScheduleBatchedJobs();
        }

        static readonly List<Vector3> cbuf = new List<Vector3>();
        static readonly List<int> ctbuf = new List<int>();

        /// <summary>Copies the current surface into the collider mesh and cooks it off the main thread.</summary>
        void StartBake(Chunk ch)
        {
            ch.colStale = false;
            ch.mesh.GetVertices(cbuf);
            if (cbuf.Count == 0) { ch.col.sharedMesh = null; return; }
            var m = ch.colMesh[ch.colNext];   // the one the collider does not use
            m.Clear();
            ch.mesh.GetTriangles(ctbuf, 0);
            m.indexFormat = ch.mesh.indexFormat;
            m.SetVertices(cbuf);
            m.SetTriangles(ctbuf, 0);
            ch.bake = new BakeJob { id = m.GetEntityId() }.Schedule();
            ch.baking = true;
            baking.Add(ch);
        }

        static readonly List<Vector3> vbuf = new List<Vector3>();
        static readonly List<int> tbuf = new List<int>();

        void Rebuild(Chunk ch)
        {
            vbuf.Clear(); tbuf.Clear();
            Vector3Int baseV = ch.cc * C;
            for (int lx = 0; lx < C; lx++)
                for (int ly = 0; ly < C; ly++)
                    for (int lz = 0; lz < C; lz++)
                    {
                        if (!Bit(ch, Idx(lx, ly, lz))) continue;
                        Vector3Int g = new Vector3Int(baseV.x + lx, baseV.y + ly, baseV.z + lz);
                        for (int d = 0; d < 6; d++)
                        {
                            var o = Dir6[d];
                            int nx = lx + o.x, ny = ly + o.y, nz = lz + o.z;
                            bool solid;
                            if (nx >= 0 && nx < C && ny >= 0 && ny < C && nz >= 0 && nz < C) solid = Bit(ch, Idx(nx, ny, nz));   // inside the chunk: no lookup
                            else solid = Solid(g + o);
                            if (!solid) Face(g, d);
                        }
                    }
            ch.mesh.Clear();
            if (vbuf.Count > 0)
            {
                ch.mesh.indexFormat = vbuf.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                ch.mesh.SetVertices(vbuf);
                ch.mesh.SetTriangles(tbuf, 0);
                ch.mesh.RecalculateNormals();
                ch.mesh.RecalculateBounds();
            }
            ch.mf.sharedMesh = ch.mesh;
            ch.colStale = true;   // cooked by the next StartBake (one at a time per chunk)
        }

        void Face(Vector3Int g, int d)
        {
            Vector3 o = new Vector3(g.x * V, g.y * V, g.z * V);
            Vector3 a, b, c, e;
            switch (d)
            {
                case 0: a = o + new Vector3(V, 0, 0); b = o + new Vector3(V, V, 0); c = o + new Vector3(V, V, V); e = o + new Vector3(V, 0, V); break;
                case 1: a = o + new Vector3(0, 0, V); b = o + new Vector3(0, V, V); c = o + new Vector3(0, V, 0); e = o + new Vector3(0, 0, 0); break;
                case 2: a = o + new Vector3(0, V, 0); b = o + new Vector3(0, V, V); c = o + new Vector3(V, V, V); e = o + new Vector3(V, V, 0); break;
                case 3: a = o + new Vector3(0, 0, V); b = o + new Vector3(0, 0, 0); c = o + new Vector3(V, 0, 0); e = o + new Vector3(V, 0, V); break;
                case 4: a = o + new Vector3(V, 0, V); b = o + new Vector3(V, V, V); c = o + new Vector3(0, V, V); e = o + new Vector3(0, 0, V); break;
                default: a = o + new Vector3(0, 0, 0); b = o + new Vector3(0, V, 0); c = o + new Vector3(V, V, 0); e = o + new Vector3(V, 0, 0); break;
            }
            int n = vbuf.Count;
            vbuf.Add(a); vbuf.Add(b); vbuf.Add(c); vbuf.Add(e);
            tbuf.Add(n); tbuf.Add(n + 1); tbuf.Add(n + 2);
            tbuf.Add(n); tbuf.Add(n + 2); tbuf.Add(n + 3);
        }
    }
}

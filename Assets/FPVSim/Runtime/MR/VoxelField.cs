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
        public const float V = 0.1f;            // voxel edge (m): one grid for everybody (5 cm tested: more holes, voxels that did not clear - 10 cm is better)
        const int C = 16;                       // voxels per chunk edge
        const int N = C * C * C;
        const int Words = (N + 63) / 64;

        const int Max = 12, On = 9, Off = 3;   // a solid voxel clears after ~10 images that see through it
        /// <summary>Readings count up to here (m); beyond, only free space is cleared.</summary>
        public const float MaxRange = 8f;
        const float NearRange = 3f, MidRange = 5f;     // hit weight 3 / 2 / 1
        const float RebuildMs = 1f;                    // mesh rebuilds per frame (at least one)
        const int MaxBakes = 2;                        // collider cookings at the same time
        const float BakeEvery = 0.5f;                  // s between two cookings of one chunk
        const MeshColliderCookingOptions Cook = MeshColliderCookingOptions.CookForFasterSimulation | MeshColliderCookingOptions.EnableMeshCleaning
            | MeshColliderCookingOptions.WeldColocatedVertices | MeshColliderCookingOptions.UseFastMidphase;

        /// <summary>How much of the way before the surface stays untouched (m): depth noise grows with the square of the distance.</summary>
        /// (One voxel plus the sensor noise: tuned for the 5 cm grid - the old 10 cm + noise left two or three voxel
        /// layers before a ceiling that no ray ever cleared, so stray short readings stacked up there.)
        public static float Margin(float dist) => V + 0.012f * dist * dist;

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
            public Mesh[] colMesh = new Mesh[2]; public int colNext; public JobHandle bake; public bool baking, colStale; public float bakedAt = -10f;   // collider: two meshes, one in use, one cooking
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
            v.blueMat = MaterialLib.VoxelBlueprint;   // light blue, soft white lines only where the shape bends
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

        int renderLayer = Layers.FpvOnly;
        /// <summary>Layer of the drawn voxels: FpvOnly (only the quad's camera: your real room is seen through the
        /// passthrough) or World (a host's room shown as a virtual world, seen in every view).</summary>
        public int RenderLayer
        {
            set { renderLayer = value; foreach (var ch in chunks.Values) ch.mf.gameObject.layer = value; }
        }

        Chunk NewChunk(Vector3Int cc)
        {
            var ch = new Chunk { cc = cc, mesh = new Mesh { name = "vox" } };
            for (int i = 0; i < N; i++) ch.q[i] = 255;
            var r = new GameObject("chunkR") { layer = renderLayer };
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
        /// <summary>A measured surface point. Nothing behind it is touched: what lies behind a wall (another scanned
        /// room) stays exactly as it is.</summary>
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

        /// <summary>The solid voxels as bytes: format tag, chunk count, then per chunk its coordinates (3 x int32) and its
        /// 16^3 bits (64 x uint64 = 512 bytes). Small even for a few hundred thousand voxels, and packs well.</summary>
        const int FormatTag = 0x56580A10;   // "VX", 10 cm: anything else (the short 5 cm test) is not loaded
        public byte[] Export()
        {
            var ms = new System.IO.MemoryStream();
            using (var w = new System.IO.BinaryWriter(ms))
            {
                int count = 0;
                foreach (var ch in chunks.Values) if (Any(ch)) count++;
                w.Write(FormatTag);
                w.Write(count);
                foreach (var ch in chunks.Values)
                {
                    if (!Any(ch)) continue;
                    w.Write(ch.cc.x); w.Write(ch.cc.y); w.Write(ch.cc.z);
                    for (int i = 0; i < Words; i++) w.Write(ch.b[i]);
                }
            }
            return ms.ToArray();
        }

        static bool Any(Chunk ch) { for (int i = 0; i < Words; i++) if (ch.b[i] != 0) return true; return false; }

        /// <summary>Replaces all voxels with the exported ones (solid right away, as if seen up close). Null = empty.</summary>
        public void Import(byte[] data)
        {
            Clear();
            if (data == null || data.Length < 8) return;
            using (var r = new System.IO.BinaryReader(new System.IO.MemoryStream(data)))
            {
                if (r.ReadInt32() != FormatTag) return;   // not this format: an empty room
                int chunksN = r.ReadInt32();
                if (chunksN < 0 || data.Length != 8 + chunksN * (12 + Words * 8)) return;
                var bits = new ulong[Words];
                for (int k = 0; k < chunksN; k++)
                {
                    var cc = new Vector3Int(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
                    for (int i = 0; i < Words; i++) bits[i] = r.ReadUInt64();
                    for (int i = 0; i < N; i++)
                    {
                        if ((bits[i >> 6] & (1UL << (i & 63))) == 0) continue;
                        int lx = i / (C * C), ly = i / C % C, lz = i % C;   // inverse of Idx
                        Put(new Vector3Int(cc.x * C + lx, cc.y * C + ly, cc.z * C + lz));
                    }
                }
            }
        }

        void Put(Vector3Int v)
        {
            var cc = ChunkOf(v);
            var ch = Find(cc) ?? NewChunk(cc);
            int lx = v.x - cc.x * C, ly = v.y - cc.y * C, lz = v.z - cc.z * C;
            int idx = Idx(lx, ly, lz);
            ch.n[idx] = Max; ch.q[idx] = 20;   // as if seen from 2 m
            if (!Bit(ch, idx)) SetSolid(ch, idx, lx, ly, lz, true);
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

            // collider cooking runs on worker threads, but unlimited it keeps every core busy while the room changes
            // all the time (the whole headset stutters, passthrough included): a few at once, each chunk at most twice a second
            float now = Time.unscaledTime;
            foreach (var ch in chunks.Values)
            {
                if (baking.Count >= MaxBakes) break;
                if (ch.colStale && !ch.baking && now - ch.bakedAt >= BakeEvery) { ch.bakedAt = now; StartBake(ch); }
            }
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

        static readonly bool[] mask = new bool[C * C];
        static readonly bool[] faces = new bool[C * C];   // the slice's faces before merging (the edges are read from it)
        static readonly List<Vector4> uvCell = new List<Vector4>(), uvEdge = new List<Vector4>();

        /// <summary>
        /// The chunk's visible faces, merged into as few rectangles as possible (greedy meshing): a flat wall is a few
        /// big quads instead of one per voxel - far fewer triangles to draw and to cook, also with small voxels.
        /// Lines are drawn only on real edges of the shape (where the surface bends, outward or inward), never across a flat
        /// surface: every quad carries, per side, which of its border cells end the surface there (the shader draws those).
        /// </summary>
        void Rebuild(Chunk ch)
        {
            vbuf.Clear(); tbuf.Clear(); uvCell.Clear(); uvEdge.Clear();
            Vector3Int baseV = ch.cc * C;
            var l = new int[3];
            for (int d = 0; d < 6; d++)
            {
                var o = Dir6[d];
                int ax = o.x != 0 ? 0 : o.y != 0 ? 1 : 2, ua = (ax + 1) % 3, va = (ax + 2) % 3;
                for (int sl = 0; sl < C; sl++)
                {
                    // which voxels of this slice show a face in direction d
                    for (int u = 0; u < C; u++)
                        for (int v = 0; v < C; v++)
                        {
                            l[ax] = sl; l[ua] = u; l[va] = v;
                            bool face = false;
                            if (Bit(ch, Idx(l[0], l[1], l[2])))
                            {
                                int nx = l[0] + o.x, ny = l[1] + o.y, nz = l[2] + o.z;
                                bool solid = nx >= 0 && nx < C && ny >= 0 && ny < C && nz >= 0 && nz < C
                                    ? Bit(ch, Idx(nx, ny, nz))   // inside the chunk: no lookup
                                    : Solid(new Vector3Int(baseV.x + l[0], baseV.y + l[1], baseV.z + l[2]) + o);
                                face = !solid;
                            }
                            mask[u * C + v] = face;
                        }
                    System.Array.Copy(mask, faces, mask.Length);
                    // merge: grow each free face along u, then along v while the whole row is there
                    for (int u = 0; u < C; u++)
                        for (int v = 0; v < C; v++)
                        {
                            if (!mask[u * C + v]) continue;
                            int w = 1;
                            while (u + w < C && mask[(u + w) * C + v]) w++;
                            int h = 1;
                            while (v + h < C)
                            {
                                bool row = true;
                                for (int k = 0; k < w; k++) if (!mask[(u + k) * C + v + h]) { row = false; break; }
                                if (!row) break;
                                h++;
                            }
                            for (int du = 0; du < w; du++) for (int dv = 0; dv < h; dv++) mask[(u + du) * C + v + dv] = false;
                            Quad(baseV, d, ax, ua, va, sl, u, v, w, h, Edges(baseV, o, ax, ua, va, sl, u, v, w, h));
                        }
                }
            }
            ch.mesh.Clear();
            if (vbuf.Count > 0)
            {
                ch.mesh.indexFormat = vbuf.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                ch.mesh.SetVertices(vbuf);
                ch.mesh.SetUVs(0, uvCell);
                ch.mesh.SetUVs(1, uvEdge);
                ch.mesh.SetTriangles(tbuf, 0);
                ch.mesh.RecalculateNormals();
                ch.mesh.RecalculateBounds();
            }
            ch.mf.sharedMesh = ch.mesh;
            ch.colStale = true;   // cooked by the next StartBake (one at a time per chunk)
        }

        /// <summary>Is there a face in direction o at this cell of the slice (also just outside the chunk)?</summary>
        bool FaceAt(Vector3Int baseV, Vector3Int o, int ax, int ua, int va, int sl, int uu, int vv)
        {
            if (uu >= 0 && uu < C && vv >= 0 && vv < C) return faces[uu * C + vv];
            var g = baseV;
            g[ax] += sl; g[ua] += uu; g[va] += vv;
            return Solid(g) && !Solid(g + o);
        }

        /// <summary>Per side of the quad (u-, u+, v-, v+), a bit per border cell: 1 = the surface ends there (an edge).</summary>
        Vector4 Edges(Vector3Int baseV, Vector3Int o, int ax, int ua, int va, int sl, int u, int v, int w, int h)
        {
            int um = 0, up = 0, vm = 0, vp = 0;
            for (int k = 0; k < h; k++)
            {
                if (!FaceAt(baseV, o, ax, ua, va, sl, u - 1, v + k)) um |= 1 << k;
                if (!FaceAt(baseV, o, ax, ua, va, sl, u + w, v + k)) up |= 1 << k;
            }
            for (int k = 0; k < w; k++)
            {
                if (!FaceAt(baseV, o, ax, ua, va, sl, u + k, v - 1)) vm |= 1 << k;
                if (!FaceAt(baseV, o, ax, ua, va, sl, u + k, v + h)) vp |= 1 << k;
            }
            return new Vector4(um, up, vm, vp);
        }

        /// <summary>One merged face: w x h voxels on slice sl of the chunk, facing direction d (outward winding).</summary>
        void Quad(Vector3Int baseV, int d, int ax, int ua, int va, int sl, int u, int v, int w, int h, Vector4 edges)
        {
            var o = Dir6[d];
            float plane = (baseV[ax] + sl + (o[ax] > 0 ? 1 : 0)) * V;
            Vector3 P(int uu, int vv)
            {
                var p = Vector3.zero;
                p[ax] = plane; p[ua] = (baseV[ua] + uu) * V; p[va] = (baseV[va] + vv) * V;
                return p;
            }
            Vector3 a = P(u, v), b = P(u + w, v), c = P(u + w, v + h), e = P(u, v + h);
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), o) < 0f) { var t = b; b = e; e = t; }   // outward, as the collider expects
            int n = vbuf.Count;
            vbuf.Add(a); vbuf.Add(b); vbuf.Add(c); vbuf.Add(e);
            // cell coordinates inside the quad (u along ua, v along va) and its size, for the edge lines
            Vector4 Cell(Vector3 p) => new Vector4(p[ua] / V - (baseV[ua] + u), p[va] / V - (baseV[va] + v), w, h);
            uvCell.Add(Cell(a)); uvCell.Add(Cell(b)); uvCell.Add(Cell(c)); uvCell.Add(Cell(e));   // no array per quad
            for (int k = 0; k < 4; k++) uvEdge.Add(edges);
            tbuf.Add(n); tbuf.Add(n + 1); tbuf.Add(n + 2);
            tbuf.Add(n); tbuf.Add(n + 2); tbuf.Add(n + 3);
        }
    }
}

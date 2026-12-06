using System.Collections.Generic;
using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// "Bergtal": a big low-poly mountain valley for free flight, racing, combat and capture the flag. Its layout
    /// follows the classic two-base valley of team shooters (a Valhalla-style map): a grassy valley closed in by
    /// snowy cliffs, a river from a waterfall behind one base that runs between two hills and ends in a lake at the
    /// other end, two base towers at the ends, a crashed transport on the far side between two hills with a cave
    /// running through each of them towards a base, a rock outcrop over the river, an old wall, trees and rocks. Everything is built in code (one terrain mesh, shared tree / rock meshes, static batching).
    /// Valley axis = x (bases at x = -115 / +115), the launch pad sits on the open meadow at the origin.
    /// </summary>
    public static class ValleyBuilder
    {
        // ---------------------------------------------------------------- layout (also used by the combat layout)
        public static readonly Vector3 RedBase = new Vector3(-115f, 0f, -10f);
        public static readonly Vector3 BlueBase = new Vector3(115f, 0f, -10f);
        public static readonly Vector3 SouthOutpost = new Vector3(28f, 0f, -26f);
        public static readonly Vector3 NorthOutpost = new Vector3(72f, 0f, 62f);
        /// <summary>The flag stands on top of the high central hill.</summary>
        public static readonly Vector2 HighHill = new Vector2(15f, 48f);
        static readonly Vector2 LowHill = new Vector2(-40f, 6f);
        static readonly Vector2 Lake = new Vector2(-122f, 55f);
        static readonly Vector3 WreckAt = new Vector3(0f, 0f, -58f);
        static readonly Vector2[] River =
        {
            new Vector2(146f, 64f), new Vector2(128f, 42f), new Vector2(100f, 26f), new Vector2(62f, 22f),
            new Vector2(30f, 22f), new Vector2(-5f, 24f), new Vector2(-45f, 30f), new Vector2(-80f, 42f), new Vector2(-110f, 52f)
        };
        const float WaterY = -0.7f;

        const float Xmin = -230f, Xmax = 230f, Zmin = -160f, Zmax = 160f, Step = 4f;

        public static GameObject Build()
        {
            var root = new GameObject("Valley");
            var t = root.transform;

            BuildTerrain(t);
            BuildWater(t);
            var rnd = new System.Random(1234);

            var stone = MaterialLib.LitColor(new Color(0.52f, 0.52f, 0.5f));
            var darkStone = MaterialLib.LitColor(new Color(0.36f, 0.37f, 0.38f));
            var metal = MaterialLib.LitColor(new Color(0.62f, 0.64f, 0.66f));
            var red = MaterialLib.LitColor(new Color(0.75f, 0.14f, 0.1f));
            var blue = MaterialLib.LitColor(new Color(0.14f, 0.32f, 0.8f));
            BaseTower(t, RedBase, +1f, red, metal, darkStone);
            BaseTower(t, BlueBase, -1f, blue, metal, darkStone);
            Outpost(t, SouthOutpost, stone);
            Outpost(t, NorthOutpost, stone);
            Wreck(t, WreckAt, metal, darkStone);
            var grass = MaterialLib.LitColor(new Color(0.3f, 0.48f, 0.22f));
            CaveHill(t, new Vector3(-46f, 0f, -56f), -1f, stone, darkStone, grass);   // nose cave: towards red
            CaveHill(t, new Vector3(46f, 0f, -56f), +1f, stone, darkStone, grass);    // rear cave: towards blue
            Outcrop(t, stone, grass);
            LaunchPad(t, RedBase, +1f, red);
            LaunchPad(t, BlueBase, -1f, blue);
            OldWall(t, new Vector3(-20f, 0f, 66f), stone, darkStone);
            Trees(t, rnd);
            Rocks(t, rnd, stone);
            Mountains(t, rnd);

            StaticBatchingUtility.Combine(root);
            root.SetActive(false);
            return root;
        }

        // ---------------------------------------------------------------- terrain
        static float Smooth(float a, float b, float x) { float k = Mathf.Clamp01((x - a) / (b - a)); return k * k * (3f - 2f * k); }

        static float DistRiver(Vector2 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < River.Length - 1; i++)
            {
                Vector2 a = River[i], b = River[i + 1], ab = b - a;
                float k = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                best = Mathf.Min(best, (p - (a + ab * k)).magnitude);
            }
            return best;
        }

        static float Hill(Vector2 p, Vector2 c, float r, float h)
        {
            float d = (p - c).magnitude / r;
            return d >= 1f ? 0f : h * (1f - Smooth(0f, 1f, d));
        }

        /// <summary>Ground height of the valley (also used to place things on it).</summary>
        public static float Height(float x, float z)
        {
            var p = new Vector2(x, z);
            float n = Mathf.PerlinNoise(x * 0.025f + 11.3f, z * 0.025f + 7.1f) - 0.5f;
            float n2 = Mathf.PerlinNoise(x * 0.07f + 3.7f, z * 0.07f + 1.9f) - 0.5f;
            float h = n * 3f + n2 * 1.2f;

            // canyon walls: sides and ends, rough and high, with spires
            float side = Mathf.Abs(z) - 72f, end = Mathf.Abs(x) - 140f;
            float wall = Mathf.Max(Smooth(0f, 26f, side), Smooth(0f, 30f, end));
            float rough = Mathf.PerlinNoise(x * 0.04f, z * 0.04f) * 22f + Mathf.PerlinNoise(x * 0.11f + 5f, z * 0.11f + 5f) * 8f;
            h += wall * (48f + rough);

            h += Hill(p, HighHill, 34f, 17f) + Hill(p, LowHill, 26f, 9f);
            // the two cave hills are built as rock (they have a tunnel): only a gentle rise around them
            h += Hill(p, new Vector2(-46f, -56f), 30f, 2.5f) + Hill(p, new Vector2(46f, -56f), 30f, 2.5f);

            // flat ground: launch pad + stand, bases, outposts
            h *= Mathf.Lerp(0.15f, 1f, Smooth(8f, 20f, p.magnitude));
            foreach (var b in new[] { RedBase, BlueBase, SouthOutpost, NorthOutpost, WreckAt })
                h *= Smooth(12f, 26f, (p - new Vector2(b.x, b.z)).magnitude);
            // the tunnel floors run level through the cave hills
            for (int s = -1; s <= 1; s += 2)
            {
                float dx = Mathf.Abs(x - s * 46f), dz = Mathf.Abs(z + 56f);
                if (dx < 26f && dz < 10f) h *= Mathf.Max(Smooth(4f, 10f, dz), Smooth(20f, 26f, dx));
            }

            // river bed and lake
            float dr = DistRiver(p);
            if (dr < 9f) h = Mathf.Lerp(-1.6f, h, Smooth(3f, 9f, dr));
            float dl = (p - Lake).magnitude;
            if (dl < 34f) h = Mathf.Lerp(-2.6f, h, Smooth(20f, 34f, dl));
            return h;
        }

        static void BuildTerrain(Transform t)
        {
            int nx = Mathf.RoundToInt((Xmax - Xmin) / Step), nz = Mathf.RoundToInt((Zmax - Zmin) / Step);
            var hgt = new float[nx + 1, nz + 1];
            for (int i = 0; i <= nx; i++)
                for (int j = 0; j <= nz; j++) hgt[i, j] = Height(Xmin + i * Step, Zmin + j * Step);

            // render mesh: flat-shaded triangles, one submesh per surface (grass, rock, snow, sand)
            var verts = new List<Vector3>(nx * nz * 6);
            var subs = new[] { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
            void Tri(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 nrm = Vector3.Cross(b - a, c - a).normalized;
                float y = (a.y + b.y + c.y) / 3f;
                int k = y < -0.2f ? 3 : y > 46f && nrm.y > 0.55f ? 2 : y > 62f ? 2 : nrm.y < 0.82f || y > 24f ? 1 : 0;
                int i0 = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                subs[k].Add(i0); subs[k].Add(i0 + 1); subs[k].Add(i0 + 2);
            }
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                {
                    float x0 = Xmin + i * Step, z0 = Zmin + j * Step;
                    var a = new Vector3(x0, hgt[i, j], z0);
                    var b = new Vector3(x0 + Step, hgt[i + 1, j], z0);
                    var c = new Vector3(x0, hgt[i, j + 1], z0 + Step);
                    var d = new Vector3(x0 + Step, hgt[i + 1, j + 1], z0 + Step);
                    if (((i + j) & 1) == 0) { Tri(a, c, b); Tri(b, c, d); }
                    else { Tri(a, c, d); Tri(a, d, b); }
                }
            var mesh = new Mesh { name = "ValleyTerrain", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.subMeshCount = 4;
            for (int k = 0; k < 4; k++) mesh.SetTriangles(subs[k], k);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject("Terrain");
            go.transform.SetParent(t, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = new[]
            {
                MaterialLib.LitColor(new Color(0.33f, 0.52f, 0.24f)),   // grass
                MaterialLib.LitColor(new Color(0.46f, 0.44f, 0.41f)),   // rock
                MaterialLib.LitColor(new Color(0.92f, 0.94f, 0.97f)),   // snow
                MaterialLib.LitColor(new Color(0.62f, 0.57f, 0.44f)),   // river bank / lake bed
            };
            mr.receiveShadows = true;

            // collider: the same surface with shared vertices (a third of the size)
            var cverts = new Vector3[(nx + 1) * (nz + 1)];
            for (int i = 0; i <= nx; i++)
                for (int j = 0; j <= nz; j++) cverts[i * (nz + 1) + j] = new Vector3(Xmin + i * Step, hgt[i, j], Zmin + j * Step);
            var ctris = new int[nx * nz * 6];
            int n = 0;
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                {
                    int a = i * (nz + 1) + j, b = (i + 1) * (nz + 1) + j, c = a + 1, d = b + 1;
                    ctris[n++] = a; ctris[n++] = c; ctris[n++] = b;
                    ctris[n++] = b; ctris[n++] = c; ctris[n++] = d;
                }
            var cmesh = new Mesh { name = "ValleyCollider", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, vertices = cverts, triangles = ctris };
            go.AddComponent<MeshCollider>().sharedMesh = cmesh;
        }

        static void BuildWater(Transform t)
        {
            var water = MaterialLib.LitColor(new Color(0.16f, 0.42f, 0.55f));
            // one water sheet: the ground covers it everywhere except the river bed and the lake
            var w = Prims.Make(PrimitiveType.Plane, t, new Vector3(-5f, WaterY, 30f), new Vector3(32f, 1f, 14f), water, false, "Water");
            w.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // the waterfall: steps of falling water down the cliff to the river's source, white foam at its foot
            var fall = MaterialLib.UnlitColor(new Color(0.75f, 0.88f, 0.95f));
            var foam = MaterialLib.UnlitColor(new Color(0.95f, 0.98f, 1f));
            Vector2 src = River[0];
            var dir = (River[0] - River[1]).normalized;   // into the cliff
            float top = 0f;
            for (int s = 0; s < 6; s++)
            {
                Vector2 p = src + dir * (3f + s * 3.2f);
                float y = Height(p.x, p.y);
                if (y < top) break;
                top = y;
            }
            top = Mathf.Max(top, 22f);
            float yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
            var rot = Quaternion.Euler(0f, yaw, 0f);
            var basePos = new Vector3(src.x, 0f, src.y) + new Vector3(dir.x, 0f, dir.y) * 2f;
            Prims.Make(PrimitiveType.Cube, t, basePos + Vector3.up * (top * 0.5f + WaterY), new Vector3(7f, top, 1.2f), fall, false, "Waterfall", rot);
            Prims.Make(PrimitiveType.Cylinder, t, new Vector3(src.x, WaterY + 0.15f, src.y), new Vector3(11f, 0.2f, 8f), foam, false, "Foam", rot);
        }

        // ---------------------------------------------------------------- structures
        static Vector3 OnGround(Vector3 p) => new Vector3(p.x, Height(p.x, p.z), p.z);

        /// <summary>A beacon tower: a walled lower floor with three entrances (front, both sides... rear dips in),
        /// an open upper deck on pillars, a tall beacon spire with the team colour. facing = +1 faces +x.</summary>
        static void BaseTower(Transform t, Vector3 at, float facing, Material team, Material metal, Material dark)
        {
            var g = new GameObject("Base").transform;
            g.SetParent(t, false);
            g.localPosition = OnGround(at);
            g.localRotation = Quaternion.Euler(0f, facing > 0f ? 90f : -90f, 0f);   // local +z = towards the valley centre

            Prims.Make(PrimitiveType.Cube, g, new Vector3(0, 0.25f, 0), new Vector3(22f, 0.5f, 22f), dark, true, "Floor");
            // lower walls (3 m), gaps for the entrances: front middle, both sides middle, rear ramp
            void Wall(Vector3 c, Vector3 s) => Prims.Make(PrimitiveType.Cube, g, c, s, metal, true, "Wall");
            const float H = 4f, half = 10f, gap = 5f, seg = half - gap * 0.5f;
            foreach (float sx in new[] { -1f, 1f })
            {
                Wall(new Vector3(sx * (gap * 0.5f + seg * 0.5f), H * 0.5f + 0.5f, half), new Vector3(seg, H, 0.8f));    // front
                Wall(new Vector3(sx * (gap * 0.5f + seg * 0.5f), H * 0.5f + 0.5f, -half), new Vector3(seg, H, 0.8f));   // rear
                Wall(new Vector3(sx * half, H * 0.5f + 0.5f, gap * 0.5f + seg * 0.5f), new Vector3(0.8f, H, seg));     // sides
                Wall(new Vector3(sx * half, H * 0.5f + 0.5f, -(gap * 0.5f + seg * 0.5f)), new Vector3(0.8f, H, seg));
            }
            // upper deck with a hole in the middle (you see the floor below), team-coloured rim
            float deckY = H + 0.9f;
            foreach (float sx in new[] { -1f, 1f })
            {
                Prims.Make(PrimitiveType.Cube, g, new Vector3(sx * 7f, deckY, 0), new Vector3(8f, 0.6f, 22f), dark, true, "Deck");
                Prims.Make(PrimitiveType.Cube, g, new Vector3(0, deckY, sx * 7f), new Vector3(6f, 0.6f, 8f), dark, true, "Deck");
                Prims.Make(PrimitiveType.Cube, g, new Vector3(sx * 11f, deckY + 0.6f, 0), new Vector3(0.4f, 0.6f, 22f), team, false, "Rim");
                Prims.Make(PrimitiveType.Cube, g, new Vector3(0, deckY + 0.6f, sx * 11f), new Vector3(22f, 0.6f, 0.4f), team, false, "Rim");
            }
            // the beacon: four slanted fins around a tall core, a light ring on top
            Prims.Make(PrimitiveType.Cube, g, new Vector3(0, deckY + 16f, -6f), new Vector3(2.2f, 32f, 2.2f), metal, true, "Spire");
            for (int i = 0; i < 4; i++)
            {
                var rot = Quaternion.Euler(0f, i * 90f + 45f, 0f) * Quaternion.Euler(8f, 0f, 0f);
                Prims.Make(PrimitiveType.Cube, g, new Vector3(0, deckY + 9f, -6f) + rot * new Vector3(0f, 0f, 1.8f), new Vector3(0.5f, 18f, 2.4f), dark, true, "Fin", rot);
            }
            Prims.Make(PrimitiveType.Cylinder, g, new Vector3(0, deckY + 33f, -6f), new Vector3(4.5f, 0.4f, 4.5f), team, false, "Beacon");
            // ramp from the ground to the upper deck at the rear
            Prims.Make(PrimitiveType.Cube, g, new Vector3(0, deckY * 0.5f, -16f), new Vector3(5f, 0.5f, 13f), dark, true, "Ramp",
                Quaternion.Euler(-Mathf.Atan2(deckY, 12f) * Mathf.Rad2Deg, 0f, 0f));
        }

        static void Outpost(Transform t, Vector3 at, Material stone)
        {
            var p = OnGround(at);
            Prims.Make(PrimitiveType.Cube, t, p + new Vector3(0, 0.2f, 0), new Vector3(12f, 0.4f, 12f), stone, true, "Outpost");
            for (int i = 0; i < 4; i++)
            {
                float a = i * 90f + 45f;
                var o = Quaternion.Euler(0f, a, 0f) * new Vector3(0f, 0f, 7.5f);
                Prims.Make(PrimitiveType.Cube, t, p + o + Vector3.up * 2.5f, new Vector3(1.4f, 5f, 1.4f), stone, true, "Pillar");
            }
        }

        /// <summary>A crashed transport between the bases: hull halves, a wing and a tail, sunk into the ground.</summary>
        static void Wreck(Transform t, Vector3 at, Material metal, Material dark)
        {
            var g = new GameObject("Wreck").transform;
            g.SetParent(t, false);
            g.localPosition = OnGround(at) + Vector3.down * 0.8f;
            g.localRotation = Quaternion.Euler(0f, 96f, 0f);   // lying along the valley, between the two caves
            Prims.Make(PrimitiveType.Cube, g, new Vector3(0, 2.2f, 0), new Vector3(5.5f, 4.5f, 14f), metal, true, "Hull", Quaternion.Euler(-6f, 0f, 9f));
            Prims.Make(PrimitiveType.Cube, g, new Vector3(1.5f, 1.8f, -11f), new Vector3(5f, 3.8f, 7f), metal, true, "Hull", Quaternion.Euler(10f, 18f, -14f));
            Prims.Make(PrimitiveType.Cube, g, new Vector3(-6f, 2.4f, 2f), new Vector3(9f, 0.5f, 4f), dark, true, "Wing", Quaternion.Euler(0f, 0f, -12f));
            Prims.Make(PrimitiveType.Cube, g, new Vector3(1.8f, 5.5f, -14f), new Vector3(0.5f, 5f, 3.5f), dark, true, "Tail", Quaternion.Euler(0f, 0f, -20f));
            Prims.Make(PrimitiveType.Cube, g, new Vector3(0, 4.8f, 3f), new Vector3(4f, 0.6f, 6f), dark, true, "Roof", Quaternion.Euler(-6f, 0f, 9f));
        }

        /// <summary>
        /// A hill of rough rock with a cave running straight through it along x (from the wreck towards a base):
        /// two side ridges, a roof of slabs, slopes over the ends, grass on top. dir = -1: the tunnel leads to -x.
        /// </summary>
        static void CaveHill(Transform t, Vector3 at, float dir, Material stone, Material dark, Material grass)
        {
            var g = new GameObject("CaveHill").transform;
            g.SetParent(t, false);
            g.localPosition = OnGround(at) + Vector3.down * 0.3f;
            const float L = 40f, W = 8f, Ht = 7f;   // tunnel length, width, height
            for (int s = -1; s <= 1; s += 2)
            {
                // side ridges: a low inner wall and a big sloped outer block
                Prims.Make(PrimitiveType.Cube, g, new Vector3(0f, Ht * 0.5f, s * (W * 0.5f + 2f)), new Vector3(L, Ht, 4f), dark, true, "TunnelWall");
                Prims.Make(PrimitiveType.Cube, g, new Vector3(0f, 4.5f, s * (W * 0.5f + 9f)), new Vector3(L + 4f, 12f, 12f), stone, true, "Ridge",
                    Quaternion.Euler(s * 14f, 0f, 0f));
                Prims.Make(PrimitiveType.Cube, g, new Vector3(s * 3f, 1.5f, s * (W * 0.5f + 18f)), new Vector3(L - 6f, 6f, 10f), stone, true, "Slope",
                    Quaternion.Euler(s * 30f, s * 6f, 0f));
            }
            // roof: thick slabs, a grassy cap with a lumpy top
            Prims.Make(PrimitiveType.Cube, g, new Vector3(0f, Ht + 2f, 0f), new Vector3(L, 4f, W + 10f), stone, true, "Roof");
            Prims.Make(PrimitiveType.Cube, g, new Vector3(-4f, Ht + 4.6f, 0f), new Vector3(L - 10f, 2.4f, W + 14f), grass, true, "Cap", Quaternion.Euler(0f, 4f, 2f));
            Prims.Make(PrimitiveType.Cube, g, new Vector3(6f, Ht + 6.4f, -2f), new Vector3(16f, 2.4f, 12f), grass, true, "Cap", Quaternion.Euler(3f, -12f, -4f));
            // the ends: slanted blocks over the tunnel mouths, so the hill does not end in a wall
            for (int e = -1; e <= 1; e += 2)
                Prims.Make(PrimitiveType.Cube, g, new Vector3(e * (L * 0.5f + 2f), Ht + 1f, 0f), new Vector3(6f, 4f, W + 22f), stone, true, "Mouth",
                    Quaternion.Euler(0f, 0f, e * -32f));
            // a few loose boulders at the tunnel mouths
            Prims.Make(PrimitiveType.Cube, g, new Vector3(dir * (L * 0.5f + 5f), 1f, W * 0.5f + 3f), new Vector3(3f, 2.5f, 3f), stone, true, "Boulder", Quaternion.Euler(10f, 30f, 5f));
            Prims.Make(PrimitiveType.Cube, g, new Vector3(-dir * (L * 0.5f + 4f), 0.8f, -(W * 0.5f + 3f)), new Vector3(2.5f, 2f, 2.5f), stone, true, "Boulder", Quaternion.Euler(-8f, 15f, 12f));
        }

        /// <summary>The rock outcrop the river passes under, in front of the waterfall base.</summary>
        static void Outcrop(Transform t, Material stone, Material grass)
        {
            var c = new Vector2(100f, 26f);
            var p = new Vector3(c.x, 0f, c.y);
            float yaw = Mathf.Atan2(River[2].x - River[3].x, River[2].y - River[3].y) * Mathf.Rad2Deg + 90f;   // across the river
            var rot = Quaternion.Euler(0f, yaw, 0f);
            Prims.Make(PrimitiveType.Cube, t, p + rot * new Vector3(-9f, 3f, 0f), new Vector3(6f, 8f, 9f), stone, true, "OutcropLeg", rot * Quaternion.Euler(0f, 0f, 8f));
            Prims.Make(PrimitiveType.Cube, t, p + rot * new Vector3(9f, 3f, 0f), new Vector3(6f, 8f, 9f), stone, true, "OutcropLeg", rot * Quaternion.Euler(0f, 0f, -8f));
            Prims.Make(PrimitiveType.Cube, t, p + new Vector3(0f, 7.5f, 0f), new Vector3(26f, 3f, 11f), stone, true, "Outcrop", rot * Quaternion.Euler(0f, 0f, 2f));
            Prims.Make(PrimitiveType.Cube, t, p + new Vector3(0f, 9.2f, 0f), new Vector3(22f, 1f, 9f), grass, true, "OutcropTop", rot);
        }

        /// <summary>The launch pad in front of a base (a slanted plate with team-coloured chevrons).</summary>
        static void LaunchPad(Transform t, Vector3 basePos, float facing, Material team)
        {
            var p = OnGround(basePos + new Vector3(facing * 17f, 0f, 0f));
            var rot = Quaternion.Euler(0f, facing > 0f ? 90f : -90f, 0f);
            var glow = MaterialLib.UnlitColor(facing > 0f ? new Color(1f, 0.35f, 0.25f) : new Color(0.35f, 0.6f, 1f));
            Prims.Make(PrimitiveType.Cube, t, p + Vector3.up * 0.5f, new Vector3(6f, 1f, 6f), team, true, "LaunchPad", rot * Quaternion.Euler(-12f, 0f, 0f));
            for (int i = 0; i < 3; i++)
                Prims.Make(PrimitiveType.Cube, t, p + rot * new Vector3(0f, 1.15f + i * 0.25f, -1.6f + i * 1.6f), new Vector3(3.6f, 0.08f, 0.5f), glow, false, "Chevron",
                    rot * Quaternion.Euler(-12f, 0f, 0f));
        }

        /// <summary>An old wall across part of the valley: tall blocks with gaps to fly through.</summary>
        static void OldWall(Transform t, Vector3 at, Material stone, Material dark)
        {
            for (int i = 0; i < 7; i++)
            {
                if (i == 2 || i == 5) continue;   // the gaps
                var p = OnGround(at + new Vector3(i * 7f - 21f, 0f, i * 0.8f));
                float h = 10f + (i % 3) * 2.5f;
                Prims.Make(PrimitiveType.Cube, t, p + Vector3.up * (h * 0.5f - 0.5f), new Vector3(6.6f, h, 3f), stone, true, "WallBlock");
                Prims.Make(PrimitiveType.Cube, t, p + Vector3.up * (h - 0.2f), new Vector3(7.2f, 0.8f, 3.6f), dark, false, "WallCap");
            }
            var bridgeAt = OnGround(at + new Vector3(0f, 0f, 1.6f));
            Prims.Make(PrimitiveType.Cube, t, bridgeAt + Vector3.up * 11.5f, new Vector3(36f, 1.2f, 3.2f), dark, true, "WallTop");
        }

        // ---------------------------------------------------------------- nature
        static bool Free(Vector2 p)
        {
            if (Mathf.Abs(p.y) > 74f || Mathf.Abs(p.x) > 140f) return false;                 // not on the cliffs
            if (p.magnitude < 22f || DistRiver(p) < 11f || (p - Lake).magnitude < 36f) return false;
            foreach (var b in new[] { RedBase, BlueBase, SouthOutpost, NorthOutpost })
                if ((p - new Vector2(b.x, b.z)).magnitude < 24f) return false;
            if ((p - HighHill).magnitude < 12f) return false;                                // the flag stands up there
            if (Mathf.Abs(p.y + 56f) < 26f && Mathf.Abs(Mathf.Abs(p.x) - 46f) < 30f) return false;   // the cave hills
            if ((p - new Vector2(WreckAt.x, WreckAt.z)).magnitude < 20f) return false;
            if ((p - new Vector2(100f, 26f)).magnitude < 16f) return false;                   // the outcrop
            return true;
        }

        static Mesh coneMesh, rockMesh;

        static Mesh Cone()
        {
            if (coneMesh != null) return coneMesh;
            const int n = 7;
            var v = new List<Vector3>(); var tr = new List<int>();
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.PI * 2f / n, a1 = (i + 1) * Mathf.PI * 2f / n;
                var p0 = new Vector3(Mathf.Cos(a0) * 0.5f, 0f, Mathf.Sin(a0) * 0.5f);
                var p1 = new Vector3(Mathf.Cos(a1) * 0.5f, 0f, Mathf.Sin(a1) * 0.5f);
                int k = v.Count;
                v.Add(p0); v.Add(new Vector3(0f, 1f, 0f)); v.Add(p1);
                tr.Add(k); tr.Add(k + 1); tr.Add(k + 2);
                k = v.Count;
                v.Add(p0); v.Add(p1); v.Add(Vector3.zero);
                tr.Add(k); tr.Add(k + 1); tr.Add(k + 2);
            }
            coneMesh = new Mesh { name = "LowPolyCone" };
            coneMesh.SetVertices(v); coneMesh.SetTriangles(tr, 0);
            coneMesh.RecalculateNormals(); coneMesh.RecalculateBounds();
            return coneMesh;
        }

        static Mesh Rock()
        {
            if (rockMesh != null) return rockMesh;
            // a jittered octahedron, flat shaded
            var r = new System.Random(7);
            Vector3 J(Vector3 p) => p * (0.8f + (float)r.NextDouble() * 0.4f);
            var pts = new[] { J(Vector3.right), J(Vector3.left), J(Vector3.up * 0.7f), J(Vector3.down * 0.3f), J(Vector3.forward), J(Vector3.back) };
            int[] f = { 0, 2, 4, 4, 2, 1, 1, 2, 5, 5, 2, 0, 0, 4, 3, 4, 1, 3, 1, 5, 3, 5, 0, 3 };
            var v = new List<Vector3>(); var tr = new List<int>();
            for (int i = 0; i < f.Length; i += 3)
            {
                int k = v.Count;
                v.Add(pts[f[i]]); v.Add(pts[f[i + 1]]); v.Add(pts[f[i + 2]]);
                tr.Add(k); tr.Add(k + 1); tr.Add(k + 2);
            }
            rockMesh = new Mesh { name = "LowPolyRock" };
            rockMesh.SetVertices(v); rockMesh.SetTriangles(tr, 0);
            rockMesh.RecalculateNormals(); rockMesh.RecalculateBounds();
            return rockMesh;
        }

        static GameObject MeshObj(Transform t, string name, Mesh m, Material mat, Vector3 pos, Vector3 scale, Quaternion rot, bool collider)
        {
            var go = new GameObject(name);
            go.transform.SetParent(t, false);
            go.transform.localPosition = pos; go.transform.localRotation = rot; go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = m;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            if (collider) go.AddComponent<MeshCollider>().sharedMesh = m;   // non-convex static collider, scaled with the object
            return go;
        }

        static void Trees(Transform t, System.Random rnd)
        {
            var trunk = MaterialLib.LitColor(new Color(0.33f, 0.23f, 0.15f));
            Material[] needles = { MaterialLib.LitColor(new Color(0.13f, 0.33f, 0.2f)), MaterialLib.LitColor(new Color(0.17f, 0.4f, 0.22f)) };
            var cone = Cone();
            int placed = 0;
            for (int tries = 0; tries < 900 && placed < 110; tries++)
            {
                var p = new Vector2((float)rnd.NextDouble() * 280f - 140f, (float)rnd.NextDouble() * 148f - 74f);
                // groves: denser on the valley sides, sparse in the middle
                if (Mathf.Abs(p.y) < 40f && rnd.NextDouble() < 0.65) continue;
                if (!Free(p)) continue;
                float y = Height(p.x, p.y);
                if (y < 0f || y > 14f) continue;
                float h = 7f + (float)rnd.NextDouble() * 9f;
                var at = new Vector3(p.x, y, p.y);
                Prims.Make(PrimitiveType.Cylinder, t, at + Vector3.up * (h * 0.15f), new Vector3(0.6f, h * 0.15f, 0.6f), trunk, true, "Trunk");
                var mat = needles[rnd.Next(needles.Length)];
                MeshObj(t, "Pine", cone, mat, at + Vector3.up * (h * 0.2f), new Vector3(h * 0.45f, h * 0.55f, h * 0.45f), Quaternion.Euler(0f, rnd.Next(360), 0f), true);
                MeshObj(t, "Pine", cone, mat, at + Vector3.up * (h * 0.5f), new Vector3(h * 0.32f, h * 0.5f, h * 0.32f), Quaternion.Euler(0f, rnd.Next(360), 0f), false);
                placed++;
            }
        }

        static void Rocks(Transform t, System.Random rnd, Material stone)
        {
            var rock = Rock();
            int placed = 0;
            for (int tries = 0; tries < 600 && placed < 55; tries++)
            {
                var p = new Vector2((float)rnd.NextDouble() * 290f - 145f, (float)rnd.NextDouble() * 160f - 80f);
                if (!Free(p) && Mathf.Abs(p.y) < 74f) continue;
                if (p.magnitude < 22f) continue;
                float s = 1.5f + (float)rnd.NextDouble() * (Mathf.Abs(p.y) > 60f ? 7f : 3.5f);
                var at = new Vector3(p.x, Height(p.x, p.y) - s * 0.15f, p.y);
                MeshObj(t, "Rock", rock, stone, at, new Vector3(s * 1.3f, s, s), Quaternion.Euler(0f, rnd.Next(360), 0f), true);
                placed++;
            }
        }

        /// <summary>Snowy peaks far behind the canyon walls (no colliders, nobody flies there).</summary>
        static void Mountains(Transform t, System.Random rnd)
        {
            var rockM = MaterialLib.LitColor(new Color(0.42f, 0.43f, 0.47f));
            var snow = MaterialLib.LitColor(new Color(0.93f, 0.95f, 0.98f));
            var cone = Cone();
            for (int i = 0; i < 22; i++)
            {
                float a = i / 22f * Mathf.PI * 2f + (float)rnd.NextDouble() * 0.2f;
                float r = 330f + (float)rnd.NextDouble() * 90f;
                var p = new Vector3(Mathf.Cos(a) * r * 1.2f, -10f, Mathf.Sin(a) * r);
                float h = 110f + (float)rnd.NextDouble() * 120f, w = h * (1.1f + (float)rnd.NextDouble() * 0.6f);
                var rot = Quaternion.Euler(0f, rnd.Next(360), 0f);
                MeshObj(t, "Mountain", cone, rockM, p, new Vector3(w, h, w), rot, false);
                MeshObj(t, "Snowcap", cone, snow, p + Vector3.up * h * 0.62f, new Vector3(w * 0.39f, h * 0.39f, w * 0.39f), rot, false);
            }
        }
    }
}

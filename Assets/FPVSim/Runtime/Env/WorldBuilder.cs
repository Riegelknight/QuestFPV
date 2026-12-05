using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// The virtual worlds besides the arena, built from primitives (no assets, static-batched, few
    /// materials -> cheap on Quest). They are built at real scale for a 5" quad; the player stands
    /// in them as a giant (the rig is scaled up), so from outside they look like a miniature.
    /// The middle around the origin stays open: that is where the player and the launch pad are.
    /// </summary>
    public static class WorldBuilder
    {
        /// <summary>World ids in menu order.</summary>
        public static readonly string[] Ids = { "room", "city", "jungle", "arena", "valley" };

        public static string Name(string id)
        {
            switch (id)
            {
                case "room": return "Mixed Reality";
                case "city": return "Stadt";
                case "jungle": return "Dschungel";
                case "valley": return "Bergtal";
                default: return "Arena";
            }
        }

        // ------------------------------------------------------------------ city
        public static GameObject BuildCity()
        {
            var root = new GameObject("City");
            var t = root.transform;
            var rng = new System.Random(42);
            var asphalt = MaterialLib.LitColor(new Color(0.22f, 0.23f, 0.25f));
            var walk = MaterialLib.LitColor(new Color(0.55f, 0.55f, 0.52f));
            var grass = MaterialLib.LitColor(new Color(0.25f, 0.5f, 0.22f));
            var leaf = MaterialLib.LitColor(new Color(0.16f, 0.4f, 0.15f));
            var trunk = MaterialLib.LitColor(new Color(0.35f, 0.24f, 0.15f));
            var glass = MaterialLib.LitColor(new Color(0.25f, 0.35f, 0.45f));
            var lineMat = MaterialLib.LitColor(new Color(0.9f, 0.85f, 0.4f));
            Color[] facade = { new Color(0.85f, 0.8f, 0.7f), new Color(0.7f, 0.42f, 0.32f), new Color(0.6f, 0.65f, 0.7f),
                               new Color(0.9f, 0.9f, 0.88f), new Color(0.45f, 0.5f, 0.55f), new Color(0.82f, 0.62f, 0.4f) };

            Prims.Make(PrimitiveType.Plane, t, Vector3.zero, new Vector3(40, 1, 40), asphalt, true, "Ground").GetComponent<Renderer>().receiveShadows = true;
            // central plaza with a small park: where you stand
            Prims.Make(PrimitiveType.Cube, t, new Vector3(0, 0.05f, 0), new Vector3(46, 0.1f, 46), walk, true, "Plaza");
            Prims.Make(PrimitiveType.Cube, t, new Vector3(0, 0.12f, 14), new Vector3(30, 0.12f, 12), grass, true, "Park");
            for (int i = 0; i < 7; i++)
                Tree(t, new Vector3(-13 + i * 4.3f, 0.1f, 14 + (i % 2 == 0 ? -3 : 3)), 5f + (float)rng.NextDouble() * 3f, trunk, leaf);
            // fountain
            Prims.Make(PrimitiveType.Cylinder, t, new Vector3(0, 0.4f, -8), new Vector3(5, 0.4f, 5), walk, true, "Fountain");
            Prims.Make(PrimitiveType.Cylinder, t, new Vector3(0, 1.6f, -8), new Vector3(0.8f, 1.6f, 0.8f), walk, true, "FountainPole");

            const float block = 30f, street = 14f, pitch = block + street;
            for (int bx = -3; bx <= 3; bx++)
                for (int bz = -3; bz <= 3; bz++)
                {
                    if (Mathf.Abs(bx) <= 0 && Mathf.Abs(bz) <= 0) continue;   // plaza
                    var c = new Vector3(bx * pitch, 0f, bz * pitch);
                    Prims.Make(PrimitiveType.Cube, t, c + new Vector3(0, 0.08f, 0), new Vector3(block + 3f, 0.16f, block + 3f), walk, true, "Sidewalk");
                    // 1-4 buildings per block
                    int n = 1 + rng.Next(4);
                    for (int k = 0; k < n; k++)
                    {
                        float w = n == 1 ? block - 4f : (block - 6f) * 0.5f;
                        float d = n <= 2 ? block - 4f : (block - 6f) * 0.5f;
                        float ox = n == 1 ? 0f : (k % 2 == 0 ? -1f : 1f) * (w * 0.5f + 1f);
                        float oz = n <= 2 ? 0f : (k < 2 ? -1f : 1f) * (d * 0.5f + 1f);
                        float dist = c.magnitude;
                        float h = 8f + (float)rng.NextDouble() * (dist < 70f ? 22f : 48f);   // towers towards the outside
                        var mat = MaterialLib.LitColor(facade[rng.Next(facade.Length)]);
                        var bp = c + new Vector3(ox, h * 0.5f, oz);
                        Prims.Make(PrimitiveType.Cube, t, bp, new Vector3(w, h, d), mat, true, "Building");
                        // window bands
                        for (float y = 4f; y < h - 2f; y += 4f)
                            Prims.Make(PrimitiveType.Cube, t, c + new Vector3(ox, y, oz), new Vector3(w + 0.1f, 1.2f, d + 0.1f), glass, false, "Windows");
                        // rooftop box
                        if (rng.NextDouble() > 0.5)
                            Prims.Make(PrimitiveType.Cube, t, c + new Vector3(ox, h + 1.2f, oz), new Vector3(w * 0.3f, 2.4f, d * 0.3f), walk, true, "Roof");
                    }
                }
            // street markings along the two main avenues
            for (int i = -9; i <= 9; i++)
            {
                Prims.Make(PrimitiveType.Cube, t, new Vector3(pitch * 0.5f, 0.02f, i * 9f), new Vector3(0.3f, 0.02f, 4f), lineMat, false, "Line");
                Prims.Make(PrimitiveType.Cube, t, new Vector3(i * 9f, 0.02f, pitch * 0.5f), new Vector3(4f, 0.02f, 0.3f), lineMat, false, "Line");
            }
            // a pedestrian bridge between two blocks: something to dive under
            Prims.Make(PrimitiveType.Cube, t, new Vector3(pitch * 0.5f, 7f, pitch), new Vector3(street + 4f, 0.8f, 3f), walk, true, "Bridge");
            StaticBatchingUtility.Combine(root);
            root.SetActive(false);
            return root;
        }

        // ------------------------------------------------------------------ jungle
        public static GameObject BuildJungle()
        {
            var root = new GameObject("Jungle");
            var t = root.transform;
            var rng = new System.Random(7);
            var ground = MaterialLib.LitColor(new Color(0.22f, 0.32f, 0.14f));
            var water = MaterialLib.LitColor(new Color(0.15f, 0.35f, 0.45f));
            var trunk = MaterialLib.LitColor(new Color(0.32f, 0.22f, 0.13f));
            var stone = MaterialLib.LitColor(new Color(0.48f, 0.47f, 0.42f));
            var moss = MaterialLib.LitColor(new Color(0.3f, 0.42f, 0.22f));
            Material[] leaves = { MaterialLib.LitColor(new Color(0.12f, 0.36f, 0.12f)), MaterialLib.LitColor(new Color(0.18f, 0.45f, 0.14f)),
                                  MaterialLib.LitColor(new Color(0.1f, 0.3f, 0.16f)) };

            Prims.Make(PrimitiveType.Plane, t, Vector3.zero, new Vector3(40, 1, 40), ground, true, "Ground").GetComponent<Renderer>().receiveShadows = true;
            // clearing in the middle (where you stand)
            Prims.Make(PrimitiveType.Cylinder, t, new Vector3(0, 0.03f, 0), new Vector3(36, 0.03f, 36), moss, true, "Clearing");

            // river: a winding band of water segments
            Vector3 prev = new Vector3(-180f, 0.04f, 40f);
            for (int i = 1; i <= 24; i++)
            {
                var p = new Vector3(-180f + i * 15f, 0.04f, 40f + Mathf.Sin(i * 0.55f) * 28f);
                var mid = (prev + p) * 0.5f;
                float ang = Mathf.Atan2(p.x - prev.x, p.z - prev.z) * Mathf.Rad2Deg;
                Prims.Make(PrimitiveType.Cube, t, mid, new Vector3(12f, 0.05f, (p - prev).magnitude + 4f), water, false, "River", Quaternion.Euler(0, ang, 0));
                prev = p;
            }

            // temple ruin: stepped pyramid with a gap through the top
            var temple = new Vector3(-55f, 0f, -60f);
            for (int s = 0; s < 5; s++)
            {
                float w = 30f - s * 5.5f, h = 3.2f;
                Prims.Make(PrimitiveType.Cube, t, temple + new Vector3(0, s * h + h * 0.5f, 0), new Vector3(w, h, w), stone, true, "Temple");
            }
            Prims.Make(PrimitiveType.Cube, t, temple + new Vector3(-3.5f, 19f, 0), new Vector3(2f, 6f, 7f), stone, true, "TemplePillar");
            Prims.Make(PrimitiveType.Cube, t, temple + new Vector3(3.5f, 19f, 0), new Vector3(2f, 6f, 7f), stone, true, "TemplePillar");
            Prims.Make(PrimitiveType.Cube, t, temple + new Vector3(0, 22.8f, 0), new Vector3(9f, 1.6f, 7f), stone, true, "TempleLintel");
            // fallen stone arches in the jungle
            for (int i = 0; i < 4; i++)
            {
                float a = i * 1.6f + 0.4f;
                var c = new Vector3(Mathf.Cos(a) * 70f, 0f, Mathf.Sin(a) * 70f);
                float yaw = a * Mathf.Rad2Deg;
                var rot = Quaternion.Euler(0, yaw, 0);
                Prims.Make(PrimitiveType.Cube, t, c + rot * new Vector3(-4f, 4f, 0), new Vector3(1.6f, 8f, 1.6f), stone, true, "Arch", rot);
                Prims.Make(PrimitiveType.Cube, t, c + rot * new Vector3(4f, 4f, 0), new Vector3(1.6f, 8f, 1.6f), stone, true, "Arch", rot);
                Prims.Make(PrimitiveType.Cube, t, c + rot * new Vector3(0, 8.6f, 0), new Vector3(9.6f, 1.4f, 1.8f), stone, true, "Arch", rot);
            }
            // rocks
            for (int i = 0; i < 18; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = 30f + (float)rng.NextDouble() * 120f;
                float sz = 2f + (float)rng.NextDouble() * 5f;
                Prims.Make(PrimitiveType.Sphere, t, new Vector3(Mathf.Cos(a) * r, sz * 0.25f, Mathf.Sin(a) * r), new Vector3(sz * 1.3f, sz * 0.7f, sz), stone, true, "Rock");
            }
            // trees: dense outside the clearing, giant trunks to weave through
            for (int i = 0; i < 140; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = 24f + (float)rng.NextDouble() * 160f;
                var p = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                if (Mathf.Abs(p.z - (40f + Mathf.Sin((p.x + 180f) / 15f * 0.55f) * 28f)) < 9f) continue;   // keep the river free
                if ((p - temple).magnitude < 20f) continue;
                float h = 10f + (float)rng.NextDouble() * 18f;
                Tree(t, p, h, trunk, leaves[rng.Next(leaves.Length)]);
            }
            // fallen logs
            for (int i = 0; i < 6; i++)
            {
                float a = i * 1.05f, r = 40f + i * 12f;
                Prims.Make(PrimitiveType.Cylinder, t, new Vector3(Mathf.Cos(a) * r, 0.8f, Mathf.Sin(a) * r), new Vector3(1.4f, 7f, 1.4f), trunk, true, "Log",
                    Quaternion.Euler(90f, a * 60f, 0f));
            }
            StaticBatchingUtility.Combine(root);
            root.SetActive(false);
            return root;
        }

        static void Tree(Transform t, Vector3 p, float h, Material trunk, Material leaf)
        {
            float tw = Mathf.Max(0.4f, h * 0.06f);
            Prims.Make(PrimitiveType.Cylinder, t, p + new Vector3(0, h * 0.35f, 0), new Vector3(tw, h * 0.35f, tw), trunk, true, "Trunk");
            Prims.Make(PrimitiveType.Sphere, t, p + new Vector3(0, h * 0.75f, 0), new Vector3(h * 0.55f, h * 0.4f, h * 0.55f), leaf, false, "Crown");
            Prims.Make(PrimitiveType.Sphere, t, p + new Vector3(h * 0.12f, h * 0.95f, -h * 0.08f), new Vector3(h * 0.38f, h * 0.3f, h * 0.38f), leaf, false, "Crown");
        }
    }
}

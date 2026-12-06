using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Procedural VR race arena (no external assets needed, all static, few materials ->
    /// cheap on Quest): grid ground, a "bando" parking deck, pillars, containers, a tower, trees.
    /// </summary>
    public static class ArenaBuilder
    {
        public static GameObject Build()
        {
            var root = new GameObject("Arena");
            var t = root.transform;

            var concrete = MaterialLib.LitColor(new Color(0.55f, 0.55f, 0.53f));
            var darkConcrete = MaterialLib.LitColor(new Color(0.38f, 0.38f, 0.37f));
            var rust = MaterialLib.LitColor(new Color(0.55f, 0.27f, 0.15f));
            var blue = MaterialLib.LitColor(new Color(0.15f, 0.3f, 0.6f));
            var green = MaterialLib.LitColor(new Color(0.2f, 0.45f, 0.2f));
            var leaf = MaterialLib.LitColor(new Color(0.16f, 0.38f, 0.14f));
            var trunk = MaterialLib.LitColor(new Color(0.35f, 0.24f, 0.15f));
            var white = MaterialLib.LitColor(new Color(0.9f, 0.9f, 0.9f));
            var orange = MaterialLib.LitColor(new Color(1f, 0.45f, 0.05f));

            // ground: 400 x 400 m with procedural grid
            var ground = Prims.Make(PrimitiveType.Plane, t, Vector3.zero, new Vector3(40, 1, 40), MaterialLib.Grid, true, "Ground");
            ground.GetComponent<Renderer>().receiveShadows = true;


            // parking deck "bando" at (22, 0, 62): 24 x 16 m, deck top at 3.5 m
            var deck = new GameObject("Bando").transform;
            deck.SetParent(t, false);
            deck.localPosition = new Vector3(22, 0, 62);
            deck.localRotation = Quaternion.Euler(0, 60, 0);
            Prims.Make(PrimitiveType.Cube, deck, new Vector3(0, 3.25f, 0), new Vector3(24, 0.5f, 16), concrete, true, "Deck");
            for (int ix = -2; ix <= 2; ix++)
                for (int iz = -1; iz <= 1; iz++)
                    Prims.Make(PrimitiveType.Cube, deck, new Vector3(ix * 5.5f, 1.5f, iz * 7f), new Vector3(0.6f, 3f, 0.6f), darkConcrete, true, "Pillar");
            // walls with window gaps on the deck
            for (int i = -2; i <= 2; i++)
            {
                if (i == 0) continue;
                Prims.Make(PrimitiveType.Cube, deck, new Vector3(i * 5f, 5f, -7.8f), new Vector3(3.2f, 3f, 0.3f), darkConcrete, true, "Wall");
                Prims.Make(PrimitiveType.Cube, deck, new Vector3(i * 5f, 5f, 7.8f), new Vector3(3.2f, 3f, 0.3f), darkConcrete, true, "Wall");
            }
            Prims.Make(PrimitiveType.Cube, deck, new Vector3(0, 6.75f, 0), new Vector3(24, 0.4f, 16), concrete, true, "Roof");
            // ramp up to the deck
            Prims.Make(PrimitiveType.Cube, deck, new Vector3(-15.5f, 1.6f, 0), new Vector3(9f, 0.4f, 5f), concrete, true, "Ramp",
                Quaternion.Euler(0, 0, 21f));

            // tower at (62, 0, 22)
            Prims.Make(PrimitiveType.Cube, t, new Vector3(62, 12.5f, 22), new Vector3(4, 25, 4), white, true, "Tower");
            for (int i = 0; i < 5; i++)
                Prims.Make(PrimitiveType.Cube, t, new Vector3(62, 3 + i * 5f, 22), new Vector3(4.3f, 0.4f, 4.3f), orange, true, "TowerBand");

            // container yard
            Color[] cc = { new Color(0.6f, 0.15f, 0.12f), new Color(0.15f, 0.3f, 0.6f), new Color(0.2f, 0.45f, 0.2f), new Color(0.75f, 0.6f, 0.1f) };
            var rng = new System.Random(7);
            for (int i = 0; i < 9; i++)
            {
                var pos = new Vector3(30 + (i % 3) * 3.2f, 1.3f, -28 + (i / 3) * 7f);
                Prims.Make(PrimitiveType.Cube, t, pos, new Vector3(2.5f, 2.6f, 6f), MaterialLib.LitColor(cc[rng.Next(cc.Length)]), true, "Container");
                if (rng.NextDouble() > 0.5)
                    Prims.Make(PrimitiveType.Cube, t, pos + new Vector3(0, 2.6f, 0), new Vector3(2.5f, 2.6f, 6f), MaterialLib.LitColor(cc[rng.Next(cc.Length)]), true, "Container");
            }

            // pillar slalom along the start straight
            for (int i = 0; i < 6; i++)
                Prims.Make(PrimitiveType.Cylinder, t, new Vector3((i % 2 == 0 ? -4f : 4f), 3f, 14 + i * 4.5f), new Vector3(0.8f, 3f, 0.8f), rust, true, "SlalomPole");

            // dive: a low bridge
            Prims.Make(PrimitiveType.Cube, t, new Vector3(28, 2.2f, -16), new Vector3(10, 0.4f, 3), blue, true, "Bridge");
            Prims.Make(PrimitiveType.Cube, t, new Vector3(23.2f, 1.0f, -16), new Vector3(0.4f, 2f, 3), blue, true);
            Prims.Make(PrimitiveType.Cube, t, new Vector3(32.8f, 1.0f, -16), new Vector3(0.4f, 2f, 3), blue, true);

            // trees ring
            for (int i = 0; i < 46; i++)
            {
                float a = i / 46f * Mathf.PI * 2f;
                float r = 95f + (float)rng.NextDouble() * 30f;
                var p = new Vector3(Mathf.Cos(a) * r + 20f, 0, Mathf.Sin(a) * r + 20f);
                float h = 6f + (float)rng.NextDouble() * 8f;
                Prims.Make(PrimitiveType.Cylinder, t, p + new Vector3(0, h * 0.3f, 0), new Vector3(0.5f, h * 0.3f, 0.5f), trunk, true, "Trunk");
                Prims.Make(PrimitiveType.Sphere, t, p + new Vector3(0, h * 0.75f, 0), new Vector3(h * 0.55f, h * 0.6f, h * 0.55f), leaf, false, "Crown");
            }
            // a few trees inside the field
            Vector3[] inner = { new Vector3(-20, 0, 30), new Vector3(-26, 0, 8), new Vector3(10, 0, -40), new Vector3(70, 0, 55) };
            foreach (var p in inner)
            {
                Prims.Make(PrimitiveType.Cylinder, t, p + new Vector3(0, 2.5f, 0), new Vector3(0.6f, 2.5f, 0.6f), trunk, true, "Trunk");
                Prims.Make(PrimitiveType.Sphere, t, p + new Vector3(0, 7f, 0), new Vector3(6f, 6f, 6f), green, true, "Crown");
            }

            // static batching: combine everything (huge draw-call win on Quest)
            StaticBatchingUtility.Combine(root);
            return root;
        }
    }
}

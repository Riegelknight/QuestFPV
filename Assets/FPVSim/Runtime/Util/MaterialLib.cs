using System.Collections.Generic;
using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Central material cache. Base materials are created by the editor setup in
    /// Assets/FPVSim/Resources/FPV so their shaders are guaranteed to be in the build.
    /// Colour variants are cached so the SRP batcher can batch them.
    /// </summary>
    public static class MaterialLib
    {
        static Material lit, unlit, transparent, mrSurface, uiOverlay, grid, skybox, additive, stereoScreen, blueprint, voxelBlueprint, xray, smoke;
        static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();

        static Material Load(ref Material slot, string name, string fallbackShader)
        {
            if (slot != null) return slot;
            slot = Resources.Load<Material>("FPV/" + name);
            if (slot == null)
            {
                var sh = Shader.Find(fallbackShader);
                if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
                if (sh == null) sh = Shader.Find("Hidden/InternalErrorShader");
                Debug.LogWarning("[FPV] Material FPV/" + name + " missing, using " + (sh ? sh.name : "null") +
                                 ". Run menu FPV > 1. Setup Project.");
                slot = new Material(sh);
            }
            return slot;
        }

        public static Material Lit => Load(ref lit, "Lit", "Universal Render Pipeline/Simple Lit");
        public static Material Unlit => Load(ref unlit, "Unlit", "FPV/Unlit");
        public static Material Transparent => Load(ref transparent, "Transparent", "FPV/UnlitTransparent");
        public static Material Additive => Load(ref additive, "Additive", "FPV/UnlitAdditive");
        /// <summary>Soft, vertex-coloured transparent trails (rocket smoke).</summary>
        public static Material Smoke => Load(ref smoke, "Smoke", "FPV/Smoke");
        public static Material MRSurface => Load(ref mrSurface, "MRSurface", "FPV/MRSurface");
        public static Material UIOverlay => Load(ref uiOverlay, "UIOverlay", "FPV/UIOverlay");
        /// <summary>Red highlight that shows through walls (fill behind walls, outline in the open).</summary>
        public static Material XRay => Load(ref xray, "XRay", "FPV/XRayOutline");
        public static Material Grid => Load(ref grid, "Grid", "FPV/Grid");
        public static Material Blueprint => Load(ref blueprint, "Blueprint", "FPV/Blueprint");
        public static Material VoxelBlueprint => Load(ref voxelBlueprint, "VoxelBlueprint", "FPV/VoxelBlueprint");
        static Material vaporSky;
        /// <summary>Meta SDK's own environment (neon grid sky, from the Core SDK CubeShooter sample): FPV backdrop in the room.</summary>
        public static Material VaporSky => Load(ref vaporSky, "VaporwaveSky", "Skybox/VaporwaveGrid");
        static Material cloudSky;
        /// <summary>Voxel room backdrop: clouds above the horizon, black void below. Keeps up/down readable in FPV.</summary>
        public static Material CloudSky => Load(ref cloudSky, "CloudVoidSky", "Skybox/CloudVoid");
        public static Material Skybox => Load(ref skybox, "Skybox", "Skybox/Procedural");
        static Material cloudGen;
        /// <summary>Makes the cloud sky's seamless noise texture once (Graphics.Blit).</summary>
        public static Material CloudGen => Load(ref cloudGen, "CloudGen", "Hidden/FPV/CloudGen");
        /// <summary>Base for the in-world FPV screen (left / right eye texture).</summary>
        public static Material StereoScreen => Load(ref stereoScreen, "StereoScreen", "FPV/StereoScreen");

        /// <summary>Drawn over the world, never hidden by it (hands, pointer beams): the FPV unlit shaders' depth test
        /// set to Always. Only on a material of its own (an instance), never on a shared one.</summary>
        public static Material OnTop(Material m)
        {
            if (m != null && m.HasProperty("_ZTest")) m.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
            return m;
        }

        public static Material LitColor(Color c) { return Variant("lit", Lit, c); }
        public static Material UnlitColor(Color c) { return Variant("unlit", Unlit, c); }
        public static Material TransparentColor(Color c) { return Variant("tr", Transparent, c); }
        public static Material AdditiveColor(Color c) { return Variant("add", Additive, c); }

        static Material Variant(string kind, Material baseMat, Color c)
        {
            string key = kind + ColorUtility.ToHtmlStringRGBA(c);
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(baseMat) { name = key };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            cache[key] = m;
            return m;
        }
    }

    /// <summary>Primitive helpers (colliders removed unless requested).</summary>
    public static class Prims
    {
        public static GameObject Make(PrimitiveType type, Transform parent, Vector3 localPos, Vector3 localScale,
                                      Material mat, bool keepCollider = false, string name = null,
                                      Quaternion? localRot = null)
        {
            var go = GameObject.CreatePrimitive(type);
            if (name != null) go.name = name;
            if (!keepCollider)
            {
                var col = go.GetComponent<Collider>();
                if (col) Object.DestroyImmediate(col);
            }
            else if (type == PrimitiveType.Cylinder)
            {
                // a cylinder primitive comes with a CAPSULE collider: flat or wide ones turn into an invisible
                // sphere (the jungle clearing became an 18 m dome the quad was pushed onto)
                Object.DestroyImmediate(go.GetComponent<Collider>());
                go.AddComponent<MeshCollider>().sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
            }
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot ?? Quaternion.identity;
            go.transform.localScale = localScale;
            var r = go.GetComponent<Renderer>();
            if (r && mat) r.sharedMaterial = mat;
            return go;
        }

        public static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform t in go.transform) SetLayerRecursive(t.gameObject, layer);
        }

        public static void SetShadows(GameObject go, bool cast, bool receive)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = cast ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = receive;
            }
        }
    }

    public static class Layers
    {
        public const int World = 0;
        public const int FpvOnly = 1;   // seen through the quad's camera only (screen feed, FPV): virtual room, screen OSD
        public const int UI = 5;        // headset only: menus, hands, controllers, passthrough occluders
        public const int OwnQuad = 6;   // your own quad's model: never drawn in FPV or on the screen
        public const int WorldMask = ~((1 << UI) | (1 << FpvOnly));
    }

    public static class TimeFmt
    {
        public static string Lap(float t)
        {
            if (t <= 0f || float.IsInfinity(t) || t > 3600f) return "--:--.--";
            int m = (int)(t / 60f);
            float s = t - m * 60f;
            return m.ToString("00") + ":" + s.ToString("00.00");
        }
    }
}

using System.Collections.Generic;
using Meta.XR.EnvironmentDepth;
using UnityEngine;
using UnityEngine.Rendering;

namespace FPVSim
{
    /// <summary>
    /// The Quest depth image itself. Meta's EnvironmentDepthManager provides it as a GPU texture each time the
    /// sensor delivers a new one, together with the depth camera's matrix of that very image. A small compute
    /// shader samples a G x G grid of the left eye, read back without stalling (AsyncGPUReadback). So the scan
    /// gets thousands of measurements per depth image instead of a few hundred single raycasts per frame, and
    /// knows exactly when a new image arrived. Hands are removed from the image by the system.
    /// Off whenever nothing is scanned (FPV, course flown, virtual worlds): the depth sensor costs GPU and battery.
    /// </summary>
    public class DepthFeed : MonoBehaviour
    {
        public const int G = 96;

        public class Frame
        {
            public readonly float[] raw = new float[G * G];   // 0..1 depth buffer values, row 0 = bottom
            public Matrix4x4 invPV;                             // depth NDC -> tracking space (= RoomSpace local)
            public Vector4 zParams;                             // NDC -> linear depth (Meta's parameters)
            public int id;                                      // counts depth images
        }

        static readonly int TexId = Shader.PropertyToID("_EnvironmentDepthTexture");
        static readonly int ReprojId = Shader.PropertyToID("_EnvironmentDepthReprojectionMatrices");
        static readonly int ZParamsId = Shader.PropertyToID("_EnvironmentDepthZBufferParams");
        static readonly int OutId = Shader.PropertyToID("_Out");
        static readonly int GId = Shader.PropertyToID("_G");
        static readonly int SizeId = Shader.PropertyToID("_Size");

        EnvironmentDepthManager edm;
        ComputeShader cs;
        int kernel;
        ComputeBuffer buf;
        Texture lastTex;
        bool inFlight;
        Frame ready;
        readonly Queue<Frame> pool = new Queue<Frame>();
        readonly List<Matrix4x4> mats = new List<Matrix4x4>(2);
        int ids;

        /// <summary>Depth images read back so far.</summary>
        public int Frames => ids;

        public static DepthFeed Create(Transform parent)
        {
            if (!SystemInfo.supportsComputeShaders) { QuestLog.Mark("Tiefenbild: keine Compute-Shader"); return null; }
            var shader = Resources.Load<ComputeShader>("FPV/DepthGrid");
            if (shader == null) { QuestLog.Mark("Tiefenbild: Shader fehlt"); return null; }
            if (!EnvironmentDepthManager.IsSupported) { QuestLog.Mark("Tiefenbild: nicht unterstützt (Occlusion-Feature?)"); return null; }
            var go = new GameObject("Depth Feed");
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            var edm = go.AddComponent<EnvironmentDepthManager>();
            edm.OcclusionShadersMode = OcclusionShadersMode.None;   // only the data, no occlusion rendering
            edm.RemoveHands = true;
            var f = go.AddComponent<DepthFeed>();
            f.edm = edm;
            f.cs = shader;
            f.kernel = shader.FindKernel("Grid");
            f.buf = new ComputeBuffer(G * G, sizeof(float));
            for (int i = 0; i < 3; i++) f.pool.Enqueue(new Frame());   // reading back, ready, being used
            go.SetActive(true);
            QuestLog.Mark("Tiefenbild: gestartet");
            return f;
        }

        /// <summary>Depth sensor on/off (off saves GPU and battery).</summary>
        public void SetRunning(bool on)
        {
            if (edm != null && edm.enabled != on) { edm.enabled = on; lastTex = null; }
        }

        /// <summary>The newest depth image not yet taken (null if none). Hand it back with Release.</summary>
        public Frame Take() { var f = ready; ready = null; return f; }
        public void Release(Frame f) { if (f != null) pool.Enqueue(f); }

        void LateUpdate()
        {
            // the texture and its matrix are both set by the depth manager before rendering: a matching pair here
            if (edm == null || !edm.enabled || !edm.IsDepthAvailable || inFlight || pool.Count == 0) return;
            var tex = Shader.GetGlobalTexture(TexId);
            if (tex == null || tex == lastTex) return;
            mats.Clear();
            Shader.GetGlobalMatrixArray(ReprojId, mats);
            if (mats.Count == 0) return;
            lastTex = tex;

            var f = pool.Dequeue();
            f.invPV = mats[0].inverse;
            f.zParams = Shader.GetGlobalVector(ZParamsId);
            f.id = ++ids;
            cs.SetTexture(kernel, TexId, tex);
            cs.SetBuffer(kernel, OutId, buf);
            cs.SetInt(GId, G);
            cs.SetFloat(SizeId, tex.width);
            int groups = (G + 7) / 8;
            cs.Dispatch(kernel, groups, groups, 1);
            inFlight = true;
            AsyncGPUReadback.Request(buf, req =>
            {
                inFlight = false;
                if (req.hasError || this == null) { pool.Enqueue(f); return; }
                req.GetData<float>().CopyTo(f.raw);
                if (ready != null) pool.Enqueue(ready);   // nobody took the previous one: the newer wins
                ready = f;
            });
        }

        void OnDestroy()
        {
            buf?.Release();
            buf = null;
        }
    }
}

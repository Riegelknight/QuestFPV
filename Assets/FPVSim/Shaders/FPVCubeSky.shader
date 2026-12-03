// A sky from a cubemap: one texture read per pixel. The room's procedural sky is rendered into it once,
// so FPV (the whole view at full eye resolution) does not pay for the cloud noise every frame. It turns slowly: drifting clouds.
Shader "FPV/CubeSky"
{
    Properties
    {
        [NoScaleOffset] _Tex ("Cubemap", Cube) = "grey" {}
        _Spin ("Drift (deg/s)", Float) = 0.4
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float3 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            samplerCUBE _Tex;
            float _Spin;

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;   // the direction is the vertex itself: per-face texcoords made visible panel seams
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                // the clouds drift slowly round the zenith (the baked sky turns, one rotation per frame is free)
                float a = _Time.y * _Spin * 0.0174533;
                float s, c; sincos(a, s, c);
                float3 d = float3(c * i.dir.x - s * i.dir.z, i.dir.y, s * i.dir.x + c * i.dir.z);
                return half4(texCUBE(_Tex, d).rgb, 1.0);
            }
            ENDCG
        }
    }
}

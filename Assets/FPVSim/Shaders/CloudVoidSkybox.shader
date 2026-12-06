// Voxel-room backdrop: a soft sky with cloud cover above the horizon and a dark void below.
// One cloud layer on the sky dome (no stacked planes) from a seamless noise tile: cheap on the Quest, drifting slowly.
Shader "Skybox/CloudVoid"
{
    Properties
    {
        _SkyTop ("Sky Top", Color) = (0.10, 0.28, 0.62, 1)
        _HorizonColor ("Horizon", Color) = (0.66, 0.82, 0.96, 1)
        _CloudColor ("Cloud Light", Color) = (1.0, 1.0, 1.0, 1)
        _CloudShade ("Cloud Shade", Color) = (0.72, 0.80, 0.90, 1)
        _VoidColor ("Void", Color) = (0.003, 0.005, 0.010, 1)
        _VoidHorizon ("Void Horizon", Color) = (0.020, 0.050, 0.090, 1)
        _CloudScale ("Cloud Scale", Float) = 0.9
        _CloudSpeed ("Cloud Speed", Float) = 0.01
        _CloudCover ("Cloud Cover", Range(0, 1)) = 0.55
        _CloudSoft ("Cloud Softness", Range(0.02, 0.5)) = 0.2
        [NoScaleOffset] _CloudTex ("Cloud noise (made at start by Hidden/FPV/CloudGen)", 2D) = "black" {}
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

            half4 _SkyTop;
            half4 _HorizonColor;
            half4 _CloudColor;
            half4 _CloudShade;
            half4 _VoidColor;
            half4 _VoidHorizon;
            float _CloudScale;
            float _CloudSpeed;
            float _CloudCover;
            float _CloudSoft;
            sampler2D _CloudTex;   // seamless tile: R = noise, G = noise a little behind (light)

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
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 dir = normalize(i.dir);
                float y = dir.y;

                // sky: bright haze at the horizon, deeper blue overhead
                half3 sky = lerp(_HorizonColor.rgb, _SkyTop.rgb, saturate(pow(saturate(y), 0.6) * 1.3));

                // clouds on a curved layer above you; domain warp gives puffy, irregular shapes
                float h = max(y, 0.0);
                float2 uv = dir.xz / (h + 0.18) * _CloudScale + _Time.y * _CloudSpeed * float2(1.0, 0.35);
                // the noise comes from one seamless, tiling texture (made once at start): one read per pixel, and no
                // faces or panels anywhere - the earlier cubemap bake showed its six faces as patches with edges
                float2 noise = tex2D(_CloudTex, uv * 0.125).rg;   // the tile spans 8 noise cells
                float n = noise.r;
                // soft cloud borders: a wide falloff, squared so the edge fades out instead of ending in a line
                float dens = smoothstep(_CloudCover - _CloudSoft, _CloudCover + _CloudSoft, n);
                dens = dens * dens * (3.0 - 2.0 * dens);
                // light from above: a second sample a bit "behind" darkens the cloud undersides
                float n2 = noise.g;
                float lit = smoothstep(0.0, 1.0, saturate(0.6 + (n - n2) * 1.6));
                half3 cloud = lerp(_CloudShade.rgb, _CloudColor.rgb, lit);
                dens *= smoothstep(0.0, 0.25, y);               // thin out into the horizon haze
                half3 upper = lerp(sky, cloud, dens * 0.95);

                // void below, no hard edge: a wide haze band blends sky into the dark
                half3 lower = lerp(_VoidHorizon.rgb, _VoidColor.rgb, saturate(-y * 2.5));
                float t = smoothstep(-0.18, 0.08, y);
                half3 haze = lerp(_HorizonColor.rgb, _VoidHorizon.rgb, 0.45);
                half3 c = lerp(lower, upper, t);
                c = lerp(c, haze, (1.0 - abs(t * 2.0 - 1.0)) * 0.5);   // soft glow right at the horizon
                return half4(c, 1.0);
            }
            ENDCG
        }
    }
}

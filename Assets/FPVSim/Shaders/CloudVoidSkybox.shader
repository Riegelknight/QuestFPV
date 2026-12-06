// Voxel-room backdrop: a soft sky with cloud cover above the horizon and a dark void below.
// One procedural layer on the sky dome (no stacked planes), 4 value-noise octaves: cheap on the Quest.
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

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;   // the direction is the vertex itself: per-face texcoords made visible panel seams
                return o;
            }

            // sine-free hash: no blocky patterns at the half precision of mobile GPUs
            float hash2(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float valueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = hash2(i);
                float b = hash2(i + float2(1, 0));
                float c = hash2(i + float2(0, 1));
                float d = hash2(i + float2(1, 1));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            // fbm with a rotation per octave: no grid-aligned streaks
            float fbm(float2 p)
            {
                const float2x2 rot = float2x2(0.8, -0.6, 0.6, 0.8);
                float s = 0.0, a = 0.5;
                for (int k = 0; k < 5; k++)
                {
                    s += a * valueNoise(p);
                    p = mul(rot, p) * 2.02 + 3.7;
                    a *= 0.5;
                }
                return s;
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
                float2 warp = float2(fbm(uv * 0.5 + 11.3), fbm(uv * 0.5 + 47.1));
                float n = fbm(uv + warp * 1.6);
                // soft cloud borders: a wide falloff, squared so the edge fades out instead of ending in a line
                float dens = smoothstep(_CloudCover - _CloudSoft, _CloudCover + _CloudSoft, n);
                dens = dens * dens * (3.0 - 2.0 * dens);
                // light from above: a second sample a bit "behind" darkens the cloud undersides
                float n2 = fbm(uv + warp * 1.6 + float2(0.18, 0.12));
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

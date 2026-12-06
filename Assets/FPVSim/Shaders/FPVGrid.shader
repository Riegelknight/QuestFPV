// Ground: asphalt-like base with 1 m / 10 m grid lines, lambert + main light shadows + fog.
Shader "FPV/Grid"
{
    Properties
    {
        [MainColor] _BaseColor ("Base", Color) = (0.32,0.36,0.33,1)
        _LineColor ("Lines", Color) = (0.85,0.9,0.85,1)
        _MajorColor ("Major Lines", Color) = (1,0.55,0.1,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Name "Grid"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _LineColor;
                half4 _MajorColor;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float fog : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            float GridLine(float2 p, float spacing, float width)
            {
                float2 g = abs(frac(p / spacing - 0.5) - 0.5) * spacing;
                float2 fw = max(fwidth(p), 1e-4);
                float2 l = 1 - saturate((g - width) / fw);
                return max(l.x, l.y);
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 p = i.positionWS.xz;
                float minor = GridLine(p, 1.0, 0.015) * 0.35;
                float major = GridLine(p, 10.0, 0.06);
                // subtle noise so it reads as a surface, not a plastic plane
                float n = frac(sin(dot(floor(p * 2.0), float2(12.9898, 78.233))) * 43758.5453);
                half3 albedo = _BaseColor.rgb * (0.92 + 0.08 * n);
                albedo = lerp(albedo, _LineColor.rgb, minor);
                albedo = lerp(albedo, _MajorColor.rgb, major * 0.8);

                float4 sc = TransformWorldToShadowCoord(i.positionWS);
                Light light = GetMainLight(sc);
                half ndl = saturate(dot(normalize(i.normalWS), light.direction));
                half3 lit = albedo * (light.color * ndl * light.shadowAttenuation + SampleSH(i.normalWS));
                lit = MixFog(lit, i.fog);
                return half4(lit, 1);
            }
            ENDHLSL
        }
    }
}

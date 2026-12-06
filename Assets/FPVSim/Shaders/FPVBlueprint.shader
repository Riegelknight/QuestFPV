// Blueprint look for the real room in FPV: navy surface, light-blue world grid (10 cm / 1 m),
// triplanar so walls, tables and floor all get lines. Unlit, both sides, single-pass stereo.
Shader "FPV/Blueprint"
{
    Properties
    {
        [MainColor] _BaseColor ("Base", Color) = (0.06,0.16,0.34,1)
        _LineColor ("Lines", Color) = (0.55,0.8,1,1)
        _EdgeShade ("Side shade", Range(0,1)) = 0.35
        _Cell ("Fine grid (m)", Float) = 0.1
        _ObjectSpace ("Grid in object space", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Cull Off
        Pass
        {
            Name "Blueprint"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _LineColor;
                half _EdgeShade;
                float _Cell;
                float _ObjectSpace;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float3 gridPos : TEXCOORD2; float3 gridN : TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                // voxels: the grid in their own space, so the lines sit on the voxel edges wherever the room lies
                o.gridPos = _ObjectSpace > 0.5 ? v.positionOS.xyz : p.positionWS;
                o.gridN = _ObjectSpace > 0.5 ? v.normalOS : o.normalWS;
                return o;
            }

            float GridLine(float2 p, float spacing, float width)
            {
                float2 g = abs(frac(p / spacing - 0.5) - 0.5) * spacing;
                float2 fw = max(fwidth(p), 1e-4);
                float2 l = 1 - saturate((g - width) / fw);
                return max(l.x, l.y);
            }

            float Grid(float2 p) { return max(GridLine(p, _Cell, 0.003 * _Cell / 0.1) * 0.35, GridLine(p, 1.0, 0.008)); }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n = abs(normalize(i.gridN));
                float3 w = n / max(n.x + n.y + n.z, 1e-4);
                float3 p = i.gridPos;
                float g = Grid(p.yz) * w.x + Grid(p.xz) * w.y + Grid(p.xy) * w.z;
                // walls a bit darker than floors / table tops so the shape reads
                half shade = lerp(1.0 - _EdgeShade, 1.0, abs(normalize(i.normalWS)).y);
                half3 c = lerp(_BaseColor.rgb * shade, _LineColor.rgb, saturate(g));
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}

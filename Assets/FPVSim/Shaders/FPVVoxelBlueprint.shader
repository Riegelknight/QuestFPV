// The scanned room's voxels in FPV, blueprint style but easy on the eyes: a very light, soft blue (little blue light)
// with soft white lines - only on the real edges of the shape (where the surface bends, outward or inward), never
// across a flat surface. The mesh tells per quad side which border cells end the surface (uv1, a bit per cell).
// Unlit, walls a little darker than floors so the shape reads; single-pass stereo.
Shader "FPV/VoxelBlueprint"
{
    Properties
    {
        [MainColor] _BaseColor ("Surface", Color) = (0.72, 0.81, 0.90, 1)
        _LineColor ("Edges", Color) = (0.93, 0.95, 0.97, 1)
        _EdgeShade ("Side shade", Range(0,1)) = 0.12
        _LineWidth ("Line width (voxels)", Float) = 0.06
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Cull Off
        Pass
        {
            Name "VoxelBlueprint"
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
                float _LineWidth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 cell : TEXCOORD0;    // xy: position inside the quad in voxels, zw: the quad's size in voxels
                float4 edges : TEXCOORD1;   // per side (u-, u+, v-, v+): a bit per border cell, 1 = the surface ends there
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 cell : TEXCOORD0;
                nointerpolation float2 size : TEXCOORD1;
                nointerpolation float4 edges : TEXCOORD2;
                float3 normalWS : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.cell = v.cell.xy;
                o.size = v.cell.zw;
                o.edges = v.edges;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            // bit `index` of a mask stored as a float (exact up to 16 bits)
            float Bit(float mask, float index) { return fmod(floor(mask / exp2(index) + 0.0001), 2.0); }

            // an antialiased line of width _LineWidth along a side, at distance d from it
            float Side(float d, float fw) { return 1.0 - saturate((d - _LineWidth) / fw); }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 p = i.cell;
                float2 fw = max(fwidth(p), 1e-4);
                float cu = clamp(floor(p.x), 0.0, i.size.x - 1.0);   // which border cell along each side
                float cv = clamp(floor(p.y), 0.0, i.size.y - 1.0);
                float e = Bit(i.edges.x, cv) * Side(p.x, fw.x);
                e = max(e, Bit(i.edges.y, cv) * Side(i.size.x - p.x, fw.x));
                e = max(e, Bit(i.edges.z, cu) * Side(p.y, fw.y));
                e = max(e, Bit(i.edges.w, cu) * Side(i.size.y - p.y, fw.y));
                half shade = lerp(1.0 - _EdgeShade, 1.0, abs(normalize(i.normalWS)).y);
                half3 c = lerp(_BaseColor.rgb * shade, _LineColor.rgb, saturate(e));
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}

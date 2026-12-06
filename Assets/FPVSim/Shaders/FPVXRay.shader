// Highlight that shows through walls (capture the flag: the flag carrier).
// Pass 1: where the object is hidden behind something, a see-through red fill.
// Pass 2: where it is visible, a red outline (inverted hull, pushed out along the normals).
// Transparent+400: after the world (so the depth test against walls works), before the menu / OSD (Overlay).
Shader "FPV/XRayOutline"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.12, 0.08, 1)
        _HiddenAlpha ("Alpha behind walls", Range(0, 1)) = 0.6
        _Width ("Outline width (m)", Float) = 0.012
    }
    SubShader
    {
        Tags { "Queue"="Transparent+400" "RenderType"="Transparent" "IgnoreProjector"="True" "RenderPipeline"="UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            half _HiddenAlpha;
            float _Width;
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
        ENDHLSL

        Pass
        {
            Name "Hidden"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Back
            ZWrite Off
            ZTest Greater
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }
            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return half4(_Color.rgb, _HiddenAlpha);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Outline"
            Tags { "LightMode"="UniversalForward" }
            Cull Front
            ZWrite Off
            ZTest LEqual
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 ws = TransformObjectToWorld(v.positionOS.xyz) + normalize(TransformObjectToWorldNormal(v.normalOS)) * _Width;
                o.positionCS = TransformWorldToHClip(ws);
                return o;
            }
            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return half4(_Color.rgb, 1);
            }
            ENDHLSL
        }
    }
}

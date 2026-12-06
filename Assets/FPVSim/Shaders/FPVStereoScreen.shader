Shader "FPV/StereoScreen"
{
    // Live picture of the drone camera on a screen in the world. 3D: the left eye sees _LeftTex,
    // the right eye _RightTex (two cameras on the quad). 2D: both textures are the same.
    Properties
    {
        [MainTexture] _LeftTex ("Left", 2D) = "black" {}
        _RightTex ("Right", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Name "StereoScreen"
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_LeftTex); SAMPLER(sampler_LeftTex);
            TEXTURE2D(_RightTex); SAMPLER(sampler_RightTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _LeftTex_ST;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 c;
            #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED) || defined(UNITY_SINGLE_PASS_STEREO)
                if (unity_StereoEyeIndex == 0) c = SAMPLE_TEXTURE2D(_LeftTex, sampler_LeftTex, i.uv);
                else c = SAMPLE_TEXTURE2D(_RightTex, sampler_RightTex, i.uv);
            #else
                c = SAMPLE_TEXTURE2D(_LeftTex, sampler_LeftTex, i.uv);
            #endif
                c.a = 1;
                return c;
            }
            ENDHLSL
        }
    }
}

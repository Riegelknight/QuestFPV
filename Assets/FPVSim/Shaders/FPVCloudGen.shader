// Generates the cloud texture once (Graphics.Blit into a 2D render texture): R = cloud noise, G = the same noise a
// little "behind" (for the light on the clouds). Seamlessly tileable - periodic value noise, every octave's lattice
// wraps - so the sky can repeat it without a single seam. The sky (Skybox/CloudVoid) then reads one texel per pixel.
Shader "Hidden/FPV/CloudGen"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            static const float Period = 8.0;   // lattice cells across the texture (octave 0)

            float hash2(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            // value noise whose lattice repeats every `period` cells
            float vnoise(float2 p, float period)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float2 i0 = fmod(i + period * 64.0, period);
                float2 i1 = fmod(i + 1.0 + period * 64.0, period);
                float a = hash2(i0);
                float b = hash2(float2(i1.x, i0.y));
                float c = hash2(float2(i0.x, i1.y));
                float d = hash2(i1);
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float fbm(float2 p, float period)
            {
                float s = 0.0, a = 0.5;
                for (int k = 0; k < 5; k++)
                {
                    s += a * vnoise(p, period);
                    p *= 2.0; period *= 2.0; a *= 0.5;
                }
                return s;
            }

            float4 frag (v2f_img i) : SV_Target
            {
                float2 p = i.uv * Period;
                // domain warp (puffy, irregular shapes), periodic too: half the frequency, half the period
                float2 warp = float2(fbm(p * 0.5 + 11.0, Period * 0.5), fbm(p * 0.5 + 47.0, Period * 0.5));
                float2 q = p + warp * 1.6;
                float n = fbm(q, Period);
                float n2 = fbm(q + float2(0.18, 0.12), Period);
                return float4(n, n2, 0.0, 1.0);
            }
            ENDCG
        }
    }
}

using System;
using UnityEngine;

namespace FPVSim.Core
{
    public enum RatesType { Actual = 0, Betaflight = 1 }

    /// <summary>
    /// Betaflight rate curves (same formulas as Betaflight's applyActualRates / applyBetaflightRates).
    /// Axis index: 0 = roll, 1 = pitch, 2 = yaw.
    /// Actual:     a = center sensitivity (deg/s), b = max rate (deg/s), c = expo (0..1)
    /// Betaflight: a = RC rate (e.g. 1.0), b = super rate (0..0.99), c = RC expo (0..1)
    /// </summary>
    [Serializable]
    public class RateProfile
    {
        public string name = "BF Default";
        public RatesType type = RatesType.Actual;
        public float[] a = { 70f, 70f, 70f };
        public float[] b = { 670f, 670f, 670f };
        public float[] c = { 0f, 0f, 0f };

        public RateProfile Clone()
        {
            var r = (RateProfile)MemberwiseClone();
            r.a = (float[])a.Clone(); r.b = (float[])b.Clone(); r.c = (float[])c.Clone();
            return r;
        }

        /// <summary>Stick [-1..1] to angular rate in deg/s.</summary>
        public float Apply(int axis, float stick)
        {
            stick = Mathf.Clamp(stick, -1f, 1f);
            float abs = Mathf.Abs(stick);
            if (type == RatesType.Actual)
            {
                float expo = c[axis];
                float expof = abs * (Pow5(stick) * expo + stick * (1f - expo));
                float center = a[axis];
                float movement = Mathf.Max(0f, b[axis] - center);
                return stick * center + movement * expof;
            }
            else
            {
                float s = stick;
                float expo = c[axis];
                if (expo > 0f) s = s * abs * abs * abs * expo + s * (1f - expo);
                float rcRate = a[axis];
                if (rcRate > 2f) rcRate += 14.54f * (rcRate - 2f);
                float rate = 200f * rcRate * s;
                float super = b[axis];
                if (super > 0f)
                {
                    float f = 1f / Mathf.Clamp(1f - abs * super, 0.01f, 1f);
                    rate *= f;
                }
                return Mathf.Clamp(rate, -1998f, 1998f);
            }
        }

        public float MaxRate(int axis) { return Mathf.Abs(Apply(axis, 1f)); }

        static float Pow5(float x) { float x2 = x * x; return x2 * x2 * x; }

        public static RateProfile[] Presets()
        {
            return new[]
            {
                // tuned for Quest thumbsticks AND radios: calm centre, 720 deg/s flips, some expo
                new RateProfile { name = "Einsteiger (Standard)", type = RatesType.Actual,
                    a = new[] {100f,100f,90f}, b = new[] {520f,520f,400f}, c = new[] {0.20f,0.20f,0.15f} },
                new RateProfile { name = "Mittel", type = RatesType.Actual,
                    a = new[] {130f,130f,110f}, b = new[] {680f,680f,500f}, c = new[] {0.30f,0.30f,0.25f} },
                new RateProfile { name = "BF 4.x Default", type = RatesType.Actual,
                    a = new[] {70f,70f,70f}, b = new[] {670f,670f,670f}, c = new[] {0f,0f,0f} },
                new RateProfile { name = "Freestyle", type = RatesType.Actual,
                    a = new[] {200f,200f,180f}, b = new[] {850f,850f,650f}, c = new[] {0.54f,0.54f,0.4f} },
                new RateProfile { name = "Racing", type = RatesType.Actual,
                    a = new[] {250f,250f,220f}, b = new[] {650f,650f,500f}, c = new[] {0.2f,0.2f,0.1f} },
                new RateProfile { name = "Cinematic", type = RatesType.Actual,
                    a = new[] {120f,120f,100f}, b = new[] {400f,400f,300f}, c = new[] {0.3f,0.3f,0.2f} },
                new RateProfile { name = "Classic BF 1.0/0.70", type = RatesType.Betaflight,
                    a = new[] {1.0f,1.0f,1.0f}, b = new[] {0.70f,0.70f,0.70f}, c = new[] {0f,0f,0f} },
                new RateProfile { name = "Sehr sanft", type = RatesType.Actual,
                    a = new[] {60f,60f,60f}, b = new[] {340f,340f,280f}, c = new[] {0.55f,0.55f,0.45f} },
            };
        }
    }
}

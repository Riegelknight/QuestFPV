using System;

namespace FPVSim.Core
{
    /// <summary>
    /// Health of one drone. Used by single player (crash = destroyed) and later by combat modes
    /// (weapon hits). The authority applies damage; clients only display it. Pure C#, so the
    /// multiplayer server can run the same rules.
    /// </summary>
    public class DroneHealth
    {
        public float max = 100f;
        public float hp = 100f;
        public bool Destroyed => hp <= 0f;
        public int lastAttacker = -1;

        /// <summary>amount, attacker (-1 = world / crash)</summary>
        public event Action<float, int> Damaged;
        /// <summary>attacker (-1 = world / crash)</summary>
        public event Action<int> Killed;

        public void Damage(float amount, int attacker = -1)
        {
            if (Destroyed || amount <= 0f) return;
            hp = Math.Max(0f, hp - amount);
            lastAttacker = attacker;
            Damaged?.Invoke(amount, attacker);
            if (hp <= 0f) Killed?.Invoke(attacker);
        }

        public void Restore() { hp = max; lastAttacker = -1; }
    }


    /// <summary>
    /// When does an impact destroy the quad. dv = velocity change of the impact (m/s), roughly
    /// the speed into the wall. Thresholds follow what such quads survive in reality:
    /// a ducted whoop shrugs off a lot relative to its speed, a 5" breaks props/arms at ~40 km/h.
    /// </summary>
    public static class CrashModel
    {
        public static float BreakSpeed(string quadId, float toughness)
        {
            float b = quadId == "whoop65" ? 7f : 12f;
            return b * Math.Max(0.3f, toughness);
        }

        /// <summary>Damage of one impact: nothing below 40 % of the break speed, 100 at the break speed.</summary>
        public static float ImpactDamage(float dv, float breakSpeed)
        {
            float soft = breakSpeed * 0.4f;
            if (dv <= soft) return 0f;
            if (dv >= breakSpeed) return 1000f;
            return (dv - soft) / (breakSpeed - soft) * 35f;   // scratches add up, but never kill alone
        }
    }
}

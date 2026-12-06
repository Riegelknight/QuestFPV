using System;
using UnityEngine;

namespace FPVSim.Core
{
    public enum FlightMode { Acro = 0, Angle = 1 }

    /// <summary>Normalised pilot command, independent of the input device.</summary>
    [Serializable]
    public struct RcCommand
    {
        public float roll;       // -1..1, right = +
        public float pitch;      // -1..1, forward (nose down) = +
        public float yaw;        // -1..1, right = +
        public float throttle;   // 0..1
        public bool angleMode;
        public bool valid;
        public bool noArm;       // the source cannot arm right now (hand tracking: no hand on the throttle ball)
    }

    /// <summary>
    /// What the pilot asks for: flight mode, rotation rate per axis (Betaflight rate curves)
    /// and the thrust command. Deliberately NO simulated PID / motor mixer: the quad follows the
    /// commanded rates directly with a short, fixed response time (QuadPhysics). That is what makes
    /// a sim feel direct and predictable (the "Liftoff feel"), instead of reproducing every
    /// imperfection of a real flight controller.
    /// </summary>
    public class FlightController
    {
        public RateProfile rates = RateProfile.Presets()[0];
        /// <summary>Per-quad multiplier on roll/pitch rate.</summary>
        public float rateScale = 1f;
        /// <summary>Multiplier on yaw rate.</summary>
        public float yawScale = 1f;
        /// <summary>Angle mode: max tilt (deg) and how fast it levels.</summary>
        public float angleLimitDeg = 55f, angleStrength = 8f;

        public bool Armed { get; private set; }
        public FlightMode Mode { get; private set; }
        /// <summary>Desired rotation rate, deg/s (x = roll right, y = pitch nose-down, z = yaw right).</summary>
        public Vector3 SetpointDeg { get; private set; }
        /// <summary>Throttle as the stick gives it (OSD).</summary>
        public float ThrottleOut { get; private set; }
        /// <summary>Thrust command 0..1 of max thrust (idle included while armed).</summary>
        public float ThrustCmd { get; private set; }
        public string ArmBlockReason { get; private set; } = "";

        float idle = 0.01f;
        /// <summary>Throttle (after the curve) -> share of max thrust above idle: as on the real thing, motor rpm ~
        /// throttle and thrust ~ rpm², so thrust ~ throttle² (no other curve).</summary>
        public float ThrustOf(float thr) => thr * thr;

        /// <summary>Inverse of ThrustOf.</summary>
        public float ThrottleFor(float y) => Mathf.Clamp01(Mathf.Sqrt(Mathf.Max(y, 0f)));

        public void Configure(QuadPreset q)
        {
            idle = q.idleThrottle * q.idleThrottle;
            Reset();
        }

        public void Reset()
        {
            Armed = false;
            SetpointDeg = Vector3.zero;
            ThrustCmd = 0f;
        }

        public void ForceDisarm() { Armed = false; ThrustCmd = 0f; }

        /// <param name="upInBody">world up expressed in body axes (for angle mode)</param>
        public void Step(RcCommand rc, Vector3 upInBody)
        {
            // No arm button, in every mode: the quad goes live the moment the throttle is put to zero
            // (sprung sticks: pull fully down once), and stays live until it crashes (destroyed ->
            // respawn -> zero again) or the input is lost.
            if (!rc.valid) { Armed = false; ArmBlockReason = ""; }
            else if (!Armed)
            {
                if (rc.throttle < 0.05f && !rc.noArm) { Armed = true; ArmBlockReason = ""; }
                else ArmBlockReason = "THROTTLE";
            }
            Mode = rc.angleMode ? FlightMode.Angle : FlightMode.Acro;

            if (!Armed)
            {
                SetpointDeg = Vector3.zero;
                ThrottleOut = 0f;
                ThrustCmd = 0f;
                return;
            }

            Vector3 sp;
            sp.x = rates.Apply(0, rc.roll) * rateScale;
            sp.y = rates.Apply(1, rc.pitch) * rateScale;
            sp.z = rates.Apply(2, rc.yaw) * yawScale;
            if (Mode == FlightMode.Angle)
            {
                float curPitch = Mathf.Atan2(-upInBody.z, upInBody.y) * Mathf.Rad2Deg;
                float curRoll = Mathf.Atan2(-upInBody.x, upInBody.y) * Mathf.Rad2Deg;
                sp.x = Mathf.Clamp((rc.roll * angleLimitDeg - curRoll) * angleStrength, -600f, 600f);
                sp.y = Mathf.Clamp((rc.pitch * angleLimitDeg - curPitch) * angleStrength, -600f, 600f);
            }
            SetpointDeg = sp;

            float thr = Mathf.Clamp01(rc.throttle);   // the stick as it is: no extra throttle curve
            ThrottleOut = thr;
            ThrustCmd = idle + ThrustOf(thr) * (1f - idle);   // default thrust ~ rpm^2 ~ throttle^2, like a real ESC/motor
        }
    }
}

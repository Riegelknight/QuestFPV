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
        public bool turtle;      // flip-over mode (held)
        public bool valid;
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
        public float throttleMid = 0.5f, throttleExpo = 0f;
        /// <summary>Angle mode: max tilt (deg) and how fast it levels.</summary>
        public float angleLimitDeg = 55f, angleStrength = 8f;

        public bool Armed { get; private set; }
        public FlightMode Mode { get; private set; }
        /// <summary>Desired rotation rate, deg/s (x = roll right, y = pitch nose-down, z = yaw right).</summary>
        public Vector3 SetpointDeg { get; private set; }
        /// <summary>Throttle after the curve (OSD).</summary>
        public float ThrottleOut { get; private set; }
        /// <summary>Thrust command 0..1 of max thrust (idle included while armed).</summary>
        public float ThrustCmd { get; private set; }
        public string ArmBlockReason { get; private set; } = "";
        public bool TurtleActive { get; private set; }

        float idle = 0.01f;
        /// <summary>0 = thrust ~ throttle^2, 1 = linear thrust.</summary>
        public float thrustLinear;

        /// <summary>Throttle (after the curve) -> share of max thrust above idle.</summary>
        public float ThrustOf(float thr) => Mathf.Lerp(thr * thr, thr, Mathf.Clamp01(thrustLinear));

        /// <summary>Inverse of ThrustOf.</summary>
        public float ThrottleFor(float y)
        {
            float a = Mathf.Clamp01(thrustLinear);
            if (a > 0.999f) return Mathf.Clamp01(y);
            return Mathf.Clamp01((-a + Mathf.Sqrt(a * a + 4f * (1f - a) * Mathf.Max(y, 0f))) / (2f * (1f - a)));
        }

        public float ThrottleCurve(float t)
        {
            if (throttleExpo <= 0f) return t;
            float tmp = t - throttleMid;
            float y = tmp > 0f ? 1f - throttleMid : throttleMid;
            if (y <= 1e-4f) return t;
            return Mathf.Clamp01(throttleMid + tmp * (1f - throttleExpo + throttleExpo * tmp * tmp / (y * y)));
        }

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
                if (rc.throttle < 0.05f) { Armed = true; ArmBlockReason = ""; }
                else ArmBlockReason = "THROTTLE";
            }
            Mode = rc.angleMode ? FlightMode.Angle : FlightMode.Acro;
            TurtleActive = Armed && rc.turtle;

            if (!Armed)
            {
                SetpointDeg = Vector3.zero;
                ThrottleOut = 0f;
                ThrustCmd = 0f;
                return;
            }

            Vector3 sp;
            if (TurtleActive)
            {
                // flip over: strong roll / pitch in the stick direction, no lift
                sp = new Vector3(rc.roll * 500f, rc.pitch * 500f, 0f);
                SetpointDeg = sp;
                ThrottleOut = 0f;
                ThrustCmd = 0f;
                return;
            }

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

            float thr = ThrottleCurve(Mathf.Clamp01(rc.throttle));
            ThrottleOut = thr;
            ThrustCmd = idle + ThrustOf(thr) * (1f - idle);   // default thrust ~ rpm^2 ~ throttle^2, like a real ESC/motor
        }
    }
}

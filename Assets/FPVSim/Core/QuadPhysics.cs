using UnityEngine;

namespace FPVSim.Core
{
    /// <summary>
    /// The flight "engine", kept deliberately simple and direct:
    ///  - rotation: the body rate follows the pilot's setpoint with a short fixed response time
    ///    (no PID ringing, no motor saturation, no yaw kick) -> crisp and predictable;
    ///  - thrust: one value along the body up axis, spins up a bit faster than it spins down;
    ///  - air: quadratic body drag, thrust loss at high speed (sets a realistic top speed) and
    ///    rotor drag (sideways grip that makes turns carve instead of slide).
    /// Gravity and collisions are applied by the host. Body frame = Unity axes (+X right, +Y up, +Z forward).
    /// </summary>
    public class QuadPhysics
    {
        public QuadPreset preset;
        /// <summary>Feel knobs: 1 = preset values.</summary>
        public float thrustScale = 1f, dragScale = 1f, gripScale = 1f;
        /// <summary>Motor spin-up time (s); &lt;= 0: the preset's own (2.5x its time constant). Spin-down 1.6x longer.</summary>
        public float motorLag = -1f;
        /// <summary>Response time of the rotation (s). Lower = more direct.</summary>
        public float response = 0.025f;
        public readonly float[] rpm = new float[4];     // for sound / prop animation only
        public float AverageRpm { get; private set; }
        public float Thrust { get; private set; }       // 0..1 of max thrust

        public QuadPhysics(QuadPreset p) { SetPreset(p); }

        public void SetPreset(QuadPreset p) { preset = p; ResetState(); }

        public void ResetState()
        {
            Thrust = 0f;
            AverageRpm = 0f;
            for (int i = 0; i < 4; i++) rpm[i] = 0f;
        }

        /// <summary>Max total thrust (N) with the current power setting.</summary>
        public float MaxThrust => preset.maxThrustPerMotor * 4f * thrustScale * boost;
        /// <summary>Game effects on the motors (1 = none): carrying the flag slows, a boost gate speeds up.</summary>
        public float boost = 1f;

        /// <param name="fc">pilot command (setpoint + thrust)</param>
        /// <param name="velBody">linear velocity, body frame</param>
        /// <param name="wBody">angular velocity (rad/s, body frame) - updated in place</param>
        public Vector3 Step(float dt, FlightController fc, Vector3 velBody, ref Vector3 wBody)
        {
            var p = preset;

            // ---- rotation: follow the setpoint (first order) ----
            if (fc.Armed)
            {
                Vector3 sp = fc.SetpointDeg * Mathf.Deg2Rad;
                Vector3 target = new Vector3(sp.y, sp.z, -sp.x);      // FC axes -> Unity body axes
                float kRp = 1f - Mathf.Exp(-dt / Mathf.Max(response, 0.005f));
                float kYaw = 1f - Mathf.Exp(-dt / Mathf.Max(response * 1.8f, 0.008f));
                wBody.x += (target.x - wBody.x) * kRp;
                wBody.z += (target.z - wBody.z) * kRp;
                wBody.y += (target.y - wBody.y) * kYaw;
            }
            else
            {
                wBody *= Mathf.Exp(-dt * 1.5f);   // disarmed: tumbles freely, a little air damping
            }

            // ---- thrust ----
            float want = fc.ThrustCmd;
            float up = motorLag > 0f ? motorLag : p.motorTimeConstant * 2.5f;
            float tau = want > Thrust ? up : up * 1.6f;
            Thrust += (want - Thrust) * (1f - Mathf.Exp(-dt / Mathf.Max(tau, 0.005f)));
            float rpmNow = Mathf.Sqrt(Mathf.Max(Thrust, 0f)) * p.maxRpm;
            for (int i = 0; i < 4; i++) rpm[i] = rpmNow;
            AverageRpm = rpmNow;

            // thrust drops as the props "outrun" the air coming at them (axial inflow)
            float vAxial = velBody.y;
            float pitchSpeed = Mathf.Max(rpmNow / 60f * p.propPitch * 1.3f, 1f);
            float inflow = Mathf.Clamp(1f - vAxial / pitchSpeed, 0f, 1.15f);
            float T = MaxThrust * Thrust * inflow;
            Vector3 F = new Vector3(0f, T, 0f);

            // ---- air ----
            Vector3 v = velBody;
            Vector3 drag = new Vector3(
                -p.quadDrag.x * v.x * Mathf.Abs(v.x),
                -p.quadDrag.y * v.y * Mathf.Abs(v.y),
                -p.quadDrag.z * v.z * Mathf.Abs(v.z)) - v * p.linearDrag;
            drag += new Vector3(-v.x, 0f, -v.z) * (p.rotorDrag * gripScale * T);   // rotor drag: grip in turns
            F += drag * dragScale;
            return F;
        }
    }
}

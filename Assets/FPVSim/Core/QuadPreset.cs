using System;
using UnityEngine;

namespace FPVSim.Core
{
    /// <summary>
    /// Physical description of a quad. Body frame = Unity convention:
    /// +X right, +Y up (thrust axis), +Z forward (camera direction).
    /// Values are own estimates of typical real hardware (not copied from GPL presets).
    /// </summary>
    [Serializable]
    public class QuadPreset
    {
        public string id = "race5";
        public string displayName = "5\" Chameleon Ti";

        [Header("Mass / inertia")]
        public float mass = 0.62f;                       // kg ready to fly
        public Vector3 inertia = new Vector3(0.0017f, 0.0030f, 0.0017f); // kg m^2 (x=pitch, y=yaw, z=roll)

        [Header("Geometry")]
        public float motorHalfX = 0.078f;                // m, lateral motor offset
        public float motorHalfZ = 0.068f;                // m, longitudinal motor offset (stretched X)
        public float propRadius = 0.065f;                // m (5.1" prop)
        public float colliderRadius = 0.11f;

        [Header("Propulsion")]
        public float maxThrustPerMotor = 15.5f;          // N at full battery, static
        public float maxRpm = 30000f;                    // loaded rpm at full throttle, full battery
        public float propPitch = 0.089f;                 // m (3.5")
        public float motorTimeConstant = 0.012f;         // s, rpm lag
        public float idleThrottle = 0.055f;              // dshot idle

        [Header("Aero")]
        /// <summary>Frame drag area per body axis (m², x = side, y = from above, z = front), drag coefficient 1.2.
        /// Values of measured / calibrated real quads (libfpv presets: 5" freestyler, BetaFPV Air65 II).</summary>
        public Vector3 frameDragArea = new Vector3(0.0095f, 0.0085f, 0.0095f);
        /// <summary>Rotor drag factor: share of the momentum drag of the air one disc pulls through (open props 0.6,
        /// ducted whoop 1.0 - matches Faessler et al. 2018, 0.45 1/s at hover on a 5").</summary>
        public float rotorDragK = 0.6f;

        [Header("Camera")]
        public float cameraUptiltDeg = 30f;
        public Vector3 cameraOffset = new Vector3(0f, 0.042f, 0.042f);   // above the prop plane: props only at the lower edge

        [Header("Visual")]
        public float visualScale = 1f;

        public QuadPreset Clone() { return (QuadPreset)MemberwiseClone(); }

        public static QuadPreset Race5()
        {
            return new QuadPreset();
        }

        /// <summary>65 mm 1S tiny whoop: the quad of your room (Mixed Reality).</summary>
        public static QuadPreset Whoop65()
        {
            return new QuadPreset
            {
                id = "whoop65",
                displayName = "65mm Whoop Lippe Flach (1S)",
                mass = 0.026f,
                inertia = new Vector3(1.2e-5f, 2.2e-5f, 1.2e-5f),
                motorHalfX = 0.023f,
                motorHalfZ = 0.023f,
                propRadius = 0.0155f,
                colliderRadius = 0.036f,
                maxThrustPerMotor = 0.333f,   // 34 g per motor: BetaFPV's bench figures for 0702 + Gemfan 1219S
                maxRpm = 48000f,
                propPitch = 0.048f,   // 1.9" (Gemfan 1219S)
                motorTimeConstant = 0.018f,
                idleThrottle = 0.06f,
                frameDragArea = new Vector3(0.0022f, 0.0045f, 0.0022f),
                rotorDragK = 1.0f,
                cameraUptiltDeg = 15f,
                cameraOffset = new Vector3(0f, 0.0215f, 0.019f),   // on the canopy nose, above the duct rims
                visualScale = 0.33f
            };
        }

        public static QuadPreset ById(string id)
        {
            switch (id)
            {
                case "whoop65": return Whoop65();
                default: return Race5();
            }
        }

        public static readonly string[] AllIds = { "race5", "whoop65" };
    }
}

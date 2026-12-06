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
        public string displayName = "5\" Racer";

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
        public Vector3 quadDrag = new Vector3(0.014f, 0.030f, 0.012f); // N/(m/s)^2 per body axis
        public float linearDrag = 0.02f;                 // N/(m/s)
        /// <summary>Rotor drag: sideways force per N of thrust per m/s (s/m). 5": ~0.004, whoop: ~0.012.</summary>
        public float rotorDrag = 0.004f;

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

        public static QuadPreset Freestyle5()
        {
            var p = new QuadPreset
            {
                id = "free5",
                displayName = "5\" Freestyle (6S)",
                mass = 0.72f,
                inertia = new Vector3(0.0021f, 0.0036f, 0.0021f),
                maxThrustPerMotor = 17.0f,
                maxRpm = 27000f,
                propPitch = 0.094f,
                motorTimeConstant = 0.014f,
                cameraUptiltDeg = 35f,
                quadDrag = new Vector3(0.016f, 0.034f, 0.014f)
            };
            return p;
        }

        /// <summary>65 mm 1S tiny whoop: the quad of your room (Mixed Reality).</summary>
        public static QuadPreset Whoop65()
        {
            return new QuadPreset
            {
                id = "whoop65",
                displayName = "65mm Tiny Whoop (1S)",
                mass = 0.026f,
                inertia = new Vector3(1.2e-5f, 2.2e-5f, 1.2e-5f),
                motorHalfX = 0.023f,
                motorHalfZ = 0.023f,
                propRadius = 0.0155f,
                colliderRadius = 0.036f,
                maxThrustPerMotor = 0.26f,
                maxRpm = 48000f,
                propPitch = 0.025f,
                motorTimeConstant = 0.018f,
                idleThrottle = 0.06f,
                quadDrag = new Vector3(0.0035f, 0.0045f, 0.0035f),
                linearDrag = 0.002f,
                rotorDrag = 0.012f,
                cameraUptiltDeg = 15f,
                cameraOffset = new Vector3(0f, 0.0215f, 0.019f),   // on the canopy nose, above the duct rims
                visualScale = 0.33f
            };
        }

        public static QuadPreset ById(string id)
        {
            switch (id)
            {
                case "free5": return Freestyle5();
                case "whoop65": return Whoop65();
                default: return Race5();
            }
        }

        public static readonly string[] AllIds = { "race5", "free5", "whoop65" };
    }
}

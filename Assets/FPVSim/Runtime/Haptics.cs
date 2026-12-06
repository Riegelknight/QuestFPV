using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.InputSystem.XR.Haptics;

namespace FPVSim
{
    /// <summary>Short vibration on impacts: both Quest controllers and a Bluetooth gamepad.</summary>
    public class Haptics : MonoBehaviour
    {
        static Haptics inst;
        float padUntil;

        public static void Pulse(float amplitude, float seconds)
        {
            amplitude = Mathf.Clamp01(amplitude);
            if (amplitude < 0.05f) return;
            if (inst == null) inst = new GameObject("Haptics").AddComponent<Haptics>();
            Send(XRController.leftHand, amplitude, seconds);
            Send(XRController.rightHand, amplitude, seconds);
            var g = Gamepad.current;
            if (g != null)
            {
                try { g.SetMotorSpeeds(amplitude * 0.6f, amplitude); inst.padUntil = Time.unscaledTime + seconds; }
                catch { /* some BT pads have no motors */ }
            }
        }

        /// <summary>One controller only (grabbing, building).</summary>
        public static void PulseHand(bool left, float amplitude, float seconds)
        {
            amplitude = Mathf.Clamp01(amplitude);
            if (amplitude < 0.05f) return;
            Send(left ? XRController.leftHand : XRController.rightHand, amplitude, seconds);
        }

        static void Send(InputDevice d, float amp, float sec)
        {
            if (d == null) return;
            var cmd = SendHapticImpulseCommand.Create(0, amp, sec);
            d.ExecuteCommand(ref cmd);
        }

        void Update()
        {
            if (padUntil > 0f && Time.unscaledTime > padUntil)
            {
                padUntil = 0f;
                var g = Gamepad.current;
                if (g != null) try { g.SetMotorSpeeds(0f, 0f); } catch { }
            }
        }
    }
}

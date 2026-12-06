using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace FPVSim
{
    /// <summary>
    /// Android exposes an RC transmitter in joystick mode (BetaFPV LiteRadio, Radiomaster, Jumper,
    /// any EdgeTX/OpenTX radio, USB or Bluetooth) as "AndroidJoystick". Unity's layout for it only
    /// has stick X/Y and a trigger, although the device reports all its axes (Z, Rx, Ry, Rz ...) in
    /// the same state block. This override adds those axes as real controls, so throttle, yaw and
    /// the switches become readable.
    /// </summary>
    public static class AndroidRcSupport
    {
        // AndroidGameControllerState: 7 uint of button bits (28 bytes = key codes 0..223), then float axis[48]
        const int AxisBase = 28, KeyBits = 224;

        static readonly (string name, int axis)[] Axes =
        {
            ("axisX", 0), ("axisY", 1), ("axisZ", 11), ("axisRx", 12), ("axisRy", 13), ("axisRz", 14),
            ("axisHatX", 15), ("axisHatY", 16), ("axisLTrigger", 17), ("axisRTrigger", 18),
            ("axisThrottle", 19), ("axisRudder", 20), ("axisWheel", 21), ("axisGas", 22), ("axisBrake", 23),
            ("axisGeneric1", 32), ("axisGeneric2", 33), ("axisGeneric3", 34), ("axisGeneric4", 35),
            ("axisGeneric5", 36), ("axisGeneric6", 37), ("axisGeneric7", 38), ("axisGeneric8", 39),
            ("axisGeneric9", 40), ("axisGeneric10", 41), ("axisGeneric11", 42), ("axisGeneric12", 43),
            ("axisGeneric13", 44), ("axisGeneric14", 45), ("axisGeneric15", 46), ("axisGeneric16", 47),
            ("axisPressure", 2), ("axisTilt", 25),
            // the rest of Android's 48 axes: a radio channel can land on any of them (one switch never showed up)
            ("axisA3", 3), ("axisA4", 4), ("axisA5", 5), ("axisA6", 6), ("axisA7", 7), ("axisA8", 8), ("axisA9", 9), ("axisA10", 10),
            ("axisA24", 24), ("axisA26", 26), ("axisA27", 27), ("axisA28", 28), ("axisA29", 29), ("axisA30", 30), ("axisA31", 31),
        };

        static readonly (string name, int key)[] Buttons =
        {
            ("btnA", 96), ("btnB", 97), ("btnC", 98), ("btnX", 99), ("btnY", 100), ("btnZ", 101),
            ("btnL1", 102), ("btnR1", 103), ("btnL2", 104), ("btnR2", 105), ("btnThumbL", 106), ("btnThumbR", 107),
            ("btnStart", 108), ("btnSelect", 109), ("btnMode", 110),
            // joystick-class HID devices (RC radios) report their buttons as BUTTON_1..16
            ("btn1", 188), ("btn2", 189), ("btn3", 190), ("btn4", 191), ("btn5", 192), ("btn6", 193), ("btn7", 194), ("btn8", 195),
            ("btn9", 196), ("btn10", 197), ("btn11", 198), ("btn12", 199), ("btn13", 200), ("btn14", 201), ("btn15", 202), ("btn16", 203),
            ("btnDpadCenter", 23),
            ("btnUp", 19), ("btnDown", 20), ("btnLeft", 21), ("btnRight", 22),
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                var sb = new StringBuilder();
                sb.Append("{\"name\":\"FpvAndroidJoystickAxes\",\"extend\":\"AndroidJoystick\",\"controls\":[");
                for (int i = 0; i < Axes.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append("{\"name\":\"").Append(Axes[i].name).Append("\",\"layout\":\"Axis\",\"offset\":")
                      .Append(AxisBase + Axes[i].axis * 4).Append(",\"format\":\"FLT\"}");
                }
                // buttons arrive as Android key codes in the same state block (bit = key code): the known ones by name,
                // every other code of the 224 as "btnK<code>" - a switch the radio sends as an unusual key code showed up
                // nowhere before (not in the channel view, so it could not be assigned)
                var named = new bool[KeyBits];
                foreach (var b in Buttons)
                {
                    named[b.key] = true;
                    sb.Append(",{\"name\":\"").Append(b.name).Append("\",\"layout\":\"Button\",\"offset\":0,\"bit\":").Append(b.key).Append('}');
                }
                for (int k = 1; k < KeyBits; k++)
                    if (!named[k]) sb.Append(",{\"name\":\"btnK").Append(k).Append("\",\"layout\":\"Button\",\"offset\":0,\"bit\":").Append(k).Append('}');
                sb.Append("]}");
                InputSystem.RegisterLayoutOverride(sb.ToString());
            }
            catch (System.Exception e) { Debug.LogWarning("[FPV] RC-Joystick-Layout: " + e.Message); }
#endif
        }

        /// <summary>
        /// Standard mapping of FPV radios in joystick mode (AETR channel order, EdgeTX/OpenTX and
        /// BetaFPV default): CH1 roll = X, CH2 pitch = Y, CH3 throttle = Z, CH4 yaw = Rx.
        /// Switches differ per radio and are assigned in the menu.
        /// </summary>
        /// <summary>Axes that can carry throttle / yaw (after X/Y, which are always roll / pitch).</summary>
        public const int CurrentMapVersion = 3;   // 3: yaw no longer re-guessed onto a second throttle channel

        public static readonly string[] Candidates =
            { "axisZ", "axisRx", "axisRy", "axisRz", "axisThrottle", "axisRudder", "axisGeneric1", "axisGeneric2", "axisGeneric3", "axisGeneric4" };

        public static bool TryDefaultMapping(InputDevice d, RcCalibration rc)
        {
            if (d == null) return false;
            string roll = Find(d, "axisX", "stick/x"), pitch = Find(d, "axisY", "stick/y");
            if (roll == null || pitch == null) return false;
            string name = ((d.description.product ?? "") + " " + d.displayName).ToLowerInvariant();
            bool betafpv = name.Contains("betafpv");

            // throttle: the unsprung stick rests at the bottom (-1); BetaFPV radios report it on Rx
            string thr = betafpv && d.TryGetChildControl("axisRx") != null ? "axisRx" : null;
            if (thr == null)
                foreach (var c in Candidates)
                    if (d.TryGetChildControl(c) is AxisControl a && a.ReadValue() < -0.8f) { thr = c; break; }
            if (thr == null) thr = Find(d, "axisZ", "z");
            // yaw: a centred axis that is not the throttle; corrected live as soon as the pilot moves it
            string yaw = null;
            foreach (var c in betafpv ? new[] { "axisRy", "axisRz", "axisZ" } : Candidates)
            {
                if (c == thr) continue;
                if (d.TryGetChildControl(c) is AxisControl a && Mathf.Abs(a.ReadValue()) < 0.2f) { yaw = c; break; }
            }
            if (thr == null || yaw == null) return false;
            rc.deviceProduct = d.description.product;
            rc.roll = new RcAxisMap { controlPath = roll, min = -1f, center = 0f, max = 1f };
            rc.pitch = new RcAxisMap { controlPath = pitch, min = -1f, center = 0f, max = 1f };
            rc.throttle = new RcAxisMap { controlPath = thr, min = -1f, center = 0f, max = 1f };
            rc.yaw = new RcAxisMap { controlPath = yaw, min = -1f, center = 0f, max = 1f };
            rc.autoMapped = true;
            rc.autoMapVersion = CurrentMapVersion;
            QuestLog.Mark("RC-Standardbelegung: Roll=" + roll + " Pitch=" + pitch + " Gas=" + thr + " Yaw=" + yaw);
            return true;
        }

        /// <summary>
        /// Auto-mapped radios: when the pilot moves a stick on an axis that is not used yet (and the
        /// value passes through the middle range, i.e. a stick and not a switch), that axis becomes yaw.
        /// Fixes radios whose channel order differs from the standard without any calibration.
        /// </summary>
        public static bool LearnYaw(InputDevice d, RcCalibration rc, ref float yawPeak)
        {
            if (d == null || !rc.autoMapped) return false;
            // BetaFPV radios have a fixed, known layout (yaw = Ry): nothing to guess. Guessing here once swapped yaw
            // for a second copy of the throttle channel eight seconds after a fresh install.
            string name = ((d.description.product ?? "") + " " + d.displayName).ToLowerInvariant();
            if (name.Contains("betafpv")) return false;
            var yc = d.TryGetChildControl(rc.yaw.controlPath) as AxisControl;
            var tc = d.TryGetChildControl(rc.throttle.controlPath) as AxisControl;
            float thr = tc != null ? tc.ReadValue() : float.NaN;
            if (yc != null) yawPeak = Mathf.Max(yawPeak, Mathf.Abs(yc.ReadValue()));
            if (yawPeak > 0.3f) return false;   // the mapped yaw axis works: nothing to learn
            foreach (var c in Candidates)
            {
                if (c == rc.throttle.controlPath || c == rc.yaw.controlPath) continue;
                if (!(d.TryGetChildControl(c) is AxisControl a)) continue;
                float raw = a.ReadValue();
                if (!float.IsNaN(thr) && Mathf.Abs(raw - thr) < 0.03f) continue;   // the throttle channel reported twice
                float v = Mathf.Abs(raw);
                if (v > 0.35f && v < 0.9f)
                {
                    QuestLog.Mark("RC: Yaw-Achse gelernt: " + c + " (vorher " + rc.yaw.controlPath + ")");
                    rc.yaw = new RcAxisMap { controlPath = c, min = -1f, center = 0f, max = 1f };
                    return true;
                }
            }
            return false;
        }

        static string Find(InputDevice d, params string[] paths)
        {
            foreach (var p in paths) if (d.TryGetChildControl(p) != null) return p;
            return null;
        }
    }
}

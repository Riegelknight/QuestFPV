using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FPVSim
{
    /// <summary>
    /// Gamepad stick setup: which raw axis is which function (src), its direction (sign) and the
    /// per-axis centre and range. Raw axes: 0 left x, 1 left y, 2 right x, 3 right y.
    /// Outputs: 0 yaw, 1 throttle, 2 roll, 3 pitch (same order as the raw pair, so identity = default).
    /// </summary>
    [Serializable]
    public class StickCal
    {
        public float[] center = { 0f, 0f, 0f, 0f };
        public float[] min = { -1f, -1f, -1f, -1f };
        public float[] max = { 1f, 1f, 1f, 1f };
        public int[] src = { 0, 1, 2, 3 };
        public float[] sign = { 1f, 1f, 1f, 1f };

        bool Valid => center != null && center.Length == 4 && min != null && min.Length == 4 && max != null && max.Length == 4;

        /// <summary>Raw axis j normalised to -1..1 around its own centre.</summary>
        public float Norm(int j, float v)
        {
            if (!Valid) return Mathf.Clamp(v, -1f, 1f);
            float c = center[j];
            float n = v >= c ? (v - c) / Mathf.Max(max[j] - c, 0.05f) : (v - c) / Mathf.Max(c - min[j], 0.05f);
            return Mathf.Clamp(n, -1f, 1f);
        }

        public Vector4 Apply(Vector2 l, Vector2 r)
        {
            var raw = new Vector4(l.x, l.y, r.x, r.y);
            bool map = src != null && src.Length == 4 && sign != null && sign.Length == 4;
            var o = new Vector4();
            for (int i = 0; i < 4; i++)
            {
                int j = map ? Mathf.Clamp(src[i], 0, 3) : i;
                float sg = map && sign[i] < 0f ? -1f : 1f;
                o[i] = sg * Norm(j, raw[j]);
            }
            return o;
        }
    }

    /// <summary>Gamepad stick setup: the shared guided steps (StickTeach) on the two sticks, with a short rumble per position.</summary>
    public class GamepadSetup
    {
        readonly StickTeach teach = new StickTeach();
        AppSettings s;
        readonly float[] raw = new float[4];
        float stopRumbleAt;
        string message = "";

        public bool Running => teach.Running;
        public string Message => teach.Running || teach.Finished ? teach.Message : message;
        public float Progress => teach.Progress;

        bool Read()
        {
            var g = Gamepad.current;
            if (g == null) return false;
            var l = g.leftStick.ReadValue(); var r = g.rightStick.ReadValue();
            raw[0] = l.x; raw[1] = l.y; raw[2] = r.x; raw[3] = r.y;
            return true;
        }

        public void Start(AppSettings settings)
        {
            s = settings;
            if (!Read()) { message = "Kein Gamepad verbunden."; return; }
            teach.Start(raw);
        }

        public void Cancel(string why = "Einrichtung abgebrochen") { teach.Cancel(why); }

        static void Motor(float v)
        {
            var g = Gamepad.current;
            if (g == null) return;
            try { g.SetMotorSpeeds(v, v); } catch { }
        }

        public void Update(float dt)
        {
            if (stopRumbleAt > 0f && Time.unscaledTime > stopRumbleAt) { stopRumbleAt = 0f; Motor(0f); }
            if (!teach.Running) return;
            if (!Read()) { teach.Cancel("Gamepad getrennt"); return; }
            teach.Tick(raw, dt);
            if (teach.Pulse) { Motor(0.4f); stopRumbleAt = Time.unscaledTime + 0.12f; }
            if (teach.Finished) Store();
        }

        /// <summary>StickCal outputs: 0 yaw, 1 throttle, 2 roll, 3 pitch.</summary>
        void Store()
        {
            var cal = new StickCal();
            void Put(int output, StickTeach.Channel c, bool sprungThrottle)
            {
                int j = c.axis;
                cal.src[output] = j;
                cal.sign[output] = c.plus;
                cal.center[j] = c.center;
                float lo = c.lo, hi = c.hi;
                if (sprungThrottle) lo = c.center - (hi - c.center);   // only pushed up: the down side mirrors it
                cal.min[j] = Mathf.Min(lo, hi); cal.max[j] = Mathf.Max(lo, hi);
            }
            Put(1, teach.ch[StickTeach.Throttle], true);
            Put(0, teach.ch[StickTeach.Yaw], false);
            Put(3, teach.ch[StickTeach.Pitch], false);
            Put(2, teach.ch[StickTeach.Roll], false);
            s.calPad = cal;
            s.Save();
        }
    }
}

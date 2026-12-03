using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// The guided stick setup shared by radios and gamepads. Works on raw axis values only.
    /// Order (each position held briefly at the end stop):
    ///   1. throttle down, let every stick go: the centre of all axes
    ///   2. throttle up            3. yaw left      4. yaw right
    ///   5. pitch down             6. pitch up      7. roll left     8. roll right
    /// A position counts when the stick was moved at least a bit, passed the middle range (a switch
    /// jumps, a stick does not) and then stands still (only possible at the end stop). The first
    /// direction of a channel picks its axis (never one that is already taken); the next position
    /// starts only once the stick is back past its centre.
    /// </summary>
    public class StickTeach
    {
        public const int Throttle = 0, Yaw = 1, Pitch = 2, Roll = 3;

        public struct Channel { public int axis; public float center, lo, hi; public float plus; }   // plus: raw sign of "+"
        public readonly Channel[] ch = new Channel[4];

        public bool Running { get; private set; }
        public bool Finished { get; private set; }
        public string Message { get; private set; } = "";
        public float Progress { get; private set; }
        /// <summary>Set for one call when a position was recognised (the wrapper gives feedback).</summary>
        public bool Pulse { get; private set; }

        const float IdleTimeout = 10f;
        const float MinMove = 0.35f;
        const float StillBand = 0.02f;
        const float StillTime = 0.3f;
        const float CentreTime = 1.0f;

        struct Pos { public string name, prompt; public int ch; public float dir; }
        static readonly Pos[] Steps =
        {
            new Pos { name = "Mitte",        prompt = "Gas ganz nach UNTEN, dann alle Sticks loslassen.", ch = -1 },
            new Pos { name = "Gas hoch",     prompt = "Gas ganz nach OBEN und kurz halten.",               ch = Throttle, dir = 1f },
            new Pos { name = "Yaw links",    prompt = "Linker Stick nach LINKS und kurz halten.",          ch = Yaw, dir = -1f },
            new Pos { name = "Yaw rechts",   prompt = "Linker Stick nach RECHTS und kurz halten.",         ch = Yaw, dir = 1f },
            new Pos { name = "Pitch runter", prompt = "Rechter Stick nach UNTEN und kurz halten.",         ch = Pitch, dir = -1f },
            new Pos { name = "Pitch hoch",   prompt = "Rechter Stick nach OBEN und kurz halten.",          ch = Pitch, dir = 1f },
            new Pos { name = "Roll links",   prompt = "Rechter Stick nach LINKS und kurz halten.",         ch = Roll, dir = -1f },
            new Pos { name = "Roll rechts",  prompt = "Rechter Stick nach RECHTS und kurz halten.",        ch = Roll, dir = 1f },
        };

        int step, n;
        bool releasing;
        float hold, idle;
        int cand = -1;
        float[] centre, last, anchor, acc;
        int[] mid;
        bool[] used, chSet;
        int samples;

        public void Start(float[] v)
        {
            n = v.Length;
            centre = new float[n]; last = (float[])v.Clone(); anchor = (float[])v.Clone(); acc = new float[n];
            mid = new int[n]; used = new bool[n]; chSet = new bool[4];
            Running = true; Finished = false;
            Go(0);
        }

        public void Cancel(string why)
        {
            if (Running) Message = why + " - alte Einstellung bleibt.";
            Running = false;
        }

        void Go(int s)
        {
            step = s; releasing = false; hold = idle = 0f; cand = -1; samples = 0;
            for (int i = 0; i < n; i++) { mid[i] = 0; acc[i] = 0f; anchor[i] = last[i]; }
            Progress = 0f;
            UpdateMessage();
        }

        void UpdateMessage()
        {
            string now = releasing ? (Steps[step].ch == Throttle ? "OK - Gas wieder runter." : "OK - loslassen.") : Steps[step].prompt;
            Message = "Schritt " + (step + 1) + "/" + Steps.Length + ":  " + now +
                      (step + 1 < Steps.Length ? "\nDanach: " + Steps[step + 1].name : "");
        }

        public void Tick(float[] v, float dt)
        {
            Pulse = false;
            if (!Running) return;
            bool moving = false;
            for (int i = 0; i < n; i++) { if (Mathf.Abs(v[i] - last[i]) > 0.01f) moving = true; last[i] = v[i]; }
            var p = Steps[step];
            idle = moving || releasing || p.ch < 0 ? 0f : idle + dt;
            if (idle > IdleTimeout) { Cancel("Abgebrochen (10 s keine Eingabe)"); return; }

            if (p.ch < 0) { TickCentre(v, dt); return; }

            if (releasing)
            {
                // back past the centre (throttle: back near the bottom)
                var c = ch[p.ch];
                float back = (v[c.axis] - c.center) * c.plus * p.dir;
                float limit = p.ch == Throttle ? 0.1f * Mathf.Abs(c.hi - c.center) : 0.05f;
                if (back < limit) Next();
                return;
            }

            int axis; float plus;
            if (!chSet[p.ch])
            {
                // the free axis pushed furthest from its centre
                axis = -1; float bv = 0f;
                for (int i = 0; i < n; i++)
                {
                    if (used[i]) continue;
                    float d = Mathf.Abs(v[i] - centre[i]);
                    if (d > bv) { bv = d; axis = i; }
                }
                if (axis != cand) { cand = axis; hold = 0f; for (int i = 0; i < n; i++) mid[i] = 0; if (axis >= 0) anchor[axis] = v[axis]; }
                if (axis < 0) return;
                plus = Mathf.Sign(v[axis] - centre[axis]) * p.dir;
            }
            else { axis = ch[p.ch].axis; plus = ch[p.ch].plus; }

            float amount = (v[axis] - centre[axis]) * plus * p.dir;   // > 0: pushed the asked way
            if (amount > 0.2f && amount < 0.65f) mid[axis]++;
            if (amount < MinMove) { hold = 0f; anchor[axis] = v[axis]; Progress = Mathf.Clamp01(amount / MinMove) * 0.5f; return; }
            if (mid[axis] < 2) { hold = 0f; return; }   // jumped there: a switch, not a stick
            if (Mathf.Abs(v[axis] - anchor[axis]) > StillBand) { anchor[axis] = v[axis]; hold = 0f; }
            else hold += dt;
            Progress = 0.5f + Mathf.Clamp01(hold / StillTime) * 0.5f;
            if (hold < StillTime) return;

            if (!chSet[p.ch])
            {
                chSet[p.ch] = true; used[axis] = true;
                ch[p.ch] = new Channel { axis = axis, center = centre[axis], lo = centre[axis], hi = centre[axis], plus = plus };
            }
            var cc = ch[p.ch];
            if (p.dir > 0f) cc.hi = v[axis]; else cc.lo = v[axis];   // the end stop of this side
            ch[p.ch] = cc;
            releasing = true;
            Pulse = true;
            UpdateMessage();
        }

        void TickCentre(float[] v, float dt)
        {
            bool still = true;
            for (int i = 0; i < n; i++)
                if (Mathf.Abs(v[i] - anchor[i]) > StillBand * 2f) { still = false; anchor[i] = v[i]; }
            if (!still) { hold = 0f; samples = 0; for (int i = 0; i < n; i++) acc[i] = 0f; }
            else { hold += dt; samples++; for (int i = 0; i < n; i++) acc[i] += v[i]; }
            Progress = Mathf.Clamp01(hold / CentreTime);
            if (hold < CentreTime) return;
            for (int i = 0; i < n; i++) centre[i] = acc[i] / Mathf.Max(samples, 1);
            Pulse = true;
            Next();
        }

        void Next()
        {
            if (step + 1 >= Steps.Length)
            {
                Running = false; Finished = true;
                Message = "Fertig - gespeichert. Die Sticks sind eingelernt.";
                return;
            }
            Go(step + 1);
        }
    }
}

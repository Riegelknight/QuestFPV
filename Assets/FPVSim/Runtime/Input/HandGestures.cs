using UnityEngine;
using UnityEngine.XR.Hands;

namespace FPVSim
{
    /// <summary>Game state that decides what the hand pinches do.</summary>
    public enum HandState { None, Menu, Build, Flight }

    /// <summary>
    /// All hand gestures in one place. Only pinches of thumb + index (confirm / grab / reset) and
    /// thumb + middle (menu) are used, each per hand. Pointing = the index finger's own ray.
    ///
    /// Always:           thumb + middle (either hand)        -> menu open / close
    /// Not armed (Build): thumb + index (either hand)        -> new gate in empty space (grabbed at once),
    ///                                                         grab a near gate; other hand's pinch on a
    ///                                                         held gate deletes it;
    ///                                                         both palms up, 0.5 s -> sticks under the hands
    /// Armed (Flight):   thumb + index (either hand)        -> reset
    /// Menu:             point + thumb + index (either hand) -> confirm
    ///
    /// System gestures stay the Quest's own (left palm towards you = our menu, right palm = Meta button).
    /// While the OS reports such a gesture, the pinches of that hand are ignored until the fingers open.
    /// </summary>
    public static class HandGestures
    {
        public static HandState State = HandState.None;
        public static bool GatesAllowed, PadsAllowed;
        /// <summary>Set by TrackBuilder: which hand holds a gate right now (index 0 = left, 1 = right).</summary>
        public static readonly bool[] Holding = new bool[2];

        const float On = 0.75f, Off = 0.5f;   // hysteresis on the pinch strength
        const float TapMax = 0.6f;

        struct Finger { public bool held, down, up, tap, blocked; public float since; }
        static readonly Finger[] f = new Finger[4];   // 0 L index, 1 L middle, 2 R index, 3 R middle
        static readonly bool[] suppress = new bool[4];   // pinch closed while the gesture meaning changed: ignored until released
        static HandState lastState = HandState.None;
        static int frame = -1;
        static readonly bool[] sysPrev = new bool[4];   // logs when the OS reports a system gesture (Meta button, menu)

        static int I(bool left, bool middle) => (left ? 0 : 2) + (middle ? 1 : 0);

        /// <summary>Pinch is closed (after any system gesture of that hand has ended).</summary>
        public static bool Held(bool left, bool middle) { Tick(); return f[I(left, middle)].held; }
        /// <summary>Edge: pinch just closed.</summary>
        public static bool Down(bool left, bool middle) { Tick(); return f[I(left, middle)].down; }

        static void Tick()
        {
            if (frame == Time.frameCount) return;
            frame = Time.frameCount;
            // a change of what the gestures mean (menu, reset, arming): every pinch that is closed now must be
            // opened first, so the same closed hand does not fire the new action
            bool changed = State != lastState;
            lastState = State;
            for (int i = 0; i < 4; i++)
            {
                bool left = i < 2, middle = (i & 1) == 1;
                ref var x = ref f[i];
                bool sys = SystemGesture(left);
                if (sys != sysPrev[i]) { sysPrev[i] = sys; if (!middle) QuestLog.Mark("Systemgeste " + (left ? "links" : "rechts") + (sys ? " an" : " aus")); }
                float s = HandStickInput.PinchStrength(left, middle);
                bool closed = x.held || x.blocked ? s > Off : s > On;
                if (sys && closed) x.blocked = true;
                if (!closed) x.blocked = false;
                if (!closed) suppress[i] = false;
                else if (State == HandState.Menu || changed) suppress[i] = true;
                bool sup = suppress[i] && State != HandState.Menu;   // menu's own clicks still work
                bool now = closed && !x.blocked && !sup;
                x.down = now && !x.held;
                x.up = !now && x.held;
                x.tap = x.up && Time.unscaledTime - x.since < TapMax;
                if (x.down) x.since = Time.unscaledTime;
                x.held = now;
            }
        }

        static bool SystemGesture(bool left)
        {
            var aim = left ? MetaAimHand.left : MetaAimHand.right;
            if (aim == null || !aim.added || aim.aimFlags == null) return false;
            return ((ulong)aim.aimFlags.ReadValue() & (ulong)(MetaAimFlags.SystemGesture | MetaAimFlags.MenuPressed)) != 0;
        }

        // ------------------------------------------------------------------ consumers
        /// <summary>Menu open / close: thumb + middle of either hand (always active).</summary>
        public static bool MenuToggle => Down(true, true) || Down(false, true);

        /// <summary>Menu confirm of one hand while pointing: thumb + index (edge).</summary>
        public static bool MenuOk(bool left) => State == HandState.Menu && Down(left, false);

        /// <summary>Reset while armed: thumb + index of either hand.</summary>
        public static bool ResetTap => State == HandState.Flight && (Down(true, false) || Down(false, false));

        /// <summary>Label on the palm while it is turned up: re-centres the stick pads (building, hands flying).</summary>
        public static string PalmLabel(bool left) => State == HandState.Build && PadsAllowed && HandStickInput.PalmUpNow(left) ? "Pads setzen" : "";

        /// <summary>Grab held by this hand (thumb + index, only while building).</summary>
        public static bool GrabHeld(bool left) => State == HandState.Build && GatesAllowed && Held(left, false);

        // ------------------------------------------------------------------ labels at the fingertips
        /// <summary>Short label for the finger tip; "" = nothing happens with this pinch right now.</summary>
        public static string Label(bool left, bool middle)
        {
            if (middle) return State == HandState.Menu ? "Schließen" : "Menü";   // thumb + middle: always the menu
            switch (State)
            {
                case HandState.Menu: return "OK";
                case HandState.Flight: return "Reset";
                case HandState.Build:
                    if (!GatesAllowed) return "";
                    if (Holding[left ? 1 : 0]) return "Löschen";   // the other hand holds a gate
                    if (Holding[left ? 0 : 1]) return "";
                    return "Tor";
            }
            return "";
        }
    }
}

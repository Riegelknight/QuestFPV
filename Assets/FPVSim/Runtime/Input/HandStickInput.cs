using System.Collections.Generic;
using FPVSim.Core;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace FPVSim
{
    /// <summary>
    /// Hand-tracking flight, "excavator" style: two pads with a ball each in front of the body; a palm
    /// near a ball grabs it, its position over the pad is the stick (left throttle/yaw, right
    /// roll/pitch). Released or out of sight: right ball recentres, throttle stays - only a hand at its ball moves it.
    /// Both palms up for 0.5 s (before take-off) put the pads under the hands, parallel, facing square to the line
    /// between the hands. Menu = Quest left-hand menu gesture (Meta aim flags). Tracking space.
    /// </summary>
    public class HandStickInput : IPilotInput
    {
        readonly AppSettings s;
        readonly XRRig rig;
        bool holdL, holdR;
        float armHold;
        const float ArmHoldTime = 0.3f;   // throttle ball held at the bottom this long = arm
        Vector2 stickL = new Vector2(0f, -1f), stickR;
        float movedUntil, ringTime;
        readonly OneEuro filterL = new OneEuro(), filterR = new OneEuro();

        /// <summary>
        /// One-euro filter (Casiez 2012), the usual cure for hand-tracking tremor: strong smoothing while the hand is
        /// (almost) still, almost none when it moves fast - a calm centre without the lag a plain average would add.
        /// </summary>
        class OneEuro
        {
            const float MinCutoff = 2f, Beta = 10f, DCutoff = 1f;   // Hz, 1/m, Hz: at 0.5 m/s already ~7 Hz (barely any lag)
            Vector3 x, dx; bool has;
            public void Reset() => has = false;
            public Vector3 Step(Vector3 v, float dt)
            {
                if (!has || dt <= 0f) { has = true; x = v; dx = Vector3.zero; return v; }
                Vector3 d = (v - x) / dt;
                dx = Vector3.Lerp(dx, d, Alpha(DCutoff, dt));
                float cut = MinCutoff + Beta * dx.magnitude;
                x = Vector3.Lerp(x, v, Alpha(cut, dt));
                return x;
            }
            static float Alpha(float cutoff, float dt) { float tau = 1f / (2f * Mathf.PI * cutoff); return 1f / (1f + tau / dt); }
        }
        bool seen;   // both hands were tracked at least once

        /// <summary>
        /// Palm facing up, from joints only (no guessed joint axis): normal = forward x side, with the side
        /// taken per hand (right: thumb - pinky, left: pinky - thumb). Normal pointing up = palm up.
        /// </summary>
        /// <summary>Palm of this hand faces up right now (for the label and the re-centre gesture).</summary>
        public static bool PalmUpNow(bool left) => PalmUp(left);

        static bool PalmUp(bool left)
        {
            float ny = PalmNormalY(left);
            return ny > 0.7f;
        }

        /// <summary>Palm normal's up component (NaN if the hand is not tracked well enough).</summary>
        static float PalmNormalY(bool left)
        {
            var h = Sub;
            if (h == null) return float.NaN;
            var hand = left ? h.leftHand : h.rightHand;
            if (!hand.isTracked) return float.NaN;
            if (!Joint(hand, XRHandJointID.Wrist, out var wrist) || !Joint(hand, XRHandJointID.MiddleMetacarpal, out var mid) ||
                !Joint(hand, XRHandJointID.ThumbTip, out var thumb) || !Joint(hand, XRHandJointID.LittleMetacarpal, out var little)) return float.NaN;
            Vector3 fwd = mid - wrist;
            Vector3 side = left ? little - thumb : thumb - little;
            if (fwd.sqrMagnitude < 1e-6f || side.sqrMagnitude < 1e-6f) return float.NaN;
            return Vector3.Cross(fwd, side).normalized.y;
        }
        RcCommand lastCmd;

        /// <summary>Pads were just moved with "Sticks hier" (short highlight).</summary>
        public bool JustMoved => Time.unscaledTime < movedUntil;
        public bool HoldingLeft => holdL;
        public bool HoldingRight => holdR;
        public float CamTilt => 0f;
        public Vector4 Sticks => new Vector4(stickL.x, stickL.y, stickR.x, stickR.y);

        public HandStickInput(AppSettings settings, XRRig r) { s = settings; rig = r; }
        public string Name => "Hand-Tracking";
        /// <summary>
        /// Hands fly while they are tracked - and stay the input when tracking drops (hands out of the cameras' view,
        /// e.g. looking up at the quad) as long as no controller is picked up: losing sight of a hand must never
        /// disarm or change the sticks.
        /// </summary>
        public bool Available
        {
            get
            {
                if (TryPalms(out _, out _)) { seen = true; return true; }
                return seen && !(rig.Left.Tracked || rig.Right.Tracked);
            }
        }

        // ------------------------------------------------------------------ hand data
        static XRHandSubsystem cached;
        static readonly List<XRHandSubsystem> tmp = new List<XRHandSubsystem>();

        public static XRHandSubsystem Sub
        {
            get
            {
                if (cached != null && cached.running) return cached;
                tmp.Clear();
                SubsystemManager.GetSubsystems(tmp);
                cached = null;
                foreach (var h in tmp) if (h.running) { cached = h; break; }
                return cached;
            }
        }

        static bool Joint(XRHand hand, XRHandJointID id, out Vector3 p)
        {
            p = default;
            if (!hand.isTracked) return false;
            if (!hand.GetJoint(id).TryGetPose(out var pose)) return false;
            p = pose.position;
            return true;
        }

        /// <summary>Palm positions in tracking space (Camera Offset local).</summary>
        public static bool TryPalms(out Vector3 left, out Vector3 right)
        {
            left = right = default;
            var h = Sub;
            if (h == null) return false;
            return Joint(h.leftHand, XRHandJointID.Palm, out left) & Joint(h.rightHand, XRHandJointID.Palm, out right);
        }

        static bool JointPose(XRHand hand, XRHandJointID id, out Pose p)
        {
            p = default;
            return hand.isTracked && hand.GetJoint(id).TryGetPose(out p);
        }

        /// <summary>The Quest's own pinch strength (same signal the OS uses), 0..1; -1 if unavailable.</summary>
        static float AimPinch(bool left, bool middle)
        {
            var aim = left ? MetaAimHand.left : MetaAimHand.right;
            if (aim == null || !aim.added) return -1f;
            var c = middle ? aim.pinchStrengthMiddle : aim.pinchStrengthIndex;
            return c != null ? c.ReadValue() : -1f;
        }

        /// <summary>Pinch strength 0..1: the OS value if available, else thumb-tip distance (0 or 1).</summary>
        public static float PinchStrength(bool left, bool middle)
        {
            float a = AimPinch(left, middle);
            if (a >= 0f) return a;
            var h = Sub; if (h == null) return 0f;
            var hand = left ? h.leftHand : h.rightHand;
            if (!hand.isTracked) return 0f;
            return Pinch(hand, middle ? XRHandJointID.MiddleTip : XRHandJointID.IndexTip, middle ? 0.03f : 0.028f) ? 1f : 0f;
        }

        static bool Pinch(XRHand hand, XRHandJointID finger, float dist)
        {
            return Joint(hand, XRHandJointID.ThumbTip, out var a) && Joint(hand, finger, out var b) && (a - b).magnitude < dist;
        }

        /// <summary>Pinch point (between thumb and index tip) of one hand in tracking space.</summary>
        public static bool TryPinch(bool left, out Vector3 point, out bool pinching)
        {
            point = default; pinching = false;
            var h = Sub;
            if (h == null) return false;
            var hand = left ? h.leftHand : h.rightHand;
            if (!Joint(hand, XRHandJointID.ThumbTip, out var a) || !Joint(hand, XRHandJointID.IndexTip, out var b)) return false;
            point = (a + b) * 0.5f;
            pinching = HandGestures.Held(left, false);
            return true;
        }

        /// <summary>Palm orientation (forward = towards the fingers, up = back of the hand), tracking space.</summary>
        public static bool TryHandRotation(bool left, out Quaternion rot)
        {
            rot = Quaternion.identity;
            var h = Sub;
            if (h == null || !JointPose(left ? h.leftHand : h.rightHand, XRHandJointID.Palm, out var p)) return false;
            rot = p.rotation;
            return true;
        }

        /// <summary>
        /// Menu ray of the right hand in tracking space: the index finger's own axis (the whole finger,
        /// with a little steering from the last joint), smoothed over frames so it stays steady.
        /// Click = thumb + MIDDLE finger, so the index keeps pointing.
        /// </summary>
        public static bool HandTracked(bool left)
        {
            var h = Sub;
            return h != null && (left ? h.leftHand : h.rightHand).isTracked;
        }

        public static bool TryJointPose(bool left, XRHandJointID id, out Pose p)
        {
            p = default;
            var h = Sub;
            return h != null && JointPose(left ? h.leftHand : h.rightHand, id, out p);
        }

        /// <summary>One joint of one hand in tracking space (CameraOffset local); false if not tracked.</summary>
        public static bool TryJoint(bool left, XRHandJointID id, out Vector3 p)
        {
            p = default;
            var h = Sub;
            if (h == null) return false;
            var hand = left ? h.leftHand : h.rightHand;
            return hand.isTracked && Joint(hand, id, out p);
        }

        /// <summary>
        /// The OS pointer ray (Meta aim pose, tracking space): the same ray the system's own hand pointer uses.
        /// </summary>
        public static bool TryAimRay(bool left, out Vector3 origin, out Vector3 dir)
        {
            origin = dir = default;
            var h = Sub;
            if (h == null || !(left ? h.leftHand : h.rightHand).isTracked) return false;
            var aim = left ? MetaAimHand.left : MetaAimHand.right;
            if (aim == null || !aim.added || aim.devicePosition == null || aim.deviceRotation == null) return false;
            origin = aim.devicePosition.ReadValue();
            dir = aim.deviceRotation.ReadValue() * Vector3.forward;
            return dir.sqrMagnitude > 0.1f;
        }

        /// <summary>Tip positions of one hand's index and middle finger (fingertip labels).</summary>
        public static bool TryFingertips(bool left, out Vector3 index, out Vector3 middle)
        {
            index = middle = default;
            var h = Sub;
            if (h == null) return false;
            var hand = left ? h.leftHand : h.rightHand;
            if (!hand.isTracked) return false;
            return Joint(hand, XRHandJointID.IndexTip, out index) & Joint(hand, XRHandJointID.MiddleTip, out middle);
        }

        // ------------------------------------------------------------------ pad geometry
        public static Quaternion PadRot(AppSettings s) => Quaternion.Euler(0f, s.handPadYaw, 0f);

        public static Vector3 PadLocal(AppSettings s, bool left, Vector3 p)
        {
            return Quaternion.Inverse(PadRot(s)) * (p - (left ? s.handPadLeft : s.handPadRight));
        }


        /// <summary>Default pads: in front of the head, at about belly height.</summary>
        public static void EnsureDefaultPads(AppSettings s, XRRig rig)
        {
            if (s.handPadsSet) return;
            Vector3 head = rig.HeadLocalPosition;
            Vector3 f = rig.HeadLocalRotation * Vector3.forward; f.y = 0f;
            if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
            f.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, f);
            Vector3 c = head + f * 0.36f + Vector3.down * 0.62f;   // low: out of the view
            s.handPadYaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            s.handPadLeft = c - right * 0.21f;    // the bigger pads must not overlap
            s.handPadRight = c + right * 0.21f;
            s.handPadsSet = head != Vector3.zero;   // only persist once tracking gave a real head pose
        }

        // ------------------------------------------------------------------ input
        public RcCommand Read(float dt)
        {
            // the sticks only change where a tracked hand moves them: a hand out of sight lets go of its ball
            // (right / yaw spring back to the centre, throttle stays where it is) - the command stays valid
            var cmd = new RcCommand { valid = true };
            bool okL = TryJoint(true, XRHandJointID.Palm, out var pl);
            bool okR = TryJoint(false, XRHandJointID.Palm, out var pr);
            if (okL || okR) EnsureDefaultPads(s, rig);

            // sticks re-centre: both palms turned up for 0.5 s, while building
            bool both = okL && okR && HandGestures.State == HandState.Build && PalmUp(true) && PalmUp(false);
            ringTime = !both ? 0f : ringTime >= 0f ? ringTime + dt : ringTime;
            if (ringTime > 0.5f) { ringTime = -1f; PadsUnderHands(pl, pr); }   // -1: fires once per hold

            // ---- balls ----
            if (okL) UpdateHand(true, filterL.Step(pl, dt), ref holdL, ref stickL); else { filterL.Reset(); Let(true, ref holdL, ref stickL); }
            if (okR) UpdateHand(false, filterR.Step(pr, dt), ref holdR, ref stickR); else { filterR.Reset(); Let(false, ref holdR, ref stickR); }

            // a small dead zone and the same expo as the Quest sticks: the centre stays calm with a hand in the air
            float db = 0.04f;
            const float expo = 0.15f;
            cmd.yaw = StickMath.Expo(StickMath.Deadband(stickL.x, db), expo);
            cmd.throttle = Mathf.Clamp01((stickL.y + 1f) * 0.5f);
            cmd.roll = StickMath.Expo(StickMath.Deadband(stickR.x, db), expo);
            cmd.pitch = StickMath.Expo(StickMath.Deadband(stickR.y, db), expo);
            cmd.angleMode = s.angleMode;
            // a throttle ball nobody holds sits at zero: that must not arm (before, the quad went live by itself at
            // the start, and took off as soon as the controllers took over with their throttle at hover)
            // and only a deliberate pull: held at the bottom for a moment. A hand pulled back or lowered drags the ball
            // along until it lets go (it lets go only well outside the pad), so a short pass through zero must not count.
            armHold = holdL && stickL.y <= -0.9f ? armHold + dt : 0f;
            cmd.noArm = armHold < ArmHoldTime;
            lastCmd = cmd;
            return cmd;
        }

        void PadsUnderHands(Vector3 pl, Vector3 pr)
        {
            // forward = square to the line between the hands, whatever the head or the palms point at:
            // both pads are always parallel and face straight ahead of the hands
            Vector3 across = pr - pl; across.y = 0f;
            Vector3 f = across.sqrMagnitude > 0.01f ? Vector3.Cross(across.normalized, Vector3.up) : rig.HeadLocalRotation * Vector3.forward;
            f.y = 0f;
            if (f.sqrMagnitude > 1e-4f) s.handPadYaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            // left: palm at the back end of its pad = throttle zero (sprung stick at the bottom);
            // right: palm on the centre = right stick centred. Deliberate, not a symmetry bug.
            s.handPadLeft = pl;   // both pads centred under the hands; arming = throttle down (hand below centre)
            s.handPadRight = pr;
            s.handPadsSet = true;
            s.Save();
            stickL = Vector2.zero; stickR = Vector2.zero;
            holdL = holdR = true;
            movedUntil = Time.unscaledTime + 0.6f;
            Haptics.Pulse(0.3f, 0.05f);
        }

        void UpdateHand(bool left, Vector3 palm, ref bool hold, ref Vector2 stick)
        {
            Vector3 local = PadLocal(s, left, palm);
            float rx = Mathf.Max(left ? s.handRange.x : s.handRange.z, 0.02f);
            float rz = Mathf.Max(left ? s.handRange.y : s.handRange.w, 0.02f);
            Vector3 ball = new Vector3(stick.x * rx, 0f, stick.y * rz);
            if (!hold)
            {
                // snap: the hand comes close to its ball
                if ((local - ball).magnitude < 0.06f) hold = true;
            }
            else if (Mathf.Abs(local.y) > 0.15f || Mathf.Abs(local.x) > rx * 2.5f || Mathf.Abs(local.z) > rz * 2.5f)
            {
                hold = false;   // hand pulled away: let go
            }

            if (hold) stick = new Vector2(Mathf.Clamp(local.x / rx, -1f, 1f), Mathf.Clamp(local.z / rz, -1f, 1f));
            else Spring(left, ref stick);
        }

        /// <summary>A hand out of sight: it lets go of its ball.</summary>
        static void Let(bool left, ref bool hold, ref Vector2 stick) { hold = false; Spring(left, ref stick); }

        static void Spring(bool left, ref Vector2 stick)
        {
            if (left) stick.x = Mathf.MoveTowards(stick.x, 0f, 6f * Time.unscaledDeltaTime);   // yaw springs back, throttle stays
            else stick = Vector2.MoveTowards(stick, Vector2.zero, 6f * Time.unscaledDeltaTime);
        }

        public void ForceDisarm() { lastCmd = default; }   // the pads keep their position (throttle is not pulled to zero)

        static int menuFrame; static bool menuPrev, menuEdge;

        /// <summary>Edge: the left-hand system menu gesture was completed this frame.</summary>
        public static bool MenuGesture()
        {
            if (Time.frameCount == menuFrame) return menuEdge;
            menuFrame = Time.frameCount;
            bool now = false;
            var aim = MetaAimHand.left;
            if (aim != null && aim.added && aim.aimFlags != null)
                now = ((ulong)aim.aimFlags.ReadValue() & (ulong)MetaAimFlags.MenuPressed) != 0;
            menuEdge = now && !menuPrev;
            menuPrev = now;
            return menuEdge;
        }
    }
}

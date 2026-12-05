using System.Collections.Generic;
using FPVSim.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace FPVSim
{
    public interface IPilotInput
    {
        string Name { get; }
        bool Available { get; }
        RcCommand Read(float dt);
        /// <summary>-1..1 while a camera-tilt control is held (valid after Read).</summary>
        float CamTilt { get; }
    }

    static class StickMath
    {
        /// <summary>Betaflight-style expo: finer around the centre, full rate at the end.</summary>
        public static float Expo(float v, float e)
        {
            e = Mathf.Clamp01(e);
            return v * (1f - e) + v * v * v * e;
        }

        public static float Deadband(float v, float db)
        {
            float a = Mathf.Abs(v);
            if (a <= db) return 0f;
            return Mathf.Sign(v) * (a - db) / (1f - db);
        }
    }

    // ------------------------------------------------------------------------------------------
    /// <summary>RC transmitter (USB-OTG joystick or Bluetooth HID) or any HID joystick/gamepad, via the axis mapping in settings.</summary>
    public class RcHidInput : IPilotInput
    {
        readonly AppSettings s;
        public RcHidInput(AppSettings settings) { s = settings; }
        public string Name => "RC-Sender " + (Device != null ? "(" + Device.displayName + ")" : "(nicht verbunden)");

        public InputDevice Device { get; private set; }
        bool prevResetHigh;
        public bool ResetPressed { get; private set; }
        public float CamTilt { get; private set; }
        /// <summary>Edge of the assigned "view" control: next view.</summary>
        public bool ViewPressed { get; private set; }
        public bool ShootPressed { get; private set; }
        /// <summary>Edge of the assigned "delete" control: deletes a gate held by a hand (building only).</summary>
        public bool DeletePressed { get; private set; }
        /// <summary>Edge of the assigned "gate" control: a gate around the quad, or delete the one it is at.</summary>
        public bool GatePressed { get; private set; }
        bool prevViewHigh, prevShootHigh, prevDeleteHigh, prevGateHigh, prevWeaponHigh;
        /// <summary>The assigned shoot control is held right now.</summary>
        public bool ShootHeld => prevShootHigh;
        /// <summary>Edge of the assigned "weapon" control (the barrier).</summary>
        public bool WeaponPressed { get; private set; }
        public bool WeaponHeld => prevWeaponHigh;

        public static bool Edge(InputDevice d, RcAxisMap m, ref bool prevHigh)
        {
            if (!m.IsSet) { prevHigh = false; return false; }
            bool hi = ReadMapped(d, m, false) > 0.5f;
            bool edge = hi && !prevHigh;
            prevHigh = hi;
            return edge;
        }

        public bool Available
        {
            get
            {
                Device = FindDevice();
                if (Device == null) return false;
                // no mapping, or an automatic one made for another device: standard AETR layout
                bool stale = s.rc.autoMapped && (Device.description.product != s.rc.deviceProduct ||
                                                 s.rc.autoMapVersion < AndroidRcSupport.CurrentMapVersion);
                if ((!s.rc.IsComplete || stale) && Device is Joystick && AndroidRcSupport.TryDefaultMapping(Device, s.rc))
                {
                    s.Save();
                    QuestLog.Mark("RC-Sender '" + Device.displayName + "': Standardbelegung AETR gesetzt");
                }
                return s.rc.IsComplete;
            }
        }

        InputDevice cachedDevice;
        float nextFind;

        public InputDevice FindDevice()
        {
            if (cachedDevice != null && cachedDevice.added && Time.unscaledTime < nextFind) return cachedDevice;
            nextFind = Time.unscaledTime + 1f;
            cachedDevice = FindDeviceNow();
            return cachedDevice;
        }

        InputDevice FindDeviceNow()
        {
            // the mapped device, else the best-scoring one (BT radios register several sub-devices)
            InputDevice best = null; int bestAxes = -1;
            foreach (var d in InputSystem.devices)
            {
                if (!(d is Joystick) && !(d is Gamepad)) continue;
                if (d.description.interfaceName == "XRInputV1" || d.name.Contains("XR")) continue;
                if (IsPhantom(d)) continue;
                if (!string.IsNullOrEmpty(s.rc.deviceProduct) && !s.rc.deviceProduct.StartsWith("Device 0x") &&
                    d.description.product == s.rc.deviceProduct) return d;
                int n = Score(d);
                if (n > bestAxes) { bestAxes = n; best = d; }
            }
            return best;
        }

        /// <summary>Nameless "Device 0x..." joystick the Quest registers by itself.</summary>
        public static bool IsPhantom(InputDevice d)
        {
            string p = d.description.product;
            return d is Joystick && (string.IsNullOrWhiteSpace(p) || p.StartsWith("Device 0x"));
        }

        static int Score(InputDevice d)
        {
            string name = (d.description.product ?? "") + " " + d.displayName;
            string low = name.ToLowerInvariant();
            int sc = LeafAxes(d).Count;
            if (d is Gamepad) sc += 50;
            if (!string.IsNullOrWhiteSpace(d.description.product) && !d.description.product.StartsWith("Device 0x")) sc += 100;
            foreach (var k in new[] { "betafpv", "radiomaster", "jumper", "frsky", "edgetx", "opentx", "tbs", "radio", "joystick", "tx" })
                if (low.Contains(k)) { sc += 200; break; }
            if (d.lastUpdateTime > 0 && UnityEngine.Time.realtimeSinceStartupAsDouble - d.lastUpdateTime < 5.0) sc += 20;   // sending right now
            return sc;
        }

        public static List<AxisControl> LeafAxes(InputDevice d)
        {
            var list = new List<AxisControl>();
            if (d == null) return list;
            bool hasRaw = d.TryGetChildControl("axisZ") != null;
            foreach (var c in d.allControls)
            {
                if (!(c is AxisControl ax)) continue;
                if (c.children.Count > 0) continue;
                if (c.synthetic && c.parent is StickControl) continue;   // stick sub-axes duplicated as synthetics
                // Android RC joystick: the raw axisX/axisY... controls replace the generic stick/trigger
                if (hasRaw && !c.name.StartsWith("axis") && !c.name.StartsWith("btn")) continue;
                string n = c.name;
                if (n == "up" || n == "down" || n == "left" || n == "right") continue;
                list.Add(ax);
            }
            return list;
        }

        public static float ReadMapped(InputDevice d, RcAxisMap m, bool bipolar)
        {
            if (!m.IsSet) return 0f;
            d = DeviceOf(d, m);
            if (d == null) return 0f;
            var c = d.TryGetChildControl(m.controlPath) as AxisControl;   // the generic overload THROWS on a type mismatch
            if (c == null) return 0f;
            float raw = c.ReadValue();
            float v;
            if (bipolar)
            {
                v = raw >= m.center
                    ? (raw - m.center) / Mathf.Max(m.max - m.center, 1e-4f)
                    : (raw - m.center) / Mathf.Max(m.center - m.min, 1e-4f);
                v = Mathf.Clamp(v, -1f, 1f);
            }
            else
            {
                v = Mathf.Clamp01((raw - m.min) / Mathf.Max(m.max - m.min, 1e-4f));
            }
            if (m.invert) v = bipolar ? -v : 1f - v;
            return v;
        }

        static readonly Dictionary<string, InputDevice> byProduct = new Dictionary<string, InputDevice>();
        static float byProductAt = -10f;

        /// <summary>The device a binding was made on (another sub-device of the same controller, or another controller).</summary>
        static InputDevice DeviceOf(InputDevice d, RcAxisMap m)
        {
            if (string.IsNullOrEmpty(m.device) || (d != null && d.description.product == m.device)) return d;
            if (Time.unscaledTime - byProductAt > 1f || (byProduct.TryGetValue(m.device, out var c) && (c == null || !c.added)))
            {
                byProductAt = Time.unscaledTime;
                byProduct.Clear();
                foreach (var x in InputSystem.devices)
                    if ((x is Joystick || x is Gamepad) && !string.IsNullOrEmpty(x.description.product) && !byProduct.ContainsKey(x.description.product))
                        byProduct[x.description.product] = x;
            }
            return byProduct.TryGetValue(m.device, out var dev) ? dev : d;
        }

        public RcCommand Read(float dt)
        {
            var d = Device ?? FindDevice();
            var cmd = new RcCommand { valid = d != null };
            if (d == null) return cmd;
            var c = s.rc;
            if (AndroidRcSupport.LearnYaw(d, c, ref yawPeak)) s.Save();
            cmd.throttle = ReadMapped(d, c.throttle, false);
            cmd.yaw = StickMath.Deadband(ReadMapped(d, c.yaw, true), s.stickDeadband);
            cmd.pitch = StickMath.Deadband(ReadMapped(d, c.pitch, true), s.stickDeadband);
            cmd.roll = StickMath.Deadband(ReadMapped(d, c.roll, true), s.stickDeadband);
            // flight mode = the one setting (menu "Fluggefühl"); an assigned button toggles it, a switch sets it
            if (c.mode.IsSet)
            {
                bool hi = ReadMapped(d, c.mode, false) > 0.5f;
                if (DeviceOf(d, c.mode)?.TryGetChildControl(c.mode.controlPath) is ButtonControl) { if (hi && !modeLatch) s.angleMode = !s.angleMode; }
                else if (hi != modeLatch) s.angleMode = hi;
                modeLatch = hi;
            }
            cmd.angleMode = s.angleMode;
            if (c.reset.IsSet)
            {
                bool hi = ReadMapped(d, c.reset, false) > 0.5f;
                ResetPressed = hi && !prevResetHigh;
                prevResetHigh = hi;
            }
            else ResetPressed = DefaultEdge(d, "reset", ref prevResetHigh);
            ViewPressed = Edge(d, c.view, ref prevViewHigh);
            ShootPressed = Edge(d, c.shoot, ref prevShootHigh);
            WeaponPressed = Edge(d, c.weapon, ref prevWeaponHigh);
            DeletePressed = c.delete.IsSet ? Edge(d, c.delete, ref prevDeleteHigh) : ResetPressed;   // default: same button as reset
            GatePressed = Edge(d, c.gate, ref prevGateHigh);
            float up = c.camUp.IsSet ? ReadMapped(d, c.camUp, false) : 0f;
            float down = c.camDown.IsSet ? ReadMapped(d, c.camDown, false) : 0f;
            CamTilt = (up > 0.5f ? 1f : 0f) - (down > 0.5f ? 1f : 0f);
            cmd.turtle = c.turtle.IsSet && ReadMapped(d, c.turtle, false) > 0.5f;
            return cmd;
        }
        bool modeLatch;
        float yawPeak;
        bool menuHigh; int menuFrame; bool menuEdge;

        /// <summary>Edge of the assigned "menu" control; polled every frame, also with the menu open.</summary>
        public bool MenuEdge()
        {
            if (Time.frameCount == menuFrame) return menuEdge;
            menuFrame = Time.frameCount;
            menuEdge = false;
            var d = FindDevice();
            if (d == null) { menuHigh = false; return false; }
            if (!s.rc.menu.IsSet) { menuEdge = DefaultEdge(d, "menu", ref menuHigh); return menuEdge; }
            bool hi = ReadMapped(d, s.rc.menu, false) > 0.5f;
            menuEdge = hi && !menuHigh;
            menuHigh = hi;
            return menuEdge;
        }

        // Out of the box only reset (+ delete, same button: flying vs building) and the menu are set:
        // radio = its first two buttons (BUTTON_1 / 2, or A / B in a gamepad-style report), gamepad = A / Start.
        // Everything else, and these too, can be changed in "Tasten zuweisen".
        static readonly string[] DefaultReset = { "btn1", "btnA" }, DefaultMenu = { "btn2", "btnB" };
        static readonly string[] PadReset = { "buttonSouth" }, PadMenu = { "start" };

        /// <summary>Text for the bindings page, null = no default.</summary>
        public static string DefaultBinding(string target) =>
            target == "reset" ? "Taste 1 / A" : target == "delete" ? "wie Neustart" : target == "menu" ? "Taste 2 / Start" : null;

        bool DefaultEdge(InputDevice d, string target, ref bool high)
        {
            bool hi = false;
            bool pad = d is Gamepad;
            foreach (var p in target == "reset" ? (pad ? PadReset : DefaultReset) : (pad ? PadMenu : DefaultMenu))
                if (!BoundElsewhere(p) && d.TryGetChildControl(p) is ButtonControl b && b.isPressed) hi = true;
            bool edge = hi && !high;
            high = hi;
            return edge;
        }

        /// <summary>The pilot put this button on another function: the default steps aside.</summary>
        bool BoundElsewhere(string path)
        {
            foreach (var t in RcBindLearner.Targets)
            {
                var m = RcBindLearner.Get(s.rc, t);
                if (m != null && m.IsSet && m.controlPath == path) return true;
            }
            return false;
        }

        public void ForceDisarm() { }
    }

    // ------------------------------------------------------------------------------------------
    /// <summary>Gamepad, mode 2: the sticks only. Every button is assigned in "Tasten zuweisen" (defaults: A reset / delete, Start menu).</summary>
    public class GamepadInput : IPilotInput
    {
        readonly AppSettings s;
        /// <summary>Throttle that hovers the current quad (sprung stick centre).</summary>
        public System.Func<float> Hover;
        public float CamTilt => 0f;   // camera tilt, reset, flight mode ...: all assigned buttons ("Tasten zuweisen")
        public GamepadInput(AppSettings settings) { s = settings; }
        public string Name => "Gamepad " + (Gamepad.current != null ? "(" + Gamepad.current.displayName + ")" : "");
        /// <summary>Only a gamepad with a real product name counts. Generic Android devices ("Device 0x…")
        /// are not trusted, so they never switch the pilot away from hands or disable the stick pads.</summary>
        public bool Available => Gamepad.current != null && SureBluetoothPad(Gamepad.current);

        public static bool SureBluetoothPad(Gamepad g)
        {
            string n = g.description.product ?? "";
            return n.Length > 0 && n.IndexOf("Device", System.StringComparison.OrdinalIgnoreCase) < 0;
        }

        public RcCommand Read(float dt)
        {
            var g = Gamepad.current;
            var cmd = new RcCommand { valid = g != null };
            if (g == null) return cmd;
            var cal = s.calPad.Apply(g.leftStick.ReadValue(), g.rightStick.ReadValue());
            var l = new Vector2(cal.x, cal.y);
            var r = new Vector2(cal.z, cal.w);
            // sprung stick: centre = hover, up = climb, full down = 0 (goes live)
            float h = Mathf.Clamp(Hover != null ? Hover() : 0.35f, 0.1f, 0.8f);
            float ly = StickMath.Deadband(l.y, 0.06f);
            cmd.throttle = l.y < -0.9f ? 0f : (ly >= 0f ? Mathf.Lerp(h, 1f, ly) : Mathf.Lerp(h, 0f, -ly));
            cmd.yaw = StickMath.Deadband(l.x, Mathf.Max(s.stickDeadband, 0.06f));
            cmd.pitch = StickMath.Deadband(r.y, Mathf.Max(s.stickDeadband, 0.06f));
            cmd.roll = StickMath.Deadband(r.x, Mathf.Max(s.stickDeadband, 0.06f));
            cmd.angleMode = s.angleMode;
            return cmd;
        }

        public void ForceDisarm() { }
    }

    // ------------------------------------------------------------------------------------------
    /// <summary>Editor tests: W/S throttle, X zero, arrows pitch/roll, A/D yaw, Tab angle, R reset.
    /// Starts at half throttle like a sprung stick in its centre: arming needs X (throttle to zero) first.</summary>
    public class KeyboardInput : IPilotInput
    {
        float throttle = 0.5f;
        bool angle = true;
        public string Name => "Tastatur";
        public bool Available => Keyboard.current != null;
        public bool ResetPressed { get; private set; }
        public float CamTilt { get; private set; }

        public RcCommand Read(float dt)
        {
            var k = Keyboard.current;
            var cmd = new RcCommand { valid = k != null };
            if (k == null) return cmd;
            if (k.wKey.isPressed) throttle += dt * 0.8f;
            if (k.sKey.isPressed) throttle -= dt * 0.8f;
            if (k.xKey.wasPressedThisFrame) throttle = 0f;
            throttle = Mathf.Clamp01(throttle);
            if (k.tabKey.wasPressedThisFrame) angle = !angle;
            ResetPressed = k.rKey.wasPressedThisFrame;
            cmd.throttle = throttle;
            cmd.yaw = (k.dKey.isPressed ? 1f : 0f) - (k.aKey.isPressed ? 1f : 0f);
            cmd.pitch = (k.upArrowKey.isPressed ? 1f : 0f) - (k.downArrowKey.isPressed ? 1f : 0f);
            cmd.roll = (k.rightArrowKey.isPressed ? 1f : 0f) - (k.leftArrowKey.isPressed ? 1f : 0f);
            cmd.angleMode = angle;
            cmd.turtle = k.tKey.isPressed;
            CamTilt = (k.pageUpKey.isPressed ? 1f : 0f) - (k.pageDownKey.isPressed ? 1f : 0f);
            return cmd;
        }
    }

    /// <summary>
    /// "Excavator" control: each controller's tilt relative to a neutral hold is a stick
    /// (left: throttle around hover / yaw, right: pitch / roll). Neutral = first use / left stick click.
    /// </summary>
    public class MotionControllerInput : IPilotInput
    {
        readonly AppSettings s;
        readonly XRRig rig;
        readonly System.Func<float> hover;
        Quaternion neutralL = Quaternion.identity, neutralR = Quaternion.identity;
        bool calibrated;

        public float CamTilt => 0f;   // Y / X (QuestButtons)
        /// <summary>Virtual sticks (lx, ly, rx, ry) of the last Read.</summary>
        public Vector4 Sticks { get; private set; }
        public MotionControllerInput(AppSettings settings, XRRig r, System.Func<float> hoverThrottle) { s = settings; rig = r; hover = hoverThrottle; }
        public string Name => "Quest-Controller (Neigung)";
        public bool Available => rig != null && rig.XrActive && rig.Right.Tracked && rig.Left.Tracked;

        public void Calibrate()
        {
            neutralL = rig.Left.LocalRot;
            neutralR = rig.Right.LocalRot;
            calibrated = true;
        }

        /// <summary>Degrees: x = roll right, y = pitch forward.</summary>
        static Vector2 Tilt(Quaternion neutral, Quaternion cur)
        {
            Quaternion rel = Quaternion.Inverse(neutral) * cur;
            Vector3 f = rel * Vector3.forward;
            Vector3 r = rel * Vector3.right;
            return new Vector2(Mathf.Asin(Mathf.Clamp(-r.y, -1f, 1f)) * Mathf.Rad2Deg,
                               Mathf.Asin(Mathf.Clamp(-f.y, -1f, 1f)) * Mathf.Rad2Deg);
        }

        public RcCommand Read(float dt)
        {
            var cmd = new RcCommand { valid = Available };
            if (!cmd.valid) return cmd;

            if (QuestButtons.LStickDown || !calibrated) Calibrate();

            Vector2 tl = Tilt(neutralL, rig.Left.LocalRot);
            Vector2 tr = Tilt(neutralR, rig.Right.LocalRot);
            var st = new Vector4(Map(tl.x), Map(tl.y), Map(tr.x), Map(tr.y));
            Sticks = st;

            float h = Mathf.Clamp(hover != null ? hover() : 0.35f, 0.1f, 0.8f);
            cmd.throttle = st.y >= 0f ? Mathf.Lerp(h, 1f, st.y) : Mathf.Lerp(h, 0f, -st.y);
            if (st.y < -0.95f) cmd.throttle = 0f;
            cmd.yaw = StickMath.Expo(st.x, s.questStickExpo);
            cmd.roll = StickMath.Expo(st.z, s.questStickExpo);
            cmd.pitch = StickMath.Expo(st.w, s.questStickExpo);
            cmd.angleMode = s.angleMode;
            cmd.turtle = QuestTurtle(rig);
            return cmd;
        }

        /// <summary>Live virtual sticks without side effects (menu preview while Read is paused).</summary>
        public Vector4 Preview()
        {
            if (!Available) return Vector4.zero;
            if (!calibrated) Calibrate();
            Vector2 tl = Tilt(neutralL, rig.Left.LocalRot);
            Vector2 tr = Tilt(neutralR, rig.Right.LocalRot);
            return new Vector4(Map(tl.x), Map(tl.y), Map(tr.x), Map(tr.y));
        }

        float Map(float deg)
        {
            float a = Mathf.Abs(deg) - s.tiltDeadzoneDeg;
            if (a <= 0f) return 0f;
            return Mathf.Sign(deg) * Mathf.Clamp01(a / Mathf.Max(5f, s.tiltMaxDeg - s.tiltDeadzoneDeg));
        }

        /// <summary>Right grip held while it grabs nothing.</summary>
        public static bool QuestTurtle(XRRig rig) => rig.Right.Tracked && rig.Right.GripHeld && !TrackBuilder.GripBusy[1];

        public void ForceDisarm() { }
    }

    // ------------------------------------------------------------------------------------------
    /// <summary>
    /// Quest controller buttons shared by all control styles (A reset, B view, Y / X held camera up /
    /// down, menu button tap = menu, held = quit, right trigger shoot, left trigger gate, right stick
    /// click centre). Taps fire on release so a long hold never also toggles. Idempotent per frame.
    /// </summary>
    public static class QuestButtons
    {
        public const float QuitHold = 2f;
        public static bool BTap { get; private set; }
        public static bool MenuTap { get; private set; }
        public static bool ADown { get; private set; }
        public static bool LTriggerDown { get; private set; }
        public static bool RTriggerDown { get; private set; }
        public static bool LStickDown { get; private set; }
        public static bool RStickDown { get; private set; }
        /// <summary>+1 Y held, -1 X held.</summary>
        public static float CamTilt { get; private set; }
        static bool lTrigHigh, rTrigHigh;
        public static bool RTriggerHeld => rTrigHigh;
        public static bool LTriggerHeld => lTrigHigh;
        /// <summary>0..1 while the menu button is held towards "quit".</summary>
        public static float QuitProgress { get; private set; }
        static float bHold, menuHold;
        static int frame = -1;

        public static void Update(XRRig rig)
        {
            if (frame == Time.frameCount) return;
            frame = Time.frameCount;
            BTap = MenuTap = ADown = LTriggerDown = RTriggerDown = LStickDown = RStickDown = false;
            CamTilt = 0f;
            if (rig == null || !rig.XrActive) { bHold = menuHold = 0f; QuitProgress = 0f; return; }
            var L = rig.Left; var R = rig.Right;
            ADown = R.Tracked && R.PrimaryDown;
            Edge(L, ref lTrigHigh, out bool lt); LTriggerDown = lt;
            Edge(R, ref rTrigHigh, out bool rt); RTriggerDown = rt;
            LStickDown = L.Tracked && rig.LeftStickClickDown();
            RStickDown = R.Tracked && rig.RightStickClickDown();
            CamTilt = (L.Tracked && L.SecondaryHeld ? 1f : 0f) - (L.Tracked && L.PrimaryHeld ? 1f : 0f);
            BTap = Tap(R.Tracked && R.SecondaryHeld, ref bHold);
            MenuTap = Tap(L.Tracked && L.MenuHeld, ref menuHold);
            QuitProgress = Mathf.Clamp01(menuHold / QuitHold);
        }

        /// <summary>Buttons held right now no longer count (menu opened / closed with them).</summary>
        public static void Swallow() { bHold = menuHold = -1000f; QuitProgress = 0f; }

        static void Edge(XRRig.Hand h, ref bool high, out bool down)
        {
            down = h.Tracked && h.Trigger > 0.7f && !high;
            high = h.Tracked && h.Trigger > 0.4f;
        }

        static bool Tap(bool held, ref float t)
        {
            if (held) { t += Time.unscaledDeltaTime; return false; }
            bool tap = t > 0f && t < 0.5f;
            t = 0f;
            return tap;
        }
    }

    // ------------------------------------------------------------------------------------------
    /// <summary>
    /// Quest thumbsticks, mode 2. The sprung throttle stick is centred on the hover throttle
    /// (release = hover), fully down = zero. Right grip = turtle.
    /// </summary>
    public class QuestStickInput : IPilotInput
    {
        readonly AppSettings s;
        readonly XRRig rig;
        readonly System.Func<float> hover;
        public float CamTilt => 0f;   // Y / X (QuestButtons)

        public QuestStickInput(AppSettings settings, XRRig r, System.Func<float> hoverThrottle)
        {
            s = settings; rig = r; hover = hoverThrottle;
        }
        public string Name => "Quest-Controller (Sticks)";
        public bool Available => rig != null && rig.XrActive && rig.Right.Tracked;

        public RcCommand Read(float dt)
        {
            var cmd = new RcCommand { valid = Available };
            if (!cmd.valid) return cmd;

            Vector2 l = rig.Left.Stick, r = rig.Right.Stick;
            float db = 0.08f;
            float h = Mathf.Clamp(hover != null ? hover() : 0.35f, 0.1f, 0.8f);
            float ly = StickMath.Deadband(l.y, db);
            cmd.throttle = ly >= 0f ? Mathf.Lerp(h, 1f, ly) : Mathf.Lerp(h, 0f, -ly);
            if (l.y < -0.9f) cmd.throttle = 0f;
            cmd.yaw = StickMath.Expo(StickMath.Deadband(l.x, db), s.questStickExpo);
            cmd.pitch = StickMath.Expo(StickMath.Deadband(r.y, db), s.questStickExpo);
            cmd.roll = StickMath.Expo(StickMath.Deadband(r.x, db), s.questStickExpo);
            cmd.angleMode = s.angleMode;
            cmd.turtle = MotionControllerInput.QuestTurtle(rig);
            return cmd;
        }

        public void ForceDisarm() { }
    }
}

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
        public bool ResetPressed { get; private set; }
        public float CamTilt { get; private set; }
        /// <summary>Edge of the assigned "view" control: next view.</summary>
        public bool ViewPressed { get; private set; }
        public bool ShootPressed { get; private set; }
        /// <summary>Edge of the assigned "delete" control: deletes a gate held by a hand (building only).</summary>
        public bool DeletePressed { get; private set; }
        /// <summary>Edge of the assigned "gate" control: a gate around the quad, or delete the one it is at.</summary>
        public bool GatePressed { get; private set; }
        /// <summary>The assigned shoot control is held right now.</summary>
        public bool ShootHeld => shootHeld;
        /// <summary>Edge of the assigned "weapon" control (the barrier).</summary>
        public bool WeaponPressed { get; private set; }
        public bool WeaponHeld => weaponHeld;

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
            // once a second, also while nothing is connected (before, an empty result searched every frame)
            if ((cachedDevice == null || cachedDevice.added) && Time.unscaledTime < nextFind) return cachedDevice;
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
            if (string.IsNullOrEmpty(m.device)) return d;
            if (d != null && (d is Joystick || d is Gamepad) && d.description.product == m.device) return d;
            if (Time.unscaledTime - byProductAt > 1f || (byProduct.TryGetValue(m.device, out var c) && (c == null || !c.added)))
            {
                byProductAt = Time.unscaledTime;
                byProduct.Clear();
                foreach (var x in InputSystem.devices)
                {
                    if (IsXrDevice(x)) continue;
                    string k = KeyOf(x, null);
                    if (!string.IsNullOrEmpty(k) && !byProduct.ContainsKey(k)) byProduct[k] = x;
                }
            }
            return byProduct.TryGetValue(m.device, out var dev) ? dev : d;
        }

        static bool IsXrDevice(InputDevice d) => d.description.interfaceName == "XRInputV1" || d.name.Contains("XR");

        /// <summary>
        /// The other devices a controller may have registered next to the main one: further joysticks / gamepads, and any
        /// device with the same product name - a Bluetooth RC transmitter (BETAFPV) reports some of its buttons as a
        /// "pen" (barrel1-4, tip, eraser), others as a nameless second joystick.
        /// </summary>
        public static List<InputDevice> Companions(InputDevice main)
        {
            var list = new List<InputDevice>();
            if (main == null) return list;
            string prod = main.description.product;
            foreach (var d in InputSystem.devices)
            {
                if (d == main || IsXrDevice(d)) continue;
                bool joy = d is Joystick || d is Gamepad;
                bool same = !string.IsNullOrEmpty(prod) && d.description.product == prod;
                if (joy || same) list.Add(d);
            }
            return list;
        }

        /// <summary>How a binding names its device: "" = the main one; a joystick by its product; the nameless second
        /// joystick (its number changes with every connection) as "~phantom"; anything else as layout:product.</summary>
        public static string KeyOf(InputDevice d, InputDevice main)
        {
            if (d == null || d == main) return "";
            if (d is Joystick || d is Gamepad) return IsPhantom(d) ? "~phantom" : d.description.product;
            return d.layout + ":" + d.description.product;
        }

        /// <summary>What a companion device offers: a joystick all its channels, any other device (pen, keyboard) only
        /// its buttons (a pen's position and pressure are not controls of a transmitter).</summary>
        public static List<AxisControl> CompanionControls(InputDevice d)
        {
            var l = LeafAxes(d);
            if (!(d is Joystick || d is Gamepad)) l.RemoveAll(c => !(c is ButtonControl));
            return l;
        }

        public RcCommand Read(float dt)
        {
            var d = Device ?? FindDevice();
            var cmd = new RcCommand { valid = d != null };
            if (d == null) return cmd;
            var c = s.rc;
            if (!c.bindsInitialised) { StandardBinds(c, d); s.Save(); }
            if (AndroidRcSupport.LearnYaw(d, c, ref yawPeak)) s.Save();
            cmd.throttle = ReadMapped(d, c.throttle, false);
            cmd.yaw = ReadMapped(d, c.yaw, true);   // no dead zone: the game takes everything the radio sends
            cmd.pitch = ReadMapped(d, c.pitch, true);
            cmd.roll = ReadMapped(d, c.roll, true);
            // flight mode = the one setting (menu "Fluggefühl"); an assigned button toggles it, a switch sets it
            if (c.Has("mode"))
            {
                bool hi = Held(d, "mode");
                bool button = false;
                foreach (var b in c.binds) if (b.target == "mode" && b.map != null && b.map.IsSet && DeviceOf(d, b.map)?.TryGetChildControl(b.map.controlPath) is ButtonControl) button = true;
                if (button) { if (Pressed(d, "mode")) s.angleMode = !s.angleMode; }
                else if (hi != modeLatch) s.angleMode = hi;
                modeLatch = hi;
            }
            cmd.angleMode = s.angleMode;
            ResetPressed = Pressed(d, "reset");
            ViewPressed = Pressed(d, "view");
            ShootPressed = Pressed(d, "shoot");
            shootHeld = Held(d, "shoot");
            WeaponPressed = Pressed(d, "weapon");
            weaponHeld = Held(d, "weapon");
            DeletePressed = Pressed(d, "delete");
            GatePressed = Pressed(d, "gate");
            CamTilt = (Held(d, "camUp") ? 1f : 0f) - (Held(d, "camDown") ? 1f : 0f);
            return cmd;
        }

        // ---- assignments: any number of controls per function ----
        // per assignment (not per control): one control may sit on two functions of different groups (reset / delete)
        readonly Dictionary<RcBind, bool> bindHigh = new Dictionary<RcBind, bool>();
        bool shootHeld, weaponHeld;

        /// <summary>Any control of the function is on. (Straight over the list: called a dozen times a frame, so no
        /// temporary lists - the garbage collector runs non-incrementally here and would cost hitches.)</summary>
        bool Held(InputDevice d, string target)
        {
            var bs = s.rc.binds;
            for (int i = 0; i < bs.Count; i++)
                if (bs[i].target == target && bs[i].map != null && bs[i].map.IsSet && ReadMapped(d, bs[i].map, false) > 0.5f) return true;
            return false;
        }

        /// <summary>A control of the function has just come on (each control on its own: a switch with both positions on
        /// the same function fires at every flip).</summary>
        bool Pressed(InputDevice d, string target)
        {
            bool edge = false;
            var bs = s.rc.binds;
            for (int i = 0; i < bs.Count; i++)
            {
                if (bs[i].target != target || bs[i].map == null || !bs[i].map.IsSet) continue;
                var b = bs[i];
                bool hi = ReadMapped(d, b.map, false) > 0.5f;
                // seen for the first time (just assigned, still held): its state only, no press - else the button that
                // was just learnt would fire at once (a fresh "menu" closed the menu)
                if (!bindHigh.TryGetValue(b, out bool was)) was = hi;
                if (hi && !was) edge = true;
                bindHigh[b] = hi;
            }
            return edge;
        }
        bool modeLatch;
        float yawPeak;
        int menuFrame; bool menuEdge;

        /// <summary>Edge of the assigned "menu" control; polled every frame, also with the menu open.</summary>
        public bool MenuEdge()
        {
            if (Time.frameCount == menuFrame) return menuEdge;
            menuFrame = Time.frameCount;
            menuEdge = false;
            var d = FindDevice();
            if (d == null) return false;
            // a rising edge opens / closes the menu - of any control on it
            menuEdge = Pressed(d, "menu");
            return menuEdge;
        }

        /// <summary>
        /// The standard assignments, real ones (they show up in "Tasten zuweisen" and can be changed there). Radio
        /// (BETAFPV layout): Button 0 shoot, Button 1 wall and gate at the quad (never needed at the same time), both
        /// buttons also delete the gate held in the hand (never the reset switch); 3-position switch Achse 5: up camera
        /// up, down camera down; 3-position switch Achse 6: up reset, down view; 2-position switch Achse 2: menu at every
        /// flip. A switch axis the sticks use on this radio is left out (never a stick on a function). Gamepad: A reset,
        /// Start menu.
        /// </summary>
        public static void StandardBinds(RcCalibration c, InputDevice d)
        {
            c.binds.Clear();
            c.bindsInitialised = true;
            if (d == null) return;
            var sticks = new HashSet<string> { c.throttle.controlPath, c.yaw.controlPath, c.pitch.controlPath, c.roll.controlPath };
            void Bind(string target, string path, float rest, float pressed)
            {
                if (sticks.Contains(path) || d.TryGetChildControl(path) == null) return;
                var m = new RcAxisMap { controlPath = path, center = rest, min = Mathf.Min(rest, pressed), max = Mathf.Max(rest, pressed), invert = pressed < rest };
                c.binds.Add(new RcBind { target = target, map = m });
            }
            if (d is Gamepad)
            {
                Bind("reset", "buttonSouth", 0f, 1f); Bind("menu", "start", 0f, 1f);
                return;
            }
            Bind("shoot", "btn1", 0f, 1f);
            Bind("weapon", "btn2", 0f, 1f);
            Bind("gate", "btn2", 0f, 1f);
            Bind("delete", "btn1", 0f, 1f);   // a gate held in the hand: either button deletes it
            Bind("delete", "btn2", 0f, 1f);
            Bind("camUp", "axisThrottle", 0.5f, 1f);
            Bind("camDown", "axisThrottle", 0.5f, 0f);
            Bind("menu", "axisRz", 0f, 1f);
            Bind("view", "axisRz", 0f, -1f);
            Bind("reset", "axisZ", -1f, 1f);
            Bind("reset", "axisZ", 1f, -1f);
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
            cmd.throttle = l.y < -0.9f ? 0f : (l.y >= 0f ? Mathf.Lerp(h, 1f, l.y) : Mathf.Lerp(h, 0f, -l.y));
            cmd.yaw = l.x;   // no dead zone: the game takes everything the pad sends
            cmd.pitch = r.y;
            cmd.roll = r.x;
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
            CamTilt = (k.pageUpKey.isPressed ? 1f : 0f) - (k.pageDownKey.isPressed ? 1f : 0f);
            return cmd;
        }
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
            Edge(L, ref lTrigHigh, out bool lt, 0.7f, 0.35f); LTriggerDown = lt;
            Edge(R, ref rTrigHigh, out bool rt, 0.92f, 0.88f); RTriggerDown = rt;   // shoot: only (almost) fully pulled counts, the first bit back fires (small gap against flicker)
            LStickDown = L.Tracked && rig.LeftStickClickDown();
            RStickDown = R.Tracked && rig.RightStickClickDown();
            CamTilt = (L.Tracked && L.SecondaryHeld ? 1f : 0f) - (L.Tracked && L.PrimaryHeld ? 1f : 0f);
            BTap = Tap(R.Tracked && R.SecondaryHeld, ref bHold);
            MenuTap = Tap(L.Tracked && L.MenuHeld, ref menuHold);
            QuitProgress = Mathf.Clamp01(menuHold / QuitHold);
        }

        /// <summary>Buttons held right now no longer count (menu opened / closed with them).</summary>
        public static void Swallow() { bHold = menuHold = -1000f; QuitProgress = 0f; }

        /// <summary>Trigger with hysteresis: pressed past `on` = down (once, however slowly), back below `off` = up again.
        /// Right trigger (shoot): only near the end counts as held / charging, and letting it come back a little fires,
        /// so quick shots never need the trigger fully released.</summary>
        static void Edge(XRRig.Hand h, ref bool high, out bool down, float on, float off)
        {
            down = false;
            float t = h.Tracked ? h.Trigger : 0f;
            if (!high && t > on) { high = true; down = true; }
            else if (high && t < off) high = false;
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
    /// Quest controllers, mode 2: the thumbsticks, optionally plus tilting the controllers (a switch in the menu).
    /// </summary>
    public class QuestStickInput : IPilotInput
    {
        const float Expo = 0.15f;           // the short thumbsticks: a little softer around the centre
        const float TiltDeadzone = 1.5f;    // degrees: a hand never holds a controller perfectly still
        readonly AppSettings s;
        readonly XRRig rig;
        readonly System.Func<float> hover;
        Quaternion neutralL = Quaternion.identity, neutralR = Quaternion.identity;
        bool calibrated;
        public float CamTilt => 0f;   // Y / X (QuestButtons)

        public QuestStickInput(AppSettings settings, XRRig r, System.Func<float> hoverThrottle)
        {
            s = settings; rig = r; hover = hoverThrottle;
        }
        public string Name => s.questTilt ? "Quest-Controller (Sticks + Neigung)" : "Quest-Controller (Sticks)";
        public bool Available => rig != null && rig.XrActive && rig.Right.Tracked;

        /// <summary>Tilt control: the controllers' pose now is "level" (also with the left stick click).</summary>
        public void Calibrate()
        {
            neutralL = rig.Left.LocalRot;
            neutralR = rig.Right.LocalRot;
            calibrated = true;
        }

        public RcCommand Read(float dt)
        {
            var cmd = new RcCommand { valid = Available };
            if (!cmd.valid) return cmd;
            if (s.questTilt && (QuestButtons.LStickDown || !calibrated)) Calibrate();
            var st = Preview();
            // the sprung throttle stick is centred on the hover throttle (centre = hover), fully down = zero
            float h = Mathf.Clamp(hover != null ? hover() : 0.35f, 0.1f, 0.8f);
            cmd.throttle = st.y >= 0f ? Mathf.Lerp(h, 1f, st.y) : Mathf.Lerp(h, 0f, -st.y);
            if (st.y < -0.9f) cmd.throttle = 0f;
            cmd.yaw = StickMath.Expo(st.x, Expo);
            cmd.pitch = StickMath.Expo(st.w, Expo);
            cmd.roll = StickMath.Expo(st.z, Expo);
            cmd.angleMode = s.angleMode;
            return cmd;
        }

        /// <summary>The virtual sticks (lx, ly, rx, ry): the thumbsticks, plus the controllers' tilt when it is on - both
        /// add up, so a thumbstick still works while you tilt (left tilt: throttle / yaw, right: pitch / roll).</summary>
        public Vector4 Preview()
        {
            Vector2 l = rig.Left.Stick, r = rig.Right.Stick;
            var v = new Vector4(l.x, l.y, r.x, r.y);
            if (!s.questTilt || !calibrated || !rig.Left.Tracked) return v;
            Vector2 tl = Tilt(neutralL, rig.Left.LocalRot), tr = Tilt(neutralR, rig.Right.LocalRot);
            return new Vector4(Mathf.Clamp(v.x + Map(tl.x), -1f, 1f), Mathf.Clamp(v.y + Map(tl.y), -1f, 1f),
                               Mathf.Clamp(v.z + Map(tr.x), -1f, 1f), Mathf.Clamp(v.w + Map(tr.y), -1f, 1f));
        }

        /// <summary>Degrees: x = rolled right, y = tipped forward.</summary>
        static Vector2 Tilt(Quaternion neutral, Quaternion cur)
        {
            Quaternion rel = Quaternion.Inverse(neutral) * cur;
            Vector3 f = rel * Vector3.forward;
            Vector3 r = rel * Vector3.right;
            return new Vector2(Mathf.Asin(Mathf.Clamp(-r.y, -1f, 1f)) * Mathf.Rad2Deg,
                               Mathf.Asin(Mathf.Clamp(-f.y, -1f, 1f)) * Mathf.Rad2Deg);
        }

        float Map(float deg)
        {
            float a = Mathf.Abs(deg) - TiltDeadzone;
            if (a <= 0f) return 0f;
            return Mathf.Sign(deg) * Mathf.Clamp01(a / Mathf.Max(5f, s.tiltMaxDeg - TiltDeadzone));
        }

        public void ForceDisarm() { }
    }
}

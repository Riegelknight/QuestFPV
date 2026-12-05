using System.Collections.Generic;
using FPVSim.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace FPVSim
{
    /// <summary>Selects the active pilot input and exposes the latest RcCommand.</summary>
    public class InputRouter : MonoBehaviour
    {
        public AppSettings settings;
        public XRRig rig;

        public RcHidInput Rc { get; private set; }
        public GamepadInput Pad { get; private set; }
        public MotionControllerInput Motion { get; private set; }
        public QuestStickInput Sticks { get; private set; }
        public HandStickInput Hands { get; private set; }
        public readonly GamepadSetup Setup = new GamepadSetup();
        /// <summary>Edge: Quest left-hand menu gesture (palm towards you + pinch).</summary>
        public bool HandMenuToggle { get; private set; }
        /// <summary>Set by FpvGame; sprung throttle sticks centre on it.</summary>
        public float HoverThrottle = 0.35f;
        public KeyboardInput Keys { get; private set; }

        public IPilotInput Active { get; private set; }
        public RcCommand Current { get; private set; }
        public bool ResetRequested { get; private set; }
        public bool Suspended;   // menu open
        /// <summary>Frames up to this one ignore pilot buttons: the button that closed the menu must not act in flight.</summary>
        public int GuardFrame;

        public readonly RcCalibrationWizard Wizard = new RcCalibrationWizard();
        public readonly RcBindLearner Learner = new RcBindLearner();
        /// <summary>-1..1 while a camera-tilt control is held (applied by FpvGame).</summary>
        public float CamTilt { get; private set; }
        bool extraRcRead;
        /// <summary>Edge: next view (left stick click, D-pad right, assigned button, V).</summary>
        public bool ViewRequested { get; private set; }
        /// <summary>Edge: centre FPV / bring the screen back (right stick click, D-pad left, C).</summary>
        public bool CenterRequested { get; private set; }
        /// <summary>Set by the game: the right stick moves the free camera now (the quad gets no pitch / roll).</summary>
        public bool FreeCam;
        /// <summary>Right stick (roll = sideways, pitch = forward) while FreeCam is on.</summary>
        public Vector2 FreeStick { get; private set; }
        /// <summary>Edge: shoot pressed - charging starts, release fires (right trigger, assigned control, F).</summary>
        public bool ShootRequested { get; private set; }
        /// <summary>The shoot control is held (charging the shot into a rocket).</summary>
        public bool ShootHeld { get; private set; }
        /// <summary>Edge / held: the barrier control (combat): assigned control, Q, or the left trigger while building is locked.</summary>
        public bool BarrierRequested { get; private set; }
        public bool BarrierHeld { get; private set; }
        /// <summary>Edge: the delete control (radio) - TrackBuilder deletes the gate held in a hand.</summary>
        public bool DeleteRequested { get; private set; }
        /// <summary>Assigned button: a gate around the quad, or delete the gate the quad is at.</summary>
        public bool GateRequested { get; private set; }

        public void Init(AppSettings s, XRRig r)
        {
            settings = s; rig = r;
            Rc = new RcHidInput(s);
            Pad = new GamepadInput(s);
            Motion = new MotionControllerInput(s, r, () => HoverThrottle);
            Sticks = new QuestStickInput(s, r, () => HoverThrottle);
            Pad.Hover = () => HoverThrottle;
            Hands = new HandStickInput(s, r);
            if (r != null)
            {
                HandPadVisual.Create(this, r);
                HandsAndControllers.Create(r, this);
                // Quest recenter (system gesture / Meta button): place the pads in front of you again
                r.Recentered += () => { s.handPadsSet = false; };
            }
            InputSystem.onDeviceChange += OnDeviceChange;
            foreach (var d in InputSystem.devices) LogDevice(d, "vorhanden");
            Keys = new KeyboardInput();
        }

        void UpdateHandMenuGesture(float dt)
        {
            HandMenuToggle = HandStickInput.MenuGesture() || HandGestures.MenuToggle;
        }

        /// <summary>Optional stick mapping of the connected radio (gamepads: range check only).</summary>
        public string StartRcSetup()
        {
            Wizard.Cancel(); Setup.Cancel();
            Wizard.Start(Rc);
            return Wizard.Message;
        }

        /// <summary>Guided gamepad setup: which stick and direction does what, then the full range.</summary>
        public string StartPadSetup()
        {
            Wizard.Cancel(); Setup.Cancel();
            if (Gamepad.current == null) return "Kein Gamepad verbunden.";
            Setup.Start(settings);
            return Setup.Message;
        }

        public event System.Action<string> DeviceMessage;

        void OnDeviceChange(InputDevice d, InputDeviceChange change)
        {
            if (change != InputDeviceChange.Added && change != InputDeviceChange.Reconnected &&
                change != InputDeviceChange.Removed && change != InputDeviceChange.Disconnected) return;
            LogDevice(d, change.ToString());
            if (IsXr(d) || RcHidInput.IsPhantom(d) || !(d is Joystick || d is Gamepad)) return;
            // a radio or gamepad that was just connected is picked by Choose() on its own
            bool gone = change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected;
            string kind = d is Gamepad ? "Gamepad" : d is Joystick ? "Joystick/RC-Sender" : d.GetType().Name;
            string msg = gone ? "Controller getrennt: " + d.displayName
                              : "Controller verbunden: " + d.displayName + " (" + kind + ")" +
                                (d is Joystick ? " - Standardbelegung AETR aktiv (falsch? Steuerung > Sticks einlernen)" : "");
            DeviceMessage?.Invoke(msg);
        }

        static bool IsXr(InputDevice d)
        {
            return d.description.interfaceName == "XRInputV1" || d is UnityEngine.InputSystem.XR.XRController || d is UnityEngine.InputSystem.XR.XRHMD;
        }

        /// <summary>Writes the device and its controls to the log (needed to map unknown Bluetooth devices).</summary>
        static void LogDevice(InputDevice d, string what)
        {
            if (IsXr(d) || d is Keyboard || d is Mouse || d is Touchscreen) return;
            var sb = new System.Text.StringBuilder();
            int n = 0;
            foreach (var c in d.allControls)
            {
                if (c.children.Count > 0) continue;
                if (n++ > 40) { sb.Append(" ..."); break; }
                sb.Append(c.path.Substring(c.path.IndexOf('/', 1) + 1)).Append(' ');
            }
            QuestLog.Mark("Eingabegerät " + what + ": '" + d.displayName + "' typ=" + d.GetType().Name + " layout=" + d.layout +
                          " iface=" + d.description.interfaceName + " product='" + d.description.product + "' controls: " + sb);
        }

        /// <summary>
        /// Automatic: an explicit radio or a sure Bluetooth gamepad first; otherwise hand tracking when the hands
        /// are tracked (controllers put down), else the Quest controllers; the keyboard without a headset (editor).
        /// </summary>
        IPilotInput Choose()
        {
            if (Rc.Available && !(Rc.Device is Gamepad)) return Rc;
            if (Pad.Available) return Pad;                       // a named Bluetooth gamepad: it wins
            if (Rc.Available) return Rc;
            if (rig != null && rig.XrActive) return Hands.Available ? (IPilotInput)Hands : Sticks;
            return Keys;
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            QuestButtons.Update(rig);
            Wizard.Update(Rc, settings);
            Setup.Update(dt);
            UpdateHandMenuGesture(dt);
            Learner.Update(settings);
            var chosen = Choose();
            if (chosen != Active)
            {
                Active = chosen;
                Debug.Log("[FPV] Input: " + Active.Name);
                QuestLog.Mark("Eingabe: " + Active.Name + " (Rc " + Rc.Available + ", Gamepad " + Pad.Available + ", Hände " + Hands.Available +
                              ", Controller L/R " + (rig != null && rig.Left.Tracked) + "/" + (rig != null && rig.Right.Tracked) + ")");
            }

            // while the menu or a wizard owns the controls, keep the last command (the sim is paused)
            if (!(Suspended || Time.frameCount <= GuardFrame || Wizard.Running || Learner.Running || Setup.Running))
            {
                Current = Active.Read(dt);
                CamTilt = Active.CamTilt;
                // assigned RC-device buttons work whatever the active pilot input is
                extraRcRead = false;
                if (Active != Rc && Rc.FindDevice() != null)
                {
                    var extra = Rc.Read(dt);
                    extraRcRead = true;
                    if (Rc.CamTilt != 0f) CamTilt = Rc.CamTilt;
                    if (Active == Pad)
                    {
                        // a gamepad has no fixed buttons: flight mode and turtle come from "Tasten zuweisen"
                        var cur = Current;
                        cur.angleMode = extra.angleMode;
                        cur.turtle |= extra.turtle;
                        Current = cur;
                    }
                }
                if (FreeCam)
                {
                    var cur = Current;
                    FreeStick = new Vector2(cur.roll, cur.pitch);
                    cur.roll = cur.pitch = 0f;
                    Current = cur;
                }
                else FreeStick = Vector2.zero;
            }
            else { CamTilt = 0f; FreeStick = Vector2.zero; }
            if (CamTilt == 0f && !Suspended && Time.frameCount > GuardFrame) CamTilt = QuestButtons.CamTilt;

            bool reset = false;
            if (Active == Rc || extraRcRead) reset = Rc.ResetPressed;
            if (Active == Keys) reset |= Keys.ResetPressed;
            bool live = !Suspended && Time.frameCount > GuardFrame;
            bool gesture = HandGestures.ResetTap;   // thumb + index of either hand, only while flying
            if (QuestButtons.ADown || gesture) reset = true;
            ResetRequested = live && reset;   // a press made while suspended (menu, wizard) is not replayed

            bool view = false, center = false, shoot = false, del = false, gate = false, held = false, weapon = false, weaponHeld = false;
            if (live && !Wizard.Running && !Learner.Running)
            {
                if (Active == Rc || extraRcRead) { view = Rc.ViewPressed; shoot = Rc.ShootPressed; del = Rc.DeletePressed; gate = Rc.GatePressed; held = Rc.ShootHeld; weapon = Rc.WeaponPressed; weaponHeld = Rc.WeaponHeld; }
                var k = Keyboard.current;
                if (k != null) { view |= k.vKey.wasPressedThisFrame; center |= k.cKey.wasPressedThisFrame; shoot |= k.fKey.wasPressedThisFrame; held |= k.fKey.isPressed; weapon |= k.qKey.wasPressedThisFrame; weaponHeld |= k.qKey.isPressed; }
                view |= QuestButtons.BTap;
                center |= QuestButtons.RStickDown;
                shoot |= QuestButtons.RTriggerDown;
                held |= QuestButtons.RTriggerHeld;
                if (NetworkManager.LocksBuilding) { weapon |= QuestButtons.LTriggerDown; weaponHeld |= QuestButtons.LTriggerHeld; }   // left trigger = gate at the quad, unless nobody may build
            }
            ShootHeld = held;
            BarrierRequested = weapon;
            BarrierHeld = weaponHeld || weapon;
            ViewRequested = view;
            CenterRequested = center;
            ShootRequested = shoot;
            DeleteRequested = del;
            GateRequested = gate;
        }
    }

    /// <summary>
    /// "Press the button/switch you want to use for X": watches every control of the RC device /
    /// gamepad and binds the first one that changes clearly (stick axes are excluded).
    /// </summary>
    public class RcBindLearner
    {
        public string Target { get; private set; }
        public string Label { get; private set; } = "";
        public bool Running => Target != null;
        public string Message { get; private set; } = "";
        InputDevice device;
        List<AxisControl> axes = new List<AxisControl>();
        float[] baseline;
        float timer;

        public static readonly string[] Targets = { "mode", "reset", "camUp", "camDown", "turtle", "view", "menu", "shoot", "delete", "gate", "weapon" };

        /// <summary>
        /// Same button, different state: only functions of the same group conflict. Building (delete) and flying
        /// (reset, camera, view, rocket, turtle, mode, gate at the quad) never happen at the same time; the menu is global.
        /// </summary>
        public static string Group(string t) => t == "menu" ? "global" : t == "delete" ? "build" : "flight";

        public static RcAxisMap Get(RcCalibration c, string t)
        {
            switch (t)
            {
                case "mode": return c.mode;
                case "reset": return c.reset;
                case "camUp": return c.camUp;
                case "camDown": return c.camDown;
                case "turtle": return c.turtle;
                case "view": return c.view;
                case "menu": return c.menu;
                case "shoot": return c.shoot;
                case "delete": return c.delete;
                case "gate": return c.gate;
                case "weapon": return c.weapon;
            }
            return null;
        }

        static void Set(RcCalibration c, string t, RcAxisMap m)
        {
            switch (t)
            {
                case "mode": c.mode = m; break;
                case "reset": c.reset = m; break;
                case "camUp": c.camUp = m; break;
                case "camDown": c.camDown = m; break;
                case "turtle": c.turtle = m; break;
                case "view": c.view = m; break;
                case "menu": c.menu = m; break;
                case "shoot": c.shoot = m; break;
                case "delete": c.delete = m; break;
                case "gate": c.gate = m; break;
                case "weapon": c.weapon = m; break;
            }
        }

        public bool Start(RcHidInput rc, AppSettings s, string target, string label)
        {
            device = rc.FindDevice();
            if (device == null) { Message = "Kein Bluetooth-/USB-Controller oder RC-Sender gefunden."; return false; }
            // every control of every controller device: a Bluetooth controller often registers several devices,
            // and the button may sit on another one than the sticks (it is then read from that device)
            axes = RcHidInput.LeafAxes(device);
            var stickPaths = new HashSet<string> { s.rc.throttle.controlPath, s.rc.yaw.controlPath, s.rc.pitch.controlPath, s.rc.roll.controlPath };
            axes.RemoveAll(a => stickPaths.Contains(RelPath(a)));
            foreach (var d in InputSystem.devices)
            {
                if (d == device || !(d is Joystick || d is Gamepad) || string.IsNullOrEmpty(d.description.product)) continue;
                if (d.description.interfaceName == "XRInputV1" || d.name.Contains("XR")) continue;
                axes.AddRange(RcHidInput.LeafAxes(d));
            }
            baseline = new float[axes.Count];
            for (int i = 0; i < axes.Count; i++) baseline[i] = axes[i].ReadValue();
            Target = target; Label = label; timer = 0f;
            Message = "Jetzt die Taste / den Schalter für \"" + label + "\" am Controller betätigen ...\n(" + device.displayName + ", 10 s)";
            return true;
        }

        public void Cancel() { Target = null; Message = "Zuweisung abgebrochen."; }

        public void Clear(AppSettings s, string target)
        {
            Set(s.rc, target, new RcAxisMap());
            s.Save();
        }

        public void Update(AppSettings s)
        {
            if (!Running) return;
            timer += Time.unscaledDeltaTime;
            if (device == null || !device.added || timer > 10f) { Target = null; Message = "Keine Eingabe erkannt."; return; }
            for (int i = 0; i < axes.Count; i++)
            {
                float v = axes[i].ReadValue();
                float b = baseline[i];
                if (Mathf.Abs(v - b) < 0.5f) continue;
                var dev = axes[i].device;
                var m = new RcAxisMap { controlPath = RelPath(axes[i]), center = b, device = dev == device ? "" : dev.description.product };
                if (v >= b) { m.min = b; m.max = v; m.invert = false; }
                else { m.min = v; m.max = b; m.invert = true; }
                Set(s.rc, Target, m);
                // one control = one function: a button that did something else before is moved here
                foreach (var other in Targets)
                {
                    if (other == Target) continue;
                    // a button may serve two functions of different states (e.g. delete + reset); only a
                    // clash within one group, or with the global menu, moves it
                    string g1 = Group(other), g2 = Group(Target);
                    if (g1 != g2 && g1 != "global" && g2 != "global") continue;
                    var om = Get(s.rc, other);
                    if (om != null && om.IsSet && om.controlPath == m.controlPath && om.device == m.device) Set(s.rc, other, new RcAxisMap());
                }
                if (string.IsNullOrEmpty(s.rc.deviceProduct)) s.rc.deviceProduct = device.description.product;
                s.Save();
                Message = "\"" + Label + "\" = " + axes[i].displayName + " (" + m.controlPath + ")";
                QuestLog.Mark("Taste zugewiesen: " + Target + " = " + m.controlPath + " auf '" + dev.displayName + "' (" + dev.description.product +
                              (m.device.Length == 0 ? ", Hauptgerät" : ", Zweitgerät") + ") Ruhe=" + b.ToString("0.00") + " gedrückt=" + v.ToString("0.00"));
                Target = null;
                return;
            }
        }

        public static string RelPath(InputControl c)
        {
            string p = c.path;
            int i = p.IndexOf('/', 1);
            return i >= 0 ? p.Substring(i + 1) : c.name;
        }
    }

    /// <summary>Radio (HID joystick) stick setup: the shared guided steps (StickTeach) on all axes of the device.</summary>
    public class RcCalibrationWizard
    {
        readonly StickTeach teach = new StickTeach();
        InputDevice device;
        List<AxisControl> axes = new List<AxisControl>();
        float[] raw;
        string message = "";
        AppSettings settingsRef;

        public bool Running => teach.Running;
        public string Message => teach.Running || teach.Finished ? teach.Message : message;
        public float Progress => teach.Progress;

        public bool Start(RcHidInput rc)
        {
            device = rc.FindDevice();
            if (device == null) { message = "Kein RC-Sender/Joystick gefunden.\nSender per USB-C (OTG) im Joystick-Modus\noder per Bluetooth verbinden."; return false; }
            axes = new List<AxisControl>();
            foreach (var a in RcHidInput.LeafAxes(device)) if (!(a is ButtonControl)) axes.Add(a);   // buttons are not sticks
            QuestLog.Mark("RC-Wizard: Gerät '" + device.displayName + "' (" + device.layout + ") Achsen=" + axes.Count);
            if (axes.Count < 4) { message = "'" + device.displayName + "' meldet nur " + axes.Count + " Achsen - als RC-Sender nicht nutzbar."; return false; }
            raw = new float[axes.Count];
            Read();
            teach.Start(raw);
            return true;
        }

        void Read() { for (int i = 0; i < axes.Count; i++) raw[i] = axes[i].ReadValue(); }

        /// <summary>Stops without saving anything (menu closed, no input for a while).</summary>
        public void Cancel(string why = "Abgebrochen") { teach.Cancel(why); }

        public void Update(RcHidInput rc, AppSettings s)
        {
            settingsRef = s;
            if (!teach.Running) return;
            if (device == null || !device.added) { teach.Cancel("Gerät getrennt"); return; }
            Read();
            teach.Tick(raw, Time.unscaledDeltaTime);
            if (teach.Pulse) Haptics.Pulse(0.3f, 0.05f);
            if (teach.Finished) Finish();
        }

        void Finish()
        {
            var old = settingsRef.rc ?? new RcCalibration();
            var t = teach.ch[StickTeach.Throttle];
            // unsprung throttle: its centre is the bottom; up must read high
            old.throttle = new RcAxisMap { controlPath = RcBindLearner.RelPath(axes[t.axis]), center = t.center,
                                           min = Mathf.Min(t.center, t.hi), max = Mathf.Max(t.center, t.hi), invert = t.hi < t.center };
            old.yaw = Stick(teach.ch[StickTeach.Yaw]);
            old.pitch = Stick(teach.ch[StickTeach.Pitch]);
            old.roll = Stick(teach.ch[StickTeach.Roll]);   // switches stay as assigned ("Tasten zuweisen")
            old.deviceProduct = device.description.product;
            old.autoMapped = false;
            settingsRef.rc = old;
            settingsRef.Save();
            QuestLog.Mark("RC eingelernt: Gas=" + old.throttle.controlPath + " Yaw=" + old.yaw.controlPath + " Pitch=" + old.pitch.controlPath + " Roll=" + old.roll.controlPath);
        }

        RcAxisMap Stick(StickTeach.Channel c)
        {
            // the asked "+" side must read +: invert when it lies below the centre
            float lo = Mathf.Min(c.lo, c.hi), hi = Mathf.Max(c.lo, c.hi);
            return new RcAxisMap { controlPath = RcBindLearner.RelPath(axes[c.axis]), center = c.center, min = lo, max = hi, invert = c.plus < 0f };
        }
    }
}

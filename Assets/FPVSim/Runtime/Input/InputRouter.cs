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
            AndroidRcSupport.LogAndroidView();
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
            if (change == InputDeviceChange.Added && (d is Joystick || d is Gamepad)) AndroidRcSupport.LogAndroidView();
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

        // ---- diagnosis: what really arrives. While the menu is open, every control of every connected device (not the
        // headset) that moves to a new position is written to the log once per position, with device and name - so a
        // switch that "does nothing" shows whether it arrives at all, and where.
        readonly List<AxisControl> watched = new List<AxisControl>();
        readonly List<int> watchedState = new List<int>();
        int watchedDevices = -1;

        void WatchInputs()
        {
            if (InputSystem.devices.Count != watchedDevices)
            {
                watchedDevices = InputSystem.devices.Count;
                watched.Clear(); watchedState.Clear();
                foreach (var d in InputSystem.devices)
                {
                    if (d.description.interfaceName != "Android" || d is Keyboard || d is Mouse || d is Touchscreen) continue;   // controllers only (not the hands)
                    foreach (var c in RcHidInput.LeafAxes(d)) { watched.Add(c); watchedState.Add(int.MinValue); }
                }
            }
            for (int i = 0; i < watched.Count; i++)
            {
                var c = watched[i];
                if (c == null || !c.device.added) continue;
                float v = c.ReadValue();
                int q = Mathf.RoundToInt(v * 4f);   // quarter steps: a switch's positions, not a stick's every twitch
                if (q == watchedState[i]) continue;
                if (watchedState[i] != int.MinValue)
                    QuestLog.Mark("Eingang bewegt: '" + c.device.displayName + "' (" + c.device.layout + ", product '" + c.device.description.product + "') " +
                                  RcBindLearner.RelPath(c) + " = " + RcBindLearner.ControlName(c.name) + " -> " + v.ToString("0.00"));
                watchedState[i] = q;
            }
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (Suspended) WatchInputs();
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
                        // a gamepad has no fixed buttons: the flight mode comes from "Tasten zuweisen"
                        var cur = Current;
                        cur.angleMode = extra.angleMode;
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


        /// <summary>
        /// Where a function is used: flying alone, in a combat game, while building (before take-off). One control may
        /// sit on functions that are never used at the same time - the wall (combat only) and the gate at the quad
        /// (alone only), or delete (building) and reset (flying); the menu is everywhere.
        /// </summary>
        const int Solo = 1, Combat = 2, Build = 4;
        static int Where(string t) => t == "menu" ? Solo | Combat | Build : t == "delete" ? Build : t == "weapon" ? Combat : t == "gate" ? Solo : Solo | Combat;

        /// <summary>Same control and same direction (a 3-position switch is two inputs: middle to up, middle to down).</summary>
        static bool Same(RcAxisMap a, RcAxisMap b) =>
            a != null && b != null && a.controlPath == b.controlPath && (a.device ?? "") == (b.device ?? "") && a.invert == b.invert;

        static bool Clash(string t1, string t2) => (Where(t1) & Where(t2)) != 0;

        /// <summary>A control learnt for a function: added to what it already has. Was the control on another function
        /// (one that can happen at the same time), the two swap: that function gets this one's last control.</summary>
        static string Assign(RcCalibration c, string target, RcAxisMap m)
        {
            foreach (var bnd in c.binds) if (bnd.target == target && Same(bnd.map, m)) return "schon zugewiesen";
            RcBind other = null;
            foreach (var bnd in c.binds) if (bnd.target != target && Same(bnd.map, m) && Clash(bnd.target, target)) { other = bnd; break; }
            string note = "";
            if (other != null)
            {
                RcBind mine = null;
                foreach (var bnd in c.binds) if (bnd.target == target) mine = bnd;   // its last one
                if (mine != null) { mine.target = other.target; note = "getauscht mit \"" + LabelOf(other.target) + "\""; }
                else note = "von \"" + LabelOf(other.target) + "\" hierher verschoben";
                c.binds.Remove(other);
            }
            c.binds.Add(new RcBind { target = target, map = m });
            return note;
        }

        public static readonly (string id, string label)[] Labels =
        {
            ("reset", "Neustart"), ("menu", "Menü"), ("view", "Ansicht"), ("camUp", "Kamera hoch"), ("camDown", "Kamera runter"),
            ("shoot", "Schießen"), ("weapon", "Wand (halten)"), ("mode", "Acro / Angle"), ("delete", "Tor löschen (gegriffen)"),
            ("gate", "Tor an Drohne setzen / löschen")
        };

        public static string LabelOf(string t)
        {
            foreach (var l in Labels) if (l.id == t) return l.label;
            return t;
        }

        /// <summary>Short, readable name of a control: "Button 0", "Achse 6 +", "Stift 2" ... (+ / − = direction it was moved).</summary>
        public static string Describe(RcAxisMap m)
        {
            if (m == null || !m.IsSet) return "-";
            string p = m.controlPath;
            string n = ControlName(p);
            bool axis = p.StartsWith("axis");
            if (axis) n += m.invert ? " −" : " +";
            if (!string.IsNullOrEmpty(m.device)) n = (m.device == "~phantom" ? "2:" : m.device.Contains(":") ? m.device.Substring(0, m.device.IndexOf(':')) + ":" : "") + n;
            return n;
        }

        /// <summary>
        /// Axes numbered like Liftoff, from 0. Over Bluetooth a radio is a joystick: it puts its channels on the joystick
        /// axes (X, Y, Z, Rx, Ry, Rz, Throttle ...), and Android names those after joystick use ("Throttle" was the SD
        /// switch: Achse 6). Buttons: "Button n" from 0 (BUTTON_1 = Button 0), gamepad-style ones "Button A" ..., other
        /// key codes "Button K<code>".
        /// </summary>
        static readonly string[] ChannelOrder =
        {
            "axisX", "axisY", "axisZ", "axisRx", "axisRy", "axisRz", "axisThrottle", "axisRudder", "axisWheel", "axisGas", "axisBrake",
            "axisGeneric1", "axisGeneric2", "axisGeneric3", "axisGeneric4", "axisGeneric5", "axisGeneric6", "axisGeneric7", "axisGeneric8",
            "axisGeneric9", "axisGeneric10", "axisGeneric11", "axisGeneric12", "axisGeneric13", "axisGeneric14", "axisGeneric15", "axisGeneric16",
            "axisHatX", "axisHatY", "axisLTrigger", "axisRTrigger", "axisPressure", "axisTilt",
            "axisA3", "axisA4", "axisA5", "axisA6", "axisA7", "axisA8", "axisA9", "axisA10",
            "axisA24", "axisA26", "axisA27", "axisA28", "axisA29", "axisA30", "axisA31",
        };

        public static string ControlName(string p)
        {
            // numbered like Liftoff: buttons and axes from 0 (Android's BUTTON_1 = Button 0, its Throttle axis = Achse 6)
            if (p.StartsWith("btn")) { string k = p.Substring(3); return "Button " + (int.TryParse(k, out int n) ? (n - 1).ToString() : k); }
            if (p.StartsWith("barrel")) return "Stift " + p.Substring(6);
            int ch = System.Array.IndexOf(ChannelOrder, p);
            return ch >= 0 ? "Achse " + ch : p;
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
            foreach (var d in RcHidInput.Companions(device)) axes.AddRange(RcHidInput.CompanionControls(d));
            baseline = new float[axes.Count];
            for (int i = 0; i < axes.Count; i++) baseline[i] = axes[i].ReadValue();
            Target = target; Label = label; timer = 0f;
            Message = "Jetzt die Taste / den Schalter für \"" + label + "\" am Controller betätigen ...\n(" + device.displayName + ", 10 s)";
            return true;
        }

        public void Cancel() { Target = null; Message = "Zuweisung abgebrochen."; }

        public void Clear(AppSettings s, string target)
        {
            s.rc.binds.RemoveAll(b => b.target == target);
            s.Save();
        }

        /// <summary>One control off one function.</summary>
        public void Remove(AppSettings s, string target, RcAxisMap m)
        {
            s.rc.binds.RemoveAll(b => b.target == target && b.map == m);
            Message = "\"" + LabelOf(target) + "\": " + Describe(m) + " entfernt.";
            s.Save();
        }

        /// <summary>All assignments back to the standard (RcHidInput.StandardBinds).</summary>
        public void ResetAll(AppSettings s, InputDevice device)
        {
            RcHidInput.StandardBinds(s.rc, device);
            Message = "Alle Tasten auf Standard zurückgesetzt.";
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
                if (Mathf.Abs(v - b) < Threshold) continue;
                var dev = axes[i].device;
                var m = new RcAxisMap { controlPath = RelPath(axes[i]), center = b, device = RcHidInput.KeyOf(dev, device) };
                if (v >= b) { m.min = b; m.max = v; m.invert = false; }
                else { m.min = v; m.max = b; m.invert = true; }
                // from where it rested to where it was moved: a 2-position switch, a button, or one side of a 3-position
                // switch (its middle to up and its middle to down are two assignments, each on its own function)
                string note = Assign(s.rc, Target, m);
                if (string.IsNullOrEmpty(s.rc.deviceProduct)) s.rc.deviceProduct = device.description.product;
                s.Save();
                Message = "\"" + Label + "\" + " + Describe(m) + (note.Length > 0 ? "  - " + note : "");
                QuestLog.Mark("Taste zugewiesen: " + Target + " = " + m.controlPath + " auf '" + dev.displayName + "' (" + dev.description.product +
                              (m.device.Length == 0 ? ", Hauptgerät" : ", Zweitgerät") + ") Ruhe=" + b.ToString("0.00") + " gedrückt=" + v.ToString("0.00"));
                Target = null;
                return;
            }
        }

        /// <summary>How far a control must move from where it rested to count (a 3-position switch from its middle to an
        /// end moves half of its range on some transmitters: 0.5 was too strict).</summary>
        const float Threshold = 0.3f;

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

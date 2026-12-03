using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using UnityEngine.XR.ARFoundation;

namespace FPVSim
{
    /// <summary>
    /// Builds the XR Origin in code: tracked head camera (+ AR camera manager for passthrough),
    /// controller poses/buttons via Input System actions, AR session. Falls back to a desktop
    /// camera with mouse look when no headset is running (editor testing).
    /// </summary>
    public class XRRig : MonoBehaviour
    {
        public static XRRig Instance { get; private set; }

        public Transform Origin { get; private set; }
        public Transform CameraOffset { get; private set; }
        /// <summary>
        /// The physical room: tracking space as it lies in the world while you stand in your room. Floor, voxels and
        /// body colliders live here. Unlike CameraOffset it does NOT follow the drone in FPV (there the rig is moved
        /// and scaled to the drone camera), so the room stays where it is and the quad flies through it.
        /// </summary>
        public Transform RoomSpace { get; private set; }

        /// <summary>CameraOffset's pose with the rig standing in the room (Origin at zero, scale 1).</summary>
        public void SyncRoomSpace()
        {
            if (RoomSpace == null || CameraOffset == null) return;
            RoomSpace.SetPositionAndRotation(CameraOffset.localPosition, CameraOffset.localRotation);
        }
        public Camera Cam { get; private set; }
        public ARCameraManager ArCamera { get; private set; }
        public ARCameraBackground ArBackground { get; private set; }
        public bool PassthroughWanted { get; private set; }
        public ARSession ArSession { get; private set; }
        public XROrigin XrOrigin { get; private set; }
        public bool XrActive { get; private set; }

        public readonly Hand Left = new Hand();
        public readonly Hand Right = new Hand();

        public class Hand
        {
            public InputAction pos, rot, aimPos, aimRot, trigger, grip, primary, secondary, stick, menu, stickClick, tracked;
            /// <summary>Aim (pointer) pose: the ray that points straight out of the controller's front.</summary>
            public Vector3 AimLocalPos => aimPos != null ? aimPos.ReadValue<Vector3>() : LocalPos;
            public Quaternion AimLocalRot
            {
                get
                {
                    if (aimRot == null) return LocalRot;
                    var q = aimRot.ReadValue<Quaternion>();
                    return (q.x == 0 && q.y == 0 && q.z == 0 && q.w == 0) ? LocalRot : q;
                }
            }
            public Vector3 LocalPos => pos != null ? pos.ReadValue<Vector3>() : Vector3.zero;
            public Quaternion LocalRot
            {
                get
                {
                    if (rot == null) return Quaternion.identity;
                    var q = rot.ReadValue<Quaternion>();
                    return (q.x == 0 && q.y == 0 && q.z == 0 && q.w == 0) ? Quaternion.identity : q;
                }
            }
            public float Trigger => trigger != null ? trigger.ReadValue<float>() : 0f;
            public float Grip => grip != null ? grip.ReadValue<float>() : 0f;
            public Vector2 Stick => stick != null ? stick.ReadValue<Vector2>() : Vector2.zero;
            public bool PrimaryDown => primary != null && primary.WasPressedThisFrame();
            public bool PrimaryHeld => primary != null && primary.IsPressed();
            public bool MenuHeld => menu != null && menu.IsPressed();
            public bool SecondaryDown => secondary != null && secondary.WasPressedThisFrame();
            public bool SecondaryHeld => secondary != null && secondary.IsPressed();
            public bool TriggerDown => trigger != null && trigger.WasPressedThisFrame();
            public bool GripDown => grip != null && grip.WasPressedThisFrame();
            public bool GripHeld => Grip > 0.6f;
            public bool Tracked;
        }

        public bool LeftStickClickDown() { return Left.stickClick != null && Left.stickClick.WasPressedThisFrame(); }
        public bool RightStickClickDown() { return Right.stickClick != null && Right.stickClick.WasPressedThisFrame(); }

        public Vector3 HeadLocalPosition => Cam.transform.localPosition;
        public Quaternion HeadLocalRotation => Cam.transform.localRotation;

        // desktop fallback
        float yawDesk, pitchDesk;

        public static XRRig Create()
        {
            var go = new GameObject("XR Origin (FPV)");
            go.SetActive(false);
            var rig = go.AddComponent<XRRig>();
            rig.Build();
            go.SetActive(true);
            return rig;
        }

        void Build()
        {
            Instance = this;
            Origin = transform;
            XrActive = IsXrRunning();

            var offset = new GameObject("Camera Offset");
            offset.transform.SetParent(transform, false);
            CameraOffset = offset.transform;
            RoomSpace = new GameObject("Room Space").transform;   // world root, see RoomSpace

            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(offset.transform, false);
            Cam = camGo.AddComponent<Camera>();
            Cam.nearClipPlane = 0.01f;
            Cam.farClipPlane = 1500f;
            Cam.clearFlags = CameraClearFlags.Skybox;
            Cam.backgroundColor = new Color(0, 0, 0, 0);
            Cam.allowHDR = false;   // keeps alpha for passthrough, cheaper on Quest
            Cam.allowMSAA = true;
            camGo.AddComponent<AudioListener>();

            var tpd = camGo.AddComponent<TrackedPoseDriver>();
            tpd.positionInput = new InputActionProperty(MakeAction("HeadPos", "Vector3", "<XRHMD>/centerEyePosition"));
            tpd.rotationInput = new InputActionProperty(MakeAction("HeadRot", "Quaternion", "<XRHMD>/centerEyeRotation"));
            tpd.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
            tpd.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
            tpd.positionInput.action.Enable();
            tpd.rotationInput.action.Enable();

            ArCamera = camGo.AddComponent<ARCameraManager>();
            ArCamera.enabled = false;
            // same pair as the MR template / QuestSaber: manager + background
            ArBackground = camGo.AddComponent<ARCameraBackground>();
            ArBackground.enabled = false;

            XrOrigin = gameObject.AddComponent<XROrigin>();
            XrOrigin.Origin = gameObject;
            XrOrigin.CameraFloorOffsetObject = offset;
            XrOrigin.Camera = Cam;
            XrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
            XrOrigin.CameraYOffset = 0f;
            // Floor = OpenXR STAGE by default, which Horizon OS re-derives after the system menu (the floor
            // suddenly sits higher). With recentering allowed Unity uses LOCAL_FLOOR: floor height stays,
            // a system recenter moves the origin under the head.
            UnityEngine.XR.OpenXR.OpenXRSettings.SetAllowRecentering(true);

            BuildHand(Left, "LeftHand");
            BuildHand(Right, "RightHand");

            var sessionGo = new GameObject("AR Session");
            ArSession = sessionGo.AddComponent<ARSession>();

            if (!XrActive)
            {
                // desktop test camera at standing height
                camGo.transform.localPosition = new Vector3(0, 1.6f, 0);
                tpd.enabled = false;
            }
        }

        static InputAction MakeAction(string name, string type, params string[] bindings)
        {
            var a = new InputAction(name, InputActionType.Value, expectedControlType: type);
            foreach (var b in bindings) a.AddBinding(b);
            return a;
        }

        static InputAction MakeButton(string name, params string[] bindings)
        {
            var a = new InputAction(name, InputActionType.Button);
            foreach (var b in bindings) a.AddBinding(b);
            a.Enable();
            return a;
        }

        void BuildHand(Hand h, string usage)
        {
            string p = "<XRController>{" + usage + "}/";
            h.pos = MakeAction(usage + "Pos", "Vector3", p + "devicePosition", p + "pointerPosition"); h.pos.Enable();
            h.rot = MakeAction(usage + "Rot", "Quaternion", p + "deviceRotation", p + "pointerRotation"); h.rot.Enable();
            h.aimPos = MakeAction(usage + "AimPos", "Vector3", p + "pointerPosition", p + "devicePosition"); h.aimPos.Enable();
            h.aimRot = MakeAction(usage + "AimRot", "Quaternion", p + "pointerRotation", p + "deviceRotation"); h.aimRot.Enable();
            h.trigger = new InputAction(usage + "Trigger", InputActionType.Value, p + "trigger", expectedControlType: "Axis");
            h.trigger.Enable();
            h.grip = new InputAction(usage + "Grip", InputActionType.Value, p + "grip", expectedControlType: "Axis");
            h.grip.Enable();
            h.stick = MakeAction(usage + "Stick", "Vector2", p + "thumbstick", p + "primary2DAxis"); h.stick.Enable();
            h.primary = MakeButton(usage + "Primary", p + "primaryButton");
            h.secondary = MakeButton(usage + "Secondary", p + "secondaryButton");
            h.menu = MakeButton(usage + "Menu", p + "menu", p + "menuButton");
            h.stickClick = MakeButton(usage + "StickClick", p + "thumbstickClicked", p + "primary2DAxisClick");
            h.tracked = MakeButton(usage + "Tracked", p + "isTracked");
        }

        public static bool IsXrRunning()
        {
            var list = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(list);
            foreach (var d in list) if (d.running) return true;
            return false;
        }

        /// <summary>Horizontal view direction (relative to the rig's up), never zero.</summary>
        public Vector3 FlatViewForward()
        {
            Vector3 up = Origin.up;
            Vector3 f = Vector3.ProjectOnPlane(Cam.transform.forward, up);
            if (f.sqrMagnitude < 1e-4f) f = Vector3.ProjectOnPlane(Cam.transform.up, up);
            return f.sqrMagnitude < 1e-8f ? Vector3.forward : f.normalized;
        }

        /// <summary>World aim pose (laser pointer).</summary>
        public Pose HandWorldAimPose(Hand h)
        {
            return new Pose(CameraOffset.TransformPoint(h.AimLocalPos), CameraOffset.rotation * h.AimLocalRot);
        }


        /// <summary>System recenter (Meta button held): fired a few frames later, once the new pose is in.</summary>
        public event System.Action Recentered;
        readonly List<XRInputSubsystem> inputSubs = new List<XRInputSubsystem>();
        readonly HashSet<XRInputSubsystem> hooked = new HashSet<XRInputSubsystem>();
        int recenterIn = -1;
        float hookCheckAt;
        float lastRecenter = -10f;

        void HookRecenter()
        {
            if (Time.unscaledTime < hookCheckAt) return;
            hookCheckAt = Time.unscaledTime + 2f;
            inputSubs.Clear();
            SubsystemManager.GetSubsystems(inputSubs);
            foreach (var s in inputSubs)
                if (hooked.Add(s)) s.trackingOriginUpdated += _ => { recenterIn = 3; };
        }

        void UpdateRecenter()
        {
            HookRecenter();
            if (recenterIn > 0 && --recenterIn == 0)
            {
                recenterIn = -1;
                // the runtime reports several origin changes for one recenter (and on focus changes):
                // act once per second at most
                if (Time.unscaledTime - lastRecenter < 1f) return;
                lastRecenter = Time.unscaledTime;
                QuestLog.Mark("System-Neuausrichtung erkannt");
                Recentered?.Invoke();
            }
        }

        void Update()
        {
            UpdateRecenter();
            SyncRoomSpace();
            if (!XrActive)
            {
                XrActive = IsXrRunning();
                if (XrActive)
                {
                    var tpd = Cam.GetComponent<TrackedPoseDriver>();
                    if (tpd) tpd.enabled = true;
                }
            }
            // isTracked goes false when a controller is put down / hands take over; the last pose stays
            Left.Tracked = Left.LocalPos != Vector3.zero && (Left.tracked == null || Left.tracked.controls.Count == 0 || Left.tracked.IsPressed());
            Right.Tracked = Right.LocalPos != Vector3.zero && (Right.tracked == null || Right.tracked.controls.Count == 0 || Right.tracked.IsPressed());

            if (!XrActive) DesktopLook();
            PassthroughWatchdog();
        }

        void DesktopLook()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            if (mouse.rightButton.isPressed)
            {
                var d = mouse.delta.ReadValue();
                yawDesk += d.x * 0.15f;
                pitchDesk = Mathf.Clamp(pitchDesk - d.y * 0.15f, -85f, 85f);
            }
            Cam.transform.localRotation = Quaternion.Euler(pitchDesk, yawDesk, 0f);
        }

        /// <summary>Recenter helper for the desktop fallback.</summary>

        public void SetPassthrough(bool on)
        {
            // QuestSaber pattern: ARCameraManager.enabled is the switch, the Meta provider then creates
            // the passthrough composition layer (needs the OpenXR Composition Layers feature). The eye
            // buffer must be cleared to alpha 0 so the layer shows through.
            PassthroughWanted = on;
            ArCamera.enabled = on;
            ArBackground.enabled = on;
            Cam.allowHDR = false;
            Cam.clearFlags = on ? CameraClearFlags.SolidColor : CameraClearFlags.Skybox;
            Cam.backgroundColor = on ? new Color(0, 0, 0, 0) : Color.black;
            QuestLog.Mark("Passthrough " + (on ? "AN" : "AUS") + " (XR aktiv=" + XrActive + ", Session=" + ARSession.state +
                          ", Kamera-Subsystem=" + CameraSubsystemState() + ")");
            if (on) { passthroughCheckAt = Time.unscaledTime + 3f; passthroughLogged = false; }
        }

        float passthroughCheckAt;
        bool passthroughLogged;

        string CameraSubsystemState()
        {
            var sub = ArCamera != null ? ArCamera.subsystem : null;
            return sub == null ? "fehlt" : sub.running ? "läuft" : "gestoppt";
        }

        /// <summary>Re-asserts the passthrough state (focus return, watchdog) and logs it once.</summary>
        void PassthroughWatchdog()
        {
            if (restartAt > 0f)
            {
                if (Time.unscaledTime < restartAt) return;
                restartAt = -1f;
                if (PassthroughWanted) SetPassthrough(true);   // fresh passthrough layer after a long standby
            }
            if (!PassthroughWanted || Time.unscaledTime < passthroughCheckAt) return;
            passthroughCheckAt = Time.unscaledTime + 5f;
            if (!ArCamera.enabled) ArCamera.enabled = true;
            if (!ArBackground.enabled) ArBackground.enabled = true;
            if (Cam.clearFlags != CameraClearFlags.SolidColor || Cam.backgroundColor.a > 0f)
            {
                Cam.clearFlags = CameraClearFlags.SolidColor;
                Cam.backgroundColor = new Color(0, 0, 0, 0);
            }
            if (!passthroughLogged)
            {
                passthroughLogged = true;
                bool layer = GameObject.Find("Passthrough") != null;
                QuestLog.Mark("Passthrough-Check: Session=" + ARSession.state + ", Kamera-Subsystem=" + CameraSubsystemState() +
                              ", Composition-Layer=" + (layer ? "da" : "FEHLT") + ", Clear=" + Cam.clearFlags + " a=" + Cam.backgroundColor.a);
            }
        }

        float lostFocusAt = -1f, restartAt = -1f;

        /// <summary>
        /// Back from standby: after a longer pause (headset off, carried elsewhere) the runtime can hand back a broken
        /// passthrough layer (glitching points, the camera images visible) - so it is switched off for half a second
        /// and built anew. A short focus loss (system menu) only re-checks it.
        /// </summary>
        void OnApplicationFocus(bool focus)
        {
            float now = Time.realtimeSinceStartup;   // keeps running while the app is paused
            if (!focus) { if (lostFocusAt < 0f) lostFocusAt = now; return; }
            bool longAway = lostFocusAt >= 0f && now - lostFocusAt > 20f;
            lostFocusAt = -1f;
            if (!PassthroughWanted) return;
            passthroughCheckAt = 0f; passthroughLogged = false;
            if (longAway)
            {
                ArCamera.enabled = false;
                ArBackground.enabled = false;
                restartAt = Time.unscaledTime + 0.5f;
                QuestLog.Mark("Passthrough nach längerer Pause neu aufgebaut");
            }
        }

        void OnDestroy() { if (Instance == this) Instance = null; }
    }
}

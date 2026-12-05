using System;
using System.IO;
using FPVSim.Core;
using UnityEngine;

namespace FPVSim
{
    /// <summary>How you watch the quad, switchable any time while flying (left stick click).</summary>
    public enum ViewKind { Los = 0, Screen = 1, Fpv = 2 }
    /// <summary>The input sections of the Steuerung menu (the input itself is detected automatically).</summary>
    public enum InputSource { RcTransmitter = 1, Gamepad = 2, MotionControllers = 3, Hands = 4 /* hand tracking, excavator-style pads */, QuestSticks = 6 }

    [Serializable]
    public class RcAxisMap
    {
        public string controlPath = "";   // path relative to device, e.g. "stick/x" or "z"
        /// <summary>Product name of the device the control belongs to ("" = the RC/gamepad in use). A Bluetooth
        /// controller often registers several devices; a button may sit on another one than the sticks.</summary>
        public string device = "";
        public float min = -1f, center = 0f, max = 1f;
        public bool invert;
        public bool IsSet => !string.IsNullOrEmpty(controlPath);
    }

    [Serializable]
    public class RcCalibration
    {
        public string deviceProduct = "";
        public RcAxisMap throttle = new RcAxisMap();
        public RcAxisMap yaw = new RcAxisMap();
        public RcAxisMap pitch = new RcAxisMap();
        public RcAxisMap roll = new RcAxisMap();
        public RcAxisMap mode = new RcAxisMap();
        public RcAxisMap reset = new RcAxisMap();
        public RcAxisMap camUp = new RcAxisMap();     // held = camera uptilt rises
        public RcAxisMap camDown = new RcAxisMap();   // held = camera uptilt falls
        public RcAxisMap turtle = new RcAxisMap();    // switch/button: flip-over mode
        public RcAxisMap view = new RcAxisMap();      // press = next view (sight / screen / FPV)
        public RcAxisMap menu = new RcAxisMap();      // press = open / close the menu
        public RcAxisMap shoot = new RcAxisMap();     // press = fire a rocket
        public RcAxisMap delete = new RcAxisMap();    // press = delete the gate held in the hand (building only)
        public RcAxisMap gate = new RcAxisMap();      // press = a gate around the quad / delete the one it is in
        public RcAxisMap weapon = new RcAxisMap();    // press = next weapon / gadget (combat)
        public bool autoMapped;   // standard layout, not calibrated by the pilot
        public int autoMapVersion;   // bumped when the automatic mapping logic improves
        public bool IsComplete => throttle.IsSet && yaw.IsSet && pitch.IsSet && roll.IsSet;

        /// <summary>Forgets the stick channels (the standard layout takes over again); switches and buttons stay.</summary>
        public void ResetSticks()
        {
            throttle = new RcAxisMap(); yaw = new RcAxisMap(); pitch = new RcAxisMap(); roll = new RcAxisMap();
            autoMapped = false; autoMapVersion = 0;
        }
    }

    [Serializable]
    public class AppSettings
    {
        /// <summary>Bumped when defaults must replace values saved by older builds.</summary>
        public int settingsVersion;
        /// <summary>Build that wrote the file. A new APK resets rates, flight feel and stick calibrations.</summary>
        public string buildGuid = "";
        public const int CurrentVersion = 3;
        /// <summary>room, city, jungle, arena (the game always starts in room).</summary>
        public string world = "room";
        public ViewKind view = ViewKind.Los;
        public bool screen3D = true;
        public string quadVr = "race5";
        public string quadMr = "whoop65";
        /// <summary>Look of the quad (DroneModels): 0 = the base model, 1.. its reinterpretations.</summary>
        public int modelWhoop = 0, model5 = 0;
        /// <summary>Bumped when the model lists are rebuilt: the selection goes back to the default models.</summary>
        public int modelListVersion;
        public const int ModelListVersion = 2;

        public int ratePreset = 0;
        public RateProfile rates = RateProfile.Presets()[0];   // "Standard (empfohlen)"

        public float uptiltOffset = 0f;          // added to the preset's camera uptilt
        public float screenFov = 100f;           // horizontal FOV of the camera feed on the screen
        /// <summary>FPV eye distance relative to a human (1 = 6.3 cm); drone-sized keeps the props out of the eyes.</summary>
        public float fpvStereoScale = 0.3f;
        // FPV comfort (like real FPV goggles): the image follows the head and never looks around inside the quad,
        // a dark goggle frame limits it to fpvView degrees (110 = full), the own quad can be hidden
        public bool fpvLookFixed = true;
        public float fpvView = 80f;
        public bool fpvHideQuad;
        /// <summary>Combat: the barrier net stays locked to your quad and view until you place it (off: shot freely).</summary>
        public bool barrierFollow = true;
        public bool showReticle = true;
        public bool showOsd = true;
        public bool showStickOverlay = false;    // live sticks in the OSD

        public int refreshRate = 120;            // 72 / 90 / 120 (Quest 3 max; panel readback wins)
        public bool shadows = true;
        public float renderScale = 1f;
        public bool foveation = true;

        public float crashToughness = 1f;      // x break speed (0.5 fragile .. 2.5 tough)
        public bool roomCollision = true;    // live depth-sensor collision
        public float stickDeadband = 0.01f;
        /// <summary>Rate response time (ms).</summary>
        public float responseMs = 18f;
        /// <summary>Multiplier on the rate preset (all axes).</summary>
        public float rateMul = 1f;
        /// <summary>Liftoff feels ~5-10 % floatier than real gravity.</summary>
        public float gravityScale = 0.93f;
        /// <summary>Extra expo for the short Quest thumbsticks.</summary>
        public float questStickExpo = 0.15f;
        public float camTiltSpeed = 20f;   // deg/s while an assigned camera-tilt control is held
        public float throttleMid = 0.5f, throttleExpo = 0f;
        public float thrustScale = 0.8f, dragScale = 1f;
        /// <summary>Sideways grip of the props in turns (rotor drag), 1 = preset. Lower = carries more speed, drifts more.</summary>
        public float gripScale = 1f;
        /// <summary>Throttle -> thrust: 0 = quadratic like the real thing (motor rpm ~ throttle, thrust ~ rpm^2), 1 = linear.</summary>
        public float thrustLinear = 0f;
        /// <summary>Motor spin-up time (ms), real small motors with light props; spinning down takes 1.6x as long.</summary>
        public float motorLagMs = 18f;
        public float volume = 0.7f;

        public float tiltMaxDeg = 30f;
        public float tiltDeadzoneDeg = 1.5f;

        public RcCalibration rc = new RcCalibration();
        // optional stick calibration (setup wizard); identity = works without it
        public StickCal calPad = new StickCal();
        /// <summary>1 = the faulty stick calibrations of older builds were cleared once.</summary>
        public int stickCalVersion;
        public const int StickCalVersion = 1;
        // hand tracking pads (tracking space). Not set = placed in front of the body on first use.
        public bool handPadsSet;
        public bool angleMode;                   // Quest controllers + hand tracking: self-levelling instead of acro
        public Vector3 handPadLeft, handPadRight;
        public float handPadYaw;
        public Vector4 handRange = new Vector4(0.16f, 0.16f, 0.16f, 0.16f);   // half size per axis (m): Lx, Ly(fwd), Rx, Ry

        public bool ghost = true;

        // ---------------------------------------------------------------------------------
        static string FilePath => Path.Combine(Application.persistentDataPath, "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = JsonUtility.FromJson<AppSettings>(File.ReadAllText(FilePath));
                    if (s != null)
                    {
                        if (s.rates == null || s.rates.a == null || s.rates.a.Length != 3) s.rates = RateProfile.Presets()[0];
                        if (s.rc == null) s.rc = new RcCalibration();
                        if (s.calPad == null) s.calPad = new StickCal();
                        if (s.handRange.x < 0.04f) s.handRange = new Vector4(0.16f, 0.16f, 0.16f, 0.16f);   // broken value
                        if (s.modelListVersion < ModelListVersion) { s.modelWhoop = 0; s.model5 = 0; s.modelListVersion = ModelListVersion; }
                        if (s.stickCalVersion < StickCalVersion)
                        {
                            // older stick setups saved wrong mappings: back to the standard layout once
                            s.rc.ResetSticks();
                            s.calPad = new StickCal();
                            s.stickCalVersion = StickCalVersion;
                        }
                        // new APK (owner's rule): rates, flight feel and stick calibrations go back to the
                        // shipped defaults; tracks (own files), button assignments and everything else stay
                        if (s.buildGuid != Application.buildGUID)
                        {
                            s.ResetFlightAndCalibration();
                            s.buildGuid = Application.buildGUID;
                            s.settingsVersion = CurrentVersion;
                            s.Save();
                            Debug.Log("[FPV] Neue APK: Flugverhalten, Rates und Kalibrierungen auf Standard");
                            return s;
                        }
                        if (s.settingsVersion < CurrentVersion) s.Migrate();
                        return s;
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("[FPV] settings load failed: " + e.Message); }
            var fresh = new AppSettings();
            fresh.settingsVersion = CurrentVersion;
            fresh.buildGuid = Application.buildGUID;
            return fresh;
        }

        /// <summary>Older settings format: back to the shipped flight defaults.</summary>
        void Migrate()
        {
            ratePreset = 0;
            rates = RateProfile.Presets()[0];
            world = "room"; view = ViewKind.Los;
            thrustScale = 0.8f; dragScale = 1f; throttleExpo = 0f; throttleMid = 0.5f;
            settingsVersion = CurrentVersion;
            Save();
        }

        /// <summary>Rates, flight feel and stick calibrations back to the shipped defaults (switch / button assignments stay).</summary>
        public void ResetFlightAndCalibration()
        {
            var d = new AppSettings();
            ratePreset = d.ratePreset; rates = d.rates; rateMul = d.rateMul; responseMs = d.responseMs;
            angleMode = d.angleMode; thrustScale = d.thrustScale; dragScale = d.dragScale; gravityScale = d.gravityScale;
            gripScale = d.gripScale; thrustLinear = d.thrustLinear; motorLagMs = d.motorLagMs;
            throttleMid = d.throttleMid; throttleExpo = d.throttleExpo; questStickExpo = d.questStickExpo;
            stickDeadband = d.stickDeadband; tiltMaxDeg = d.tiltMaxDeg; tiltDeadzoneDeg = d.tiltDeadzoneDeg;
            if (rc == null) rc = new RcCalibration();
            rc.ResetSticks();
            calPad = new StickCal();
            stickCalVersion = StickCalVersion;
            handPadsSet = false;   // the pads are placed in front of you again; their size stays
        }

        /// <summary>Shipped defaults for everything except calibrations (hardware / body).</summary>
        public void ResetToDefaults()
        {
            var keepRc = rc; var kp = calPad;
            bool hs = handPadsSet; var hl = handPadLeft; var hr = handPadRight; float hy = handPadYaw; var hrng = handRange;
            string w = world; string bg = buildGuid;
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new AppSettings()), this);
            rc = keepRc; calPad = kp;
            handPadsSet = hs; handPadLeft = hl; handPadRight = hr; handPadYaw = hy; handRange = hrng;
            world = w; buildGuid = bg; settingsVersion = CurrentVersion;
            Save();
        }

        public void Save()
        {
            try { File.WriteAllText(FilePath, JsonUtility.ToJson(this, true)); }
            catch (Exception e) { Debug.LogWarning("[FPV] settings save failed: " + e.Message); }
        }
    }
}

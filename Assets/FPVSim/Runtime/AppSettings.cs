using System;
using System.Collections.Generic;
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

    /// <summary>One control on one function (a function can have several).</summary>
    [Serializable]
    public class RcBind
    {
        public string target = "";
        public RcAxisMap map = new RcAxisMap();
    }

    [Serializable]
    public class RcCalibration
    {
        /// <summary>Button / switch assignments: any number per function.</summary>
        public List<RcBind> binds = new List<RcBind>();

        /// <summary>The controls on one function (empty: its default, if it has one).</summary>
        public List<RcAxisMap> MapsFor(string target)
        {
            var l = new List<RcAxisMap>();
            if (binds != null) foreach (var b in binds) if (b.target == target && b.map != null && b.map.IsSet) l.Add(b.map);
            return l;
        }

        public bool Has(string target)
        {
            if (binds != null) foreach (var b in binds) if (b.target == target && b.map != null && b.map.IsSet) return true;
            return false;
        }

        public string deviceProduct = "";
        public RcAxisMap throttle = new RcAxisMap();
        public RcAxisMap yaw = new RcAxisMap();
        public RcAxisMap pitch = new RcAxisMap();
        public RcAxisMap roll = new RcAxisMap();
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
        /// <summary>Build that wrote the file. A new APK resets rates and flight feel (calibrations stay).</summary>
        public string buildGuid = "";
        /// <summary>room, city, jungle, arena (the game always starts in room).</summary>
        public string world = "room";
        public ViewKind view = ViewKind.Los;
        public bool screen3D = true;
        public string quadVr = "race5";
        public string quadMr = "whoop65";
        /// <summary>Look of the quad (DroneModels): 0 = the base model, 1.. its reinterpretations.</summary>
        public int modelWhoop = 0, model5 = 0;

        public int ratePreset = 0;
        public RateProfile rates = RateProfile.Presets()[0];   // "Standard (empfohlen)"

        public float uptiltOffset = 0f;          // added to the preset's camera uptilt
        public float screenFov = 100f;           // horizontal FOV of the camera feed on the screen
        /// <summary>FPV eye distance relative to a human (1 = 6.3 cm); drone-sized keeps the props out of the eyes.</summary>
        public float fpvStereoScale = 0.3f;
        // FPV comfort (like real FPV goggles): the image follows the head and never looks around inside the quad,
        // a dark goggle frame limits it to fpvView degrees (110 = full)
        public bool fpvLookFixed = true;
        public float fpvView = 80f;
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
        /// <summary>Multiplier on the rate preset (all axes).</summary>
        public float rateMul = 1f;
        /// <summary>Liftoff feels ~5-10 % floatier than real gravity.</summary>
        public float gravityScale = 0.93f;
        /// <summary>Extra expo for the short Quest thumbsticks.</summary>
        public float questStickExpo = 0.15f;
        public float camTiltSpeed = 20f;   // deg/s while an assigned camera-tilt control is held
        public float thrustScale = 0.8f;
        /// <summary>Sideways grip of the props in turns (rotor drag), 1 = preset. Lower = carries more speed, drifts more.</summary>
        public float gripScale = 1f;
        /// <summary>Motor inertia (ms): how quickly rotation and thrust follow the stick, as with real motors (spinning
        /// down takes 1.6x as long). The stick itself is never delayed.</summary>
        public float motorLagMs = 18f;
        public float volume = 0.7f;

        public float tiltMaxDeg = 30f;
        public float tiltDeadzoneDeg = 1.5f;

        public RcCalibration rc = new RcCalibration();
        // optional stick calibration (setup wizard); identity = works without it
        public StickCal calPad = new StickCal();
        // hand tracking pads (tracking space). Not set = placed in front of the body on first use.
        public bool handPadsSet;
        public bool angleMode;                   // Quest controllers + hand tracking: self-levelling instead of acro
        public Vector3 handPadLeft, handPadRight;
        public float handPadYaw;
        public Vector4 handRange = new Vector4(0.16f, 0.16f, 0.16f, 0.16f);   // half size per axis (m): Lx, Ly(fwd), Rx, Ry

        public bool ghost = true;
        /// <summary>Multiplayer name (at most NetConst.MaxName characters); "" = "Pilot NN" as before.</summary>
        public string playerName = "";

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
                        if (s.rc.binds == null) s.rc.binds = new List<RcBind>();
                        s.rc.binds.RemoveAll(b => b == null || b.map == null || b.target == "turtle");   // turtle mode is gone
                        if (s.calPad == null) s.calPad = new StickCal();
                        if (s.handRange.x < 0.04f) s.handRange = new Vector4(0.16f, 0.16f, 0.16f, 0.16f);   // broken value
                        // new APK: rates and flight feel go back to the shipped defaults; stick calibrations (they belong
                        // to your hardware - reset, an RC transmitter sat off centre after every update), button
                        // assignments, tracks and everything else stay
                        if (s.buildGuid != Application.buildGUID)
                        {
                            s.ResetFlight();
                            s.buildGuid = Application.buildGUID;
                            s.Save();
                            Debug.Log("[FPV] Neue APK: Flugverhalten und Rates auf Standard, Kalibrierungen bleiben");
                        }
                        return s;
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("[FPV] settings load failed: " + e.Message); }
            var fresh = new AppSettings();
            fresh.buildGuid = Application.buildGUID;
            return fresh;
        }

        /// <summary>Rates and flight feel to the shipped defaults (a new APK); calibrations stay.</summary>
        public void ResetFlight()
        {
            var d = new AppSettings();
            ratePreset = d.ratePreset; rates = d.rates; rateMul = d.rateMul;
            angleMode = d.angleMode; thrustScale = d.thrustScale; gravityScale = d.gravityScale;
            gripScale = d.gripScale; motorLagMs = d.motorLagMs; questStickExpo = d.questStickExpo;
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
            world = w; buildGuid = bg;
            Save();
        }

        public void Save()
        {
            try { File.WriteAllText(FilePath, JsonUtility.ToJson(this, true)); }
            catch (Exception e) { Debug.LogWarning("[FPV] settings save failed: " + e.Message); }
        }
    }
}

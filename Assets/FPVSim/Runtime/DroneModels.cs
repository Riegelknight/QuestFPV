using FPVSim.Core;
using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// The quad models to pick from (menu "Fluggefühl"): the two favourites (index 0, the default) and three really
    /// different designs per class.
    ///  - Whoop "Lippe Flach": flat black plate, ducts with lip on the arms, big FC diamond, canopy shell, long battery below.
    ///    "Bumper": one-piece look, black bumper bars join the ducts all round, low stepped canopy, square FC.
    ///    "Kugel": round centre disc, bubble canopy, ducts with a rolled rim top and bottom and six thin spokes.
    ///    "Gitter": open frame, no canopy: carbon cross, camera on a stand-off cage, open ring guards with posts, dipole.
    ///  - 5": "Chameleon Ti" (Armattan): 4 mm unibody, titanium camera cage, low-rider top plate with the battery.
    ///    "Deadcat GPS": front arms swept out of the camera view, separate arms, carbon side plates, GPS puck on a mast.
    ///    "H-Rahmen": two side rails with short arms, low pod, battery crosswise on top, upright whip antenna.
    ///    "Cine-Schutz": flat X with a black prop guard round every prop and an action cam on the battery.
    /// One livery for all: props front green / rear red, camera orange with black lens, battery blue with black strap,
    /// frame black, motors brown-red; whoop canopy and front ducts white, rear ducts blue. Every part is its own object
    /// (a crash can break it off) and the parts touch. The FPV camera always sits at the preset's camera position.
    /// </summary>
    public static class DroneModels
    {
        static Color C(float r, float g, float b) => new Color(r, g, b, 1f);

        static readonly Color Carbon = C(0.06f, 0.06f, 0.07f), Titanium = C(0.66f, 0.64f, 0.6f), BatteryBlue = C(0.12f, 0.25f, 0.85f),
                              Black = C(0.03f, 0.03f, 0.03f), Red = C(0.85f, 0.08f, 0.08f), Board = C(0.04f, 0.04f, 0.05f),
                              Chip = C(0.16f, 0.16f, 0.18f), Steel = C(0.7f, 0.7f, 0.74f);

        // ---------------------------------------------------------------- variations
        struct WhoopVar
        {
            public string name;
            public int ductSegs; public float ductH; public bool lip, windows; public int struts;
            public float canopyH; public float batLen, batH; public float propWidth; public bool dipole;
        }

        struct FiveVar
        {
            public string name;
            public bool hd, gopro; public float standoff, batLen, batH, armW, motorD, motorH, propWidth;
        }

        // Livery of every model: props front green / rear red, camera orange with a black lens, battery blue with a
        // black strap, frame black, motors brown-red; whoop: canopy and front ducts white, rear ducts blue.
        static readonly Color PropFront = C(0.1f, 0.85f, 0.25f), PropRear = C(0.9f, 0.1f, 0.1f), CamBody = C(1f, 0.45f, 0.05f),
                              MotorBell = C(0.5f, 0.14f, 0.09f), MotorBase = C(0.32f, 0.1f, 0.07f), White = C(0.94f, 0.95f, 0.97f), DuctBlue = C(0.1f, 0.35f, 0.9f);

        static WhoopVar W(string name, int segs = 20, float ductH = 0.0115f, bool windows = false,
                          int struts = 4, float canopyH = 0.9f, float batLen = 0.045f, float batH = 0.0075f, float propWidth = 0.42f, bool dipole = false) =>
            new WhoopVar { name = name, ductSegs = segs, ductH = ductH, lip = true, windows = windows,
                           struts = struts, canopyH = canopyH, batLen = batLen, batH = batH, propWidth = propWidth, dipole = dipole };

        static readonly WhoopVar Flach = W("Lippe Flach", ductH: 0.0105f, canopyH: 0.7f, batLen: 0.048f, batH: 0.0065f, propWidth: 0.46f);
        static readonly string[] WhoopNames = { "Lippe Flach", "Bumper", "Kugel", "Gitter" };

        static FiveVar F(string name, float width, bool hd = false, bool gopro = false, float standoff = 0.0286f, float batLen = 0.075f, float batH = 0.035f,
                         float armW = 0.016f, float motorD = 0.028f, float motorH = 0.013f) =>
            new FiveVar { name = name, propWidth = width, hd = hd, gopro = gopro, standoff = standoff, batLen = batLen, batH = batH, armW = armW, motorD = motorD, motorH = motorH };

        const float Narrow = 0.2f;

        static readonly FiveVar ChameleonTi = F("Chameleon Ti", Narrow, standoff: 0.025f, batLen: 0.07f, batH: 0.032f);
        static readonly string[] FiveNames = { "Chameleon Ti", "Deadcat GPS", "H-Rahmen", "Cine-Schutz" };

        /// <summary>Number of models of a class (index 0 = the base model, the default).</summary>
        public static int Count(bool whoop) => whoop ? WhoopNames.Length : FiveNames.Length;

        public static string Name(bool whoop, int i) => whoop ? WhoopNames[Wrap(true, i)] : FiveNames[Wrap(false, i)];

        public static int Wrap(bool whoop, int i) { int n = Count(whoop); return ((i % n) + n) % n; }

        public static int VariantFor(AppSettings s, QuadPreset p) =>
            s == null ? 0 : Wrap(p.id == "whoop65", p.id == "whoop65" ? s.modelWhoop : s.model5);

        public static void Build(DroneVisual v, QuadPreset p, bool whoop, int variant, Material ghost)
        {
            if (whoop)
                switch (variant)
                {
                    case 1: Bumper(v, p, ghost); break;
                    case 2: Kugel(v, p, ghost); break;
                    case 3: Gitter(v, p, ghost); break;
                    default: Whoop(v, p, ghost, Flach); break;
                }
            else
                switch (variant)
                {
                    case 1: Deadcat(v, p, ghost); break;
                    case 2: HFrame(v, p, ghost); break;
                    case 3: CineGuard(v, p, ghost); break;
                    default: Chameleon(v, p, ghost, ChameleonTi); break;
                }
        }

        // ---------------------------------------------------------------- materials / shapes
        sealed class Kit
        {
            readonly Material ghost;
            public Kit(Material g) { ghost = g; }
            public Material M(Color c) => ghost != null ? ghost : MaterialLib.LitColor(c);
            public Material U(Color c) => ghost != null ? ghost : MaterialLib.UnlitColor(c);
            public Material T(Color c, float a) => ghost != null ? ghost : MaterialLib.TransparentColor(new Color(c.r, c.g, c.b, a));
        }

        static GameObject Box(Transform p, Vector3 pos, Vector3 size, Material m, string name, Quaternion? rot = null) =>
            Prims.Make(PrimitiveType.Cube, p, pos, size, m, name: name, localRot: rot);

        /// <summary>Upright cylinder (Unity's is 2 high): diameter d, height h.</summary>
        static GameObject Cyl(Transform p, Vector3 pos, float d, float h, Material m, string name, Quaternion? rot = null) =>
            Prims.Make(PrimitiveType.Cylinder, p, pos, new Vector3(d, h * 0.5f, d), m, name: name, localRot: rot);

        /// <summary>A wire (thin cylinder) from a to b.</summary>
        static GameObject Wire(Transform p, Vector3 a, Vector3 b, float d, Material m, string name)
        {
            Vector3 dir = b - a;
            return Prims.Make(PrimitiveType.Cylinder, p, (a + b) * 0.5f, new Vector3(d, dir.magnitude * 0.5f, d), m, name: name,
                localRot: Quaternion.FromToRotation(Vector3.up, dir.normalized));
        }

        static Vector3 Out(Vector3 m) => new Vector3(m.x, 0, m.z).normalized;
        static Quaternion Yaw(Vector3 dir) => Quaternion.Euler(0, Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, 0);

        /// <param name="spread">visual only: the 5" body is drawn a little wider than the physics motor positions,
        /// so the props clear standoffs, cage and VTX plate (the flight model does not change)</param>
        static Vector3[] MotorPos(QuadPreset p, float spread = 1f)
        {
            float x = p.motorHalfX * spread, z = p.motorHalfZ * spread;
            return new[] { new Vector3(x, 0, -z), new Vector3(x, 0, z), new Vector3(-x, 0, -z), new Vector3(-x, 0, z) };
        }

        static readonly bool[] Cw = { true, false, false, true };   // same pairing as DroneVisual's spin

        /// <summary>
        /// One prop model, four times: hub = a simple cylinder joining three blades; every blade is ONE flat oval
        /// with pitch, from the hub out to tipR. The counter-rotating pair is the mirror image (pitch and sweep flipped).
        /// </summary>
        static void Prop(DroneVisual v, int i, Vector3 at, float r, float tipR, float width, float thick, Material blade, Material disc, bool cw)
        {
            var pr = new GameObject("Prop" + i).transform;
            pr.SetParent(v.arms[i], false);
            pr.localPosition = at;
            v.props[i] = pr;
            var root = new GameObject("Blades").transform;
            root.SetParent(pr, false);
            float dir = cw ? 1f : -1f, hubR = r * 0.1f;
            const float pitch = 14f, sweep = 7f;
            for (int b = 0; b < 3; b++)
            {
                var yaw = Quaternion.Euler(0, b * 120f + dir * sweep, 0);
                float len = tipR - hubR * 0.4f;
                Prims.Make(PrimitiveType.Sphere, root, yaw * new Vector3(0, 0, hubR * 0.4f + len * 0.5f), new Vector3(r * width, thick, len), blade,
                    name: "Blade", localRot: yaw * Quaternion.Euler(0, 0, dir * pitch));
            }
            Cyl(root, Vector3.zero, hubR * 2f, thick * 4f, blade, "Hub");
            v.blades[i] = root.gameObject;
            v.discs[i] = Prims.Make(PrimitiveType.Cylinder, pr, Vector3.zero, new Vector3(tipR * 2f, 0.0004f, tipR * 2f), disc, name: "Disc");
            v.discs[i].SetActive(false);
        }

        static GameObject Camera(DroneVisual v, Transform core, Kit k, QuadPreset p, Vector3 size, Color body, float lensD)
        {
            var cam = Box(core, p.cameraOffset, size, k.M(body), "Cam", Quaternion.Euler(-p.cameraUptiltDeg, 0, 0));
            v.FpvHidden.Add(cam);
            Prims.Make(PrimitiveType.Cylinder, cam.transform, new Vector3(0, 0, 0.6f), new Vector3(lensD, 0.3f, lensD), k.U(Black),
                name: "CamLens", localRot: Quaternion.Euler(90, 0, 0));
            return cam;
        }

        /// <summary>Ring of panels around m: count panels, radius R, from y0 up h high.</summary>
        static void Ring(Transform a, Vector3 m, int count, float R, float y0, float h, float t, Material mat, string name, float overlap = 1.06f)
        {
            float seg = 2f * R * Mathf.Tan(Mathf.PI / count) * overlap;
            for (int q = 0; q < count; q++)
            {
                float ang = q * 360f / count;
                Box(a, m + Quaternion.Euler(0, ang, 0) * new Vector3(0, y0 + h * 0.5f, R), new Vector3(seg, h, t), mat, name, Quaternion.Euler(0, ang, 0));
            }
        }

        // ================================================================= whoop "Rund" (reworked)
        static void Whoop(DroneVisual v, QuadPreset p, Material ghost, WhoopVar w)
        {
            var k = new Kit(ghost);
            var frame = k.M(Carbon);
            var duct = k.M(White);
            var ductRear = k.M(DuctBlue);
            var canopy = k.M(White);
            var pos = MotorPos(p);
            float r = p.propRadius, R = r * 1.14f;
            const float t = 0.0014f;   // the plate: from y 0 to t
            var core = v.core;

            // ---- plate centre; the arms are the arm groups (one plate)
            Box(core, new Vector3(0, t * 0.5f, 0), new Vector3(0.026f, t, 0.03f), frame, "FramePlate");

            // ---- big FC diamond on four grommets
            const float fcSize = 0.021f;
            for (int q = 0; q < 4; q++)
                Cyl(core, Quaternion.Euler(0, 45 + q * 90, 0) * new Vector3(0, 0, fcSize * 0.45f) + new Vector3(0, t + 0.0006f, 0), 0.0018f, 0.0012f, k.M(Black), "Grommet");
            float fcY = t + 0.0016f;
            Box(core, new Vector3(0, fcY, 0), new Vector3(fcSize, 0.0008f, fcSize), k.M(Board), "FC", Quaternion.Euler(0, 45, 0));
            Box(core, new Vector3(0, fcY + 0.0008f, 0), new Vector3(0.007f, 0.0008f, 0.007f), k.M(Chip), "MCU", Quaternion.Euler(0, 45, 0));
            float baseY = fcY + 0.0004f;   // the canopy stands on the FC edge

            // ---- canopy shell, kept clear of the ducts: the ducts come close at the four corners, so the canopy is
            // wide in the middle and narrow towards nose and tail (side walls in two angled halves), roof on top,
            // a sloped tail, cheeks up to the camera in the nose
            Vector3 cam = p.cameraOffset;
            float wallTop = Mathf.Lerp(baseY + 0.008f, cam.y - 0.002f, Mathf.Clamp01(w.canopyH));
            float wallH = wallTop - baseY;
            const float wMid = 0.0105f, wEnd = 0.006f, front = 0.011f, rear = -0.0115f;
            foreach (int s in new[] { -1, 1 })
                foreach (float zEnd in new[] { front, rear })
                {
                    Vector3 a0 = new Vector3(s * wMid, 0, 0), a1 = new Vector3(s * wEnd, 0, zEnd);
                    Vector3 d = a1 - a0;
                    Box(core, (a0 + a1) * 0.5f + new Vector3(0, baseY + wallH * 0.5f, 0), new Vector3(0.0012f, wallH, d.magnitude + 0.001f), canopy, "CanopyWall", Yaw(d));
                }
            Box(core, new Vector3(0, wallTop + 0.0004f, (front + rear) * 0.5f), new Vector3(wEnd * 2f, 0.0012f, front - rear), canopy, "CanopyRoof");
            Box(core, new Vector3(0, wallTop + 0.0004f, 0), new Vector3(wMid * 2f, 0.0012f, 0.008f), canopy, "CanopyRoofMid");
            Box(core, new Vector3(0, wallTop - wallH * 0.35f, rear - 0.0012f), new Vector3(wEnd * 2f, wallH * 0.7f, 0.0012f), canopy, "CanopyTail", Quaternion.Euler(20f, 0, 0));
            foreach (int s in new[] { -1, 1 })
                Box(core, new Vector3(s * 0.0056f, (wallTop + cam.y) * 0.5f, cam.z - 0.0045f), new Vector3(0.0012f, cam.y - wallTop + 0.006f, 0.008f), canopy, "CamCheek");
            Camera(v, core, k, p, new Vector3(0.0088f, 0.0088f, 0.0078f), CamBody, 0.72f);
            v.status = Box(core, new Vector3(0, wallTop + 0.0012f, -0.004f), new Vector3(0.003f, 0.0012f, 0.003f), k.U(C(1f, 0.6f, 0.05f)), "StatusLed").GetComponent<Renderer>();
            // antenna out of the canopy tail: whip or T dipole
            Vector3 aB = new Vector3(0.002f, wallTop - 0.001f, rear - 0.001f);
            if (w.dipole)
            {
                Vector3 aT = aB + new Vector3(0, 0.012f, -0.005f);
                Wire(core, aB, aT, 0.0011f, k.M(Black), "Antenna");
                Wire(core, aT + new Vector3(-0.009f, 0, 0), aT + new Vector3(0.009f, 0, 0), 0.0009f, k.M(C(0.85f, 0.65f, 0.2f)), "AntennaDipole");
            }
            else
            {
                Vector3 aT = aB + new Vector3(0, 0.018f, -0.012f);
                Wire(core, aB, aT, 0.0011f, k.M(Black), "Antenna");
                Cyl(core, aT, 0.0018f, 0.004f, duct, "AntennaTip", Quaternion.FromToRotation(Vector3.up, (aT - aB).normalized));
            }

            // ---- long whoop battery under the plate: strap, connector, wires up to the FC
            float zc = -0.002f;
            Box(core, new Vector3(0, -w.batH * 0.5f, zc), new Vector3(0.0115f, w.batH, w.batLen), k.M(BatteryBlue), "Battery");
            Box(core, new Vector3(0, -w.batH * 0.5f, zc + 0.006f), new Vector3(0.013f, w.batH + 0.0012f, 0.005f), k.M(Black), "Strap");
            Vector3 plug = new Vector3(0, -w.batH * 0.3f, zc - w.batLen * 0.5f - 0.0015f);
            Box(core, plug, new Vector3(0.006f, 0.004f, 0.003f), k.M(C(0.92f, 0.92f, 0.9f)), "Connector");
            foreach (int s in new[] { -1, 1 })
                Wire(core, plug + new Vector3(s * 0.0012f, 0.002f, 0), new Vector3(s * 0.0012f, fcY, -fcSize * 0.6f), 0.0009f, k.M(s > 0 ? Red : Black), "BatWire");

            for (int i = 0; i < 4; i++)
            {
                var a = v.arms[i];
                Vector3 m = pos[i], o = Out(m), side = Vector3.Cross(Vector3.up, o);
                // arm of the plate: from the centre out under the whole duct, the duct sits on it
                float inner = 0.012f, outer = m.magnitude + R + 0.001f;
                Box(a, o * ((inner + outer) * 0.5f) + new Vector3(0, t * 0.5f, 0), new Vector3(0.0055f, t, outer - inner), frame, "Arm", Yaw(o));
                Cyl(a, m + new Vector3(0, t * 0.5f, 0), 0.011f, t, frame, "MotorPad");

                // ---- the duct with its own parts (duct colour): wall, collar around the motor, struts, optional lip / windows
                var dm = m.z > 0f ? duct : ductRear;   // front / rear ducts in different colours
                float y0 = t;
                if (w.windows)
                {
                    // two bands with posts between: open windows in the wall
                    float band = w.ductH * 0.3f;
                    Ring(a, m, w.ductSegs, R, y0, band, 0.0011f, dm, "Duct");
                    Ring(a, m, w.ductSegs, R, y0 + w.ductH - band, band, 0.0011f, dm, "Duct");
                    for (int q = 0; q < 8; q++)
                        Box(a, m + Quaternion.Euler(0, q * 45f, 0) * new Vector3(0, y0 + w.ductH * 0.5f, R), new Vector3(0.0022f, w.ductH, 0.0011f), dm, "DuctPost", Quaternion.Euler(0, q * 45f, 0));
                }
                else Ring(a, m, w.ductSegs, R, y0, w.ductH, 0.0011f, dm, "Duct", w.ductSegs <= 8 ? 1.02f : 1.06f);
                if (w.lip)
                    for (int q = 0; q < w.ductSegs; q++)
                    {
                        float ang = q * 360f / w.ductSegs;
                        Box(a, m + Quaternion.Euler(0, ang, 0) * new Vector3(0, y0 + w.ductH, R + 0.0012f), new Vector3(2f * (R + 0.0012f) * Mathf.Tan(Mathf.PI / w.ductSegs) * 1.08f, 0.0008f, 0.0028f),
                            dm, "DuctLip", Quaternion.Euler(0, ang, 0));
                    }
                Cyl(a, m + new Vector3(0, y0 + 0.0006f, 0), 0.0102f, 0.0012f, dm, "DuctCollar");
                // struts between the arm directions so they read as part of the duct, not of the frame
                for (int q = 0; q < w.struts; q++)
                {
                    float ang = q * 360f / w.struts + (w.struts == 4 ? 45f : 60f);
                    Vector3 d = Quaternion.Euler(0, ang, 0) * o;
                    float sl = R - 0.0051f;
                    Box(a, m + d * (0.0051f + sl * 0.5f) + new Vector3(0, y0 + 0.0011f, 0), new Vector3(0.0016f, 0.0022f, sl), dm, "DuctStrut", Yaw(d));
                }

                // ---- motor on the collar, wires to the FC, wide prop reaching almost to the duct
                float mb = y0 + 0.0012f;
                Cyl(a, m + new Vector3(0, mb + 0.0009f, 0), 0.0085f, 0.0018f, k.M(MotorBase), "MotorBase");
                Cyl(a, m + new Vector3(0, mb + 0.0042f, 0), 0.0082f, 0.0048f, k.M(MotorBell), "Motor" + i);
                float top = mb + 0.0066f;
                Cyl(a, m + new Vector3(0, top + 0.0007f, 0), 0.0012f, 0.0014f, k.M(Steel), "Shaft");
                for (int q = -1; q <= 1; q++)
                    Wire(a, m - o * 0.004f + side * (q * 0.0012f) + new Vector3(0, mb + 0.0005f, 0),
                         o * (fcSize * 0.5f) + side * (q * 0.0012f) + new Vector3(0, fcY, 0), 0.0006f, k.M(C(0.12f, 0.12f, 0.13f)), "MotorWire");
                Prop(v, i, m + new Vector3(0, Mathf.Min(top + 0.0012f, y0 + w.ductH - 0.0012f), 0), r, R - 0.001f, w.propWidth, 0.0007f,
                     k.M(m.z > 0f ? PropFront : PropRear), k.T(m.z > 0f ? PropFront : PropRear, 0.25f), Cw[i]);
            }
        }

        // ================================================================= Armattan Chameleon Ti
        // 4 mm unibody main plate in compressed X, 4 dog-bone landing pads; titanium camera cage from two braces
        // (28.5 mm apart) with the camera bolted between them; a silver front standoff and two black rear standoffs
        // carry the 2 mm "low-rider" top plate, the battery sits on it behind the cage; 30.5 stack turned 45 deg;
        // rear VTX plate with SMA grommet and rubber antenna tubes; XT60 out the back.
        static void Chameleon(DroneVisual v, QuadPreset p, Material ghost, FiveVar f)
        {
            var k = new Kit(ghost);
            var carbon = k.M(Carbon);
            var ti = k.M(Titanium);
            var rubber = k.M(C(0.08f, 0.08f, 0.08f));
            var pos = MotorPos(p, 1.1f);
            float r = p.propRadius;
            const float mainT = 0.004f, topT = 0.002f;
            float topY = mainT + f.standoff;
            var core = v.core;
            Vector3 cam = p.cameraOffset;

            Box(core, new Vector3(0, mainT * 0.5f, -0.006f), new Vector3(0.046f, mainT, 0.118f), carbon, "MainPlate");
            Cyl(core, new Vector3(0, mainT + f.standoff * 0.5f, cam.z - 0.017f), 0.005f, f.standoff, k.M(C(0.78f, 0.78f, 0.8f)), "FrontStandoff");
            foreach (int s in new[] { -1, 1 })
                Cyl(core, new Vector3(s * 0.016f, mainT + f.standoff * 0.5f, -0.055f), 0.005f, f.standoff, k.M(C(0.1f, 0.1f, 0.1f)), "RearStandoff");
            Box(core, new Vector3(0, topY + topT * 0.5f, -0.02f), new Vector3(0.038f, topT, 0.078f), carbon, "TopPlate");

            // titanium cage: each brace rises at the front, runs over the camera and back down onto the top plate
            float cageTop = cam.y + 0.014f;
            foreach (int s in new[] { -1, 1 })
            {
                float x = s * 0.01425f;
                Vector3 f0 = new Vector3(x, mainT, cam.z + 0.012f), f1 = new Vector3(x, cageTop, cam.z + 0.004f), b1 = new Vector3(x, topY + topT, cam.z - 0.02f);
                Box(core, (f0 + f1) * 0.5f, new Vector3(0.006f, 0.002f, (f1 - f0).magnitude), ti, "TiBrace", Quaternion.LookRotation((f1 - f0).normalized, Vector3.right * s));
                Box(core, (f1 + b1) * 0.5f, new Vector3(0.006f, 0.002f, (b1 - f1).magnitude), ti, "TiBrace", Quaternion.LookRotation((b1 - f1).normalized, Vector3.right * s));
                Box(core, new Vector3(s * 0.0115f, cam.y, cam.z), new Vector3(0.0035f, 0.012f, 0.012f), k.M(C(0.15f, 0.15f, 0.16f)), "CamBracket");
            }
            if (f.hd) Camera(v, core, k, p, new Vector3(0.02f, 0.02f, 0.016f), CamBody, 0.82f);   // DJI-style square HD camera
            else Camera(v, core, k, p, new Vector3(0.019f, 0.019f, 0.02f), CamBody, 0.72f);
            Wire(core, cam + new Vector3(0, -0.006f, -0.01f), new Vector3(0, mainT + 0.014f, -0.002f), 0.002f, k.M(Black), "CamCable");

            // 30.5 stack, square to the frame, on soft mounts: 4-in-1 ESC below, FC above
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Cyl(core, new Vector3(sx * 0.01525f, mainT + 0.0065f, -0.014f + sz * 0.01525f), 0.004f, 0.013f, rubber, "StackMount");
            float escY = mainT + 0.0035f, fcY = mainT + 0.0115f;
            Box(core, new Vector3(0, escY, -0.014f), new Vector3(0.036f, 0.0016f, 0.036f), k.M(C(0.08f, 0.08f, 0.09f)), "ESC");
            foreach (int sx in new[] { -1, 1 })
                Box(core, new Vector3(sx * 0.008f, escY + 0.0012f, -0.014f), new Vector3(0.008f, 0.0009f, 0.026f), k.M(C(0.15f, 0.15f, 0.17f)), "Mosfets");
            Box(core, new Vector3(0, fcY, -0.014f), new Vector3(0.036f, 0.0016f, 0.036f), k.M(Board), "FC");
            Box(core, new Vector3(0, fcY + 0.0012f, -0.014f), new Vector3(0.008f, 0.001f, 0.008f), k.M(Chip), "MCU");
            Box(core, new Vector3(0.008f, escY + 0.004f, -0.004f), new Vector3(0.01f, 0.008f, 0.012f), k.M(C(0.12f, 0.12f, 0.14f)), "Capacitor");

            // rear: VTX plate between the rear standoffs; HD: the air unit with two antennas instead
            float vh = f.standoff, vy = mainT + vh * 0.5f;
            Box(core, new Vector3(0, vy, -0.0585f), new Vector3(0.03f, vh, 0.002f), carbon, "VtxPlate");
            if (f.hd)
            {
                Box(core, new Vector3(0, vy, -0.051f), new Vector3(0.03f, Mathf.Min(0.014f, vh - 0.004f), 0.012f), k.M(C(0.2f, 0.2f, 0.22f)), "AirUnit");
                foreach (int s in new[] { -1, 1 })
                {
                    Vector3 g = new Vector3(s * 0.011f, vy + 0.003f, -0.06f);
                    Cyl(core, g, 0.007f, 0.004f, rubber, "TubeMount", Quaternion.Euler(90, 0, 0));
                    Wire(core, g + new Vector3(0, 0, -0.002f), g + new Vector3(s * 0.02f, 0.035f, -0.03f), 0.003f, k.M(Black), "Antenna");
                }
            }
            else
            {
                Box(core, new Vector3(0, vy, -0.055f), new Vector3(0.02f, Mathf.Min(0.02f, vh - 0.004f), 0.005f), k.M(C(0.1f, 0.25f, 0.12f)), "VTX");
                Vector3 sma = new Vector3(0, vy + 0.004f, -0.061f);
                Cyl(core, sma, 0.009f, 0.004f, rubber, "SmaGrommet", Quaternion.Euler(90, 0, 0));
                Vector3 aEnd = sma + new Vector3(0, 0.035f, -0.03f);
                Wire(core, sma + new Vector3(0, 0, -0.002f), aEnd, 0.0045f, k.M(Black), "VtxAntenna");
                Cyl(core, aEnd, 0.01f, 0.012f, k.M(C(0.15f, 0.15f, 0.16f)), "AntennaCap", Quaternion.FromToRotation(Vector3.up, (aEnd - sma).normalized));
                foreach (int s in new[] { -1, 1 })
                {
                    Vector3 g = new Vector3(s * 0.012f, vy - 0.006f, -0.06f);
                    Cyl(core, g, 0.006f, 0.004f, rubber, "TubeMount", Quaternion.Euler(90, 0, 0));
                    Wire(core, g + new Vector3(0, 0, -0.002f), g + new Vector3(s * 0.022f, 0.04f, -0.028f), 0.0028f, k.M(C(0.9f, 0.9f, 0.9f)), "RxAntennaTube");
                }
            }

            // battery on the top plate: foam pad, strap around battery and plate, XT60 lead
            float battY = topY + topT + 0.002f + f.batH * 0.5f, bz = -0.02f;
            Box(core, new Vector3(0, topY + topT + 0.001f, bz), new Vector3(0.032f, 0.002f, 0.066f), k.M(C(0.22f, 0.22f, 0.24f)), "BatteryPad");
            Box(core, new Vector3(0, battY, bz), new Vector3(0.035f, f.batH, f.batLen), k.M(BatteryBlue), "Battery");
            Box(core, new Vector3(0, battY - 0.0005f, bz), new Vector3(0.0372f, f.batH + 0.0025f, 0.016f), k.M(Black), "Strap");
            Box(core, new Vector3(0, topY - 0.0005f, bz), new Vector3(0.0372f, 0.001f, 0.016f), k.M(Black), "StrapUnder");
            Vector3 xt = new Vector3(0, battY - f.batH * 0.25f, bz - f.batLen * 0.5f - 0.0115f);
            Box(core, xt, new Vector3(0.016f, 0.008f, 0.008f), k.M(C(0.95f, 0.8f, 0.1f)), "XT60");
            foreach (int s in new[] { -1, 1 })
            {
                var col = k.M(s > 0 ? Red : Black);
                Wire(core, new Vector3(s * 0.004f, xt.y, bz - f.batLen * 0.5f), xt + new Vector3(s * 0.003f, 0, 0.004f), 0.0035f, col, "BatLead");
                Wire(core, xt + new Vector3(s * 0.003f, -0.004f, 0), new Vector3(s * 0.006f, escY, -0.03f), 0.0035f, col, "PowerLead");
            }
            // action cam on a mount on top of the battery front
            if (f.gopro)
            {
                float camBase = battY + f.batH * 0.5f;
                Box(core, new Vector3(0, camBase + 0.004f, bz + f.batLen * 0.5f - 0.012f), new Vector3(0.03f, 0.008f, 0.02f), k.M(C(0.1f, 0.1f, 0.1f)), "ActionCamMount");
                var gp = Box(core, new Vector3(0, camBase + 0.008f + 0.0225f, bz + f.batLen * 0.5f - 0.012f), new Vector3(0.0715f, 0.045f, 0.03f), k.M(C(0.15f, 0.15f, 0.16f)), "ActionCam",
                    Quaternion.Euler(-15f, 0, 0));
                v.FpvHidden.Add(gp);
                Prims.Make(PrimitiveType.Cylinder, gp.transform, new Vector3(-0.22f, 0.05f, 0.55f), new Vector3(0.35f, 0.15f, 0.5f), k.U(Black),
                    name: "ActionCamLens", localRot: Quaternion.Euler(90, 0, 0));
            }

            var bl = k.M(PropFront);
            var blRear = k.M(PropRear);
            for (int i = 0; i < 4; i++)
            {
                var a = v.arms[i];
                Vector3 m = pos[i], o = Out(m), side = Vector3.Cross(Vector3.up, o);
                float l = m.magnitude;
                // arm of the 4 mm unibody: wider root at the bus, round motor mount
                Box(a, o * (0.022f + (l - 0.022f) * 0.5f) + new Vector3(0, mainT * 0.5f, 0), new Vector3(f.armW, mainT, l - 0.022f), carbon, "Arm", Yaw(o));
                Box(a, o * 0.03f + new Vector3(0, mainT * 0.5f, 0), new Vector3(f.armW * 1.5f, mainT, 0.03f), carbon, "ArmRoot", Yaw(o));
                Cyl(a, m + new Vector3(0, mainT * 0.5f, 0), f.motorD + 0.002f, mainT, carbon, "MotorMount");
                Box(a, o * (l * 0.6f) + new Vector3(0, -0.0015f, 0), new Vector3(0.012f, 0.003f, 0.024f), rubber, "LandingPad", Yaw(o));
                Cyl(a, m + new Vector3(0, mainT + 0.002f, 0), f.motorD, 0.004f, k.M(MotorBase), "MotorBase");
                Cyl(a, m + new Vector3(0, mainT + 0.004f + f.motorH * 0.5f, 0), f.motorD, f.motorH, k.M(MotorBell), "Motor" + i);
                float top = mainT + 0.004f + f.motorH;
                Cyl(a, m + new Vector3(0, top + 0.003f, 0), 0.005f, 0.006f, k.M(Steel), "Shaft");
                for (int q = -1; q <= 1; q++)
                    Wire(a, m - o * 0.012f + side * (q * 0.0025f) + new Vector3(0, mainT + 0.001f, 0),
                         new Vector3(Mathf.Sign(m.x) * 0.017f, escY, -0.014f + Mathf.Sign(m.z) * 0.012f) + side * (q * 0.0025f), 0.0018f, k.M(C(0.12f, 0.12f, 0.13f)), "MotorWire");   // to the ESC corner pads
                bool front = m.z > 0f;   // front pair in the signal colour, rear pair contrasting
                Prop(v, i, m + new Vector3(0, top + 0.004f, 0), r, r, f.propWidth, 0.0018f, front ? bl : blRear, k.T(front ? PropFront : PropRear, 0.22f), Cw[i]);
            }
        }
        // ================================================================= shared parts of the new designs
        /// <summary>Whoop motor on its duct collar: base, bell, shaft, wires to the FC, prop almost to the duct wall.</summary>
        static void WhoopMotor(DroneVisual v, Kit k, int i, Vector3 m, float y0, float ductTop, float fcY, float fcEdge, float r, float R, float propWidth)
        {
            var a = v.arms[i];
            Vector3 o = Out(m), side = Vector3.Cross(Vector3.up, o);
            float mb = y0 + 0.0012f;
            Cyl(a, m + new Vector3(0, mb + 0.0009f, 0), 0.0085f, 0.0018f, k.M(MotorBase), "MotorBase");
            Cyl(a, m + new Vector3(0, mb + 0.0042f, 0), 0.0082f, 0.0048f, k.M(MotorBell), "Motor" + i);
            float top = mb + 0.0066f;
            Cyl(a, m + new Vector3(0, top + 0.0007f, 0), 0.0012f, 0.0014f, k.M(Steel), "Shaft");
            for (int q = -1; q <= 1; q++)
                Wire(a, m - o * 0.004f + side * (q * 0.0012f) + new Vector3(0, mb + 0.0005f, 0),
                     o * fcEdge + side * (q * 0.0012f) + new Vector3(0, fcY, 0), 0.0006f, k.M(C(0.12f, 0.12f, 0.13f)), "MotorWire");
            bool front = m.z > 0f;
            Prop(v, i, m + new Vector3(0, Mathf.Min(top + 0.0012f, ductTop - 0.0012f), 0), r, R - 0.001f, propWidth, 0.0007f,
                 k.M(front ? PropFront : PropRear), k.T(front ? PropFront : PropRear, 0.25f), Cw[i]);
        }

        /// <summary>Whoop battery under the plate (blue, black strap), plug at the back, leads up to the FC.</summary>
        static void WhoopBattery(DroneVisual v, Kit k, float len, float h, float fcY, float fcBack, bool round)
        {
            var core = v.core;
            float zc = -0.002f;
            Box(core, new Vector3(0, -h * 0.5f, zc), new Vector3(0.0115f, h, len), k.M(BatteryBlue), "Battery");
            if (round)   // rounded ends
                foreach (int s in new[] { -1, 1 })
                    Cyl(core, new Vector3(0, -h * 0.5f, zc + s * len * 0.5f), h, 0.0115f, k.M(BatteryBlue), "Battery", Quaternion.Euler(0, 0, 90));
            Box(core, new Vector3(0, -h * 0.5f, zc + 0.008f), new Vector3(0.013f, h + 0.0012f, 0.004f), k.M(Black), "Strap");
            Box(core, new Vector3(0, -h * 0.5f, zc - 0.008f), new Vector3(0.013f, h + 0.0012f, 0.004f), k.M(Black), "Strap");
            Vector3 plug = new Vector3(0, -h * 0.3f, zc - len * 0.5f - (round ? h * 0.5f : 0f) - 0.0015f);
            Box(core, plug, new Vector3(0.006f, 0.004f, 0.003f), k.M(C(0.92f, 0.92f, 0.9f)), "Connector");
            foreach (int s in new[] { -1, 1 })
                Wire(core, plug + new Vector3(s * 0.0012f, 0.002f, 0), new Vector3(s * 0.0012f, fcY, fcBack), 0.0009f, k.M(s > 0 ? Red : Black), "BatWire");
        }

        /// <summary>5" motor on its mount: base, bell, shaft, three wires to the ESC, narrow prop.</summary>
        static void FiveMotor(DroneVisual v, Kit k, int i, Vector3 m, float baseY, Vector3 wireTo, float r, float motorD = 0.028f, float motorH = 0.013f)
        {
            var a = v.arms[i];
            Vector3 o = Out(m), side = Vector3.Cross(Vector3.up, o);
            Cyl(a, m + new Vector3(0, baseY + 0.002f, 0), motorD, 0.004f, k.M(MotorBase), "MotorBase");
            Cyl(a, m + new Vector3(0, baseY + 0.004f + motorH * 0.5f, 0), motorD, motorH, k.M(MotorBell), "Motor" + i);
            float top = baseY + 0.004f + motorH;
            Cyl(a, m + new Vector3(0, top + 0.003f, 0), 0.005f, 0.006f, k.M(Steel), "Shaft");
            for (int q = -1; q <= 1; q++)
                Wire(a, m - o * 0.012f + side * (q * 0.0025f) + new Vector3(0, baseY + 0.001f, 0), wireTo + side * (q * 0.0025f),
                     0.0018f, k.M(C(0.12f, 0.12f, 0.13f)), "MotorWire");
            bool front = m.z > 0f;
            Prop(v, i, m + new Vector3(0, top + 0.004f, 0), r, r, Narrow, 0.0018f, k.M(front ? PropFront : PropRear), k.T(front ? PropFront : PropRear, 0.22f), Cw[i]);
        }

        /// <summary>5" battery lying on a plate at y (blue, strap round battery and plate), lead to the ESC.</summary>
        static float FiveBattery(Transform core, Kit k, float y, Vector3 centre, Vector3 size, float escY)
        {
            float by = y + 0.002f + size.y * 0.5f;
            Box(core, new Vector3(centre.x, y + 0.001f, centre.z), new Vector3(size.x * 0.9f, 0.002f, size.z * 0.9f), k.M(C(0.22f, 0.22f, 0.24f)), "BatteryPad");
            Box(core, new Vector3(centre.x, by, centre.z), size, k.M(BatteryBlue), "Battery");
            bool lengthwise = size.z >= size.x;
            Vector3 strap = lengthwise ? new Vector3(size.x + 0.0022f, size.y + 0.0025f, 0.016f) : new Vector3(0.016f, size.y + 0.0025f, size.z + 0.0022f);
            Box(core, new Vector3(centre.x, by - 0.0005f, centre.z), strap, k.M(Black), "Strap");
            Vector3 xt = lengthwise ? new Vector3(centre.x, by - size.y * 0.25f, centre.z - size.z * 0.5f - 0.0115f)
                                    : new Vector3(centre.x - size.x * 0.5f - 0.0115f, by - size.y * 0.25f, centre.z);
            Box(core, xt, new Vector3(0.016f, 0.008f, 0.008f), k.M(C(0.95f, 0.8f, 0.1f)), "XT60", lengthwise ? (Quaternion?)null : Quaternion.Euler(0, 90, 0));
            foreach (int s in new[] { -1, 1 })
                Wire(core, xt + new Vector3(lengthwise ? s * 0.003f : 0, -0.004f, lengthwise ? 0 : s * 0.003f), new Vector3(s * 0.006f, escY, -0.03f), 0.0035f, k.M(s > 0 ? Red : Black), "PowerLead");
            return by + size.y * 0.5f;
        }

        /// <summary>A square 20 or 30.5 stack on soft mounts at y0: ESC below, FC above. Returns the ESC height.</summary>
        static float Stack(Transform core, Kit k, float y0, float z, float pitch)
        {
            float board = pitch + 0.0055f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Cyl(core, new Vector3(sx * pitch * 0.5f, y0 + 0.0065f, z + sz * pitch * 0.5f), 0.004f, 0.013f, k.M(C(0.08f, 0.08f, 0.08f)), "StackMount");
            float escY = y0 + 0.0035f, fcY = y0 + 0.0115f;
            Box(core, new Vector3(0, escY, z), new Vector3(board, 0.0016f, board), k.M(C(0.08f, 0.08f, 0.09f)), "ESC");
            Box(core, new Vector3(0, fcY, z), new Vector3(board, 0.0016f, board), k.M(Board), "FC");
            Box(core, new Vector3(0, fcY + 0.0012f, z), new Vector3(0.007f, 0.001f, 0.007f), k.M(Chip), "MCU");
            return escY;
        }

        // ================================================================= whoop "Bumper"
        // one-piece look: black bumper bars join the four ducts all round (front, back, both sides), thick duct walls
        // without lip, a low stepped canopy with the camera on a short mount, square FC, LED bar at the back.
        static void Bumper(DroneVisual v, QuadPreset p, Material ghost)
        {
            var k = new Kit(ghost);
            var frame = k.M(Carbon);
            var canopy = k.M(White);
            var pos = MotorPos(p);
            float r = p.propRadius, R = r * 1.14f, hx = p.motorHalfX, hz = p.motorHalfZ;
            const float t = 0.0016f, ductH = 0.0115f;
            var core = v.core;
            Vector3 cam = p.cameraOffset;

            Box(core, new Vector3(0, t * 0.5f, 0), new Vector3(0.024f, t, 0.03f), frame, "FramePlate");
            // bumper bars, tangent to the duct walls
            float bh = ductH * 0.55f, bt = 0.0018f, off = R + bt * 0.5f;
            foreach (int s in new[] { -1, 1 })
            {
                Box(core, new Vector3(s * (hx + off), t + bh * 0.5f, 0), new Vector3(bt, bh, 2f * hz), frame, "Bumper");
                Box(core, new Vector3(0, t + bh * 0.5f, s * (hz + off)), new Vector3(2f * hx, bh, bt), frame, "Bumper");
            }
            // square FC on grommets
            const float fc = 0.02f;
            float fcY = t + 0.0016f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Cyl(core, new Vector3(sx * 0.0075f, t + 0.0006f, sz * 0.0075f), 0.0018f, 0.0012f, k.M(Black), "Grommet");
            Box(core, new Vector3(0, fcY, 0), new Vector3(fc, 0.0008f, fc), k.M(Board), "FC");
            Box(core, new Vector3(0, fcY + 0.0008f, 0), new Vector3(0.007f, 0.0008f, 0.007f), k.M(Chip), "MCU");
            // stepped canopy, narrow enough to clear the ducts, camera mount to the preset camera position
            float y = fcY + 0.0004f;
            Vector3[] steps = { new Vector3(0.019f, 0.0035f, 0.024f), new Vector3(0.015f, 0.0035f, 0.02f), new Vector3(0.011f, 0.003f, 0.015f) };
            foreach (var st in steps) { Box(core, new Vector3(0, y + st.y * 0.5f, -0.002f), st, canopy, "Canopy"); y += st.y; }
            Box(core, new Vector3(0, (y + cam.y) * 0.5f - 0.002f, cam.z - 0.006f), new Vector3(0.009f, cam.y - y + 0.002f, 0.006f), canopy, "CamMount");
            Camera(v, core, k, p, new Vector3(0.0088f, 0.0088f, 0.0078f), CamBody, 0.72f);
            v.status = Box(core, new Vector3(0, y - 0.004f, -0.0145f), new Vector3(0.01f, 0.0014f, 0.0012f), k.U(C(1f, 0.6f, 0.05f)), "StatusLed").GetComponent<Renderer>();
            Vector3 aB = new Vector3(0.004f, y - 0.003f, -0.013f), aT = aB + new Vector3(0, 0.006f, -0.014f);
            Wire(core, aB, aT, 0.0011f, k.M(Black), "Antenna");
            Cyl(core, aT, 0.0018f, 0.003f, canopy, "AntennaTip", Quaternion.FromToRotation(Vector3.up, (aT - aB).normalized));
            WhoopBattery(v, k, 0.046f, 0.0075f, fcY, -fc * 0.5f, false);

            for (int i = 0; i < 4; i++)
            {
                var a = v.arms[i];
                Vector3 m = pos[i], o = Out(m);
                float inner = 0.012f, outer = m.magnitude;
                Box(a, o * ((inner + outer) * 0.5f) + new Vector3(0, t * 0.5f, 0), new Vector3(0.007f, t, outer - inner), frame, "Arm", Yaw(o));
                var dm = m.z > 0f ? k.M(White) : k.M(DuctBlue);
                Ring(a, m, 16, R, t, ductH, 0.0016f, dm, "Duct");
                Ring(a, m, 16, R - 0.0008f, t, 0.0022f, 0.0016f, dm, "DuctFoot");   // thick foot ring: the one-piece frame
                Cyl(a, m + new Vector3(0, t + 0.0006f, 0), 0.0102f, 0.0012f, dm, "DuctCollar");
                for (int q = 0; q < 3; q++)
                {
                    Vector3 d = Quaternion.Euler(0, q * 120f + 60f, 0) * o;
                    float sl = R - 0.0051f;
                    Box(a, m + d * (0.0051f + sl * 0.5f) + new Vector3(0, t + 0.0012f, 0), new Vector3(0.002f, 0.0024f, sl), dm, "DuctStrut", Yaw(d));
                }
                WhoopMotor(v, k, i, m, t, t + ductH, fcY, fc * 0.5f, r, R, 0.44f);
            }
        }

        // ================================================================= whoop "Kugel"
        // round centre disc, a bubble canopy with the camera on a neck in front, ducts with a rolled rim at top and
        // bottom and six thin spokes, rounded battery below, a long whip antenna from the top of the bubble.
        static void Kugel(DroneVisual v, QuadPreset p, Material ghost)
        {
            var k = new Kit(ghost);
            var frame = k.M(Carbon);
            var canopy = k.M(White);
            var pos = MotorPos(p);
            float r = p.propRadius, R = r * 1.14f;
            const float t = 0.0014f, ductH = 0.0125f;
            var core = v.core;
            Vector3 cam = p.cameraOffset;

            Cyl(core, new Vector3(0, t * 0.5f, 0), 0.03f, t, frame, "FramePlate");
            float fcY = t + 0.0016f;
            Cyl(core, new Vector3(0, fcY, 0), 0.02f, 0.0008f, k.M(Board), "FC");   // round FC
            Box(core, new Vector3(0, fcY + 0.0008f, 0), new Vector3(0.007f, 0.0008f, 0.007f), k.M(Chip), "MCU", Quaternion.Euler(0, 45, 0));
            // bubble: an ellipsoid that stays inside the gap between the ducts
            Vector3 bc = new Vector3(0, fcY + 0.0065f, -0.002f);
            var bubble = Prims.Make(PrimitiveType.Sphere, core, bc, new Vector3(0.02f, 0.015f, 0.025f), canopy, name: "Canopy");
            Box(core, new Vector3(0, (bc.y + cam.y) * 0.5f, (bc.z + 0.0125f + cam.z) * 0.5f - 0.002f), new Vector3(0.007f, cam.y - bc.y + 0.004f, cam.z - bc.z - 0.0125f + 0.004f), canopy, "CamNeck");
            Camera(v, core, k, p, new Vector3(0.0088f, 0.0088f, 0.0078f), CamBody, 0.72f);
            v.status = Prims.Make(PrimitiveType.Sphere, core, bc + new Vector3(0, 0.0072f, -0.004f), Vector3.one * 0.0026f, k.U(C(1f, 0.6f, 0.05f)), name: "StatusLed").GetComponent<Renderer>();
            Vector3 aB = bc + new Vector3(0.003f, 0.006f, -0.006f), aT = aB + new Vector3(0, 0.02f, -0.014f);
            Wire(core, aB, aT, 0.001f, k.M(Black), "Antenna");
            Prims.Make(PrimitiveType.Sphere, core, aT, Vector3.one * 0.0026f, canopy, name: "AntennaTip");
            WhoopBattery(v, k, 0.04f, 0.0078f, fcY, -0.009f, true);

            for (int i = 0; i < 4; i++)
            {
                var a = v.arms[i];
                Vector3 m = pos[i], o = Out(m);
                float inner = 0.014f, outer = m.magnitude;
                Box(a, o * ((inner + outer) * 0.5f) + new Vector3(0, t * 0.5f, 0), new Vector3(0.0045f, t, outer - inner), frame, "Arm", Yaw(o));
                Cyl(a, m + new Vector3(0, t * 0.5f, 0), 0.011f, t, frame, "MotorPad");
                var dm = m.z > 0f ? k.M(White) : k.M(DuctBlue);
                Ring(a, m, 24, R, t, ductH, 0.001f, dm, "Duct");
                Ring(a, m, 24, R + 0.0012f, t, 0.0016f, 0.0016f, dm, "DuctRim");               // rolled rim at the bottom ...
                Ring(a, m, 24, R + 0.0012f, t + ductH - 0.0016f, 0.0016f, 0.0016f, dm, "DuctRim");   // ... and at the top
                Cyl(a, m + new Vector3(0, t + 0.0006f, 0), 0.0102f, 0.0012f, dm, "DuctCollar");
                for (int q = 0; q < 6; q++)
                {
                    Vector3 d = Quaternion.Euler(0, q * 60f + 30f, 0) * o;
                    float sl = R - 0.0051f;
                    Box(a, m + d * (0.0051f + sl * 0.5f) + new Vector3(0, t + 0.001f, 0), new Vector3(0.0009f, 0.0016f, sl), dm, "DuctSpoke", Yaw(d));
                }
                WhoopMotor(v, k, i, m, t, t + ductH, fcY, 0.0095f, r, R, 0.4f);
            }
        }

        // ================================================================= whoop "Gitter"
        // open frame, no canopy: a carbon cross, the FC visible on grommets, four standoffs carry a small top plate
        // with the camera between two black brackets and the VTX; open ring guards (two thin rings and posts) instead
        // of closed ducts; a T dipole at the back.
        static void Gitter(DroneVisual v, QuadPreset p, Material ghost)
        {
            var k = new Kit(ghost);
            var frame = k.M(Carbon);
            var black = k.M(Black);
            var pos = MotorPos(p);
            float r = p.propRadius, R = r * 1.12f;
            const float t = 0.0014f, guardH = 0.0115f;
            var core = v.core;
            Vector3 cam = p.cameraOffset;

            Box(core, new Vector3(0, t * 0.5f, 0), new Vector3(0.018f, t, 0.018f), frame, "FramePlate", Quaternion.Euler(0, 45, 0));
            float fcY = t + 0.0016f;
            for (int q = 0; q < 4; q++)
                Cyl(core, Quaternion.Euler(0, 45 + q * 90, 0) * new Vector3(0, 0, 0.0085f) + new Vector3(0, t + 0.0006f, 0), 0.0018f, 0.0012f, black, "Grommet");
            Box(core, new Vector3(0, fcY, 0), new Vector3(0.016f, 0.0008f, 0.016f), k.M(Board), "FC");
            Box(core, new Vector3(0, fcY + 0.0008f, 0), new Vector3(0.006f, 0.0008f, 0.006f), k.M(Chip), "MCU");
            // standoff cage and top plate
            float topY = cam.y - 0.0075f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Cyl(core, new Vector3(sx * 0.0065f, (t + topY) * 0.5f, sz * 0.0065f - 0.001f), 0.0016f, topY - t, k.M(C(0.15f, 0.15f, 0.16f)), "Standoff");
            Box(core, new Vector3(0, topY + 0.0006f, 0.001f), new Vector3(0.017f, 0.0012f, 0.022f), frame, "TopPlate");
            foreach (int s in new[] { -1, 1 })
                Box(core, new Vector3(s * 0.0055f, cam.y, cam.z - 0.002f), new Vector3(0.0012f, 0.011f, 0.011f), black, "CamBracket");
            Camera(v, core, k, p, new Vector3(0.0088f, 0.0088f, 0.0078f), CamBody, 0.72f);
            Box(core, new Vector3(0, topY + 0.0016f, -0.006f), new Vector3(0.012f, 0.0008f, 0.012f), k.M(C(0.1f, 0.25f, 0.12f)), "VTX");
            v.status = Box(core, new Vector3(0.004f, topY + 0.0024f, -0.008f), new Vector3(0.002f, 0.0008f, 0.002f), k.U(C(1f, 0.6f, 0.05f)), "StatusLed").GetComponent<Renderer>();
            Vector3 aB = new Vector3(0, topY + 0.0012f, -0.009f), aT = aB + new Vector3(0, 0.011f, -0.006f);
            Wire(core, aB, aT, 0.0011f, black, "Antenna");
            Wire(core, aT + new Vector3(-0.009f, 0, 0), aT + new Vector3(0.009f, 0, 0), 0.0009f, k.M(C(0.85f, 0.65f, 0.2f)), "AntennaDipole");
            WhoopBattery(v, k, 0.046f, 0.0075f, fcY, -0.008f, false);

            for (int i = 0; i < 4; i++)
            {
                var a = v.arms[i];
                Vector3 m = pos[i], o = Out(m);
                float inner = 0.006f, outer = m.magnitude + R;
                Box(a, o * ((inner + outer) * 0.5f) + new Vector3(0, t * 0.5f, 0), new Vector3(0.005f, t, outer - inner), frame, "Arm", Yaw(o));
                Cyl(a, m + new Vector3(0, t * 0.5f, 0), 0.011f, t, frame, "MotorPad");
                var dm = m.z > 0f ? k.M(White) : k.M(DuctBlue);
                Ring(a, m, 20, R, t, 0.0016f, 0.0013f, dm, "GuardRing");
                Ring(a, m, 20, R, t + guardH - 0.0016f, 0.0016f, 0.0013f, dm, "GuardRing");
                for (int q = 0; q < 10; q++)
                {
                    var rot = Quaternion.Euler(0, q * 36f + 18f, 0);
                    Box(a, m + rot * new Vector3(0, t + guardH * 0.5f, R), new Vector3(0.0014f, guardH, 0.0013f), dm, "GuardPost", rot);
                }
                Cyl(a, m + new Vector3(0, t + 0.0006f, 0), 0.0102f, 0.0012f, dm, "DuctCollar");
                foreach (float q in new[] { 90f, -90f })
                {
                    Vector3 d = Quaternion.Euler(0, q, 0) * o;
                    float sl = R - 0.0051f;
                    Box(a, m + d * (0.0051f + sl * 0.5f) + new Vector3(0, t + 0.001f, 0), new Vector3(0.0015f, 0.002f, sl), dm, "GuardStrut", Yaw(d));
                }
                WhoopMotor(v, k, i, m, t, t + guardH, fcY, 0.008f, r, R, 0.42f);
            }
        }

        // ================================================================= 5" "Deadcat GPS"
        // the front arms are swept outwards (out of the camera view), four separate 5 mm arms bolted under a narrow
        // bottom plate, carbon side plates hold the camera, top plate with the battery, a GPS puck on a mast at the back.
        static void Deadcat(DroneVisual v, QuadPreset p, Material ghost)
        {
            var k = new Kit(ghost);
            var carbon = k.M(Carbon);
            var rubber = k.M(C(0.08f, 0.08f, 0.08f));
            var pos = MotorPos(p, 1.1f);
            for (int i = 0; i < 4; i++)
                pos[i] = pos[i].z > 0f ? new Vector3(pos[i].x * 1.22f, 0, pos[i].z * 0.86f) : new Vector3(pos[i].x * 0.97f, 0, pos[i].z * 1.06f);
            float r = p.propRadius;
            const float armT = 0.005f, botT = 0.002f;
            float botY = armT, topY = 0.034f;
            var core = v.core;
            Vector3 cam = p.cameraOffset;

            Box(core, new Vector3(0, botY + botT * 0.5f, -0.008f), new Vector3(0.038f, botT, 0.112f), carbon, "BottomPlate");
            foreach (int s in new[] { -1, 1 })
            {
                // side plates: from the bottom plate up to the top plate, wide around the camera
                Box(core, new Vector3(s * 0.0165f, (botY + topY) * 0.5f + 0.004f, cam.z - 0.012f), new Vector3(0.0018f, topY - botY + 0.012f, 0.034f), carbon, "SidePlate");
                Box(core, new Vector3(s * 0.0125f, cam.y, cam.z), new Vector3(0.0035f, 0.01f, 0.01f), k.M(C(0.15f, 0.15f, 0.16f)), "CamBracket");
                Cyl(core, new Vector3(s * 0.014f, (botY + topY) * 0.5f, -0.055f), 0.005f, topY - botY, k.M(C(0.1f, 0.1f, 0.1f)), "RearStandoff");
            }
            Box(core, new Vector3(0, topY + 0.001f, -0.024f), new Vector3(0.036f, 0.002f, 0.094f), carbon, "TopPlate");
            Camera(v, core, k, p, new Vector3(0.019f, 0.019f, 0.02f), CamBody, 0.72f);
            float escY = Stack(core, k, botY + botT, -0.02f, 0.02f);
            float battTop = FiveBattery(core, k, topY + 0.002f, new Vector3(0, 0, -0.014f), new Vector3(0.034f, 0.031f, 0.068f), escY);
            // GPS on a folding mast at the back of the top plate, VTX antennas as a V
            Vector3 mast = new Vector3(0, topY + 0.002f, -0.066f);
            Cyl(core, mast + new Vector3(0, 0.016f, 0), 0.004f, 0.032f, k.M(C(0.1f, 0.1f, 0.1f)), "GpsMast");
            Cyl(core, mast + new Vector3(0, 0.035f, 0), 0.026f, 0.007f, k.M(C(0.2f, 0.2f, 0.22f)), "Gps");
            Box(core, mast + new Vector3(0, 0.039f, 0), new Vector3(0.012f, 0.001f, 0.012f), k.M(C(0.75f, 0.65f, 0.3f)), "GpsPatch");
            foreach (int s in new[] { -1, 1 })
            {
                Vector3 g = new Vector3(s * 0.01f, topY - 0.006f, -0.06f);
                Cyl(core, g, 0.007f, 0.004f, rubber, "TubeMount", Quaternion.Euler(90, 0, 0));
                Wire(core, g + new Vector3(0, 0, -0.002f), g + new Vector3(s * 0.028f, 0.03f, -0.024f), 0.003f, k.M(Black), "Antenna");
            }

            for (int i = 0; i < 4; i++)
            {
                var a = v.arms[i];
                Vector3 m = pos[i], o = Out(m);
                Vector3 root = new Vector3(Mathf.Sign(m.x) * 0.012f, 0, m.z > 0f ? 0.03f : -0.045f);
                Vector3 d = m - root;
                Box(a, (root + m) * 0.5f + new Vector3(0, armT * 0.5f, 0), new Vector3(0.0135f, armT, d.magnitude), carbon, "Arm", Yaw(d));
                Cyl(a, m + new Vector3(0, armT * 0.5f, 0), 0.031f, armT, carbon, "MotorMount");
                Box(a, root + d * 0.55f + new Vector3(0, -0.0015f, 0), new Vector3(0.01f, 0.003f, 0.02f), rubber, "LandingPad", Yaw(d));
                FiveMotor(v, k, i, m, armT, new Vector3(Mathf.Sign(m.x) * 0.012f, escY, -0.02f + Mathf.Sign(m.z) * 0.009f), r);
            }
        }

        // ================================================================= 5" "H-Rahmen"
        // two carbon rails along the body, short straight arms out to the motors, a low black pod over the stack with
        // the camera in its open front, the battery crosswise on the pod, one upright whip antenna at the back.
        static void HFrame(DroneVisual v, QuadPreset p, Material ghost)
        {
            var k = new Kit(ghost);
            var carbon = k.M(Carbon);
            var rubber = k.M(C(0.08f, 0.08f, 0.08f));
            var pos = MotorPos(p, 1.1f);
            float r = p.propRadius;
            const float railT = 0.005f, railX = 0.024f;
            var core = v.core;
            Vector3 cam = p.cameraOffset;
            float railLen = 2f * pos[1].z + 0.02f;

            foreach (int s in new[] { -1, 1 })
                Box(core, new Vector3(s * railX, railT * 0.5f, 0), new Vector3(0.008f, railT, railLen), carbon, "Rail");
            Box(core, new Vector3(0, 0.001f, 0.01f), new Vector3(2f * railX, 0.002f, 0.07f), carbon, "BottomPlate");
            float escY = Stack(core, k, 0.002f, -0.002f, 0.0305f);
            // pod: black shell over the stack, open at the front for the camera
            float podTop = cam.y - 0.002f;
            foreach (int s in new[] { -1, 1 })
                Box(core, new Vector3(s * (railX - 0.002f), (railT + podTop) * 0.5f, -0.004f), new Vector3(0.002f, podTop - railT, 0.078f), carbon, "PodSide");
            Box(core, new Vector3(0, podTop + 0.001f, -0.008f), new Vector3(2f * railX, 0.002f, 0.07f), carbon, "PodTop");
            Box(core, new Vector3(0, (railT + podTop) * 0.5f, -0.043f), new Vector3(2f * railX, podTop - railT, 0.002f), carbon, "PodBack");
            foreach (int s in new[] { -1, 1 })
                Box(core, new Vector3(s * 0.012f, cam.y - 0.002f, cam.z - 0.002f), new Vector3(0.0035f, 0.014f, 0.012f), k.M(C(0.15f, 0.15f, 0.16f)), "CamBracket");
            Camera(v, core, k, p, new Vector3(0.019f, 0.019f, 0.02f), CamBody, 0.72f);
            FiveBattery(core, k, podTop + 0.002f, new Vector3(0, 0, -0.012f), new Vector3(0.076f, 0.03f, 0.034f), escY);
            Vector3 w0 = new Vector3(0.014f, podTop + 0.002f, -0.04f);
            Cyl(core, w0 + new Vector3(0, 0.004f, 0), 0.008f, 0.008f, rubber, "AntennaMount");
            Wire(core, w0 + new Vector3(0, 0.008f, 0), w0 + new Vector3(0, 0.06f, -0.004f), 0.0035f, k.M(Black), "Antenna");
            Cyl(core, w0 + new Vector3(0, 0.062f, -0.004f), 0.007f, 0.006f, k.M(C(0.15f, 0.15f, 0.16f)), "AntennaCap");

            for (int i = 0; i < 4; i++)
            {
                var a = v.arms[i];
                Vector3 m = pos[i];
                Vector3 root = new Vector3(Mathf.Sign(m.x) * railX, 0, m.z);
                Vector3 d = m - root;
                Box(a, (root + m) * 0.5f + new Vector3(0, railT * 0.5f, 0), new Vector3(0.012f, railT, d.magnitude + 0.006f), carbon, "Arm", Yaw(d));
                Box(a, root + new Vector3(0, railT * 0.5f, 0), new Vector3(0.012f, railT + 0.0012f, 0.02f), carbon, "ArmClamp");
                Cyl(a, m + new Vector3(0, railT * 0.5f, 0), 0.031f, railT, carbon, "MotorMount");
                Box(a, root + d * 0.5f + new Vector3(0, -0.0015f, 0), new Vector3(0.018f, 0.003f, 0.008f), rubber, "LandingPad", Yaw(d));
                FiveMotor(v, k, i, m, railT, new Vector3(Mathf.Sign(m.x) * 0.017f, escY, -0.002f + Mathf.Sign(m.z) * 0.012f), r, 0.029f, 0.014f);
            }
        }

        // ================================================================= 5" "Cine-Schutz"
        // flat true-X plate, a black prop guard round every prop on three struts, the camera between two rubber-damped
        // brackets, top plate on four standoffs with the battery, an action cam strapped to the battery front.
        static void CineGuard(DroneVisual v, QuadPreset p, Material ghost)
        {
            var k = new Kit(ghost);
            var carbon = k.M(Carbon);
            var rubber = k.M(C(0.08f, 0.08f, 0.08f));
            var pos = MotorPos(p, 1.1f);
            float r = p.propRadius, G = r * 1.08f;
            const float mainT = 0.004f, guardH = 0.028f;   // tall enough to surround the prop plane
            float topY = 0.03f;
            var core = v.core;
            Vector3 cam = p.cameraOffset;

            Box(core, new Vector3(0, mainT * 0.5f, -0.006f), new Vector3(0.05f, mainT, 0.11f), carbon, "MainPlate", Quaternion.Euler(0, 0, 0));
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Cyl(core, new Vector3(sx * 0.018f, (mainT + topY) * 0.5f, -0.016f + sz * 0.03f), 0.005f, topY - mainT, k.M(C(0.1f, 0.1f, 0.1f)), "Standoff");
            Box(core, new Vector3(0, topY + 0.001f, -0.016f), new Vector3(0.044f, 0.002f, 0.076f), carbon, "TopPlate");
            foreach (int s in new[] { -1, 1 })
            {
                Box(core, new Vector3(s * 0.0135f, cam.y - 0.004f, cam.z - 0.004f), new Vector3(0.0025f, 0.03f, 0.016f), carbon, "CamPlate");
                Cyl(core, new Vector3(s * 0.0118f, cam.y, cam.z), 0.006f, 0.002f, rubber, "Damper", Quaternion.Euler(0, 0, 90));
            }
            Camera(v, core, k, p, new Vector3(0.019f, 0.019f, 0.02f), CamBody, 0.72f);
            float escY = Stack(core, k, mainT, -0.016f, 0.0305f);
            float battTop = FiveBattery(core, k, topY + 0.002f, new Vector3(0, 0, -0.022f), new Vector3(0.035f, 0.032f, 0.072f), escY);
            Box(core, new Vector3(0, battTop + 0.004f, -0.002f), new Vector3(0.03f, 0.008f, 0.02f), rubber, "ActionCamMount");
            var gp = Box(core, new Vector3(0, battTop + 0.008f + 0.02f, -0.002f), new Vector3(0.062f, 0.04f, 0.028f), k.M(C(0.15f, 0.15f, 0.16f)), "ActionCam", Quaternion.Euler(-10f, 0, 0));
            v.FpvHidden.Add(gp);
            Prims.Make(PrimitiveType.Cylinder, gp.transform, new Vector3(-0.2f, 0.05f, 0.55f), new Vector3(0.36f, 0.15f, 0.5f), k.U(Black), name: "ActionCamLens", localRot: Quaternion.Euler(90, 0, 0));
            Vector3 sma = new Vector3(0, topY - 0.006f, -0.058f);
            Cyl(core, sma, 0.009f, 0.004f, rubber, "SmaGrommet", Quaternion.Euler(90, 0, 0));
            Wire(core, sma + new Vector3(0, 0, -0.002f), sma + new Vector3(0, 0.03f, -0.026f), 0.0045f, k.M(Black), "VtxAntenna");

            for (int i = 0; i < 4; i++)
            {
                var a = v.arms[i];
                Vector3 m = pos[i], o = Out(m);
                float l = m.magnitude;
                Box(a, o * (0.02f + (l - 0.02f) * 0.5f) + new Vector3(0, mainT * 0.5f, 0), new Vector3(0.017f, mainT, l - 0.02f), carbon, "Arm", Yaw(o));
                Cyl(a, m + new Vector3(0, mainT * 0.5f, 0), 0.03f, mainT, carbon, "MotorMount");
                Box(a, o * (l * 0.55f) + new Vector3(0, -0.0015f, 0), new Vector3(0.012f, 0.003f, 0.022f), rubber, "LandingPad", Yaw(o));
                // guard: a closed black ring a little wider than the prop, on three struts from the motor mount
                Ring(a, m, 28, G, mainT, guardH, 0.002f, carbon, "Guard");
                for (int q = 0; q < 3; q++)
                {
                    Vector3 d = Quaternion.Euler(0, q * 120f, 0) * o;
                    float sl = G - 0.015f;
                    Box(a, m + d * (0.015f + sl * 0.5f) + new Vector3(0, mainT * 0.5f, 0), new Vector3(0.004f, mainT, sl), carbon, "GuardStrut", Yaw(d));
                }
                FiveMotor(v, k, i, m, mainT, new Vector3(Mathf.Sign(m.x) * 0.017f, escY, -0.016f + Mathf.Sign(m.z) * 0.012f), r);
            }
        }
    }
}

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace FPVSim
{
    /// <summary>
    /// World + view. World: your room (passthrough, whoop) or a virtual world at real 5" scale in which
    /// the rig stands as a giant (scaled up). View: Los (watch), Screen (Los + world-fixed screen with the
    /// quad's camera, stereo via two feed cameras) or Fpv (rig scaled down and riding the camera mount;
    /// in the room the passthrough goes off and the blueprint room is shown via the FpvOnly layer).
    /// </summary>
    public class ViewManager : MonoBehaviour
    {
        public XRRig rig;
        public DroneController drone;
        public AppSettings settings;
        public MRRoom room;
        public Osd osd;
        public Light sun;
        public readonly Dictionary<string, GameObject> worlds = new Dictionary<string, GameObject>();

        public string World { get; private set; } = "room";
        public ViewKind View { get; private set; } = ViewKind.Los;
        public bool IsRoom => World == "room";

        bool roomVirtual;
        /// <summary>Multiplayer: a host's room (it does not match your real one) shown as a virtual world - no passthrough,
        /// the voxels in every view (also LOS), no scanning of your own room into it. Off when the game ends.</summary>
        public bool RoomVirtual
        {
            get => roomVirtual;
            set { if (roomVirtual == value) return; roomVirtual = value; room.ShowEverywhere(value); ApplyView(); }
        }
        /// <summary>Rig scale in sight / screen view: 1 in your room, a giant in the virtual worlds.</summary>
        public float GiantScale => IsRoom ? 1f : 12f;
        /// <summary>Where the giant stands in a virtual world (the launch pad is in front, at the origin).</summary>
        public static readonly Vector3 StandPoint = new Vector3(0f, 0f, -9f);
        /// <summary>Where the giant is now (origin of the rig): the free camera moves and turns it, a new world puts it back.</summary>
        public Vector3 Stand { get; private set; } = StandPoint;
        public float StandYaw { get; private set; }
        bool FreeView => !IsRoom && View != ViewKind.Fpv;

        /// <summary>Free camera: moves the rig (sight / screen view in a virtual world); the eyes stay above the ground.</summary>
        public void MoveStand(Vector3 delta)
        {
            var p = Stand + delta;
            float eye = rig.Cam.transform.position.y - rig.Origin.position.y;   // eye height above the rig origin (scaled)
            p.y = Mathf.Clamp(p.y, 0.5f - eye, 300f);
            Stand = p;
            if (FreeView) rig.Origin.position = p;
        }

        /// <summary>Free camera: turns the world around you (about the vertical through your head).</summary>
        public void TurnStand(float deg)
        {
            if (!FreeView) return;
            Vector3 head = rig.Cam.transform.position;
            var q = Quaternion.Euler(0f, deg, 0f);
            Vector3 p = head + q * (Stand - head);
            StandYaw += deg;
            Stand = p;
            rig.Origin.SetPositionAndRotation(p, Quaternion.Euler(0f, StandYaw, 0f));
        }

        /// <summary>Back to the start point in front of the launch pad.</summary>
        public void ResetStand()
        {
            Stand = StandPoint; StandYaw = 0f;
            if (FreeView) rig.Origin.SetPositionAndRotation(Stand, Quaternion.identity);
        }

        Transform reticle;
        Camera camL, camR;
        RenderTexture rtL, rtR;
        Transform screen;
        Material screenMat;
        bool keepScreen;

        public void Init()
        {
            BuildReticle();
            BuildScreen();
            Application.onBeforeRender += OnBeforeRender;
            rig.Recentered += () =>
            {
                if (View == ViewKind.Screen) PlaceScreen();
                captureIn = 1;   // system recenter: the head direction now = straight through the FPV camera
            };
        }

        void OnDestroy() { Application.onBeforeRender -= OnBeforeRender; }

        // FPV: head pose (yaw + pitch) that means "look straight through the camera". Taken every time
        // you switch to FPV and on a system recenter: the reticle is then dead centre.
        Quaternion neutral = Quaternion.identity;
        int captureIn = -1;

        public void CenterView() { captureIn = 1; }

        Quaternion HeadTrackingRotation()
        {
            Vector3 f = rig.CameraOffset.localRotation * rig.Cam.transform.localRotation * Vector3.forward;
            if (Mathf.Abs(f.y) > 0.98f) return Quaternion.identity;
            return Quaternion.LookRotation(f, Vector3.up);
        }

        // ------------------------------------------------------------------ world / view
        public void SetWorld(string id)
        {
            World = id;
            Stand = StandPoint; StandYaw = 0f;
            foreach (var kv in worlds) if (kv.Value) kv.Value.SetActive(kv.Key == id);
            room.SetActive(IsRoom);
            RenderSettings.fog = !IsRoom;   // a 6 m room needs no haze
            if (id == "jungle") { RenderSettings.fogColor = new Color(0.45f, 0.55f, 0.45f); RenderSettings.fogStartDistance = 40f; RenderSettings.fogEndDistance = 260f; }
            else if (id == "valley") { RenderSettings.fogColor = new Color(0.7f, 0.79f, 0.9f); RenderSettings.fogStartDistance = 140f; RenderSettings.fogEndDistance = 700f; }   // the peaks far behind stay visible
            else { RenderSettings.fogColor = new Color(0.68f, 0.76f, 0.86f); RenderSettings.fogStartDistance = 80f; RenderSettings.fogEndDistance = 420f; }
            if (sun)
            {
                sun.shadows = LightShadows.Soft;
                sun.enabled = !IsRoom;   // no sun in your room: the flat blue floor and the sky light the scene
                // room: near-overhead light so the quad's shadow lands right under it on the real floor
                sun.transform.rotation = IsRoom ? Quaternion.Euler(82f, -20f, 0f) : Quaternion.Euler(55f, -35f, 0f);
            }
            var urp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            if (urp != null) urp.shadowDistance = IsRoom ? 8f : 60f;
            ApplyView();
        }

        public void SetView(ViewKind v)
        {
            keepScreen = View == ViewKind.Screen && v == ViewKind.Screen;   // 2D <-> 3D: the screen stays put
            View = v;
            if (v == ViewKind.Fpv)
            {
                // looking straight ahead now = straight through the camera. Taken at once: the stale neutral of
                // the last FPV session (or the screen's pose) would otherwise swing the view for the first frames.
                neutral = HeadTrackingRotation();
                captureIn = 2;
                ApplyView();
                PlaceFpvOrigin();
                return;
            }
            ApplyView();
        }

        /// <summary>Screen already open: it moves to where you look now (it does not close).</summary>
        public void RecenterScreen()
        {
            if (View == ViewKind.Screen) PlaceScreen();
        }

        static readonly Color Blueprint = new Color(0.03f, 0.08f, 0.18f, 1f);

        public static string ViewName(ViewKind v, bool screen3D) =>
            v == ViewKind.Los ? "LOS" : v == ViewKind.Screen ? (screen3D ? "Leinwand 3D" : "Leinwand 2D") : "FPV";

        Material RoomSkyMaterial() => room != null && room.CollisionOn ? CloudSky() : MaterialLib.VaporSky;

        RenderTexture cloudTex;

        /// <summary>
        /// The cloud sky reads one seamless, tiling noise texture (one texel per pixel: cheap in FPV at full eye
        /// resolution, and the clouds drift). The texture is made once on the GPU; it is made again if the driver
        /// dropped it. (Before: the whole sky was baked into a cubemap - its six faces showed as patches with edges.)
        /// </summary>
        Material CloudSky()
        {
            var sky = MaterialLib.CloudSky;
            if (cloudTex == null || !cloudTex.IsCreated())
            {
                if (cloudTex == null)
                    cloudTex = new RenderTexture(1024, 1024, 0, RenderTextureFormat.ARGB32)
                    {
                        name = "CloudNoise", wrapMode = TextureWrapMode.Repeat, useMipMap = true, autoGenerateMips = true,
                        filterMode = FilterMode.Trilinear, anisoLevel = 4
                    };
                cloudTex.Create();
                Graphics.Blit(null, cloudTex, MaterialLib.CloudGen);
                QuestLog.Mark("Himmel: Wolkentextur erzeugt (1024, nahtlos)");
            }
            sky.SetTexture("_CloudTex", cloudTex);
            return sky;
        }

        /// <summary>Re-applies the view (e.g. after voxel mode was switched, so the backdrop follows it).</summary>
        public void RefreshSky() => ApplyView();

        void ApplyView()
        {
            bool fpv = View == ViewKind.Fpv, scr = View == ViewKind.Screen;
            bool virtualRoom = IsRoom && (fpv || roomVirtual);
            rig.SetPassthrough(IsRoom && !virtualRoom);
            room.VirtualLook = virtualRoom;
            if (rig.Cam)
            {
                // room FPV: voxel mode (real room collision on) gets clouds above / void below, so up and down stay readable;
                // without voxels the Meta SDK environment is the backdrop; everywhere else the camera keeps its own skybox
                var sky = rig.Cam.GetComponent<Skybox>();
                if (virtualRoom)
                {
                    if (sky == null) sky = rig.Cam.gameObject.AddComponent<Skybox>();
                    sky.material = RoomSkyMaterial();
                    sky.enabled = true;
                    rig.Cam.clearFlags = CameraClearFlags.Skybox;
                }
                // leaving room FPV: only the sky goes - the clear colour is SetPassthrough's (transparent for the
                // passthrough). Setting an opaque colour here hid the passthrough until the watchdog fixed it ~2 s later
                // (the black after FPV -> LOS; a second quick switch was instant because the sky was already off).
                else if (sky != null && sky.enabled) sky.enabled = false;
            }
            foreach (var c in new[] { camL, camR })
                if (c)
                {
                    // the screen feed sees the same backdrop as FPV in the room; virtual worlds keep their skybox
                    var cs = c.GetComponent<Skybox>();
                    if (IsRoom)
                    {
                        if (cs == null) cs = c.gameObject.AddComponent<Skybox>();
                        cs.material = RoomSkyMaterial();
                        cs.enabled = true;
                        c.clearFlags = CameraClearFlags.Skybox;
                    }
                    else
                    {
                        if (cs != null) cs.enabled = false;
                        c.clearFlags = CameraClearFlags.Skybox;
                        c.backgroundColor = Blueprint;
                    }
                }
            if (!fpv) PlaceStand();
            // the feed cameras only serve the screen view; FPV renders straight from the drone (your eyes are its camera)
            screen.gameObject.SetActive(scr);
            camL.enabled = scr;
            camR.enabled = scr && settings.screen3D;
            // your own quad: not on the 3D screen (its frame right before both eyes is awful); the 2D screen is fine
            int feedMask = Layers.WorldMask | (1 << Layers.FpvOnly);
            if (settings.screen3D) feedMask &= ~(1 << Layers.OwnQuad);
            camL.cullingMask = camR.cullingMask = feedMask;
            screenMat.SetTexture("_RightTex", settings.screen3D ? rtR : rtL);
            if (scr && !keepScreen) PlaceScreen();
            keepScreen = false;
            if (drone.Visual)
            {
                drone.Visual.SetFpvView(fpv);
                Prims.SetLayerRecursive(drone.Visual.gameObject, Layers.OwnQuad);
            }
            HandsAndControllers.HideControllers = fpv;
            HandsAndControllers.InRoom = IsRoom;
            rig.Cam.nearClipPlane = fpv ? 0.004f : 0.01f * GiantScale;
            // FpvOnly = what only the quad's camera sees (virtual room, screen OSD): in FPV the eyes ARE that camera
            // your own quad never shows in FPV (its frame and props in the view look awful)
            rig.Cam.cullingMask = fpv ? ~(1 << Layers.OwnQuad) : ~(1 << Layers.FpvOnly);
            UpdateGoggle(fpv);
            ApplyOsdPlacement();
            UpdateFpvCamFov();
            PlaceScreenCams();
            var src = drone.GetComponent<AudioSource>();
            if (src) src.spatialBlend = fpv ? 0f : 1f;   // onboard sound in FPV, from the quad otherwise
        }

        void PlaceStand()
        {
            rig.Origin.localScale = Vector3.one * GiantScale;
            if (IsRoom) rig.Origin.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            else rig.Origin.SetPositionAndRotation(Stand, Quaternion.Euler(0f, StandYaw, 0f));
        }

        public void ApplyOsdPlacement()
        {
            if (osd == null) return;
            Osd.InRoom = IsRoom;
            switch (View)
            {
                case ViewKind.Fpv:
                    osd.SetTagMode(false);
                    osd.SetPadShown(room != null && room.Active);
                    // fixed in front of the eyes like on real goggles (never turning with the quad): an anchor, not
                    // part of the moving world; inside the goggle window
                    osd.Attach(rig.Cam.transform, HudDistance, Mathf.Min(60f, settings.fpvView * 0.85f), Layers.World);   // rig-local: seen at HudDistance
                    break;
                case ViewKind.Screen:
                    osd.SetTagMode(false);
                    osd.SetPadShown(true);
                    osd.Attach(camL.transform, HudDistance * EyeScale(), Mathf.Clamp(settings.screenFov, 60f, 150f) * 0.95f, Layers.FpvOnly);   // same depth as the reticle
                    break;
                default:
                    osd.SetTagMode(true);   // nothing head-locked: the info board stands at the launch pad
                    osd.SetPadShown(true);
                    break;
            }
        }

        public void UpdateFpvCamFov()
        {
            if (camL == null) return;
            float aspect = rtL.width / (float)rtL.height;
            float h = Mathf.Clamp(settings.screenFov, 60f, 150f);
            float v = 2f * Mathf.Atan(Mathf.Tan(h * 0.5f * Mathf.Deg2Rad) / aspect) * Mathf.Rad2Deg;
            camL.fieldOfView = v; camR.fieldOfView = v;
        }

        public void OnDroneChanged()
        {
            camL.transform.SetParent(drone.CameraMount, false);
            camR.transform.SetParent(drone.CameraMount, false);
            PlaceScreenCams();
            if (drone.Visual) drone.Visual.SetFpvView(View == ViewKind.Fpv);
            ApplyOsdPlacement();
        }

        /// <summary>The two screen cameras sit one quad-sized eye distance apart.</summary>
        void PlaceScreenCams()
        {
            float e = 0.063f * EyeScale();
            camL.transform.localPosition = settings.screen3D ? new Vector3(-e * 0.5f, 0f, 0f) : Vector3.zero;
            camR.transform.localPosition = new Vector3(e * 0.5f, 0f, 0f);
            camL.transform.localRotation = Quaternion.identity;
            camR.transform.localRotation = Quaternion.identity;
        }

        /// <summary>
        /// Everything fixed in front of the eyes in FPV / on the screen - reticle, OSD with every message, goggle frame -
        /// sits at this one depth (m as the eyes see it: far, where you look while flying). Before, the reticle was at
        /// ~40 m and the OSD text at 3 m: a message popping up made the eyes jump from one depth to the other -
        /// headaches at once (a crash's "ZERSCHELLT" / respawn text).
        /// </summary>
        const float HudDistance = 40f;

        /// <summary>
        /// FPV eye distance relative to a human (6.3 cm). Drone-sized and not your own: in full 3D (100 %) a HUD at one
        /// depth and a world at another cannot both be fused - one of them always splits in two (squinting, sore eyes;
        /// tried in fpv142 / fpv143, also with the HUD following the depth ahead). A small eye base keeps the depth gentle.
        /// </summary>
        const float FpvEyeBase = 0.3f;

        float EyeScale()
        {
            float s = FpvEyeBase;
            if (drone.Preset.id == "whoop65") s *= 0.4f;   // 65 mm whoop: even smaller eye base (everything is close)
            return s;
        }

        /// <summary>Screen view: the borderless screen appears where you look (world-fixed, put back with a recenter).</summary>
        public void PlaceScreen()
        {
            var cam = rig.Cam.transform;
            Vector3 up = rig.Origin.up;
            Vector3 flat = rig.FlatViewForward();
            // gaze direction, pitch limited so it never ends up on the floor or the ceiling
            float pitch = Mathf.Clamp(Vector3.SignedAngle(flat, cam.forward, Vector3.Cross(up, flat)), -35f, 35f);
            Vector3 fwd = Quaternion.AngleAxis(pitch, Vector3.Cross(up, flat)) * flat;
            float s = rig.Origin.lossyScale.x;
            screen.SetParent(rig.Origin, true);
            screen.position = cam.position + fwd * 1.5f * s;
            screen.rotation = Quaternion.LookRotation(fwd, up);
            screen.localScale = new Vector3(1.6f, 0.9f, 1f);   // local to the (scaled) rig
        }

        // ------------------------------------------------------------------------------------
        void LateUpdate()
        {
            if (captureIn > 0 && --captureIn == 0)
            {
                neutral = HeadTrackingRotation();
                QuestLog.Mark("FPV-Blick zentriert (Kopf " + neutral.eulerAngles.ToString("0") + ")");
            }
            Place();
            bool showReticle = (View == ViewKind.Fpv || View == ViewKind.Screen) && settings.showReticle;
            if (reticle.gameObject.activeSelf != showReticle) reticle.gameObject.SetActive(showReticle);
            if (osd) osd.SetVisible(settings.showOsd);
        }

        void OnBeforeRender() { Place(); }

        void Place()
        {
            if (drone == null) return;
            if (View == ViewKind.Fpv) PlaceFpvOrigin();
            if (reticle != null && reticle.gameObject.activeSelf)
            {
                var mount = drone.CameraMount;
                float dist = HudDistance * EyeScale();   // the eyes are EyeScale-sized: seen at HudDistance, like the OSD
                reticle.position = mount.position + mount.forward * dist;
                reticle.rotation = mount.rotation;
                reticle.localScale = Vector3.one * dist * 0.0006f;
            }
        }

        /// <summary>
        /// FPV: your eyes ARE the drone camera. Head translation is cancelled, head rotation stays free (look around).
        /// The rig is scaled down to the eye base (EyeScale) so the 3D stays gentle. Your own quad is never drawn in FPV.
        /// Only the rig moves: the room stays where it is.
        /// </summary>
        void PlaceFpvOrigin()
        {
            var mount = drone.CameraMount;
            Transform off = rig.CameraOffset;
            float s = EyeScale();
            Vector3 headLocal = off.localPosition + off.localRotation * rig.Cam.transform.localPosition;
            // fixed look (like FPV goggles): the whole head rotation is taken out, the eyes always look exactly
            // through the camera - turning the head turns the picture with it, nothing moves against the head
            Quaternion oRot = settings.fpvLookFixed
                ? mount.rotation * Quaternion.Inverse(off.localRotation * rig.Cam.transform.localRotation)
                : mount.rotation * Quaternion.Inverse(neutral);
            Vector3 pos = mount.position - oRot * (headLocal * s);
            rig.Origin.localScale = Vector3.one * s;
            rig.Origin.SetPositionAndRotation(pos, oRot);
            if (goggle != null && goggle.gameObject.activeSelf)
            {
                float d = HudDistance;   // the frame's window edge at the same depth as reticle and OSD (drawn over the world)
                goggle.localPosition = new Vector3(0f, 0f, d);
                goggle.localScale = Vector3.one * d;                       // its geometry is laid out for distance 1
            }
        }

        // ------------------------------------------------------------------------------------
        // FPV goggle frame: black all around a 4:3 window of fpvView degrees, fixed in front of the eyes and drawn
        // over the world (like the housing of real FPV goggles: the periphery never moves). 110 = no frame.
        Transform goggle;
        float goggleFor = -1f;

        /// <summary>Set by the menu while it is open (in FPV it sits in the middle of the view and is larger than the window).</summary>
        public bool HideGoggle { get => hideGoggle; set { if (hideGoggle == value) return; hideGoggle = value; UpdateGoggle(View == ViewKind.Fpv); } }
        bool hideGoggle;

        void UpdateGoggle(bool fpv)
        {
            bool on = fpv && settings.fpvView < 109f && !HideGoggle;   // the open menu follows the head: no frame over it
            if (goggle == null)
            {
                if (!on) return;
                goggle = new GameObject("FPV Goggle Frame").transform;
                goggle.SetParent(rig.Cam.transform, false);
                var mat = new Material(MaterialLib.UIOverlay) { name = "GoggleFrame", renderQueue = 3990 };   // under OSD and menu
                mat.SetColor("_Color", Color.black);
                for (int i = 0; i < 4; i++)
                {
                    var q = Prims.Make(PrimitiveType.Quad, goggle, Vector3.zero, Vector3.one, mat, false, "Side" + i);
                    q.layer = Layers.UI;
                    var r = q.GetComponent<Renderer>();
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
            }
            goggle.gameObject.SetActive(on);
            if (!on || Mathf.Approximately(goggleFor, settings.fpvView)) return;
            goggleFor = settings.fpvView;
            // in the frame's own units (distance 1): the window's half width / height, the black reaches far out
            float hw = Mathf.Tan(settings.fpvView * 0.5f * Mathf.Deg2Rad), hh = hw * 0.75f, far = 20f;
            void Side(int i, float x0, float x1, float y0, float y1)
            {
                var t = goggle.GetChild(i);
                t.localPosition = new Vector3((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, 0f);
                t.localScale = new Vector3(x1 - x0, y1 - y0, 1f);
            }
            Side(0, -far, far, hh, far);      // top
            Side(1, -far, far, -far, -hh);    // bottom
            Side(2, -far, -hw, -hh, hh);      // left
            Side(3, hw, far, -hh, hh);        // right
        }

        // ------------------------------------------------------------------------------------
        void BuildReticle()
        {
            var c = UiFactory.CreateWorldCanvas("Reticle", null, new Vector2(200, 200), 1f, Layers.FpvOnly, true);   // feed only: not in LOS
            reticle = c.transform;
            c.sortingOrder = 60;
            Color col = new Color(0.3f, 1f, 0.45f, 0.95f);
            void Bar(Vector2 aMin, Vector2 aMax)
            {
                var r = UiFactory.Rect("bar", reticle, aMin, aMax, Vector2.zero, Vector2.zero);
                var img = r.gameObject.AddComponent<Image>();
                img.color = col;
                img.material = MaterialLib.UIOverlay;
            }
            Bar(new Vector2(0.47f, 0.47f), new Vector2(0.53f, 0.53f));
            Bar(new Vector2(0.10f, 0.49f), new Vector2(0.36f, 0.51f));
            Bar(new Vector2(0.64f, 0.49f), new Vector2(0.90f, 0.51f));
            Bar(new Vector2(0.49f, 0.10f), new Vector2(0.51f, 0.36f));
            Bar(new Vector2(0.49f, 0.64f), new Vector2(0.51f, 0.90f));   // top (was missing)
            reticle.gameObject.SetActive(false);
        }

        Camera MakeFeedCam(string name, RenderTexture target)
        {
            var go = new GameObject(name);
            go.transform.SetParent(drone.CameraMount, false);
            var cam = go.AddComponent<Camera>();
            cam.targetTexture = target;
            // URP ignores Camera.stereoTargetEye: without this flag the feed camera is rendered as an
            // XR camera from the HEAD pose, so the picture moves with the head.
            var acd = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cam);
            acd.allowXRRendering = false;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 1000f;
            cam.cullingMask = Layers.WorldMask | (1 << Layers.FpvOnly);   // set per view in SetView (3D: without your own quad)
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.depth = -10;
            cam.enabled = false;
            return cam;
        }

        void BuildScreen()
        {
            rtL = new RenderTexture(1024, 576, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2, name = "FPVFeedL" };
            rtR = new RenderTexture(1024, 576, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2, name = "FPVFeedR" };
            rtL.Create(); rtR.Create();
            camL = MakeFeedCam("Feed Camera L", rtL);
            camR = MakeFeedCam("Feed Camera R", rtR);

            screenMat = new Material(MaterialLib.StereoScreen) { name = "FPVScreen" };
            screenMat.SetTexture("_LeftTex", rtL);
            screenMat.SetTexture("_RightTex", rtR);
            var go = Prims.Make(PrimitiveType.Quad, null, Vector3.zero, Vector3.one, screenMat, false, "FPV Screen");
            screen = go.transform;
            Prims.SetLayerRecursive(go, Layers.UI);
            Prims.SetShadows(go, false, false);
            go.SetActive(false);
        }
    }
}

using FPVSim.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace FPVSim
{
    /// <summary>Entry point; the scene holds only this component, everything is built in code.</summary>
    [DefaultExecutionOrder(-100)]
    public class FpvGame : MonoBehaviour
    {
        public AppSettings settings;
        public XRRig rig;
        public InputRouter input;
        public DroneController drone;
        public RaceManager race;
        public ViewManager view;
        public TrackBuilder builder;
        public VRMenu menu;
        public MRRoom room;
        BodyPresence body;
        public Osd osd;
        public Light sun;
        public float Fps { get; private set; }
        float tiltShownUntil;
        int tiltShown = int.MinValue;
        int frames; float fpsTime;

        void Start()
        {
            Application.runInBackground = true;
            // keep reading the headset while the Quest system menu is open; the default resets and
            // disables devices on focus loss, then the whole world sticks to the head
            UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
            QuestLog.Install();
            QuestLog.Mark("Start: " + Application.version + " auf " + SystemInfo.deviceModel);
            WipeUserDataOnce();
            settings = AppSettings.Load();
            QuestLog.Step("Einstellungen geladen");

            Time.fixedDeltaTime = 1f / 120f;      // PhysX (collisions) at 120 Hz; flight loop runs 4 sub-steps inside
            Time.maximumDeltaTime = 0.05f;
            Physics.defaultSolverIterations = 8;
            Physics.defaultSolverVelocityIterations = 2;

            SetupLighting();

            rig = XRRig.Create();
            QuestLog.Step("XR-Rig erstellt, XR aktiv=" + rig.XrActive);
            input = gameObject.AddComponent<InputRouter>();
            input.Init(settings, rig);
            input.DeviceMessage += m => { if (race != null) race.Flash(m); };

            room = new GameObject("MR Room").AddComponent<MRRoom>();
            room.Init(rig);
            room.CollisionOn = settings.roomCollision;
            room.Notify = m => { if (race != null) race.Flash(m); };
            body = gameObject.AddComponent<BodyPresence>();
            body.Init(this);
            QuestLog.Step("MR-Raum initialisiert");

            settings.world = "room";   // the game always starts in your room, by sight
            drone = DroneController.Spawn(QuadPreset.ById(QuadFor(settings.world)), input, settings);
            drone.SetUptiltOffset(settings.uptiltOffset);
            var audio = DroneAudio.Attach(drone);
            drone.Broke += OnDroneBroke;
            Rocket.HitLocalQuad += OnRocketHit;
            audio.volume = settings.volume;

            race = gameObject.AddComponent<RaceManager>();
            race.Init(drone, settings);
            race.Changed += PersistWorking;

            osd = Osd.Create(drone, race, input);

            view = gameObject.AddComponent<ViewManager>();
            view.rig = rig; view.drone = drone; view.settings = settings; view.room = room;
            view.osd = osd; view.sun = sun;
            view.worlds["arena"] = ArenaBuilder.Build();
            view.worlds["city"] = WorldBuilder.BuildCity();
            view.worlds["jungle"] = WorldBuilder.BuildJungle();
            view.worlds["valley"] = ValleyBuilder.Build();
            QuestLog.Step("Welten gebaut");
            view.Init();

            menu = VRMenu.Create(this);
            builder = gameObject.AddComponent<TrackBuilder>();
            builder.game = this;
            var depth = gameObject.AddComponent<DepthCollision>();
            depth.game = this; depth.room = room;

            QuestLog.Step("Drohne, Rennen, Ansicht, Menü erstellt");
            ApplyGraphics();
            SetWorld(settings.world);
            QuestLog.Step("Start fertig, Welt " + settings.world);
            StartCoroutine(LogXrState());
        }

        System.Collections.IEnumerator LogXrState()
        {
            // XR is not fully up in the same frame as Start; wait until the display reports in.
            yield return new WaitForSecondsRealtime(1.5f);
            QuestLog.XrState();
        }

        void SetupLighting()
        {
            var sunGo = new GameObject("Sun");
            sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.25f;
            sun.color = new Color(1f, 0.96f, 0.9f);
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.75f;
            sunGo.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
            RenderSettings.sun = sun;

            RenderSettings.skybox = MaterialLib.Skybox;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.55f, 0.65f, 0.8f);
            RenderSettings.ambientEquatorColor = new Color(0.45f, 0.47f, 0.5f);
            RenderSettings.ambientGroundColor = new Color(0.25f, 0.23f, 0.2f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 80f;
            RenderSettings.fogEndDistance = 420f;
            RenderSettings.fogColor = new Color(0.68f, 0.76f, 0.86f);
        }

        public string QuadFor(string world) => world == "room" ? settings.quadMr : settings.quadVr;

        public void SetWorld(string world)
        {
            settings.world = world;
            string want = QuadFor(world);
            if (drone.Preset.id != want) ChangeQuad(want);
            race.LoadTrack(TrackStore.LoadCurrent(world));
            view.SetWorld(world);
            view.SetView(ViewKind.Los);
            settings.view = ViewKind.Los;
            ResetDrone();
            settings.Save();
            QuestLog.Mark("Welt: " + world + ", Strecke " + (race.Saved ? race.Track.name : "(Arbeitsstand)") + ", " + race.gates.Count + " Tore");
        }

        public void ReloadQuad()
        {
            string want = QuadFor(settings.world);
            if (drone.Preset.id != want) { ChangeQuad(want); ResetDrone(); }
        }

        void ChangeQuad(string id)
        {
            drone.ApplyPreset(QuadPreset.ById(id));
            drone.SetUptiltOffset(settings.uptiltOffset);
            view.OnDroneChanged();
            var src = drone.GetComponent<AudioSource>();
            if (src) src.minDistance = id == "whoop65" ? 0.4f : 2f;
            var a = drone.GetComponent<DroneAudio>();
            if (a) a.bladeCount = id == "whoop65" ? 4f : 3f;
            race.OnQuadChanged();
        }

        public void SetView(ViewKind v, bool screen3D)
        {
            if (v == ViewKind.Screen && !view.IsRoom) v = ViewKind.Los;   // the screen exists only in mixed reality
            settings.screen3D = screen3D;
            view.SetView(v);
            settings.view = v;
            race.Flash(ViewManager.ViewName(v, screen3D));
        }

        /// <summary>One button: sight > screen 2D > screen 3D > FPV > sight. Virtual worlds: sight <> FPV
        /// (the screen is for mixed reality only: in a virtual world FPV goes straight to the goggle view).</summary>
        void NextView()
        {
            var v = view.View;
            if (!view.IsRoom) { SetView(v == ViewKind.Fpv ? ViewKind.Los : ViewKind.Fpv, settings.screen3D); return; }
            if (v == ViewKind.Los) SetView(ViewKind.Screen, false);
            else if (v == ViewKind.Screen && !settings.screen3D) SetView(ViewKind.Screen, true);
            else if (v == ViewKind.Screen) SetView(ViewKind.Fpv, settings.screen3D);
            else SetView(ViewKind.Los, settings.screen3D);
        }

        /// <summary>
        /// Gate building is off from take-off until the pilot resets by hand (button / gesture): the
        /// automatic respawn after a crash does not free it, so racing never spawns gates by accident.
        /// </summary>
        public bool BuildLocked { get; private set; }

        /// <summary>A track whose pad was never placed: in your room the pad floats at chest height in front of you.</summary>
        void PlacePadIfNew()
        {
            var t = race.Track;
            if (t == null || t.padPlaced || !view.IsRoom || view.View == ViewKind.Fpv || !rig.XrActive) return;
            if (rig.HeadLocalPosition.y < 0.6f) return;   // no real head pose yet
            PutPadInFront();
        }

        void UpdateBuildLock()
        {
            if (BuildLocked || menu.IsOpen || drone.Destroyed || !drone.FC.Armed || input.Current.throttle < 0.15f) return;
            BuildLocked = true;

        }

        /// <summary>Switches to the track's world first.</summary>
        public void LoadSavedTrack(TrackData t)
        {
            if (t.environment != settings.world) SetWorld(t.environment);
            var copy = TrackData.FromJson(t.ToJson());
            TrackStore.SaveCurrent(copy);
            race.LoadTrack(copy);
            if (t.environment == "room" && room != null && room.Voxels != null)
            {
                var vox = TrackStore.LoadVoxels(t.environment, t.name);   // no stored room: keep the current one
                if (vox != null) room.Voxels.Import(vox);
            }
            ResetDrone();
            race.Flash(copy.name + " geladen (" + copy.gates.Count + " Tore)");
        }

        /// <summary>Multiplayer: the host's map becomes your working track (and, in a room, your working voxels) - it
        /// stays when you leave the game. No voxels sent: your own room stays as it is.</summary>
        public void LoadNetTrack(TrackData t, byte[] vox)
        {
            if (t.environment != settings.world || view.World != t.environment) SetWorld(t.environment);
            t.name = "";
            TrackStore.SaveCurrent(t);
            race.LoadTrack(t);
            if (t.environment == "room" && vox != null && room != null && room.Voxels != null)
            {
                room.Voxels.Import(vox);
                PersistWorking();
            }
            ResetDrone();
        }

        /// <summary>Multiplayer host: the voxels of the room the track is in (null in the virtual worlds or without a scan).</summary>
        public byte[] NetVoxels() => view.IsRoom && room != null && room.Voxels != null && room.Voxels.Occupied > 0 ? room.Voxels.Export() : null;

        /// <summary>Back to the standard track: no gates, the launch pad in front of you.</summary>
        /// <summary>The start pad 45 cm in front of the head, at chest height; the drone follows if it is still on the ground.</summary>
        void PutPadInFront()
        {
            Vector3 fwd = rig.FlatViewForward();
            Vector3 p = rig.Cam.transform.position + fwd * 0.45f + Vector3.down * 0.4f;
            race.PadMoved(p, Quaternion.LookRotation(fwd, Vector3.up));
            if (!drone.FC.Armed || drone.SpeedKmh < 2f) ResetDrone(false);
        }

        /// <summary>Puts only the start pad back in front of you (the course and its gates stay).</summary>
        public void RealignStartPad()
        {
            if (race.Track == null) return;
            if (view.View == ViewKind.Fpv) { race.Flash("Im FPV nicht möglich"); return; }
            PutPadInFront();
            race.Flash("Startplattform ausgerichtet");
        }

        /// <summary>Capture the flag: no track at all in this world (the working track becomes the empty one).</summary>
        public void ClearTrack()
        {
            var t = TrackStore.Empty(settings.world);
            TrackStore.SaveCurrent(t);
            race.LoadTrack(t);
        }

        public void ResetToStandard()
        {
            var t = TrackStore.Empty(settings.world);
            TrackStore.SaveCurrent(t);
            if (room != null && room.Voxels != null) room.Voxels.Clear();
            race.LoadTrack(t);
            ResetDrone();
            race.Flash("Standard-Strecke");
        }

        float autoRespawnAt = -1f;

        /// <summary>Single player: your own rocket's blast hurts you too (in a combat game the combat layer decides).</summary>
        void OnRocketHit(int shooter, int damage)
        {
            if (NetworkManager.HostRespawns || drone == null || drone.Destroyed) return;
            drone.Health.Damage(damage, shooter);
            if (drone.Destroyed) drone.Break(Vector3.up, 2f);
            else race.Flash("Treffer · " + Mathf.RoundToInt(drone.Health.hp / drone.Health.max * 100f) + " %", new Color(1f, 0.4f, 0.3f));
        }

        void OnDroneBroke()
        {
            race.Flash("ZERSCHELLT", new Color(1f, 0.25f, 0.2f));
            race.sounds.Crash();
            autoRespawnAt = Time.time + 3f;
            QuestLog.Mark("Drohne zerschellt (" + drone.Preset.id + ", Aufprall " + drone.LastImpact.ToString("0.0") + " m/s)");
        }

        /// <summary>The space above the launch pad stays free of voxels (the sensor sees your hand / the pad there).</summary>
        void UpdateLaunchZone()
        {
            var vox = room != null ? room.Voxels : null;
            if (vox == null || drone == null) return;
            float size = Osd.PadSize(drone.Preset) * 1.2f;
            Vector3 c = vox.transform.InverseTransformPoint(drone.SpawnPosition + Vector3.up * 0.12f);
            vox.KeepOut = new Bounds(c, new Vector3(size, 0.3f, size));
            vox.HasKeepOut = true;
        }

        /// <param name="manual">false: automatic respawn (crash, upside down) - gate building stays locked</param>
        public void ResetDrone(bool manual = true)
        {
            autoRespawnAt = -1f;
            if (manual) BuildLocked = false;
            race.OnPilotReset();   // a learning run with every gate flown becomes a normal course here
            UpdateLaunchZone();
            if (room != null && room.Voxels != null && room.Voxels.HasKeepOut) room.Voxels.ClearBox(room.Voxels.KeepOut);   // never spawn into voxels
            drone.Respawn();
            race.ResetRace();
            osd.ResetTimer();
        }

        const float FreeSpeed = 1.5f;   // m/s at full stick, in your own scale (a giant moves 12x as far)
        const float FreeTurn = 90f;     // deg/s at full stick
        Vector3 freeVel;
        float freeTurn;

        /// <summary>
        /// Free camera in the virtual worlds (there is no real room to keep in place), right stick only - the left one
        /// arms: forward / back flies where you look (look up and push = rise), left / right turns the world around you.
        /// Before take-off, sight or screen view, menu closed. Eased in and out, gentle near the centre. The quad gets no
        /// pitch / roll until it takes off; the right stick click brings you back to the start. Also with hand tracking
        /// (the right stick pad); not with tilt control. Only while disarmed: the moment the quad is armed, the walk
        /// stops at once (not only once there is throttle).
        /// </summary>
        void UpdateFreeCam()
        {
            var a = input.Active;
            bool on = !view.IsRoom && view.View != ViewKind.Fpv && !BuildLocked && !menu.IsOpen && !drone.FC.Armed
                      && (a == input.Sticks || a == input.Pad || a == input.Rc || a == input.Hands);
            input.FreeCam = on;
            if (!on) { freeVel = Vector3.zero; freeTurn = 0f; }   // armed (or anything else): standing still at once
            Vector2 s = on ? input.FreeStick : Vector2.zero;
            if (s.sqrMagnitude > 1f) s.Normalize();
            s *= s.magnitude;   // fine control near the centre
            float scale = rig.Origin.lossyScale.x, dt = Time.unscaledDeltaTime;
            Vector3 target = rig.Cam.transform.forward * (s.y * FreeSpeed * scale);
            freeVel = Vector3.MoveTowards(freeVel, target, FreeSpeed * scale * 4f * dt);   // ~0.25 s to full speed
            freeTurn = Mathf.MoveTowards(freeTurn, s.x * FreeTurn, FreeTurn * 4f * dt);
            if (freeVel.sqrMagnitude > 1e-6f) view.MoveStand(freeVel * dt);
            if (Mathf.Abs(freeTurn) > 0.01f) view.TurnStand(freeTurn * dt);
        }

        /// <summary>What the hand pinches mean right now: menu, building (before take-off) or flying (take-off until a manual reset).</summary>
        void UpdateHandState()
        {
            HandGestures.State = menu.IsOpen ? HandState.Menu : BuildLocked ? HandState.Flight : HandState.Build;
            HandGestures.GatesAllowed = view.View != ViewKind.Fpv && race.Track != null;
            HandGestures.PadsAllowed = input.Active == input.Hands;   // palms-up re-centre only when flying by hand
        }

        public void ApplyGraphics()
        {
            QuestPerformance.Apply(settings);
            if (sun) sun.shadows = settings.shadows ? LightShadows.Soft : LightShadows.None;
            var a = drone != null ? drone.GetComponent<DroneAudio>() : null;
            if (a) a.volume = settings.volume;
        }

        void Update()
        {
            QuestButtons.Update(rig);   // once per frame, whoever asks first
            UpdateHandState();
            UpdateLaunchZone();
            QuestPerformance.Tick();
            input.HoverThrottle = drone.HoverThrottle;
            // multiplayer combat: no own resets or auto-respawns; reset = your quad goes down at once, back after the respawn time
            if (input.ResetRequested && !menu.IsOpen && !NetworkManager.HostRespawns) { HandsAndControllers.ShowIntro = false; ResetDrone(); }
            else if (input.ResetRequested && !menu.IsOpen && NetworkManager.HostRespawns && !drone.Destroyed) drone.Break(Vector3.up, 1f);
            if (autoRespawnAt > 0f && Time.time > autoRespawnAt && !menu.IsOpen && !NetworkManager.HostRespawns) ResetDrone(false);
            UpdateBuildLock();
            UpdateFreeCam();
            PlacePadIfNew();
            QualityOfLife();
            if (!menu.IsOpen)
            {
                Arsenal.Tick(this);   // shot (charged = rocket); in combat also the barrier
                if (input.ViewRequested) NextView();
                if (input.CenterRequested)
                {
                    if (view.View == ViewKind.Fpv) { view.CenterView(); race.Flash("Blick zentriert"); }
                    else if (view.View == ViewKind.Screen) view.PlaceScreen();
                    else if (!view.IsRoom && (view.Stand != ViewManager.StandPoint || view.StandYaw != 0f)) { view.ResetStand(); freeVel = Vector3.zero; freeTurn = 0f; race.Flash("Zurück zum Start"); }
                }
            }

            if (input.CamTilt != 0f && !menu.IsOpen)
            {
                settings.uptiltOffset = Mathf.Clamp(settings.uptiltOffset + input.CamTilt * settings.camTiltSpeed * Time.unscaledDeltaTime, -40f, 50f);
                drone.SetUptiltOffset(settings.uptiltOffset);
                tiltShownUntil = Time.time + 1.5f;
            }
            int tiltNow = Mathf.RoundToInt(drone.CameraUptilt);
            if (tiltShownUntil > Time.time && tiltNow != tiltShown) { tiltShown = tiltNow; race.Flash("Kamera " + tiltNow + "°"); }   // new text only when the angle changes
            else if (tiltShownUntil <= Time.time) tiltShown = int.MinValue;

            frames++; fpsTime += Time.unscaledDeltaTime;
            if (fpsTime >= 0.5f) { Fps = frames / fpsTime; frames = 0; fpsTime = 0f; }

            QuestLog.Heartbeat(!QuestLog.HeartbeatDue ? null :   // the text only every 10 s: no garbage per frame
                               (view != null ? view.World + "/" + view.View : "?") +
                               " armed=" + (drone != null && drone.FC != null && drone.FC.Armed ? 1 : 0) +
                               " menu=" + (menu != null && menu.IsOpen ? 1 : 0) +
                               " | " + QuestPerformance.LastStatus);
        }

        void OnApplicationPause(bool paused) { if (paused && settings != null) { settings.Save(); PersistWorking(); } }

        /// <summary>The working room (voxels) is kept with the working track.</summary>
        public void PersistWorking()
        {
            if (room != null && room.Voxels != null) TrackStore.SaveVoxels("room", "", room.Voxels.Export());
        }

        /// <summary>Saves the current track under a name, with the room scanned so far.</summary>
        public string SaveTrackAs(string name)
        {
            string saved = race.SaveAs(name);
            if (saved != null && room != null && room.Voxels != null) TrackStore.SaveVoxels(race.Track.environment, saved, room.Voxels.Export());
            return saved;
        }

        // Quest system menu / headset taken off: pause (our menu opens, like Beat Saber's pause)
        void OnApplicationFocus(bool focus)
        {
            if (!focus && menu != null && !menu.IsOpen && drone != null && drone.FC != null && drone.FC.Armed)
                menu.SetOpen(true);
        }

        /// <summary>Every new APK is a fresh game: wipe all user data (tracks, ghosts, settings) on the
        /// first start of a build the device has not seen. The log folder survives (the previous version's
        /// test log must still be readable). Test-phase rule.</summary>
        static void WipeUserDataOnce()
        {
            try
            {
                string dir = Application.persistentDataPath;
                string mark = System.IO.Path.Combine(dir, "build_guid.txt");
                string guid = Application.buildGUID;
                if (System.IO.File.Exists(mark) && System.IO.File.ReadAllText(mark).Trim() == guid && !string.IsNullOrEmpty(guid)) return;
                // Strecken, Bestrunden und Einstellungen bleiben bei jedem neuen Build erhalten.
                System.IO.File.WriteAllText(mark, guid);
                QuestLog.Mark("Neue Version erkannt: Rates und Flugverhalten auf Standard; Kalibrierungen, Strecken und Tasten bleiben");
            }
            catch (System.Exception e) { QuestLog.Mark("User-Daten zurücksetzen fehlgeschlagen: " + e.Message); }
        }

        float upsideDownTime;
        bool quitting;
        IPilotInput lastInput;

        void QualityOfLife()
        {
            // a quad lying on its back: put it back on the pad after 3 s
            bool stuck = drone != null && drone.FC != null && !menu.IsOpen &&
                         drone.transform.up.y < -0.3f && drone.Body.linearVelocity.sqrMagnitude < 0.25f &&
                         !drone.Health.Destroyed;
            upsideDownTime = stuck ? upsideDownTime + Time.deltaTime : 0f;
            if (upsideDownTime > 3f)
            {
                upsideDownTime = 0f;
                if (NetworkManager.HostRespawns) drone.Break(Vector3.up, 1f);   // combat: no free trip home, down and back after the respawn time
                else ResetDrone(false);
            }

            if (QuestButtons.QuitProgress > 0.3f)
            {
                race.Flash("Beenden  " + Mathf.CeilToInt((1f - QuestButtons.QuitProgress) * QuestButtons.QuitHold), new Color(1f, 0.4f, 0.3f));
                if (QuestButtons.QuitProgress >= 1f && !quitting)
                {
                    quitting = true;
                    QuestLog.Mark("Beenden per Menütaste halten");
                    settings.Save();
                    Application.Quit();
                }
            }

            if (input.Active != lastInput)
            {
                if (lastInput != null && input.Active != null) race.Flash("Steuerung: " + input.Active.Name);
                // another input took over while the quad stands: it has to be armed again from that one (throttle to zero)
                if (lastInput != null && drone != null && drone.FC.Armed && drone.SpeedKmh < 2f) drone.FC.ForceDisarm();
                lastInput = input.Active;
            }
        }
        void OnApplicationQuit() { settings?.Save(); PersistWorking(); }
    }
}

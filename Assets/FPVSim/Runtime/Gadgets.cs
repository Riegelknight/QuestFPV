using System.Collections.Generic;
using UnityEngine;
using FPVSim.Core;

namespace FPVSim
{
    /// <summary>
    /// The two weapons, each on its own control:
    /// shoot - a quick shot on release; hold to charge and it becomes a rocket (bigger blast, more damage,
    ///         the only thing that breaks a barrier);
    /// barrier (combat only) - held: the net flies and grows, released: it stands as a wall.
    /// </summary>
    public static class Arsenal
    {
        public const float ChargeTime = 1.7f;            // hold this long for a rocket
        static float chargeStart = -1f;
        static bool fullPulsed, told, prevHeld;
        static Gun gun;
        /// <summary>A real charge started / ended (not for taps): combat tells the others, so they see the glow.</summary>
        public static event System.Action<bool> ChargeChanged;

        static bool Combat => NetworkManager.HostRespawns;   // a combat session (combat on a track or capture the flag)

        /// <summary>0..1 while the shoot control is held (charging), -1 otherwise.</summary>
        public static float Charge => chargeStart < 0f ? -1f : Mathf.Clamp01((Time.time - chargeStart) / ChargeTime);

        /// <summary>For the OSD: the charge bar, and the barrier's cooldown in a combat game.</summary>
        public static string Hud
        {
            get
            {
                // the same colours as the gun's glow: orange while charging, red when the rocket is ready
                string h = "";
                float c = Charge;
                if (c >= 1f) h = "<color=#FF4A3A>RAKETE BEREIT</color>";
                else if (c >= 0.12f)
                {
                    int n = Mathf.FloorToInt(c * 8f);
                    h = "<color=#FFA030>LADEN " + new string('|', n) + "</color><color=#806040>" + new string('|', 8 - n) + "</color>";
                }
                if (Combat && Barrier.CoolingDown) h += (h.Length > 0 ? "   " : "") + "<color=#6FC8E6>WAND LÄDT</color>";
                return h;
            }
        }

        /// <summary>Every frame while flying (menu closed).</summary>
        public static void Tick(FpvGame g)
        {
            var input = g.input;
            var d = g.drone;
            // the gun on the quad: shown in a combat game (shots always leave from its place)
            if (Combat && gun == null) gun = Gun.Attach(d.transform, d.Preset, d.CameraMount);
            else if (!Combat && gun != null) { Object.Destroy(gun.gameObject); gun = null; }
            if (gun != null && (gun.transform.parent != d.transform || gun.PresetId != d.Preset.id)) { Object.Destroy(gun.gameObject); gun = null; }
            if (gun != null && gun.gameObject.activeSelf == d.Destroyed) gun.gameObject.SetActive(!d.Destroyed);
            if (d.Destroyed) { EndCharge(); Barrier.ReleaseOwn(); return; }

            // ---- shoot: press starts charging, release fires (a tap = a shot, held long enough = a rocket)
            // no limits: every press starts charging, every release fires (short = shot, long enough = rocket)
            bool pressed = input.ShootRequested || (input.ShootHeld && !prevHeld);
            prevHeld = input.ShootHeld;
            if (pressed && chargeStart < 0f) { chargeStart = Time.time; fullPulsed = false; }
            if (chargeStart >= 0f)
            {
                if (Charge >= 1f && !fullPulsed) { fullPulsed = true; Haptics.Pulse(0.35f, 0.06f); }
                if (!told && Charge >= 0.12f) { told = true; gun?.SetCharging(true); ChargeChanged?.Invoke(true); }
                if (!input.ShootHeld)
                {
                    bool heavy = Charge >= 1f;
                    EndCharge();
                    Rocket.Fire(d, g.view.IsRoom, heavy);
                }
            }

            // ---- barrier: its own control, combat only
            if (Combat)
            {
                if (input.BarrierRequested) Barrier.Shoot(d, g.view.IsRoom, g.settings.barrierFollow);
                else if (!input.BarrierHeld) Barrier.ReleaseOwn();
            }
        }

        static void EndCharge()
        {
            chargeStart = -1f;
            if (!told) return;
            told = false;
            gun?.SetCharging(false);
            ChargeChanged?.Invoke(false);
        }

        /// <summary>The quad model was rebuilt (another quad): the gun is made again on the next frame.</summary>
        public static void Reset() { EndCharge(); prevHeld = false; if (gun != null) Object.Destroy(gun.gameObject); gun = null; }
    }


    /// <summary>
    /// The small gun under the front of the frame (combat): shots and nets leave from its tip, aimed where the
    /// camera looks (it tilts with the camera). While a shot is charged it glows - everybody sees that.
    /// </summary>
    public class Gun : MonoBehaviour
    {
        Transform pivot, glow, halo;
        Transform mount;            // your own quad: follows the camera tilt live
        float r, chargeStart = -1f;
        public string PresetId { get; private set; }
        public float BarrelLength => r * 0.45f;

        /// <summary>Gun pivot in the quad's own space: under the frame, in front of the centre.</summary>
        public static Vector3 LocalPivot(QuadPreset p) => new Vector3(0f, -p.colliderRadius * 0.14f, p.cameraOffset.z + p.colliderRadius * 0.2f);

        /// <summary>Where a shot leaves (world): the barrel tip, along the camera.</summary>
        public static Vector3 Tip(DroneController d) =>
            d.transform.TransformPoint(LocalPivot(d.Preset)) + d.CameraMount.forward * d.Preset.colliderRadius * 0.45f;

        public static Gun Attach(Transform quad, QuadPreset p, Transform cameraMount)
        {
            var go = new GameObject("Gun");
            go.transform.SetParent(quad, false);
            go.transform.localPosition = LocalPivot(p);
            var g = go.AddComponent<Gun>();
            g.r = p.colliderRadius;
            g.PresetId = p.id;
            g.mount = cameraMount;
            g.Build(p.cameraUptiltDeg);
            return g;
        }

        void Build(float uptilt)
        {
            pivot = new GameObject("Pivot").transform;
            pivot.SetParent(transform, false);
            pivot.localRotation = Quaternion.Euler(-uptilt, 0f, 0f);
            var dark = MaterialLib.LitColor(new Color(0.12f, 0.12f, 0.13f));
            var metal = MaterialLib.LitColor(new Color(0.5f, 0.5f, 0.53f));
            float L = BarrelLength;
            Prims.Make(PrimitiveType.Cube, pivot, new Vector3(0f, 0f, -r * 0.02f), new Vector3(r * 0.22f, r * 0.16f, r * 0.22f), dark, false, "Housing");
            Prims.Make(PrimitiveType.Cylinder, pivot, new Vector3(0f, 0f, L * 0.5f), new Vector3(r * 0.08f, L * 0.5f, r * 0.08f), metal, false, "Barrel", Quaternion.Euler(90f, 0f, 0f));
            glow = Prims.Make(PrimitiveType.Sphere, pivot, new Vector3(0f, 0f, L), Vector3.zero, MaterialLib.AdditiveColor(new Color(1f, 0.55f, 0.15f, 1f)), false, "Glow").transform;
            halo = Prims.Make(PrimitiveType.Sphere, pivot, new Vector3(0f, 0f, L), Vector3.zero, MaterialLib.AdditiveColor(new Color(1f, 0.3f, 0.05f, 0.5f)), false, "Halo").transform;
            Prims.SetShadows(gameObject, false, false);
        }

        /// <summary>Charging glow on / off (charge time as for the shooter).</summary>
        public void SetCharging(bool on)
        {
            if (on && chargeStart < 0f) chargeStart = Time.time;
            if (!on) chargeStart = -1f;
        }

        void LateUpdate()
        {
            if (mount) pivot.localRotation = mount.localRotation;
            var vis = transform.parent ? transform.parent.Find("Visual") : null;   // same layer as the model (FPV may hide it)
            if (vis && vis.gameObject.layer != gameObject.layer) Prims.SetLayerRecursive(gameObject, vis.gameObject.layer);
            float c = chargeStart < 0f ? -1f : Mathf.Clamp01((Time.time - chargeStart) / Arsenal.ChargeTime);
            if (c < 0f) { glow.localScale = halo.localScale = Vector3.zero; return; }
            bool full = c >= 1f;
            float pulse = full ? 1f + 0.35f * Mathf.Sin(Time.time * 25f) : 1f + 0.1f * Mathf.Sin(Time.time * 12f);
            glow.localScale = Vector3.one * r * (0.08f + 0.22f * c) * pulse;
            halo.localScale = Vector3.one * r * (0.15f + 0.6f * c) * pulse;
        }
    }

    /// <summary>
    /// The barrier: a neon net shot from the camera, 16:9 like a screen. Neutral - whoever placed it, it is just a wall
    /// for everybody (anyone can break any of them, your own too); a point in capture the flag clears them all. While its control is
    /// held it flies straight on from where it was shot (a bit faster than the quad, so you never fly into your own;
    /// you are free to turn away) and spreads out like a shotgun spread; let go and it hardens into a solid wall
    /// (calm blue-grey with a soft glowing frame: clearly not part of the map, easy on the eyes) - block an entrance, build up your base, or turn 180 and drop one
    /// in front of someone on your tail (hitting it is like hitting the ground: fast = broken, slow = nothing).
    /// Held too long it flies out of range and comes apart in the distance (no cooldown then) - learn how far it goes.
    /// Everybody sees the net flying, not just the wall, so they can charge a rocket: only a charged rocket breaks one.
    /// As many as you like (each placed one costs a short cooldown), up to a cap so the headset never drowns in
    /// them - past it the oldest goes. Other players' barriers are the same object, driven by their messages.
    /// </summary>
    public class Barrier : MonoBehaviour
    {
        // the net's life: it opens from a point to its full size quickly (only then can it be placed - let go earlier and
        // it is placed the moment it is open), flies on slowing down, then comes apart; in the first moment of coming
        // apart it can still be placed (the net pulls itself together again)
        const float BaseSpeed = 30f, StartHeight = 0.04f, FinalHeight = 3.5f, GrowTime = 0.3f, CoastTime = 1f, Slowdown = 2.5f;
        const float DissolveTime = 0.7f, PlaceGrace = 0.25f, Cooldown = 1f, Thickness = 0.25f;
        const float Aspect = 16f / 9f;
        /// <summary>Walls per player (the oldest goes past it): set by the combat game so all players together stay
        /// at about 100 - 25 each with four players, fewer with more.</summary>
        public static int MaxPerPlayer = 25;

        /// <summary>Your own barrier (its number) started (origin, direction, speed) / was placed (position, rotation, size) / is gone.</summary>
        public static event System.Action<int, Vector3, Vector3, float, bool> Started;   // ..., follows the shooter's view
        /// <summary>Set by the combat game: another player's quad (pose and model) a following net hangs on; null = not shown.</summary>
        public static System.Func<int, (Transform quad, QuadPreset preset)> RemoteQuad;
        public static event System.Action<int, Vector3, Quaternion, float> Placed;
        public static event System.Action<int> Removed;

        static Barrier own;                       // the one on its way
        static readonly List<Barrier> ownPlaced = new List<Barrier>();
        static int nextId;
        static float cooldownUntil;
        static readonly Dictionary<long, Barrier> remote = new Dictionary<long, Barrier>();
        static long Key(int owner, int id) => ((long)owner << 32) | (uint)id;
        public static bool CoolingDown => Time.time < cooldownUntil;

        Vector3 dir;
        int id, owner;
        // "net follows the view": until it is placed it stays locked to the shooter's quad and aim, only its distance grows
        bool follow;
        Transform anchor, aim;
        QuadPreset preset;
        float dist;
        float speed, size, age, scale, dissolveAge = -1f;
        bool flying = true, isOwn;
        Transform visual;
        BoxCollider solid;
        readonly List<Transform> inner = new List<Transform>(), frame = new List<Transform>();
        Transform wall;
        Vector3[] scatter, restPos, restScale;   // a coming-apart net that is placed after all goes back to its rest pose
        bool placeWhenOpen;                      // let go while it was still opening
        bool Open => age >= GrowTime;

        // ---------------------------------------------------------------- your own
        public static void Shoot(DroneController d, bool room, bool follow)
        {
            if (CoolingDown || own != null) return;
            float s = room ? 0.12f : 1f;
            Vector3 dir = d.CameraMount.forward;
            Vector3 at = Gun.Tip(d);   // out of the gun under the frame, where the camera looks
            // free: carried along by your own speed (you never catch your own net); following: it moves away from you at its own pace
            float speed = BaseSpeed * s + (follow ? 0f : Mathf.Max(0f, Vector3.Dot(d.Body.linearVelocity, dir)) * 1.15f);
            own = Create(at, dir, speed, s, 0, true);
            own.id = nextId = (nextId + 1) & 0xFFFF;
            if (follow) own.Lock(d.transform, d.CameraMount, d.Preset);
            Haptics.Pulse(0.25f, 0.05f);
            Started?.Invoke(own.id, at, dir, speed, follow);
        }

        void Lock(Transform quad, Transform aimMount, QuadPreset p) { follow = true; anchor = quad; aim = aimMount; preset = p; }

        /// <summary>Barrier control released: the net on its way stands still and hardens - once it is fully open
        /// (let go earlier: placed the moment it is), also still in the first moment of coming apart.</summary>
        public static void ReleaseOwn()
        {
            if (own == null || !own.flying) return;
            if (!own.Open) { own.placeWhenOpen = true; return; }
            if (own.dissolveAge >= PlaceGrace) return;
            PlaceOwnNow();
        }

        static void PlaceOwnNow()
        {
            var b = own;
            own = null;
            b.Place();
            cooldownUntil = Time.time + Cooldown;
            Placed?.Invoke(b.id, b.transform.position, b.transform.rotation, b.size);
            ownPlaced.Add(b);
            while (ownPlaced.Count > MaxPerPlayer) ownPlaced[0].Remove();   // the oldest goes
        }

        /// <summary>Everything away (leaving the game).</summary>
        public static void ClearAll()
        {
            if (own) Destroy(own.gameObject);
            own = null;
            foreach (var b in ownPlaced) if (b) Destroy(b.gameObject);
            ownPlaced.Clear();
            foreach (var b in remote.Values) if (b) Destroy(b.gameObject);
            remote.Clear();
            cooldownUntil = 0f;
        }

        /// <summary>A charged rocket blew this barrier apart (happens on every headset alike, the rocket flies everywhere).</summary>
        public void Shatter()
        {
            if (flying) return;
            Explosion.Spawn(transform.position, scale * 1.4f);
            Remove();
        }

        /// <summary>Gone: out of every list (your own ones are reported).</summary>
        void Remove()
        {
            Forget();
            Destroy(gameObject);
        }

        void Forget()
        {
            if (isOwn)
            {
                if (own == this) own = null;
                ownPlaced.Remove(this);
                Removed?.Invoke(id);
            }
            else remote.Remove(Key(owner, id));
        }

        // ---------------------------------------------------------------- other players' (from their messages)
        public static void RemoteStart(int owner, int id, Vector3 at, Vector3 dir, float speed, float s, bool follow)
        {
            RemoteGone(owner, id);
            var b = Create(at, dir, speed, s, owner, false);
            b.id = id;
            if (follow && RemoteQuad != null)
            {
                var q = RemoteQuad(owner);
                if (q.quad != null && q.preset != null) b.Lock(q.quad, null, q.preset);   // hangs on their quad here, too
            }
            remote[Key(owner, id)] = b;
        }

        public static void RemotePlace(int owner, int id, Vector3 pos, Quaternion rot, float size, float s)
        {
            remote.TryGetValue(Key(owner, id), out var b);
            if (b == null)
            {
                b = Create(pos, rot * Vector3.forward, 0f, s, owner, false);
                b.id = id;
                remote[Key(owner, id)] = b;
            }
            b.transform.SetPositionAndRotation(pos, rot);   // exactly where the owner placed it
            b.size = size;
            b.Place();
        }

        public static void RemoteGone(int owner, int id)
        {
            if (remote.TryGetValue(Key(owner, id), out var b) && b)
            {
                if (b.flying) { b.Dissolve(); return; }   // flew out of range: it comes apart here too
                Destroy(b.gameObject);
            }
            remote.Remove(Key(owner, id));
        }

        /// <summary>A player left: all of theirs go.</summary>
        public static void RemoteGoneAll(int owner)
        {
            var keys = new List<long>();
            foreach (var kv in remote) if ((int)(kv.Key >> 32) == owner) { keys.Add(kv.Key); if (kv.Value) Destroy(kv.Value.gameObject); }
            foreach (var k in keys) remote.Remove(k);
        }

        // ---------------------------------------------------------------- the object
        static Barrier Create(Vector3 at, Vector3 dir, float speed, float s, int owner, bool isOwn)
        {
            var go = new GameObject(isOwn ? "Barrier (own)" : "Barrier");
            go.transform.SetPositionAndRotation(at, Quaternion.LookRotation(dir, Vector3.up));
            var b = go.AddComponent<Barrier>();
            b.dir = dir.normalized; b.speed = speed; b.scale = s; b.size = StartHeight * s; b.isOwn = isOwn; b.owner = owner;
            b.BuildVisual();
            b.Apply();
            return b;
        }

        void BuildVisual()
        {
            visual = new GameObject("Net").transform;
            visual.SetParent(transform, false);
            // soft cyan neon (additive, so not too bright), the same for everybody
            var neon = MaterialLib.AdditiveColor(new Color(0.35f, 0.75f, 0.9f, 1f));
            const int nx = 8, ny = 4;   // grid cells across / up (16:9-ish), plus the frame
            for (int i = 0; i <= nx; i++)
            {
                float t = i / (float)nx - 0.5f;
                bool edge = i == 0 || i == nx;
                var v = Prims.Make(PrimitiveType.Cube, visual, new Vector3(t, 0f, 0f), new Vector3(edge ? 0.03f : 0.012f, 1f, 0.05f), neon, false, "V").transform;
                (edge ? frame : inner).Add(v);
            }
            for (int i = 0; i <= ny; i++)
            {
                float t = i / (float)ny - 0.5f;
                bool edge = i == 0 || i == ny;
                var h = Prims.Make(PrimitiveType.Cube, visual, new Vector3(0f, t, 0f), new Vector3(1f, edge ? 0.05f : 0.02f, 0.05f), neon, false, "H").transform;
                (edge ? frame : inner).Add(h);
            }
            // the hardened wall: a calm, slightly blue grey - matte, no pattern, the glowing frame tells it is no map part
            var grey = new Color(0.42f, 0.47f, 0.53f);
            wall = Prims.Make(PrimitiveType.Cube, visual, Vector3.zero, new Vector3(1f, 1f, Thickness), MaterialLib.LitColor(grey), false, "Wall").transform;
            wall.gameObject.SetActive(false);
            // rest pose of every part (wall included): a coming-apart net that is placed after all goes back to it
            restPos = new Vector3[visual.childCount]; restScale = new Vector3[visual.childCount];
            for (int i = 0; i < restPos.Length; i++) { restPos[i] = visual.GetChild(i).localPosition; restScale[i] = visual.GetChild(i).localScale; }
            foreach (var r in GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void Apply()
        {
            visual.localScale = new Vector3(size * Aspect, size, scale);
            if (solid) solid.size = new Vector3(size * Aspect, size, Thickness * scale);
        }

        void Place()
        {
            if (dissolveAge >= 0f)   // placed in the first moment of coming apart: the net pulls itself together
            {
                dissolveAge = -1f;
                for (int i = 0; i < restPos.Length; i++) { visual.GetChild(i).localPosition = restPos[i]; visual.GetChild(i).localScale = restScale[i]; }
            }
            if (size < FinalHeight * scale) size = FinalHeight * scale;
            flying = false;
            foreach (var t in inner) t.gameObject.SetActive(false);   // the net hardens: a grey wall, the neon frame stays
            foreach (var t in frame) { var l = t.localScale; t.localScale = new Vector3(l.x, l.y, Thickness * 1.2f); }
            wall.gameObject.SetActive(true);
            if (!solid) solid = gameObject.AddComponent<BoxCollider>();   // World layer: quads crash into it, shots stop, rockets break it
            Apply();
        }

        /// <summary>Out of range: the net comes apart where it is, flying on a little.</summary>
        void Dissolve()
        {
            if (dissolveAge >= 0f) return;
            dissolveAge = 0f;
            scatter = new Vector3[visual.childCount];
            for (int i = 0; i < scatter.Length; i++) scatter[i] = Random.insideUnitSphere * 0.6f;
        }

        void Update()
        {
            if (!flying) return;
            float dt = Time.deltaTime;
            age += dt;
            if (age > GrowTime) speed *= Mathf.Exp(-Slowdown * dt);   // open: it slows down
            dist += speed * dt;
            if (follow && dissolveAge < 0f && anchor != null && anchor.gameObject.activeInHierarchy)
            {
                // locked to the quad: out along its gun (your own: the live camera tilt; others: their quad's uptilt)
                Vector3 aimDir = aim != null ? aim.forward : anchor.rotation * (Quaternion.Euler(-preset.cameraUptiltDeg, 0f, 0f) * Vector3.forward);
                Vector3 tip = anchor.TransformPoint(Gun.LocalPivot(preset)) + aimDir * preset.colliderRadius * 0.45f;
                dir = aimDir;
                transform.SetPositionAndRotation(tip + aimDir * dist, Quaternion.LookRotation(aimDir, anchor.up));
            }
            else transform.position += dir * speed * dt;   // free (or its quad is gone): straight on
            if (dissolveAge >= 0f)
            {
                dissolveAge += dt;
                if (isOwn && own == this && dissolveAge >= PlaceGrace) own = null;   // too late now: shoot again, no cooldown
                float k = 1f - dissolveAge / DissolveTime;
                for (int i = 0; i < scatter.Length; i++)
                {
                    var c = visual.GetChild(i);
                    c.localPosition += scatter[i] * dt;
                    c.localScale *= Mathf.Max(0f, 1f - dt * 3f);
                }
                if (k <= 0f) { if (isOwn || remote.ContainsKey(Key(owner, id)) && remote[Key(owner, id)] == this) Forget(); Destroy(gameObject); }
                return;
            }
            // opening: from a point to the full size, fast, easing out
            float g = Mathf.Clamp01(age / GrowTime);
            size = Mathf.Lerp(StartHeight, FinalHeight, 1f - (1f - g) * (1f - g)) * scale;
            Apply();
            if (isOwn && own == this && placeWhenOpen && Open) { PlaceOwnNow(); return; }   // let go while opening
            if (age > GrowTime + CoastTime) Dissolve();
        }
    }
}

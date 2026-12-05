using System.Collections.Generic;
using UnityEngine;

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
        public const float ChargeTime = 2f;            // hold this long for a rocket
        const float ShotCooldown = 0.18f, RocketCooldown = 0.6f;
        static float chargeStart = -1f, readyAt;
        static bool fullPulsed;

        static bool Combat => NetworkManager.HostRespawns;   // a combat session (combat on a track or capture the flag)

        /// <summary>0..1 while the shoot control is held (charging), -1 otherwise.</summary>
        public static float Charge => chargeStart < 0f ? -1f : Mathf.Clamp01((Time.time - chargeStart) / ChargeTime);

        /// <summary>For the OSD: the charge bar, and the barrier's cooldown in a combat game.</summary>
        public static string Hud
        {
            get
            {
                string h = "";
                float c = Charge;
                if (c >= 1f) h = "RAKETE!";
                else if (c >= 0.15f)
                {
                    int n = Mathf.FloorToInt(c * 5f);
                    h = "LADEN " + new string('|', n) + new string('.', 5 - n);
                }
                if (Combat && Barrier.CoolingDown) h += (h.Length > 0 ? "   " : "") + "WAND LÄDT";
                return h;
            }
        }

        /// <summary>Every frame while flying (menu closed).</summary>
        public static void Tick(FpvGame g)
        {
            var input = g.input;
            var d = g.drone;
            if (d.Destroyed) { chargeStart = -1f; Barrier.ReleaseOwn(); return; }

            // ---- shoot: press starts charging, release fires (a tap = a shot, held long enough = a rocket)
            if (input.ShootRequested && chargeStart < 0f) { chargeStart = Time.time; fullPulsed = false; }
            if (chargeStart >= 0f)
            {
                if (Charge >= 1f && !fullPulsed) { fullPulsed = true; Haptics.Pulse(0.35f, 0.06f); }
                if (!input.ShootHeld)
                {
                    bool heavy = Charge >= 1f;
                    chargeStart = -1f;
                    if (Time.time >= readyAt)
                    {
                        Rocket.Fire(d, g.view.IsRoom, heavy);
                        readyAt = Time.time + (heavy ? RocketCooldown : ShotCooldown);
                    }
                }
            }

            // ---- barrier: its own control, combat only
            if (Combat)
            {
                if (input.BarrierRequested) Barrier.Shoot(d, g.view.IsRoom);
                else if (!input.BarrierHeld) Barrier.ReleaseOwn();
            }
        }

        public static void Reset() { chargeStart = -1f; readyAt = 0f; }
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
        // balance: how fast it flies, how fast it grows, how long it may fly (= how far, how big at most)
        const float BaseSpeed = 7f, StartHeight = 0.6f, MaxHeight = 5f, GrowRate = 3f, MaxTime = 2.2f, Cooldown = 1f, Thickness = 0.25f;
        const float Aspect = 16f / 9f, DissolveTime = 0.6f;
        const int MaxPerPlayer = 25;

        /// <summary>Your own barrier (its number) started (origin, direction, speed) / was placed (position, rotation, size) / is gone.</summary>
        public static event System.Action<int, Vector3, Vector3, float> Started;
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
        float speed, size, age, scale, dissolveAge = -1f;
        bool flying = true, isOwn;
        Transform visual;
        BoxCollider solid;
        readonly List<Transform> inner = new List<Transform>(), frame = new List<Transform>();
        Transform wall;
        Vector3[] scatter;

        // ---------------------------------------------------------------- your own
        public static void Shoot(DroneController d, bool room)
        {
            if (CoolingDown || own != null) return;
            float s = room ? 0.12f : 1f;
            var mount = d.CameraMount;
            Vector3 dir = mount.forward;
            Vector3 at = mount.position + dir * (d.Preset.colliderRadius + 0.6f * s);
            // always a bit faster than you along the shot: you never catch your own net
            float speed = BaseSpeed * s + Mathf.Max(0f, Vector3.Dot(d.Body.linearVelocity, dir)) * 1.15f;
            own = Create(at, dir, speed, s, 0, true);
            own.id = nextId = (nextId + 1) & 0xFFFF;
            Haptics.Pulse(0.25f, 0.05f);
            Started?.Invoke(own.id, at, dir, speed);
        }

        /// <summary>Barrier control released: the net on its way stands still and hardens.</summary>
        public static void ReleaseOwn()
        {
            if (own == null || !own.flying || own.dissolveAge >= 0f) return;
            var b = own;
            own = null;
            b.Place();
            cooldownUntil = Time.time + Cooldown;
            Placed?.Invoke(b.id, b.transform.position, b.transform.rotation, b.size);
            ownPlaced.Add(b);
            if (ownPlaced.Count > MaxPerPlayer) ownPlaced[0].Remove();   // the oldest goes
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
        public static void RemoteStart(int owner, int id, Vector3 at, Vector3 dir, float speed, float s)
        {
            RemoteGone(owner, id);
            var b = Create(at, dir, speed, s, owner, false);
            b.id = id;
            remote[Key(owner, id)] = b;
        }

        public static void RemotePlace(int owner, int id, Vector3 pos, Quaternion rot, float size, float s)
        {
            if (remote.TryGetValue(Key(owner, id), out var b) && b != null && b.dissolveAge >= 0f) { Destroy(b.gameObject); b = null; }   // placed just as it ran out here
            if (b == null)
            {
                b = Create(pos, rot * Vector3.forward, 0f, s, owner, false);
                b.id = id;
                remote[Key(owner, id)] = b;
            }
            b.dissolveAge = -1f;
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
            foreach (var r in GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void Apply()
        {
            visual.localScale = new Vector3(size * Aspect, size, scale);
            if (solid) solid.size = new Vector3(size * Aspect, size, Thickness * scale);
        }

        void Place()
        {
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
            transform.position += dir * speed * dt;
            if (dissolveAge >= 0f)
            {
                dissolveAge += dt;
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
            age += dt;
            if (age > MaxTime) { Dissolve(); if (isOwn && own == this) own = null; return; }   // too long: gone, no cooldown
            size = Mathf.Min(size + GrowRate * scale * dt, MaxHeight * scale);
            Apply();
        }
    }
}

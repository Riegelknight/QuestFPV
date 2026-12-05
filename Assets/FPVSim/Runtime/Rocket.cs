using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Shot / rocket from the quad's camera (heavy = charged rocket: big blast, breaks barriers; otherwise a quick bolt): flies dead straight (no gravity) and explodes on the first world
    /// surface it meets, or at the end of its range. Sized for the world: tiny for the whoop in your room.
    /// </summary>
    public class Rocket : MonoBehaviour
    {
        static AudioClip launchClip, boomClip;
        static readonly RaycastHit[] hits = new RaycastHit[8];
        /// <summary>Charged rockets in the air: any shot or rocket that passes close enough shoots them down.</summary>
        static readonly System.Collections.Generic.List<Rocket> airborne = new System.Collections.Generic.List<Rocket>();
        bool gone;
        Vector3 origin;   // where it was fired: the arena check is around that, not the world origin (rooms have no floor at 0)

        Vector3 vel;
        float life, scale, volume;
        Rigidbody shooter;
        int shooterId = -1;
        bool heavy = true;

        /// <summary>Your own rocket left the quad (origin, direction, speed): multiplayer combat reports it.</summary>
        public static event System.Action<Vector3, Vector3, float, bool> Fired;
        /// <summary>Another player's shot (flying here too) hit your own quad, directly or with its blast: shooter id, heavy.</summary>
        public static event System.Action<int, bool> HitLocalQuad;

        public static void Fire(DroneController d, bool room, bool heavy)
        {
            float s = room ? 0.12f : 1f;
            Vector3 dir = d.CameraMount.forward;   // aimed where the camera looks
            Vector3 at = Gun.Tip(d);               // out of the gun under the front of the frame
            // straight along the camera axis, carried along by the quad's own speed in that direction
            float speed = (heavy ? 75f : 180f) * s + Mathf.Max(0f, Vector3.Dot(d.Body.linearVelocity, dir));
            Launch(at, dir, speed, s, d.Body, d.settings != null ? d.settings.volume : 0.7f, heavy, -1);
            Haptics.Pulse(heavy ? 0.3f : 0.12f, heavy ? 0.04f : 0.02f);
            Fired?.Invoke(at, dir, speed, heavy);
        }

        /// <summary>A rocket that flies and explodes. shooterId >= 0: another player's shot - if it hits your own quad,
        /// HitLocalQuad tells the combat layer (the one who is hit decides).</summary>
        public static void Launch(Vector3 at, Vector3 dir, float speed, float s, Rigidbody ignore, float volume, bool heavy, int shooterId)
        {
            var go = new GameObject("Rocket");
            go.transform.SetPositionAndRotation(at, Quaternion.LookRotation(dir));
            var r = go.AddComponent<Rocket>();
            r.scale = s;
            r.shooter = ignore;
            r.volume = volume;
            r.vel = dir.normalized * speed;
            r.life = heavy ? 4f : 1.4f;
            r.origin = at;
            r.shooterId = shooterId;
            r.heavy = heavy;
            if (heavy) { r.BuildVisual(); airborne.Add(r); } else r.BuildBolt();
            Sound(ref launchClip, false, at, (heavy ? 0.5f : 0.22f) * volume, s, heavy ? 1f : 1.8f);
        }

        void BuildVisual()
        {
            var body = MaterialLib.LitColor(new Color(0.8f, 0.82f, 0.85f));
            var tip = MaterialLib.LitColor(new Color(0.9f, 0.15f, 0.1f));
            var flame = MaterialLib.AdditiveColor(new Color(1f, 0.55f, 0.15f, 1f));
            float s = scale;
            Prims.Make(PrimitiveType.Cylinder, transform, Vector3.zero, new Vector3(0.025f, 0.06f, 0.025f) * s, body, localRot: Quaternion.Euler(90, 0, 0));
            Prims.Make(PrimitiveType.Sphere, transform, new Vector3(0, 0, 0.06f * s), new Vector3(0.025f, 0.025f, 0.04f) * s, tip);
            Prims.Make(PrimitiveType.Sphere, transform, new Vector3(0, 0, -0.07f * s), new Vector3(0.03f, 0.03f, 0.06f) * s, flame);
            var trail = gameObject.AddComponent<TrailRenderer>();
            trail.sharedMaterial = flame;
            trail.time = 0.25f;
            trail.widthMultiplier = 0.03f * s;
            trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
            trail.minVertexDistance = 0.05f * s;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Prims.SetShadows(gameObject, false, false);
        }

        void BuildBolt()
        {
            var glow = MaterialLib.AdditiveColor(new Color(1f, 0.85f, 0.3f, 1f));
            float s = scale;
            Prims.Make(PrimitiveType.Sphere, transform, Vector3.zero, new Vector3(0.018f, 0.018f, 0.09f) * s, glow);
            var trail = gameObject.AddComponent<TrailRenderer>();
            trail.sharedMaterial = glow;
            trail.time = 0.08f;
            trail.widthMultiplier = 0.015f * s;
            trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
            trail.minVertexDistance = 0.05f * s;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Prims.SetShadows(gameObject, false, false);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            Vector3 p = transform.position;
            Vector3 step = vel * dt;
            float dist = step.magnitude;
            int n = Physics.RaycastNonAlloc(p, step / Mathf.Max(dist, 1e-6f), hits, dist, Layers.WorldMask, QueryTriggerInteraction.Ignore);
            int best = -1;
            for (int i = 0; i < n; i++)
            {
                if (shooter != null && hits[i].rigidbody == shooter) continue;
                if (best < 0 || hits[i].distance < hits[best].distance) best = i;
            }
            // a rocket in the air on this path is shot down: both go off there (a handful of distance checks, nothing more)
            for (int i = airborne.Count - 1; i >= 0; i--)
            {
                var t = airborne[i];
                if (t == this || t == null || t.gone) continue;   // your own too: shoot your rocket down on purpose
                Vector3 tp = t.transform.position;
                float along = Mathf.Clamp(Vector3.Dot(tp - p, step) / Mathf.Max(dist * dist, 1e-8f), 0f, 1f);
                float reach = 0.3f * Mathf.Max(scale, t.scale);
                if (best >= 0 && along * dist > hits[best].distance) continue;   // a wall comes first
                if ((p + step * along - tp).sqrMagnitude > reach * reach) continue;
                t.Explode(tp, -t.vel.normalized);
                Explode(p + step * along, -vel.normalized);
                return;
            }
            if (best >= 0)
            {
                if (heavy) hits[best].collider.GetComponent<Barrier>()?.Shatter();   // a charged rocket breaks a barrier
                Explode(hits[best].point, hits[best].normal);
                return;
            }
            transform.position = p + step;
            life -= dt;
            // out of range or out of the arena: just gone, no blast on the horizon
            Vector3 q = transform.position;
            if (life <= 0f || (q - origin).sqrMagnitude > ArenaRadius * ArenaRadius * scale * scale) Vanish();
        }

        const float ArenaRadius = 300f;   // this far from where it was fired (scaled for the room): out of the playing area

        void OnDestroy() { if (heavy) airborne.Remove(this); }

        void Vanish()
        {
            if (gone) return;
            gone = true;
            Destroy(gameObject);
        }

        void Explode(Vector3 at, Vector3 normal)
        {
            if (gone) return;
            gone = true;
            Explosion.Spawn(at + normal * 0.02f * scale, heavy ? scale : scale * 0.25f);
            Sound(ref boomClip, true, at, heavy ? volume : volume * 0.25f, scale, heavy ? 1f : 2.2f);
            // debris and anything else loose gets blown away (never the live quad); a shot only hits what it touches
            float radius = (heavy ? 1.2f : 0.3f) * scale;
            bool hitMe = false;
            foreach (var c in Physics.OverlapSphere(at, radius, Layers.WorldMask, QueryTriggerInteraction.Ignore))
            {
                if (heavy) c.GetComponent<Barrier>()?.Shatter();
                var rb = c.attachedRigidbody;
                if (shooterId >= 0 && rb != null && rb.GetComponent<DroneController>() != null) hitMe = true;   // only your own quad has one
                if (rb == null || rb.isKinematic || rb.GetComponent<DroneController>() != null) continue;
                rb.AddExplosionForce((heavy ? 8f * scale + 2f : 1.5f * scale + 0.5f), at, radius, 0.3f, ForceMode.VelocityChange);
            }
            if (hitMe) HitLocalQuad?.Invoke(shooterId, heavy);
            Destroy(gameObject);
        }

        static void Sound(ref AudioClip clip, bool boom, Vector3 at, float vol, float scale, float pitch = 1f)
        {
            if (vol <= 0f) return;
            if (clip == null) clip = MakeClip(boom);
            var go = new GameObject(boom ? "Boom" : "Launch");
            go.transform.position = at;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = vol;
            src.spatialBlend = 1f;
            src.pitch = pitch;
            src.minDistance = 3f * scale;
            src.maxDistance = 400f * scale;
            src.Play();
            Destroy(go, clip.length / pitch + 0.1f);
        }

        // noise burst: low and long for the blast, bright and short for the launch
        static AudioClip MakeClip(bool boom)
        {
            int sr = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            float len = boom ? 0.9f : 0.25f;
            int n = Mathf.RoundToInt(sr * len);
            var data = new float[n];
            uint rng = boom ? 777u : 4242u;
            float lp = 0f, lp2 = 0f;
            for (int i = 0; i < n; i++)
            {
                rng = rng * 1664525u + 1013904223u;
                float w = ((rng >> 9) / 4194304f) - 1f;
                float t = i / (float)sr;
                float cut = boom ? Mathf.Lerp(0.25f, 0.03f, t / len) : 0.35f;
                lp += (w - lp) * cut;
                lp2 += (lp - lp2) * cut;
                float env = boom ? Mathf.Min(1f, i / (sr * 0.003f)) * Mathf.Exp(-t / 0.22f)
                                 : Mathf.Min(1f, i / (sr * 0.01f)) * Mathf.Exp(-t / 0.08f);
                data[i] = Mathf.Clamp(lp2 * env * (boom ? 2.2f : 1.2f), -1f, 1f);
            }
            var clip = AudioClip.Create(boom ? "rocket_boom" : "rocket_launch", n, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }
    }

    /// <summary>Fireball + flash light + smoke puff, gone after a second.</summary>
    public class Explosion : MonoBehaviour
    {
        float t, scale;
        Transform fire, smoke;
        Light flash;

        public static void Spawn(Vector3 at, float scale)
        {
            var go = new GameObject("Explosion");
            go.transform.position = at;
            var e = go.AddComponent<Explosion>();
            e.scale = scale;
            e.fire = Prims.Make(PrimitiveType.Sphere, go.transform, Vector3.zero, Vector3.zero,
                MaterialLib.AdditiveColor(new Color(1f, 0.6f, 0.2f, 1f))).transform;
            e.smoke = Prims.Make(PrimitiveType.Sphere, go.transform, Vector3.zero, Vector3.zero,
                MaterialLib.TransparentColor(new Color(0.25f, 0.24f, 0.23f, 0.45f))).transform;
            Prims.SetShadows(go, false, false);
            e.flash = go.AddComponent<Light>();
            e.flash.type = LightType.Point;
            e.flash.color = new Color(1f, 0.65f, 0.3f);
            e.flash.range = 4f * scale;
            e.flash.intensity = 6f;
        }

        void Update()
        {
            t += Time.deltaTime;
            float f = Mathf.Clamp01(t / 0.25f);
            fire.localScale = Vector3.one * (0.9f * scale * Mathf.Sqrt(f)) * (t < 0.25f ? 1f : Mathf.Max(0f, 1f - (t - 0.25f) / 0.15f));
            smoke.localScale = Vector3.one * (1.2f * scale * Mathf.Clamp01(t / 0.9f));
            smoke.localPosition = Vector3.up * 0.3f * scale * t;
            flash.intensity = Mathf.Max(0f, 6f * (1f - t / 0.3f));
            if (t > 1f) Destroy(gameObject);
        }
    }
}

using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Rocket from the quad's camera: flies dead straight (no gravity) and explodes on the first world
    /// surface it meets, or at the end of its range. Sized for the world: tiny for the whoop in your room.
    /// </summary>
    public class Rocket : MonoBehaviour
    {
        const float Cooldown = 0.35f;
        static float lastShot = -10f;
        static AudioClip launchClip, boomClip;
        static readonly RaycastHit[] hits = new RaycastHit[8];

        Vector3 vel;
        float life, scale, volume;
        Rigidbody shooter;

        public static void Fire(DroneController d, bool room)
        {
            if (Time.time - lastShot < Cooldown) return;
            lastShot = Time.time;
            float s = room ? 0.12f : 1f;
            var mount = d.CameraMount;
            Vector3 dir = mount.forward;
            var go = new GameObject("Rocket");
            go.transform.SetPositionAndRotation(mount.position + dir * d.Preset.colliderRadius - mount.up * 0.02f * s, Quaternion.LookRotation(dir));
            var r = go.AddComponent<Rocket>();
            r.scale = s;
            r.shooter = d.Body;
            r.volume = d.settings != null ? d.settings.volume : 0.7f;
            // straight along the camera axis, carried along by the quad's own speed in that direction
            r.vel = dir * (50f * s + Mathf.Max(0f, Vector3.Dot(d.Body.linearVelocity, dir)));
            r.life = room ? 3f : 4f;
            r.BuildVisual();
            Sound(ref launchClip, false, go.transform.position, 0.5f * r.volume, s);
            Haptics.Pulse(0.3f, 0.04f);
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
            if (best >= 0) { Explode(hits[best].point, hits[best].normal); return; }
            transform.position = p + step;
            life -= dt;
            if (life <= 0f) Explode(transform.position, -vel.normalized);
        }

        void Explode(Vector3 at, Vector3 normal)
        {
            Explosion.Spawn(at + normal * 0.02f * scale, scale);
            Sound(ref boomClip, true, at, volume, scale);
            // debris and anything else loose gets blown away (never the live quad)
            float radius = 1.2f * scale;
            foreach (var c in Physics.OverlapSphere(at, radius, Layers.WorldMask, QueryTriggerInteraction.Ignore))
            {
                var rb = c.attachedRigidbody;
                if (rb == null || rb.isKinematic || rb.GetComponent<DroneController>() != null) continue;
                rb.AddExplosionForce(8f * scale + 2f, at, radius, 0.3f, ForceMode.VelocityChange);
            }
            Destroy(gameObject);
        }

        static void Sound(ref AudioClip clip, bool boom, Vector3 at, float vol, float scale)
        {
            if (vol <= 0f) return;
            if (clip == null) clip = MakeClip(boom);
            var go = new GameObject(boom ? "Boom" : "Launch");
            go.transform.position = at;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = vol;
            src.spatialBlend = 1f;
            src.minDistance = 3f * scale;
            src.maxDistance = 400f * scale;
            src.Play();
            Destroy(go, clip.length + 0.1f);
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

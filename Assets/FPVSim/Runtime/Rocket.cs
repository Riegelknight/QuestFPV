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
        /// <summary>A shot or blast hit your own quad: shooter id (-1 = your own rocket), damage (0..100). The one who
        /// is hit decides - your own rocket's blast hurts you too.</summary>
        public static event System.Action<int, int> HitLocalQuad;

        public const int ShotDamage = 30, RocketDamage = 100;
        /// <summary>Set by the combat game: another player is in his spawn protection (shots fly through him).</summary>
        public static System.Func<int, bool> RemoteProtected;
        /// <summary>Blast radius of a charged rocket (m, world scale): full damage at the centre, falling off to 0 at the
        /// edge - about 95 when you fire into a wall right in front of you.</summary>
        public const float BlastRadius = 3.5f;

        // The rocket's look (the hit test itself flies dead straight): the body sits a little off its spin axis and
        // tilted, so spinning it wobbles ("eiert"); on top of that it winds along a slight spiral around the line of
        // flight. The smoke leaves right at the nozzle, so it draws that spiral.
        Transform spiral, spin, wobble, flameCore, smokeEmitter;
        TrailRenderer smokeTrail;
        float spinAngle, spiralAngle, age, flicker;
        const float SpinRevs = 7f, WobbleDeg = 4f, OffAxis = 0.007f;      // rev/s, body tilt, body off its axis (m per scale)
        const float SpiralRevs = 2.5f, SpiralRadius = 0.035f, SpiralIn = 0.35f;   // rev/s, radius (m per scale), s to grow to it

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

        /// <summary>A rocket that flies and explodes. shooterId >= 0: another player's shot, -1 your own. If it hits your own
        /// quad, HitLocalQuad tells the game how much (the one who is hit decides).</summary>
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
            float s = scale;
            var body = MaterialLib.LitColor(new Color(0.86f, 0.87f, 0.9f));
            var red = MaterialLib.LitColor(new Color(0.88f, 0.14f, 0.1f));
            var dark = MaterialLib.LitColor(new Color(0.16f, 0.16f, 0.18f));
            var flame = MaterialLib.AdditiveColor(new Color(1f, 0.55f, 0.15f, 1f));
            var flameHot = MaterialLib.AdditiveColor(new Color(1f, 0.9f, 0.6f, 1f));
            const float L = 0.18f, R = 0.018f;
            spiral = new GameObject("Spiral").transform; spiral.SetParent(transform, false);
            spin = new GameObject("Spin").transform; spin.SetParent(spiral, false);
            spin.localPosition = new Vector3(0f, 0f, L * 0.55f * s);   // the nozzle starts at the gun's muzzle, where the shots come out
            wobble = new GameObject("Wobble").transform; wobble.SetParent(spin, false);
            // off the spin axis and tilted: spinning, it wobbles
            wobble.localPosition = new Vector3(0f, OffAxis * s, 0f);
            wobble.localRotation = Quaternion.Euler(WobbleDeg, 0f, 0f);
            var w = wobble;
            Prims.Make(PrimitiveType.Cylinder, w, Vector3.zero, new Vector3(R * 2f, L * 0.5f, R * 2f) * s, body, localRot: Quaternion.Euler(90, 0, 0));        // body
            Prims.Make(PrimitiveType.Cylinder, w, new Vector3(0, 0, L * 0.22f) * s, new Vector3(R * 2.05f, L * 0.04f, R * 2.05f) * s, red, localRot: Quaternion.Euler(90, 0, 0));   // band
            Prims.Make(PrimitiveType.Sphere, w, new Vector3(0, 0, L * 0.5f) * s, new Vector3(R * 2f, R * 2f, R * 5f) * s, red);                                  // nose
            Prims.Make(PrimitiveType.Cylinder, w, new Vector3(0, 0, -L * 0.53f) * s, new Vector3(R * 1.5f, L * 0.05f, R * 1.5f) * s, dark, localRot: Quaternion.Euler(90, 0, 0));  // nozzle
            for (int i = 0; i < 4; i++)   // fins
            {
                var rot = Quaternion.Euler(0, 0, 45f + i * 90f);
                Prims.Make(PrimitiveType.Cube, w, rot * new Vector3(0, R * 1.6f, -L * 0.38f) * s, new Vector3(R * 0.18f, R * 1.4f, L * 0.22f) * s, red, localRot: rot);
            }
            // flame: a hot core and a longer orange plume behind the nozzle, flickering
            flameCore = Prims.Make(PrimitiveType.Sphere, w, new Vector3(0, 0, -L * 0.68f) * s, new Vector3(R * 1.6f, R * 1.6f, R * 4f) * s, flameHot).transform;
            Prims.Make(PrimitiveType.Sphere, flameCore, new Vector3(0, 0, -0.6f), new Vector3(1.6f, 1.6f, 1.8f), flame);
            // short glowing exhaust right behind the nozzle (it follows the body)
            var glowAt = new GameObject("Glow").transform;
            glowAt.SetParent(w, false);
            glowAt.localPosition = new Vector3(0, 0, -L * 0.6f) * s;
            var glow = glowAt.gameObject.AddComponent<TrailRenderer>();
            glow.sharedMaterial = flame;
            glow.time = 0.06f;
            glow.widthMultiplier = R * 2.4f * s;
            glow.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
            glow.minVertexDistance = 0.05f * s;
            glow.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // smoke: right at the nozzle, in the flame (no gap behind it), on the wobbling body - its trail winds along
            // the spiral, widening and fading out
            smokeEmitter = new GameObject("Smoke").transform;
            smokeEmitter.SetParent(w, false);
            smokeEmitter.localPosition = new Vector3(0f, 0f, -L * 0.58f) * s;
            smokeTrail = smokeEmitter.gameObject.AddComponent<TrailRenderer>();
            smokeTrail.sharedMaterial = MaterialLib.Smoke;
            smokeTrail.time = 1.6f;
            smokeTrail.widthMultiplier = 0.16f * s;
            smokeTrail.widthCurve = new AnimationCurve(new Keyframe(0f, 0.3f), new Keyframe(0.25f, 0.6f), new Keyframe(1f, 1f));
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(new Color(0.92f, 0.9f, 0.88f), 0f), new GradientColorKey(new Color(0.6f, 0.6f, 0.62f), 1f) },
                      new[] { new GradientAlphaKey(0.7f, 0f), new GradientAlphaKey(0.35f, 0.4f), new GradientAlphaKey(0f, 1f) });
            smokeTrail.colorGradient = g;
            smokeTrail.minVertexDistance = 0.02f * s;   // a point right from the start (else the smoke began a bit behind)
            smokeTrail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Prims.SetShadows(gameObject, false, false);
        }

        /// <summary>The rocket's own motion on top of the straight flight: spiral, spin (wobbling), flickering flame.</summary>
        void Animate(float dt)
        {
            if (spin == null) return;
            age += dt;
            spiralAngle = (spiralAngle + SpiralRevs * 2f * Mathf.PI * dt) % (2f * Mathf.PI);
            float rad = SpiralRadius * scale * Mathf.SmoothStep(0f, 1f, age / SpiralIn);   // from the muzzle out into the spiral
            spiral.localPosition = new Vector3(Mathf.Cos(spiralAngle), Mathf.Sin(spiralAngle), 0f) * rad;
            spinAngle = (spinAngle + SpinRevs * 360f * dt) % 360f;
            spin.localRotation = Quaternion.Euler(0f, 0f, spinAngle);
            flicker += dt;
            if (flameCore != null) flameCore.localScale = new Vector3(0.0288f, 0.0288f, 0.072f) * scale * (0.85f + 0.3f * Mathf.PerlinNoise(flicker * 30f, 0.5f));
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
                var dc = hits[i].rigidbody != null ? hits[i].rigidbody.GetComponent<DroneController>() : null;
                if (dc != null && dc.Protected) continue;   // just spawned: it flies through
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
            // another player's quad on the way (they have no collider here): it goes off there - the look only, the one hit
            // decides his damage himself, where the same rocket flies too. Not on the shooter's own quad.
            var rds = RemoteDrone.All;
            for (int i = 0; i < rds.Count; i++)
            {
                var rd = rds[i];
                if (rd == null || rd.PlayerId == shooterId) continue;
                if (RemoteProtected != null && RemoteProtected(rd.PlayerId)) continue;   // just spawned there: it flies through
                Vector3 tp = rd.transform.position;
                float along = Mathf.Clamp(Vector3.Dot(tp - p, step) / Mathf.Max(dist * dist, 1e-8f), 0f, 1f);
                if (best >= 0 && along * dist > hits[best].distance) continue;   // a wall comes first
                float reach = 0.2f * scale;
                if ((p + step * along - tp).sqrMagnitude > reach * reach) continue;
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
            Animate(dt);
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
            LeaveSmoke();
            Destroy(gameObject);
        }

        /// <summary>The smoke trail stays in the air a moment after the rocket is gone.</summary>
        void LeaveSmoke()
        {
            if (smokeTrail == null) return;
            smokeTrail.transform.SetParent(null, true);
            smokeTrail.emitting = false;
            Destroy(smokeTrail.gameObject, smokeTrail.time + 0.1f);
        }

        void Explode(Vector3 at, Vector3 normal)
        {
            if (gone) return;
            gone = true;
            LeaveSmoke();
            Explosion.Spawn(at + normal * 0.02f * scale, heavy ? scale * 2.8f : scale * 0.25f, heavy);   // a rocket: as big as its blast
            Sound(ref boomClip, true, at, heavy ? volume : volume * 0.25f, scale, heavy ? 0.85f : 2.2f);
            // debris and anything else loose gets blown away; your own quad (the only one with a rigidbody here) takes damage:
            // a shot only where it hits, a charged rocket over its whole blast - your own included
            float radius = (heavy ? BlastRadius : 0.3f) * scale;
            int damage = 0;
            foreach (var c in Physics.OverlapSphere(at, radius, Layers.WorldMask, QueryTriggerInteraction.Ignore))
            {
                if (heavy) c.GetComponent<Barrier>()?.Shatter();
                var rb = c.attachedRigidbody;
                if (rb != null && rb.GetComponent<DroneController>() != null)
                {
                    if (rb.GetComponent<DroneController>().Protected) continue;   // spawn protection: no damage, no shove
                    if (!heavy) { if (shooterId >= 0) damage = ShotDamage; continue; }   // your own shot never hurts you
                    float d = Mathf.Clamp01(Vector3.Distance(at, rb.worldCenterOfMass) / radius);
                    damage = Mathf.Max(damage, Mathf.RoundToInt(RocketDamage * (1f - d * d)));
                    rb.AddExplosionForce(3f * scale + 1f, at, radius, 0.2f, ForceMode.VelocityChange);   // the blast shoves you, too
                    continue;
                }
                if (rb == null || rb.isKinematic) continue;
                rb.AddExplosionForce((heavy ? 10f * scale + 2f : 1.5f * scale + 0.5f), at, radius, 0.3f, ForceMode.VelocityChange);
            }
            if (damage > 0) HitLocalQuad?.Invoke(shooterId, damage);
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

    /// <summary>Fireball + flash light + smoke puff, gone after a second. Big (a charged rocket): several fireballs,
    /// a fast shock ring and a larger, longer smoke cloud.</summary>
    public class Explosion : MonoBehaviour
    {
        float t, scale, life;
        bool big;
        Transform fire, smoke, ring;
        Transform[] balls;
        Vector3[] ballDir;
        Light flash;

        public static void Spawn(Vector3 at, float scale, bool big = false)
        {
            var go = new GameObject("Explosion");
            go.transform.position = at;
            var e = go.AddComponent<Explosion>();
            e.scale = scale; e.big = big; e.life = big ? 1.8f : 1f;
            var hot = MaterialLib.AdditiveColor(new Color(1f, 0.6f, 0.2f, 1f));
            e.fire = Prims.Make(PrimitiveType.Sphere, go.transform, Vector3.zero, Vector3.zero, hot).transform;
            e.smoke = Prims.Make(PrimitiveType.Sphere, go.transform, Vector3.zero, Vector3.zero,
                MaterialLib.TransparentColor(new Color(0.22f, 0.21f, 0.2f, 0.5f))).transform;
            if (big)
            {
                e.balls = new Transform[5]; e.ballDir = new Vector3[5];
                var warm = MaterialLib.AdditiveColor(new Color(1f, 0.42f, 0.1f, 1f));
                for (int i = 0; i < e.balls.Length; i++)
                {
                    e.balls[i] = Prims.Make(PrimitiveType.Sphere, go.transform, Vector3.zero, Vector3.zero, warm).transform;
                    e.ballDir[i] = Random.onUnitSphere * Random.Range(0.25f, 0.5f);
                }
                e.ring = Prims.Make(PrimitiveType.Sphere, go.transform, Vector3.zero, Vector3.zero,
                    MaterialLib.AdditiveColor(new Color(1f, 0.85f, 0.6f, 0.6f))).transform;
            }
            Prims.SetShadows(go, false, false);
            if (!big) return;   // a shot's spark needs no real light: with many players shooting, lights cost the most
            e.flash = go.AddComponent<Light>();
            e.flash.type = LightType.Point;
            e.flash.color = new Color(1f, 0.65f, 0.3f);
            e.flash.range = 7f * scale;
            e.flash.intensity = 8f;
        }

        void Update()
        {
            t += Time.deltaTime;
            float f = Mathf.Clamp01(t / 0.25f);
            fire.localScale = Vector3.one * (0.9f * scale * Mathf.Sqrt(f)) * (t < 0.25f ? 1f : Mathf.Max(0f, 1f - (t - 0.25f) / 0.2f));
            float sm = big ? 1.6f : 1.2f;
            smoke.localScale = Vector3.one * (sm * scale * Mathf.Clamp01(t / (big ? 1.2f : 0.9f))) * (t < life - 0.4f ? 1f : Mathf.Max(0f, (life - t) / 0.4f));
            smoke.localPosition = Vector3.up * 0.3f * scale * t;
            if (big)
            {
                for (int i = 0; i < balls.Length; i++)
                {
                    balls[i].localPosition = ballDir[i] * scale * Mathf.Sqrt(Mathf.Clamp01(t / 0.35f));
                    balls[i].localScale = Vector3.one * 0.45f * scale * Mathf.Sin(Mathf.Clamp01(t / 0.5f) * Mathf.PI);
                }
                float r = Mathf.Clamp01(t / 0.18f);   // a quick flat shock ring
                ring.localScale = r >= 1f ? Vector3.zero : new Vector3(2.2f, 0.06f, 2.2f) * scale * r;
            }
            if (flash) flash.intensity = Mathf.Max(0f, 8f * (1f - t / 0.35f));
            if (t > life) Destroy(gameObject);
        }
    }
}

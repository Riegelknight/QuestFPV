using System;
using FPVSim.Core;
using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Local quad: FlightController (pilot command -> setpoints) + QuadPhysics (direct rate following,
    /// thrust, drag) integrated in sub-steps; PhysX handles contacts. Health / crash on impacts.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class DroneController : MonoBehaviour
    {
        public QuadPreset Preset { get; private set; }
        public QuadPhysics Physics { get; private set; }
        public FlightController FC { get; private set; }
        public Rigidbody Body { get; private set; }
        public DroneVisual Visual { get; private set; }
        public Transform CameraMount { get; private set; }
        public InputRouter input;
        public AppSettings settings;

        public bool Crashed { get; private set; }
        public float LastImpact { get; private set; }
        public event Action<float> Impact;
        public uint Tick { get; private set; }
        public readonly DroneHealth Health = new DroneHealth();
        public bool Destroyed => Health.Destroyed;
        /// <summary>The quad broke apart (impact too hard).</summary>
        public event Action Broke;
        Vector3 lastVel, lastAngVel;

        Vector3 spawnPos; Quaternion spawnRot = Quaternion.identity;
        float crashTimer;
        float gravityScale = 1f;
        RcCommand latest;
        SphereCollider bodyCol;
        float uptiltOffset;

        /// <summary>Ground speed measured from the actual movement (smoothed), not from a velocity value.</summary>
        public float SpeedKmh { get; private set; }
        Vector3 lastPos; bool haveLastPos;
        public float Altitude => transform.position.y - spawnPos.y;

        public static DroneController Spawn(QuadPreset preset, InputRouter input, AppSettings s)
        {
            var go = new GameObject("Drone");
            go.SetActive(false);
            var rb = go.AddComponent<Rigidbody>();
            var d = go.AddComponent<DroneController>();
            d.input = input; d.settings = s;
            d.Body = rb;
            d.Physics = new QuadPhysics(preset);
            d.FC = new FlightController();
            d.ApplyPreset(preset);
            go.SetActive(true);
            return d;
        }

        public void ApplyPreset(QuadPreset preset)
        {
            Preset = preset;
            Physics.SetPreset(preset);
            FC.Configure(preset);
            ApplyTuning();

            var rb = Body;
            rb.mass = preset.mass;
            rb.useGravity = false;   // gravity is integrated in the flight sub-steps
            rb.linearDamping = 0f;
            rb.angularDamping = 0f;
            rb.maxAngularVelocity = 150f;
            rb.maxDepenetrationVelocity = 3f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            if (bodyCol == null) bodyCol = gameObject.AddComponent<SphereCollider>();
            bodyCol.radius = preset.colliderRadius;
            bodyCol.center = Vector3.zero;
            // box for the frame plate gives nicer ground contact than a sphere
            var box = GetComponent<BoxCollider>();
            if (box == null) box = gameObject.AddComponent<BoxCollider>();
            // the hitbox follows the model: its underside is the lowest part (whoop battery / 5" landing pads), so the
            // quad stands on the launch pad and a hand can touch it from below; the whoop box covers the ducts
            bool whoop = preset.id == "whoop65";
            float bottom = BottomOf(preset), top = whoop ? 0.022f : 0.035f;
            box.size = whoop ? new Vector3(0.086f, top - bottom, 0.086f)
                             : new Vector3(preset.motorHalfX * 2.4f, top - bottom, preset.motorHalfZ * 2.6f);
            box.center = new Vector3(0f, (top + bottom) * 0.5f, 0f);
            bodyCol.radius = whoop ? preset.colliderRadius * 0.55f : 0.04f;
            bodyCol.center = new Vector3(0f, bottom + bodyCol.radius, 0f);

            var pm = new PhysicsMaterial("quad") { bounciness = 0.25f, dynamicFriction = 0.5f, staticFriction = 0.6f,
                bounceCombine = PhysicsMaterialCombine.Maximum, frictionCombine = PhysicsMaterialCombine.Average };
            bodyCol.sharedMaterial = pm; box.sharedMaterial = pm;

            // inertia must be set after colliders (Unity recomputes it when colliders change)
            rb.inertiaTensor = preset.inertia;
            rb.inertiaTensorRotation = Quaternion.identity;
            rb.centerOfMass = Vector3.zero;

            if (Visual != null) Destroy(Visual.gameObject);
            Visual = DroneVisual.Build(transform, preset, false, DroneModels.VariantFor(settings, preset));

            if (CameraMount == null)
            {
                CameraMount = new GameObject("FPV Camera Mount").transform;
                CameraMount.SetParent(transform, false);
            }
            CameraMount.localPosition = preset.cameraOffset;
            SetUptiltOffset(uptiltOffset);
            Physics.ResetState();
        }

        /// <summary>Another look for the same quad (menu): only the model is rebuilt.</summary>
        public void RebuildVisual()
        {
            bool fpv = Visual != null && Visual.core != null && !Visual.core.gameObject.activeSelf;
            bool shown = Visual == null || Visual.gameObject.activeSelf;
            if (Visual != null) Destroy(Visual.gameObject);
            Visual = DroneVisual.Build(transform, Preset, false, DroneModels.VariantFor(settings, Preset));
            Visual.SetFpvView(fpv);
            Visual.gameObject.SetActive(shown);
        }

        public void ApplyTuning()
        {
            FC.rates = settings.rates;
            float mul = Mathf.Clamp(settings.rateMul, 0.3f, 3f);
            FC.rateScale = mul;   // same rates on every quad: the pilot's own rates, as on the real radio
            FC.yawScale = mul;
            gravityScale = Mathf.Clamp(settings.gravityScale, 0.5f, 1.5f);
            Physics.thrustScale = settings.thrustScale;
            // one motor inertia for everything, as on a real quad: the rotation (the motors speeding up / slowing down
            // to turn it) and the thrust follow the stick with the same lag - the stick itself is never delayed
            float motor = Mathf.Clamp(settings.motorLagMs, 5f, 80f) * 0.001f;
            Physics.response = motor;
            Physics.gripScale = Mathf.Clamp(settings.gripScale, 0f, 3f);
            Physics.motorLag = motor;
        }

        public void SetUptiltOffset(float off)
        {
            uptiltOffset = off;
            if (CameraMount != null)
                CameraMount.localRotation = Quaternion.Euler(-(Preset.cameraUptiltDeg + off), 0f, 0f);
        }

        public float CameraUptilt => Preset.cameraUptiltDeg + uptiltOffset;

        /// <summary>Stick position that hovers (inverse of the FC's idle + thr^2 throttle map).</summary>
        public float HoverThrottle
        {
            get
            {
                float frac = Preset.mass * 9.81f * gravityScale / Mathf.Max(4f * Preset.maxThrustPerMotor * Physics.thrustScale, 1e-4f);
                float idle = Preset.idleThrottle * Preset.idleThrottle;
                return FC.ThrottleFor(Mathf.Clamp01((frac - idle) / Mathf.Max(1f - idle, 1e-3f)));
            }
        }

        /// <summary>Lowest point of the model below the quad's centre (its hitbox ends there too).</summary>
        public static float BottomOf(QuadPreset p) => p.id == "whoop65" ? -0.0086f : -0.003f;

        public void SetSpawn(Vector3 p, Quaternion r) { spawnPos = p; spawnRot = r; }
        public Vector3 SpawnPosition => spawnPos;
        public Quaternion SpawnRotation => spawnRot;

        float spawnGraceUntil;

        public void Respawn()
        {
            spawnGraceUntil = Time.time + 1f;
            Body.isKinematic = false;
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
            Body.position = spawnPos;
            Body.rotation = spawnRot;
            transform.SetPositionAndRotation(spawnPos, spawnRot);
            haveLastPos = false; SpeedKmh = 0f;
            FC.ForceDisarm();
            FC.Reset();
            Physics.ResetState();
            Crashed = false;
            Health.Restore();
            if (Visual != null) Visual.gameObject.SetActive(true);
            foreach (var c in GetComponents<Collider>()) c.enabled = true;
            if (input != null && input.Motion != null) input.Motion.ForceDisarm();
            if (input != null && input.Sticks != null) input.Sticks.ForceDisarm();
            if (input != null && input.Hands != null) input.Hands.ForceDisarm();
            if (input != null && input.Rc != null) input.Rc.ForceDisarm();
            if (input != null && input.Pad != null) input.Pad.ForceDisarm();
        }

        void Update()
        {
            if (input != null) latest = input.Current;
        }

        // PhysX runs at the fixed rate (collisions only); the flight model integrates in sub-steps
        // (120 Hz x 4 = 480 Hz) and hands the result back to the rigidbody.
        public const int SubSteps = 4;

        void FixedUpdate()
        {
            float dtFixed = Time.fixedDeltaTime;
            float h = dtFixed / SubSteps;
            Tick++;
            if (Health.Destroyed) return;   // wreck: nothing flies any more until respawn

            // start from what PhysX left us (includes collision responses)
            Vector3 v = Body.linearVelocity;
            Vector3 w = Body.angularVelocity;
            Quaternion q = Body.rotation;
            float invMass = 1f / Mathf.Max(Preset.mass, 1e-4f);
            Vector3 g = UnityEngine.Physics.gravity * gravityScale;

            if (crashTimer > 0f) { crashTimer -= dtFixed; if (crashTimer <= 0f) Crashed = false; }

            for (int k = 0; k < SubSteps; k++)
            {
                Quaternion inv = Quaternion.Inverse(q);
                Vector3 wBody = inv * w;            // rad/s, Unity body axes
                Vector3 vBody = inv * v;
                FC.Step(latest, inv * Vector3.up);
                Vector3 fBody = Physics.Step(h, FC, vBody, ref wBody);
                v += (q * fBody * invMass + g) * h;
                w = q * wBody;
                float wl = w.magnitude;
                if (wl > 1e-6f) q = Quaternion.AngleAxis(wl * h * Mathf.Rad2Deg, w / wl) * q;
            }

            // speed from the real displacement of the last physics step (includes collisions)
            Vector3 bp = Body.position;
            if (haveLastPos)
            {
                float kmh = (bp - lastPos).magnitude / Mathf.Max(dtFixed, 1e-4f) * 3.6f;
                SpeedKmh = Mathf.Lerp(SpeedKmh, kmh, 0.25f);
            }
            lastPos = bp; haveLastPos = true;

            // hand the result to PhysX: it moves the body and resolves contacts
            Body.linearVelocity = v;
            Body.angularVelocity = Vector3.ClampMagnitude(w, Body.maxAngularVelocity);
            lastVel = v; lastAngVel = w;
        }



        /// <summary>Breaks the quad apart (also usable by combat: weapon kill).</summary>
        /// <param name="severity">impact / break speed: decides how far it comes apart</param>
        public void Break(Vector3 normal, float severity = 1.5f)
        {
            if (Visual == null || !Visual.gameObject.activeSelf) return;
            if (!Health.Destroyed) Health.Damage(10000f);
            bool fpv = Visual.core != null && !Visual.core.gameObject.activeSelf;   // FPV hides the centre: it breaks too
            Visual.SetFpvView(false);
            DroneDebris.Spawn(Visual, lastVel, normal, lastAngVel, severity, Preset.mass);
            Visual.SetFpvView(fpv);
            Visual.gameObject.SetActive(false);
            foreach (var c in GetComponents<Collider>()) c.enabled = false;
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
            Body.isKinematic = true;
            FC.ForceDisarm();
            Physics.ResetState();
            Haptics.Pulse(1f, 0.35f);
            Broke?.Invoke();
        }

        void OnCollisionEnter(Collision c)
        {
            float imp = c.impulse.magnitude / Mathf.Max(Preset.mass, 1e-3f); // m/s velocity change
            // hands and head: unarmed = a toy, the quad only bounces (no damage, no crash flag)
            if (!FC.Armed && c.collider.GetComponent<BodyPart>() != null) return;
            // no damage while the quad is not armed (it stands on / falls off its pad), in the first second after a
            // respawn (spawned into something: it is pushed out, not broken) and from its own wreckage. Without this a
            // pad inside a voxel, a hand or a pile of debris broke every new quad at once, endlessly.
            bool harmless = !FC.Armed || Time.time < spawnGraceUntil || c.collider.GetComponentInParent<DroneDebris>() != null;
            LastImpact = imp;
            float crashThreshold = Preset.id == "whoop65" ? 4f : 9f;
            if (imp > crashThreshold && FC.Armed) { Crashed = true; crashTimer = 0.5f; }
            Impact?.Invoke(imp);
            if (Health.Destroyed) return;
            Haptics.Pulse(imp / 12f, 0.06f + Mathf.Clamp01(imp / 12f) * 0.12f);
            if (settings != null && !harmless)   // light hits cost health, a hard one destroys the quad at once
            {
                float br = CrashModel.BreakSpeed(Preset.id, settings.crashToughness);
                float dmg = CrashModel.ImpactDamage(imp, br);
                if (dmg > 0f) Health.Damage(dmg);
                if (Health.Destroyed)
                {
                    Vector3 n = c.contactCount > 0 ? c.GetContact(0).normal : -lastVel.normalized;
                    Break(n, imp / Mathf.Max(br, 0.1f));
                }
            }
        }
    }
}

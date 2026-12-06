using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Procedural quad sound, synthesised on the audio thread and spatialised on the quad:
    ///  - four motor tones (blade-pass frequency + harmonics + the slower motor rotation), slightly
    ///    detuned against each other and split apart while the quad rotates - that beating is what
    ///    makes a real quad sound alive instead of like one buzzing saw wave;
    ///  - a low-pass that opens with throttle (dull at idle, bright when punching out);
    ///  - prop "whoosh" (band-passed noise) with thrust and wind noise with speed;
    ///  - a short noise burst on impacts.
    /// All parameters glide per sample (no zipper noise), output is soft-clipped (no crackle).
    /// Other players' quads get the same sound, quieter, driven by their speed (their motors are not sent).
    /// </summary>
    public class DroneAudio : MonoBehaviour
    {
        public DroneController drone;
        public float volume = 0.7f;
        public float bladeCount = 3f;
        /// <summary>The game's volume setting (other players' quads follow it too).</summary>
        public static float Master = 0.7f;
        const float RemoteVolume = 0.6f;   // others a little quieter than your own quad
        // another player's quad: no simulation here, so speed (km/h) and a model's top speed drive the sound
        float remoteMaxRpm, remoteTopKmh;
        public float RemoteSpeedKmh;

        static readonly float[] Detune = { 1.000f, 1.013f, 0.989f, 1.022f };
        static readonly float[] SplitSign = { 1f, -1f, -0.6f, 0.6f };
        const int TableSize = 2048;
        static float[] sine;

        // targets (main thread) and current values (audio thread)
        readonly float[] tFreq = new float[4], cFreq = new float[4];
        readonly double[] phase = new double[4], phaseRot = new double[4];
        volatile float tTone, tNoise, tWind, tCut;
        float cTone, cNoise, cWind, cCut = 0.05f;
        float impactAmp;
        float sampleRate = 48000f;
        uint rng = 22222;
        float toneLp, toneLp2, n1, n2, wLp;

        public static DroneAudio Attach(DroneController d)
        {
            var a = Create(d.gameObject, d.Preset);
            a.drone = d;
            d.Impact += a.OnImpact;
            return a;
        }

        /// <summary>Another player's quad (shown, not simulated): its sound from where it flies.</summary>
        public static DroneAudio AttachRemote(GameObject go, Core.QuadPreset p)
        {
            var a = go.GetComponent<DroneAudio>() ?? Create(go, p);
            a.SetPreset(p);
            return a;
        }

        public void SetPreset(Core.QuadPreset p)
        {
            bool whoop = p.id == "whoop65";
            bladeCount = whoop ? 4f : 3f;
            remoteMaxRpm = p.maxRpm;
            remoteTopKmh = whoop ? 55f : 135f;
            var src = GetComponent<AudioSource>();
            if (src) src.minDistance = whoop ? 0.4f : 2f;
        }

        static DroneAudio Create(GameObject go, Core.QuadPreset p)
        {
            var src = go.GetComponent<AudioSource>();
            if (src == null) src = go.AddComponent<AudioSource>();
            src.playOnAwake = true;
            src.loop = true;
            src.spatialBlend = 1f;
            src.dopplerLevel = 0.6f;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.maxDistance = 300f;
            var a = go.AddComponent<DroneAudio>();
            a.SetPreset(p);
            int sr = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            a.sampleRate = sr;
            if (sine == null)
            {
                sine = new float[TableSize + 1];
                for (int i = 0; i <= TableSize; i++) sine[i] = Mathf.Sin(2f * Mathf.PI * i / TableSize);
            }
            // streaming mono clip: synthesised in the PCM callback, spatialised by the AudioSource
            src.clip = AudioClip.Create("QuadMotors", sr, 1, sr, true, a.OnPcmRead);
            src.Play();
            return a;
        }

        void OnImpact(float v) { impactAmp = Mathf.Max(impactAmp, Mathf.Clamp01(v / 10f) * volume); }

        void Update()
        {
            if (drone == null) { UpdateRemote(); return; }
            if (drone.Physics == null) return;
            float maxRpm = Mathf.Max(drone.Preset.maxRpm, 1f);
            float rpm = drone.Physics.AverageRpm;
            float n = Mathf.Clamp01(rpm / maxRpm);
            // rotating = motors work against each other: their pitches drift apart
            float split = drone.FC != null ? Mathf.Clamp01(drone.FC.SetpointDeg.magnitude / 900f) * 0.07f : 0f;
            float paused = Time.timeScale <= 0f ? 0f : 1f;   // menu open: silence
            for (int i = 0; i < 4; i++)
                tFreq[i] = rpm / 60f * bladeCount * Detune[i] * (1f + split * SplitSign[i]);
            tTone = rpm > 1f ? (0.05f + 0.13f * n) * volume * paused : 0f;
            tNoise = n * n * 0.10f * volume * paused;
            float sp = Mathf.Clamp01(drone.SpeedKmh / 140f);
            tWind = sp * sp * 0.08f * volume * paused;
            tCut = Mathf.Lerp(0.06f, 0.5f, Mathf.Sqrt(n));
        }

        void UpdateRemote()
        {
            // no motor data from the others: about hover at rest, rising with speed
            float sp = Mathf.Clamp01(RemoteSpeedKmh / Mathf.Max(remoteTopKmh, 1f));
            float n = 0.4f + 0.55f * sp;
            float rpm = n * remoteMaxRpm, v = Master * RemoteVolume;
            for (int i = 0; i < 4; i++) tFreq[i] = rpm / 60f * bladeCount * Detune[i];
            tTone = (0.05f + 0.13f * n) * v;
            tNoise = n * n * 0.10f * v;
            tWind = sp * sp * 0.08f * v;
            tCut = Mathf.Lerp(0.06f, 0.5f, Mathf.Sqrt(n));
        }

        static float Sin(double p)
        {
            float f = (float)(p - System.Math.Floor(p)) * TableSize;
            int i = (int)f;
            // float rounding can land exactly on TableSize, NaN phases on int.MinValue
            if ((uint)i >= TableSize) { i = 0; f = 0f; }
            return sine[i] + (sine[i + 1] - sine[i]) * (f - i);
        }

        void OnPcmRead(float[] data)
        {
            if (sine == null) { System.Array.Clear(data, 0, data.Length); return; }
            float invSr = 1f / sampleRate;
            float invBlades = 1f / Mathf.Max(bladeCount, 1f);
            for (int s = 0; s < data.Length; s++)
            {
                // parameter glides (~20 ms)
                cTone += (tTone - cTone) * 0.0012f;
                cNoise += (tNoise - cNoise) * 0.0012f;
                cWind += (tWind - cWind) * 0.0008f;
                cCut += (tCut - cCut) * 0.001f;

                float tone = 0f;
                if (cTone > 1e-5f)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        cFreq[i] += (tFreq[i] - cFreq[i]) * 0.003f;
                        phase[i] += cFreq[i] * invSr;
                        phaseRot[i] += cFreq[i] * invBlades * invSr;
                        if (phase[i] > 1e6) phase[i] -= System.Math.Floor(phase[i]);
                        if (phaseRot[i] > 1e6) phaseRot[i] -= System.Math.Floor(phaseRot[i]);
                        double p = phase[i];
                        tone += Sin(p) * 0.55f + Sin(p * 2.0) * 0.25f + Sin(p * 3.0) * 0.12f
                              + Sin(phaseRot[i]) * 0.22f;
                    }
                    tone *= 0.25f * cTone;
                }
                // throttle-dependent two-pole low-pass on the motor tones
                toneLp += (tone - toneLp) * cCut;
                toneLp2 += (toneLp - toneLp2) * cCut;

                rng = rng * 1664525u + 1013904223u;
                float white = ((rng >> 9) / 4194304f) - 1f;
                // prop whoosh: crude band-pass (difference of two low-passes)
                n1 += (white - n1) * 0.35f;
                n2 += (n1 - n2) * 0.04f;
                // wind: dark rumble
                wLp += (white - wLp) * 0.015f;

                float v = toneLp2 * 1.6f + (n1 - n2) * cNoise + wLp * cWind * 4f + white * impactAmp * 0.5f;
                impactAmp *= 0.9992f;
                // soft clip
                v = v / (1f + Mathf.Abs(v));
                data[s] = v;
            }
        }
    }
}

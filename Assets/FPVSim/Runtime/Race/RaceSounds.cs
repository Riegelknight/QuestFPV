using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Short synthesized beeps (no audio assets): gate passed, lap / best lap, crash. Every good
    /// racing sim gives this acoustic feedback, so the eyes can stay on the line.
    /// </summary>
    public class RaceSounds : MonoBehaviour
    {
        AudioSource src;
        AudioClip gate, lap, best, crash;
        public float volume = 0.7f;

        public static RaceSounds Create()
        {
            var go = new GameObject("Race Sounds");
            var r = go.AddComponent<RaceSounds>();
            r.src = go.AddComponent<AudioSource>();
            r.src.spatialBlend = 0f;
            r.src.playOnAwake = false;
            r.gate = Tone("gate", new[] { 1320f }, 0.07f);
            r.lap = Tone("lap", new[] { 880f, 1320f }, 0.09f);
            r.best = Tone("best", new[] { 880f, 1175f, 1760f }, 0.1f);
            r.crash = Noise("crash", 0.35f);
            return r;
        }

        public void Gate() { Play(gate, 0.5f); }
        public void Lap(bool isBest) { Play(isBest ? best : lap, 0.7f); }
        public void Crash() { Play(crash, 0.8f); }

        void Play(AudioClip c, float v) { if (c != null && volume > 0f) src.PlayOneShot(c, v * volume); }

        static AudioClip Tone(string name, float[] notes, float noteLen)
        {
            int sr = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            int per = Mathf.RoundToInt(sr * noteLen);
            var data = new float[per * notes.Length];
            for (int n = 0; n < notes.Length; n++)
                for (int i = 0; i < per; i++)
                {
                    float t = i / (float)sr;
                    float env = Mathf.Min(1f, i / (sr * 0.004f)) * Mathf.Clamp01(1f - i / (float)per);
                    data[n * per + i] = Mathf.Sin(2f * Mathf.PI * notes[n] * t) * env * 0.5f;
                }
            var clip = AudioClip.Create(name, data.Length, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        static AudioClip Noise(string name, float len)
        {
            int sr = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            int n = Mathf.RoundToInt(sr * len);
            var data = new float[n];
            uint rng = 12345;
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                rng = rng * 1664525u + 1013904223u;
                float w = ((rng >> 9) / 4194304f) - 1f;
                lp += (w - lp) * 0.2f;
                float env = Mathf.Exp(-i / (sr * 0.08f));
                data[i] = lp * env * 0.9f;
            }
            var clip = AudioClip.Create(name, n, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}

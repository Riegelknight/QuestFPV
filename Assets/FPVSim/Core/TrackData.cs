using System;
using System.Collections.Generic;
using UnityEngine;

namespace FPVSim.Core
{
    [Serializable]
    public class GateData
    {
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public float size = 1.5f;     // inner opening in metres
        public int kind;              // 0 = square gate, 1 = flag/pole (future)
    }

    /// <summary>
    /// A track in one world. Gates are placed freely (no order); the first flight through all of them
    /// defines the course as the exact sequence flown (a gate may come up more than once).
    /// Normal: launch pad -> course -> last step = finish. Endless: back through the first gate closes
    /// the loop, step 0 = start/finish line. Spawn = the launch pad.
    /// </summary>
    [Serializable]
    public class TrackData
    {
        public string name = "";              // "" = the working track (not saved under a name)
        public string environment = "room";   // world id: room, city, jungle, arena
        public List<GateData> gates = new List<GateData>();
        public Vector3 spawnPosition;
        public Quaternion spawnRotation = Quaternion.identity;
        public int kind;                      // 0 = not learned yet, 1 = normal, 2 = endless
        public List<int> course = new List<int>();     // gate index per step, flight order
        public List<int> courseDir = new List<int>();  // +1 / -1: direction through the gate at that step
        public bool padPlaced;                // false: the game puts the pad in front of you (room: chest height)

        public string ToJson() { return JsonUtility.ToJson(this, true); }
        public static TrackData FromJson(string json) { return JsonUtility.FromJson<TrackData>(json); }
    }

    [Serializable]
    public struct GhostFrame
    {
        public float t;
        public Vector3 p;
        public Quaternion r;
    }

    /// <summary>Recorded lap (pose samples, interpolated on playback).</summary>
    [Serializable]
    public class GhostRecording
    {
        public string trackName;
        public string quadId;
        public float lapTime;
        /// <summary>Time since the lap start at gate 1..n-1 (live split deltas).</summary>
        public List<float> splits = new List<float>();
        public List<GhostFrame> frames = new List<GhostFrame>();


        public void Add(float t, Vector3 p, Quaternion r)
        {
            frames.Add(new GhostFrame { t = t, p = p, r = r });
        }

        public bool Sample(float t, out Vector3 p, out Quaternion r)
        {
            p = Vector3.zero; r = Quaternion.identity;
            int n = frames.Count;
            if (n == 0) return false;
            if (t <= frames[0].t) { p = frames[0].p; r = frames[0].r; return true; }
            if (t >= frames[n - 1].t) { p = frames[n - 1].p; r = frames[n - 1].r; return false; }
            int lo = 0, hi = n - 1;
            while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (frames[mid].t <= t) lo = mid; else hi = mid; }
            var a = frames[lo]; var b = frames[hi];
            float u = (t - a.t) / Mathf.Max(b.t - a.t, 1e-5f);
            p = Vector3.LerpUnclamped(a.p, b.p, u);
            r = Quaternion.Slerp(a.r, b.r, u);
            return true;
        }
    }
}

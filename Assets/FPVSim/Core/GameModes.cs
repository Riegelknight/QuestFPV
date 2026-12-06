using System;
using System.Collections.Generic;

namespace FPVSim.Core
{
    /// <summary>What the race rules react to (local; a later multiplayer layer can feed the same events).</summary>
    public enum RaceEventType : byte { GatePassed = 1, RunStart = 5 }

    public struct RaceEvent
    {
        public RaceEventType type;
        public int playerId;
        public int targetId;   // step index
        public double time;
    }

    public class LapResult
    {
        public int playerId;
        public int lap;
        public float lapTime;
        public bool isBest;
    }

    /// <summary>
    /// Time trial on a course = sequence of steps (a gate may appear several times).
    /// Normal: the run starts with RunStart (take-off) and ends at the last step.
    /// Endless: a lap starts and ends at step 0; passing step 0 mid-lap restarts the lap.
    /// GatePassed.targetId = step index.
    /// </summary>
    public class RaceMode
    {
        public const int Normal = 1, Endless = 2;

        public int kind;
        public int steps;

        public class PlayerProgress
        {
            public int nextStep;
            public bool lapRunning;
            public bool done;              // normal: finish reached, waiting for a reset
            public double lapStart;
            public int lap;                // completed laps
            public float bestLap = float.MaxValue;
            public float lastLap;
            public List<float> splits = new List<float>();
        }

        readonly Dictionary<int, PlayerProgress> players = new Dictionary<int, PlayerProgress>();
        double now;

        public event Action<LapResult> LapCompleted;
        public event Action<int, int> StepPassed;      // player, step
        public event Action<int> LapStarted;

        public PlayerProgress Get(int id)
        {
            if (!players.TryGetValue(id, out var p)) { p = new PlayerProgress(); players[id] = p; }
            return p;
        }

        public void Begin(double time) { now = time; players.Clear(); }

        public float CurrentLapTime(int id)
        {
            var p = Get(id);
            return p.lapRunning ? (float)(now - p.lapStart) : 0f;
        }

        public void Tick(double time) { now = time; }

        void StartLap(PlayerProgress p, int id, double t, int next)
        {
            p.lapRunning = true;
            p.done = false;
            p.lapStart = t;
            p.nextStep = next;
            p.splits.Clear();
            LapStarted?.Invoke(id);
        }

        void FinishLap(PlayerProgress p, int id, double t)
        {
            float lt = (float)(t - p.lapStart);
            p.lap++;
            p.lastLap = lt;
            bool best = lt < p.bestLap;
            if (best) p.bestLap = lt;
            LapCompleted?.Invoke(new LapResult { playerId = id, lap = p.lap, lapTime = lt, isBest = best });
        }

        public void HandleEvent(RaceEvent e)
        {
            if (kind == 0 || steps <= 0) return;
            var p = Get(e.playerId);
            if (e.type == RaceEventType.RunStart)
            {
                if (kind == Normal && !p.lapRunning && !p.done) StartLap(p, e.playerId, e.time, 0);
                return;
            }
            if (e.type != RaceEventType.GatePassed) return;
            int s = e.targetId;
            if (kind == Normal)
            {
                if (!p.lapRunning || s != p.nextStep) return;
                p.splits.Add((float)(e.time - p.lapStart));
                StepPassed?.Invoke(e.playerId, s);
                if (s == steps - 1) { FinishLap(p, e.playerId, e.time); p.lapRunning = false; p.done = true; }
                else p.nextStep++;
                return;
            }
            // endless
            if (s == 0)
            {
                if (p.lapRunning && p.nextStep == 0) FinishLap(p, e.playerId, e.time);
                StartLap(p, e.playerId, e.time, steps > 1 ? 1 : 0);
                StepPassed?.Invoke(e.playerId, 0);
                return;
            }
            if (p.lapRunning && s == p.nextStep)
            {
                p.splits.Add((float)(e.time - p.lapStart));
                p.nextStep = (s + 1) % steps;
                StepPassed?.Invoke(e.playerId, s);
            }
        }
    }
}

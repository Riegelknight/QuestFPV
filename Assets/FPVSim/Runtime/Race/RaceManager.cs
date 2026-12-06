using System.Collections.Generic;
using FPVSim.Core;
using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Track of the current world: gates, launch pad, timing, ghost.
    ///
    /// Learning run (course unknown): starts at take-off, every gate pass (any direction, repeats allowed)
    /// is recorded. Once every gate has been flown:
    ///  - back through the very first gate in the same direction (2+ gates) -> ENDLESS course: the passes
    ///    before it are the lap, step 0 = start/finish, the lap time runs from the first gate;
    ///  - a reset instead -> NORMAL course: all passes up to the reset, the last one is the finish,
    ///    the time runs from take-off.
    /// The learning run is lap 1 (time + ghost). Any gate change makes it a new, unlearned track.
    /// </summary>
    [DefaultExecutionOrder(60)]   // after the quad's physics step of this frame
    public class RaceManager : MonoBehaviour
    {
        public DroneController drone;
        public AppSettings settings;
        /// <summary>Race events are handled in Update (after the physics step that produced them).</summary>
        readonly System.Collections.Generic.Queue<RaceEvent> pending = new System.Collections.Generic.Queue<RaceEvent>();
        public readonly RaceMode mode = new RaceMode();

        public TrackData Track { get; private set; }
        public readonly List<Gate> gates = new List<Gate>();
        Transform gateRoot;

        struct Pass { public int gate, dir; public float t; }
        readonly List<Pass> passes = new List<Pass>();
        double runStart;                   // take-off of the current learning run / normal run
        bool learning, waitTakeoff, announcedAll;

        GhostRecording recording, best;
        double recordStart;
        bool recordingActive;
        float recordAccum;
        Transform ghostRoot;
        DroneVisual ghostVisual;

        Vector3 prevPos;
        bool havePrev;

        public string LastMessage { get; private set; } = "";
        public Color MessageColor { get; private set; } = new Color(1f, 0.85f, 0.2f);
        public float MessageTime { get; private set; }
        static readonly Color Yellow = new Color(1f, 0.85f, 0.2f);
        static readonly Color Faster = new Color(0.3f, 1f, 0.4f);
        static readonly Color Slower = new Color(1f, 0.35f, 0.3f);
        public readonly List<float> SessionLaps = new List<float>();
        public const int LocalId = 0;   // single player
        public RaceSounds sounds;

        public bool Finished => Track != null && Track.kind != 0 && Track.course.Count > 0 && gates.Count > 0;
        public bool Endless => Finished && Track.kind == RaceMode.Endless;
        public bool Saved => Track != null && !string.IsNullOrEmpty(Track.name);
        /// <summary>Leaving now would lose a finished or just fully flown track: ask before switching.</summary>
        public bool UnsavedFinished => (Finished && !Saved) || (learning && AllGatesFlown());
        public float BestLap => best != null ? best.lapTime : 0f;
        public RaceMode.PlayerProgress Progress => mode.Get(LocalId);
        public float CurrentLapTime => learning
            ? (AllGatesFlown() && passes.Count > 0 ? passes[passes.Count - 1].t : (float)(Time.timeAsDouble - runStart))
            : mode.CurrentLapTime(LocalId);
        public event System.Action Changed;

        public void Init(DroneController d, AppSettings s)
        {
            drone = d; settings = s;
            sounds = RaceSounds.Create();
            sounds.volume = s.volume;
            mode.LapCompleted += r => { if (r.playerId == LocalId) HandleLap(r, mode.Get(LocalId).splits, false); };
            mode.LapStarted += id => { if (id == LocalId) StartRecording(); };
            mode.StepPassed += (id, step) =>
            {
                if (id != LocalId) return;
                RefreshGateStates();
                ShowSplitDelta();
                if (!(Endless && step == 0) && !(Track.kind == RaceMode.Normal && step == Track.course.Count - 1)) sounds.Gate();
            };
            mode.Begin(Time.timeAsDouble);
        }

        // ------------------------------------------------------------------ loading
        public void LoadTrack(TrackData t)
        {
            Track = t;
            if (t.course == null) t.course = new List<int>();
            if (t.courseDir == null) t.courseDir = new List<int>();
            if (gateRoot != null) Destroy(gateRoot.gameObject);
            gateRoot = new GameObject("Track").transform;
            gates.Clear();
            for (int i = 0; i < t.gates.Count; i++) gates.Add(Gate.Create(gateRoot, t.gates[i], i));
            if (!CourseValid(t)) { t.kind = 0; t.course.Clear(); t.courseDir.Clear(); }
            best = settings.ghost ? TrackStore.LoadGhost(t, drone.Preset.id) : null;
            EnsureGhostVisual();
            if (drone != null) drone.SetSpawn(t.spawnPosition, t.spawnRotation);
            ResetRace();
        }

        bool CourseValid(TrackData t)
        {
            if (t.kind == 0 || t.course.Count == 0 || t.course.Count != t.courseDir.Count) return false;
            foreach (int g in t.course) if (g < 0 || g >= t.gates.Count) return false;
            return t.kind != RaceMode.Endless || t.gates.Count >= 2;
        }

        public void SetVisible(bool v)
        {
            if (gateRoot) gateRoot.gameObject.SetActive(v);
            if (!v && ghostRoot) ghostRoot.gameObject.SetActive(false);
        }

        /// <summary>Back to the pad: the next take-off starts a learning run (or a normal run).</summary>
        public void ResetRace()
        {
            mode.kind = Finished ? Track.kind : 0;
            mode.steps = Finished ? Track.course.Count : 0;
            mode.Begin(Time.timeAsDouble);
            learning = false;
            waitTakeoff = true;
            announcedAll = false;
            passes.Clear();
            recordingActive = false;
            havePrev = false;
            RefreshGateStates();
        }

        /// <summary>The course changed in flight: this run no longer counts, nothing is timed until the next reset.</summary>
        public void AbortRun()
        {
            waitTakeoff = false;
            learning = false;
            recordingActive = false;
            passes.Clear();
            havePrev = false;
            mode.Begin(Time.timeAsDouble);
            RefreshGateStates();
        }

        /// <summary>Called by a pilot reset (button, gesture or respawn) before ResetRace: closes a normal course.</summary>
        public void OnPilotReset()
        {
            if (!Finished && learning && AllGatesFlown()) FinishNormal();
        }

        // ------------------------------------------------------------------ editing (TrackBuilder)
        public Gate AddGate(GateData d)
        {
            Track.gates.Add(d);
            var g = Gate.Create(gateRoot, d, gates.Count);
            gates.Add(g);
            MarkChanged();
            return g;
        }

        public void RemoveGate(Gate g)
        {
            int i = gates.IndexOf(g);
            if (i < 0) return;
            gates.RemoveAt(i);
            Track.gates.RemoveAt(i);
            Destroy(g.gameObject);
            for (int k = 0; k < gates.Count; k++) gates[k].index = k;
            MarkChanged();
        }

        public void GateMoved(Gate g) { g.SyncData(); MarkChanged(); }

        /// <summary>The course stays; a normal course starts at the pad, so its old ghost no longer fits.</summary>
        public void PadMoved(Vector3 pos, Quaternion rot)
        {
            Track.spawnPosition = pos;
            Track.spawnRotation = rot;
            Track.padPlaced = true;
            drone.SetSpawn(pos, rot);
            if (Finished && Track.kind == RaceMode.Normal && best != null)
            {
                TrackStore.DeleteGhost(Track, drone.Preset.id);
                best = null;
            }
            TrackStore.SaveCurrent(Track);
            Changed?.Invoke();
        }

        void MarkChanged()
        {
            foreach (var g in gates) g.SyncData();
            if (Finished || Saved) Flash("Neue Strecke");
            Track.kind = 0;
            Track.course.Clear();
            Track.courseDir.Clear();
            Track.name = "";   // first: the ghost below is the working track's, a saved track keeps its own
            TrackStore.DeleteGhost(Track, drone.Preset.id);
            best = null;
            EnsureGhostVisual();
            ResetRace();
            TrackStore.SaveCurrent(Track);
            Changed?.Invoke();
        }

        // ------------------------------------------------------------------ saving
        public bool HasTrack => Track != null && gates.Count > 0;

        /// <summary>The open track was deleted from the list: it stays, without a name (can be saved again).</summary>
        public void ForgetName()
        {
            if (Track == null) return;
            Track.name = "";
            TrackStore.SaveCurrent(Track);
            Changed?.Invoke();
        }

        public string SaveAs(string name)
        {
            if (!HasTrack) return null;
            foreach (var g in gates) g.SyncData();
            var src = TrackData.FromJson(Track.ToJson());   // keeps the current name: its ghost is the one to copy
            string saved = TrackStore.SaveAs(Track, name);
            Track.name = saved;
            TrackStore.CopyGhost(src, Track, drone.Preset.id);
            TrackStore.SaveCurrent(Track);
            Flash(saved + " gespeichert", Faster);
            Changed?.Invoke();
            return saved;
        }

        // ------------------------------------------------------------------ flying
        /// <summary>Every frame, right after the quad moved (the physics runs once per frame): gates and timing.</summary>
        void CheckGates()
        {
            if (drone == null || gates.Count == 0 || Time.deltaTime <= 0f) return;   // paused (menu): nothing flies
            double now = Time.timeAsDouble;

            if (waitTakeoff && drone.FC.Armed && !drone.Destroyed && drone.input != null && drone.input.Current.throttle > 0.12f)
            {
                waitTakeoff = false;
                runStart = now;
                if (!Finished) { learning = true; StartRecording(); }
                else if (Track.kind == RaceMode.Normal)
                    pending.Enqueue(new RaceEvent { type = RaceEventType.RunStart, playerId = LocalId, time = now });
            }

            Vector3 p = drone.Body.position;
            if (havePrev && (p - prevPos).sqrMagnitude < 25f)
            {
                if (Finished) CheckCourse(p, now);
                else if (learning)
                    for (int i = 0; i < gates.Count; i++)
                    {
                        int dir = gates[i].CrossedAny(prevPos, p);
                        if (dir != 0) { LearnPass(i, dir, now); break; }
                    }
            }
            prevPos = p; havePrev = true;
        }

        void CheckCourse(Vector3 p, double now)
        {
            var prog = mode.Get(LocalId);
            if (Track.kind == RaceMode.Normal)
            {
                if (prog.lapRunning && Crosses(prog.nextStep, p)) SendStep(prog.nextStep, now);
                return;
            }
            int expect = prog.lapRunning ? prog.nextStep : 0;
            if (Crosses(expect, p)) SendStep(expect, now);
            else if (prog.lapRunning && expect != 0 && Crosses(0, p)) SendStep(0, now);   // through the start mid-lap: new lap
        }

        bool Crosses(int step, Vector3 p)
        {
            if (step < 0 || step >= Track.course.Count) return false;
            return gates[Track.course[step]].CrossedAny(prevPos, p) != 0;   // through the opening, from either side
        }

        void SendStep(int step, double now) =>
            pending.Enqueue(new RaceEvent { type = RaceEventType.GatePassed, playerId = LocalId, targetId = step, time = now });

        bool AllGatesFlown()
        {
            if (gates.Count == 0) return false;
            var seen = new HashSet<int>();
            foreach (var ps in passes) seen.Add(ps.gate);
            return seen.Count == gates.Count;
        }

        void LearnPass(int gate, int dir, double now)
        {
            bool allBefore = AllGatesFlown();
            if (allBefore && gates.Count >= 2 && passes.Count > 0 && gate == passes[0].gate && dir == passes[0].dir)
            {
                FinishEndless(now);
                return;
            }
            passes.Add(new Pass { gate = gate, dir = dir, t = (float)(now - runStart) });
            sounds.Gate();
            if (!announcedAll && AllGatesFlown()) { announcedAll = true; Flash("Alle Tore", Faster); }
            RefreshGateStates();
        }

        /// <summary>Back through the first gate: the passes so far are one lap, timed from the first gate.</summary>
        void FinishEndless(double now)
        {
            float t0 = passes[0].t;
            float lapTime = (float)(now - runStart) - t0;
            var splits = new List<float>();
            for (int k = 1; k < passes.Count; k++) splits.Add(passes[k].t - t0);
            StoreCourse(RaceMode.Endless);
            TrimRecording(t0, t0 + lapTime);
            HandleLap(new LapResult { playerId = LocalId, lap = 1, lapTime = lapTime, isBest = true }, splits, true);

            // the endless laps start right here, through the start
            mode.kind = RaceMode.Endless;
            mode.steps = Track.course.Count;
            mode.Begin(now);
            SendStep(0, now);
            Changed?.Invoke();
        }

        /// <summary>Reset after all gates: every pass up to now is the course, the last one is the finish.</summary>
        void FinishNormal()
        {
            float lapTime = passes[passes.Count - 1].t;
            var splits = new List<float>();
            foreach (var ps in passes) splits.Add(ps.t);
            StoreCourse(RaceMode.Normal);
            TrimRecording(0f, lapTime);
            HandleLap(new LapResult { playerId = LocalId, lap = 1, lapTime = lapTime, isBest = true }, splits, true);
            Changed?.Invoke();
        }

        void StoreCourse(int kind)
        {
            Track.kind = kind;
            Track.course.Clear();
            Track.courseDir.Clear();
            foreach (var ps in passes) { Track.course.Add(ps.gate); Track.courseDir.Add(ps.dir); }
            foreach (var g in gates) g.SyncData();
            learning = false;
            passes.Clear();
            TrackStore.SaveCurrent(Track);
        }

        /// <summary>The learning recording started at take-off: keep [from, to] and make it start at 0.</summary>
        void TrimRecording(float from, float to)
        {
            if (recording == null) return;
            var kept = new List<GhostFrame>();
            foreach (var f in recording.frames)
                if (f.t >= from - 0.02f && f.t <= to + 0.02f) kept.Add(new GhostFrame { t = Mathf.Max(0f, f.t - from), p = f.p, r = f.r });
            recording.frames = kept;
            recordingActive = false;
        }

        void Update()
        {
            CheckGates();
            while (pending.Count > 0) mode.HandleEvent(pending.Dequeue());
            mode.Tick(Time.timeAsDouble);

            if (recordingActive)
            {
                recordAccum += Time.deltaTime;
                if (recordAccum >= 1f / 30f)
                {
                    recordAccum = 0f;
                    recording.Add((float)(Time.timeAsDouble - recordStart), drone.transform.position, drone.transform.rotation);
                    if (recording.frames.Count > 30 * 600) recordingActive = false; // 10 min cap
                }
            }

            bool show = ghostRoot != null && best != null && settings.ghost && Finished && Progress.lapRunning && gateRoot != null && gateRoot.gameObject.activeSelf;
            if (ghostRoot != null && ghostRoot.gameObject.activeSelf != show) ghostRoot.gameObject.SetActive(show);
            if (show && best.Sample(CurrentLapTime, out var gp, out var gr))
            {
                ghostRoot.SetPositionAndRotation(gp, gr);
                ghostVisual.ghostRpm = 20000f;
            }
        }

        void StartRecording()
        {
            recording = new GhostRecording { trackName = Track.name, quadId = drone.Preset.id };
            recordStart = Time.timeAsDouble;
            recordAccum = 1f;
            recordingActive = true;
        }

        void HandleLap(LapResult r, List<float> splits, bool firstRun)
        {
            float prevBest = BestLap;
            bool newBest = prevBest <= 0f || r.lapTime < prevBest;
            sounds.Lap(newBest);
            SessionLaps.Add(r.lapTime);
            if (SessionLaps.Count > 50) SessionLaps.RemoveAt(0);
            if (newBest && recording != null && settings.ghost)
            {
                recording.lapTime = r.lapTime;
                recording.splits = new List<float>(splits);
                best = recording;
                TrackStore.SaveGhost(Track, recording);
                if (Saved)
                {
                    var working = TrackData.FromJson(Track.ToJson()); working.name = "";
                    TrackStore.SaveGhost(working, recording);
                }
                EnsureGhostVisual();
            }
            recording = null;
            recordingActive = false;
            RefreshGateStates();
            if (firstRun) Flash((Endless ? "Endlos  " : "Strecke fertig  ") + TimeFmt.Lap(r.lapTime), Faster);
            else if (prevBest <= 0f) Flash(TimeFmt.Lap(r.lapTime), Faster);
            else
            {
                float d = r.lapTime - prevBest;
                Flash((newBest ? "BESTZEIT  " : "") + TimeFmt.Lap(r.lapTime) + "   " + d.ToString("+0.00;-0.00"), newBest ? Faster : Slower);
            }
        }

        void ShowSplitDelta()
        {
            if (best == null || best.splits == null) return;
            var splits = mode.Get(LocalId).splits;
            int i = splits.Count - 1;
            if (i < 0 || i >= best.splits.Count) return;
            float d = splits[i] - best.splits[i];
            Flash(d.ToString("+0.00;-0.00"), d <= 0f ? Faster : Slower);
        }

        public void Flash(string msg) { Flash(msg, Yellow); }
        public void Flash(string msg, Color c, float seconds = 3f)
        {
            if (MessageSeconds > 3f && Time.time - MessageTime < MessageSeconds && seconds <= 3f) return;   // a long one (the win) is not covered by the small ones
            LastMessage = msg; MessageColor = c; MessageTime = Time.time; MessageSeconds = seconds;
        }
        public float MessageSeconds { get; private set; } = 3f;

        void EnsureGhostVisual()
        {
            if (ghostRoot == null) ghostRoot = new GameObject("Ghost").transform;
            if (ghostVisual == null || ghostVisual.name != "GhostVisual_" + drone.Preset.id)
            {
                if (ghostVisual != null) Destroy(ghostVisual.gameObject);
                ghostVisual = DroneVisual.Build(ghostRoot, drone.Preset, true);
                ghostVisual.name = "GhostVisual_" + drone.Preset.id;
            }
            ghostRoot.gameObject.SetActive(false);
        }

        public void OnQuadChanged()
        {
            best = settings.ghost && Track != null ? TrackStore.LoadGhost(Track, drone.Preset.id) : null;
            EnsureGhostVisual();
        }

        // ------------------------------------------------------------------ gate colours + labels
        /// <summary>
        /// Gate colours.
        /// Building (course not done yet): every gate orange; a gate flown through turns green; once all are flown, the
        /// FIRST gate flown turns red - flying through it now makes the course endless (else a reset ends it there).
        /// Racing: every gate green except the one to fly next: orange - or red when that one is the goal (the last gate
        /// of a normal course; the start / finish gate of an endless one, also before the first lap: time starts there). A finished normal run:
        /// all green until the reset. Yellow (can be grabbed) wins over all of it.
        /// </summary>
        public void RefreshGateStates()
        {
            int n = gates.Count;
            if (n == 0) return;
            if (!Finished)
            {
                bool all = AllGatesFlown();
                int first = all && passes.Count > 0 ? passes[0].gate : -1;
                int last = all && passes.Count > 0 ? passes[passes.Count - 1].gate : -1;
                var flown = new HashSet<int>();
                foreach (var ps in passes) flown.Add(ps.gate);
                for (int i = 0; i < n; i++)
                {
                    gates[i].SetState(i == first ? Gate.State.Finish : flown.Contains(i) ? Gate.State.Passed : Gate.State.Normal);
                    gates[i].SetLabel(i == last ? "ZIEL" : "");
                }
                return;
            }

            var prog = mode.Get(LocalId);
            var course = Track.course;
            int steps = course.Count;
            bool endless = Track.kind == RaceMode.Endless;
            // steps still ahead in this lap (labels: a gate flown more than once per lap gets a mark per extra pass)
            int from = prog.lapRunning ? prog.nextStep : prog.done ? steps : 0;
            if (endless && prog.lapRunning && prog.nextStep == 0) from = steps;
            int nextStep = prog.lapRunning ? prog.nextStep : prog.done ? -1 : 0;
            int next = nextStep >= 0 ? course[nextStep] : -1;
            bool goal = nextStep >= 0 && (endless ? nextStep == 0 : nextStep == steps - 1);   // endless: start = finish line, always red when next
            var remaining = new int[n];
            for (int k = from; k < steps; k++) remaining[course[k]]++;

            for (int i = 0; i < n; i++)
            {
                gates[i].SetState(i != next ? Gate.State.Passed : goal ? Gate.State.Finish : Gate.State.Normal);
                string name = endless ? (i == course[0] ? "START" : "") : (i == course[steps - 1] ? "ZIEL" : "");
                int extra = Mathf.Max(0, remaining[i] - 1);
                string marks = extra > 0 ? new string('/', extra) : "";
                gates[i].SetLabel(name.Length > 0 && marks.Length > 0 ? name + "  " + marks : name + marks);
            }
        }

        // ------------------------------------------------------------------ texts
        public string HudLine
        {
            get
            {
                if (gates.Count == 0) return "";
                if (!Finished) return learning ? TimeFmt.Lap(CurrentLapTime) : "";
                string b = BestLap > 0 ? "BEST " + TimeFmt.Lap(BestLap) : "";
                var p = Progress;
                if (p.lapRunning) return (Endless ? "RUNDE " + (p.lap + 1) + "   " : "") + TimeFmt.Lap(CurrentLapTime) + (b.Length > 0 ? "   " + b : "");
                if (p.done) return TimeFmt.Lap(p.lastLap) + (b.Length > 0 ? "   " + b : "");
                return b;
            }
        }

        public string MenuStatus
        {
            get
            {
                if (Track == null) return "";
                if (gates.Count == 0) return "Keine Tore";
                string b = BestLap > 0 ? "   ·   Best " + TimeFmt.Lap(BestLap) : "";
                string kind = Endless ? "Endlos" : Finished ? "Strecke" : "Neue Strecke";
                return (Saved ? Track.name : kind) + "   ·   " + gates.Count + " Tore" + b;
            }
        }
    }
}

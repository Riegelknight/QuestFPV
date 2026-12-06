using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace FPVSim.Net.Race
{
    /// <summary>What the race layer needs from the game (implemented by the game, which this assembly never sees).</summary>
    public interface IRaceLocal
    {
        /// <summary>Host: the current map (track, world, voxels in a room) packed for sending; taken once.</summary>
        byte[] TrackPayload();
        /// <summary>Client: fly the host's map from now on.</summary>
        void ApplyTrack(byte[] payload);
        /// <summary>Your quad's pose, false while there is none (wrecked).</summary>
        bool LocalPose(out Vector3 pos, out Quaternion rot);
        byte QuadId { get; }
        byte Variant { get; }
    }

    public sealed class RaceRemote
    {
        public int id;
        public string name;
        public byte quad, variant;
        public Vector3 pos;
        public Quaternion rot = Quaternion.identity;
        public bool visible;
        public int lastStep = -1;
        internal readonly List<(float t, Vector3 p, Quaternion r)> samples = new List<(float, Vector3, Quaternion)>();
    }

    public sealed class RaceResult
    {
        public int id;
        public string name;
        public float best;   // 0 = none yet
        public int laps;
    }

    /// <summary>
    /// Multiplayer race on top of the session: everybody flies with their own physics and their own clock; the others
    /// are only drawn (positions 12 times a second, unreliable, shown 150 ms late and interpolated). Gates passed,
    /// laps and best times go reliable to everybody; every headset keeps the table itself (trusting what is reported -
    /// no referee); the host only hands the table so far to a newcomer. A joining player gets the host's map once, with a hash check (the track is fixed while the
    /// game runs). Big maps (rooms with voxels) are packed once when hosting and go out
    /// at a capped rate (~2 Mbit/s), so newcomers never flood the host's line.
    /// </summary>
    public sealed class RaceNet : IDisposable
    {
        const byte MsgPose = 1, MsgTrack = 2, MsgTrackOk = 3, MsgGate = 4, MsgLap = 5, MsgResults = 6, MsgTrackNeed = 7;
        const float PoseHz = 12f, Delay = 0.15f;
        const int Chunk = 1000;
        /// <summary>Map download to newcomers: at most this many bytes per second (~2 Mbit/s), however many join at once
        /// and whatever the frame rate - a slow internet line at the host must not make everybody else's quads jerk.</summary>
        const float SendRate = 250000f;
        float sendCredit;

        readonly NetSession s;
        readonly IRaceLocal local;
        public readonly Dictionary<int, RaceRemote> Remotes = new Dictionary<int, RaceRemote>();
        public readonly List<RaceResult> Results = new List<RaceResult>();
        /// <summary>Client: the host's track has arrived and checked out. Host: always.</summary>
        public bool TrackSynced { get; private set; }
        public string TrackHash { get; private set; } = "";
        /// <summary>Short news for the player ("Anna: 12,34 s").</summary>
        public event Action<string> News;
        public event Action ResultsChanged;
        /// <summary>Off in combat on a track: the combat layer sends the position already (25 Hz), twice would be waste.</summary>
        public bool SendPoses = true;

        float poseAt;
        byte[] payload;
        readonly List<(int to, int idx)> outbox = new List<(int, int)>();
        byte[][] parts;
        string partsHash;
        int partsGot;
        /// <summary>Client: 0..1 while the map is coming in.</summary>
        public float TrackProgress => TrackSynced ? 1f : parts == null ? 0f : (float)partsGot / parts.Length;

        public RaceNet(NetSession session, IRaceLocal game)
        {
            s = session; local = game;
            s.Message += OnMessage;
            s.PeerJoined += OnJoined;
            s.PeerLeft += OnLeft;
            TrackSynced = s.IsHost;
            // host: the map is packed right away, while hosting (menu open) - not later in flight when the first player joins
            if (s.IsHost) { payload = local.TrackPayload() ?? new byte[0]; TrackHash = Hash(payload); }
            foreach (var p in s.Peers) OnJoined(p.id, p.name);
        }

        public void Dispose()
        {
            s.Message -= OnMessage;
            s.PeerJoined -= OnJoined;
            s.PeerLeft -= OnLeft;
        }

        void OnJoined(int id, string name)
        {
            if (Results.Find(x => x.id == id) == null) Results.Add(new RaceResult { id = id, name = name });
            if (id == s.LocalId) return;
            if (!Remotes.ContainsKey(id)) Remotes[id] = new RaceRemote { id = id, name = name };
            if (s.IsHost) { SendTrack(id); SendResults(id); }
            ResultsChanged?.Invoke();
        }

        void OnLeft(int id)
        {
            Remotes.Remove(id);
            outbox.RemoveAll(x => x.to == id);
            Results.RemoveAll(x => x.id == id);
            ResultsChanged?.Invoke();
        }

        /// <summary>Call every frame after the session's Poll.</summary>
        public void Tick()
        {
            if (!s.Connected || s.Closed) return;
            float now = Time.unscaledTime;
            if (now >= poseAt && TrackSynced)
            {
                poseAt = now + 1f / PoseHz;
                if (SendPoses && local.LocalPose(out var p, out var r))
                {
                    s.Begin().Byte(local.QuadId).Byte(local.Variant).Vec(p).RotQ(r);
                    s.Send(MsgPose, false);
                }
            }
            // the map parts: by time, not per frame (a part = ~1 kB), with a small reserve for a quick start
            sendCredit = outbox.Count > 0 ? Mathf.Min(sendCredit + SendRate * Time.unscaledDeltaTime, 8f * Chunk) : 0f;
            while (outbox.Count > 0 && sendCredit >= Chunk)
            {
                sendCredit -= Chunk;
                var (to, idx) = outbox[0];
                outbox.RemoveAt(0);
                SendPart(to, idx);
            }
            foreach (var rm in Remotes.Values) Interpolate(rm, now - Delay);
        }

        static void Interpolate(RaceRemote rm, float t)
        {
            var sm = rm.samples;
            if (sm.Count == 0) { rm.visible = false; return; }
            rm.visible = Time.unscaledTime - sm[sm.Count - 1].t < 2f;
            if (t <= sm[0].t || sm.Count == 1) { rm.pos = sm[0].p; rm.rot = sm[0].r; return; }
            for (int i = sm.Count - 1; i > 0; i--)
            {
                if (sm[i - 1].t > t) continue;
                var a = sm[i - 1]; var b = sm[i];
                float k = b.t > a.t ? Mathf.Clamp01((t - a.t) / (b.t - a.t)) : 1f;
                rm.pos = Vector3.Lerp(a.p, b.p, k);
                rm.rot = Quaternion.Slerp(a.r, b.r, k);
                return;
            }
            var last = sm[sm.Count - 1];
            rm.pos = last.p; rm.rot = last.r;
        }

        // ------------------------------------------------------------------ reports from the local race
        public void ReportGate(int step, float time)
        {
            s.Begin().UShort((ushort)step).Float(time);
            s.Send(MsgGate, true);
        }

        /// <summary>Your lap: everybody adds it to their own table (no referee).</summary>
        public void ReportLap(float lapTime)
        {
            s.Begin().Float(lapTime);
            s.Send(MsgLap, true);
            AddLap(s.LocalId, lapTime);
        }

        void AddLap(int id, float lapTime)
        {
            var row = Results.Find(x => x.id == id);
            if (row == null) { row = new RaceResult { id = id, name = s.PeerName(id) }; Results.Add(row); }
            row.laps++;
            bool best = row.best <= 0f || lapTime < row.best;
            if (best) row.best = lapTime;
            if (best) News?.Invoke(row.name + ": " + lapTime.ToString("0.00") + " s");
            Sort();
            ResultsChanged?.Invoke();
        }

        void Sort() => Results.Sort((a, b) => (a.best <= 0f ? float.MaxValue : a.best).CompareTo(b.best <= 0f ? float.MaxValue : b.best));

        /// <summary>Host: the table so far, for a newcomer.</summary>
        void SendResults(int to)
        {
            var w = s.Begin().Byte((byte)Results.Count);
            foreach (var row in Results) w.Byte((byte)row.id).Str(row.name).Float(row.best).UShort((ushort)row.laps);
            s.Send(MsgResults, true, to);
        }

        // ------------------------------------------------------------------ track transfer
        int PartCount => Mathf.Max(1, (payload.Length + Chunk - 1) / Chunk);

        void SendTrack(int to)
        {
            if (payload == null) { payload = local.TrackPayload() ?? new byte[0]; TrackHash = Hash(payload); }
            outbox.RemoveAll(x => x.to == to);
            for (int i = 0; i < PartCount; i++) outbox.Add((to, i));
        }

        void SendPart(int to, int i)
        {
            int off = i * Chunk, len = Mathf.Min(Chunk, payload.Length - off);
            s.Begin().Str(TrackHash).UShort((ushort)i).UShort((ushort)PartCount).Bytes(payload, off, Mathf.Max(len, 0));
            s.Send(MsgTrack, true, to);
        }

        static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                var h = sha.ComputeHash(data);
                var sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        void OnTrackPart(NetReader r)
        {
            string hash = r.Str();
            int idx = r.UShort(), count = r.UShort();
            var bytes = r.Bytes();
            if (TrackSynced && hash == TrackHash) return;
            if (hash != partsHash || parts == null || parts.Length != count) { parts = new byte[count][]; partsHash = hash; partsGot = 0; TrackSynced = false; }
            if (idx >= count) return;
            if (parts[idx] == null) partsGot++;
            parts[idx] = bytes;
            foreach (var p in parts) if (p == null) return;
            int total = 0;
            foreach (var p in parts) total += p.Length;
            var all = new byte[total];
            int o = 0;
            foreach (var p in parts) { Buffer.BlockCopy(p, 0, all, o, p.Length); o += p.Length; }
            parts = null;
            if (Hash(all) != hash) { s.Begin().Str(hash); s.Send(MsgTrackNeed, true, 0); return; }   // broken: ask again
            TrackHash = hash;
            local.ApplyTrack(all);
            TrackSynced = true;
            s.Begin().Str(hash);
            s.Send(MsgTrackOk, true, 0);
            News?.Invoke("Strecke vom Host geladen");
            ResultsChanged?.Invoke();
        }

        // ------------------------------------------------------------------ incoming
        void OnMessage(int from, byte type, NetReader r)
        {
            switch (type)
            {
                case MsgPose:
                    if (!Remotes.TryGetValue(from, out var rm)) break;
                    rm.quad = r.Byte(); rm.variant = r.Byte();
                    var p = r.Vec(); var q = r.RotQ();
                    rm.samples.Add((Time.unscaledTime, p, q));
                    if (rm.samples.Count > 8) rm.samples.RemoveAt(0);
                    break;
                case MsgTrack: if (!s.IsHost) OnTrackPart(r); break;
                case MsgTrackNeed: if (s.IsHost) SendTrack(from); break;
                case MsgTrackOk: break;
                case MsgGate:
                    if (Remotes.TryGetValue(from, out var g)) g.lastStep = r.UShort();
                    break;
                case MsgLap: AddLap(from, r.Float()); break;
                case MsgResults:
                    if (s.IsHost) break;
                    // joining: the table so far (from then on everybody counts the laps themselves)
                    int n = r.Byte();
                    for (int i = 0; i < n; i++)
                    {
                        var row = new RaceResult { id = r.Byte(), name = r.Str(), best = r.Float(), laps = r.UShort() };
                        if (row.id == s.LocalId) continue;
                        Results.RemoveAll(x => x.id == row.id);
                        Results.Add(row);
                    }
                    Sort();
                    ResultsChanged?.Invoke();
                    break;
            }
        }
    }
}

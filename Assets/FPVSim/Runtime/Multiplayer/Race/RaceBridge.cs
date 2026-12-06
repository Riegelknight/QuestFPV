using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using FPVSim.Core;
using FPVSim.Net;
using FPVSim.Net.Race;
using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Multiplayer race in the game: feeds the race layer with your pose, gates and laps, loads the host's track on
    /// the clients and draws the others. Physics, timing and the course logic stay exactly the local single-player
    /// ones - the net only watches. The host plays the track he has open (any world; in a room with its voxels);
    /// it stays the joiner's working track after leaving. Single player never runs any of this.
    /// </summary>
    public class RaceBridge : IModeBridge, IRaceLocal
    {
        static readonly string[] Quads = { "race5", "free5", "whoop65" };

        readonly FpvGame game;
        NetSession s;
        RaceNet net;
        readonly Dictionary<int, RemoteDrone> drones = new Dictionary<int, RemoteDrone>();
        readonly List<int> goneTmp = new List<int>();   // reused every frame

        /// <summary>Off in combat on a track: the combat bridge draws the others (with their fresher state).</summary>
        readonly bool drawOthers;

        public RaceBridge(FpvGame g, bool drawOthers = true) { game = g; this.drawOthers = drawOthers; }

        public void Begin(NetSession session)
        {
            s = session;
            net = new RaceNet(s, this);
            net.SendPoses = drawOthers;   // combat on a track: the combat layer's state carries the position
            net.News += m => game.race.Flash(m);
            game.race.mode.StepPassed += OnStep;
            game.race.mode.LapCompleted += OnLap;
            Osd.Board = Board;
        }

        public void End()
        {
            if (net == null) return;
            game.race.mode.StepPassed -= OnStep;
            game.race.mode.LapCompleted -= OnLap;
            net.Dispose();
            net = null;
            if (Osd.Board == (System.Func<string>)Board) Osd.Board = null;
            foreach (var d in drones.Values) if (d) Object.Destroy(d.gameObject);
            drones.Clear();
        }

        public void Tick()
        {
            if (net == null) return;
            net.Tick();
            if (!drawOthers) return;
            foreach (var rm in net.Remotes.Values)
            {
                if (!drones.TryGetValue(rm.id, out var d) || d == null) { d = RemoteDrone.Create(rm.name); d.PlayerId = rm.id; drones[rm.id] = d; }
                d.Set(Quads[Mathf.Clamp(rm.quad, 0, Quads.Length - 1)], rm.variant, rm.pos, rm.rot, rm.visible);
            }
            var gone = goneTmp; gone.Clear();
            foreach (var id in drones.Keys) if (!net.Remotes.ContainsKey(id)) gone.Add(id);
            foreach (int id in gone) { if (drones[id]) Object.Destroy(drones[id].gameObject); drones.Remove(id); }
        }

        void OnStep(int player, int step) { if (player == RaceManager.LocalId) net?.ReportGate(step, game.race.CurrentLapTime); }

        void OnLap(LapResult r) { if (r.playerId == RaceManager.LocalId) net?.ReportLap(r.lapTime); }

        public IEnumerable<string> Lines()
        {
            yield return "Rennen · " + (s.IsHost ? "Host" : "Mitspieler") + " · " + s.Status +
                         (!s.IsHost && net != null && !net.TrackSynced ? " · Strecke wird geladen " + Mathf.RoundToInt(net.TrackProgress * 100f) + " %" : "");
            if (net == null) yield break;
            int rank = 1;
            foreach (var row in net.Results)
                yield return rank++ + ".  " + row.name + (row.id == s.LocalId ? " (du)" : "") + "   " +
                             (row.best > 0f ? row.best.ToString("0.00") + " s" : "–") + "   " + row.laps + " Runden";
        }

        /// <summary>Times list at the side of the view (OSD / info board): best lap per pilot.</summary>
        string Board()
        {
            if (net == null) return "";
            var sb = new StringBuilder("BESTZEITEN");
            int rank = 1;
            foreach (var row in net.Results)
                sb.Append('\n').Append(rank++).Append(". ").Append(row.name).Append(row.id == s.LocalId ? " (du)" : "")
                  .Append("  ").Append(row.best > 0f ? row.best.ToString("0.00") + " s" : "–");
            if (!s.IsHost && !net.TrackSynced) sb.Append("\nStrecke lädt ").Append(Mathf.RoundToInt(net.TrackProgress * 100f)).Append(" %");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ IRaceLocal
        // map = gzip( int jsonLength, json (UTF-8), voxel bytes (may be empty) )
        public byte[] TrackPayload()
        {
            var t = game.race.Track;
            var json = Encoding.UTF8.GetBytes(t != null ? t.ToJson() : "");
            var vox = game.NetVoxels() ?? new byte[0];
            var ms = new MemoryStream();
            using (var z = new GZipStream(ms, CompressionMode.Compress))
            using (var w = new BinaryWriter(z))
            {
                w.Write(json.Length); w.Write(json); w.Write(vox);
            }
            var data = ms.ToArray();
            QuestLog.Mark("Mehrspieler: Karte " + (data.Length / 1024) + " KB (" + (t != null ? t.gates.Count : 0) + " Tore, " + vox.Length / 12 + " Voxel)");
            return data;
        }

        public void ApplyTrack(byte[] payload)
        {
            TrackData t; byte[] vox;
            try
            {
                using (var z = new GZipStream(new MemoryStream(payload), CompressionMode.Decompress))
                using (var r = new BinaryReader(z))
                {
                    int n = r.ReadInt32();
                    t = TrackData.FromJson(Encoding.UTF8.GetString(r.ReadBytes(n)));
                    var rest = new MemoryStream();
                    z.CopyTo(rest);
                    vox = rest.Length > 0 ? rest.ToArray() : null;
                }
            }
            catch (System.Exception e) { game.race.Flash("Strecke kaputt angekommen"); QuestLog.Mark("Mehrspieler: Karte unlesbar " + e.Message); return; }
            if (t == null) return;
            game.LoadNetTrack(t, vox);
            QuestLog.Mark("Mehrspieler: Karte geladen, " + t.environment + ", " + t.gates.Count + " Tore" + (vox != null ? ", " + vox.Length / 12 + " Voxel" : ""));
        }

        public bool LocalPose(out Vector3 pos, out Quaternion rot)
        {
            var d = game.drone;
            pos = d.transform.position; rot = d.transform.rotation;
            return !d.Destroyed;
        }

        public byte QuadId => (byte)Mathf.Max(0, System.Array.IndexOf(Quads, game.drone.Preset.id));
        public byte Variant => (byte)DroneModels.VariantFor(game.settings, game.drone.Preset);
    }
}

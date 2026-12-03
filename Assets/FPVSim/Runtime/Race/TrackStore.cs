using System;
using System.Collections.Generic;
using System.IO;
using FPVSim.Core;
using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Tracks, best laps and ghosts as JSON in persistentDataPath/tracks.
    /// Per world there is one working track ("current", always auto-saved, also when unfinished)
    /// and any number of named saved tracks (any name the player gives, e.g. "Strecke 1" or "Looping").
    /// </summary>
    public static class TrackStore
    {
        public const int MaxName = 24;

        static string Dir
        {
            get
            {
                var d = Path.Combine(Application.persistentDataPath, "tracks");
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                return d;
            }
        }

        static string Safe(string n) { foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_'); return n; }
        static string FileOf(string env, string name) => Path.Combine(Dir, Safe(env + "_" + (string.IsNullOrEmpty(name) ? "current" : name)) + ".json");

        static TrackData Read(string path)
        {
            if (!File.Exists(path)) return null;
            try { var t = TrackData.FromJson(File.ReadAllText(path)); if (t != null && t.gates != null) return t; }
            catch (Exception e) { Debug.LogWarning("[FPV] track load failed: " + e.Message); }
            return null;
        }

        static void Write(string path, TrackData t)
        {
            try { File.WriteAllText(path, t.ToJson()); }
            catch (Exception e) { Debug.LogWarning("[FPV] track save failed: " + e.Message); }
        }

        /// <summary>The working track of a world (copy of a saved one, or what is being built).</summary>
        public static TrackData LoadCurrent(string env)
        {
            var t = Read(FileOf(env, ""));
            if (t != null) { t.environment = env; return t; }
            return Empty(env);
        }

        public static void SaveCurrent(TrackData t) { Write(FileOf(t.environment, ""), t); }

        public static TrackData Empty(string env)
        {
            var t = new TrackData { environment = env };
            t.spawnPosition = DefaultSpawn(env);
            t.spawnRotation = Quaternion.identity;
            return t;
        }

        /// <summary>Launch pad of an empty track: in front of the player.</summary>
        public static Vector3 DefaultSpawn(string env) => env == "room" ? new Vector3(0f, 0.03f, 0.6f) : new Vector3(0f, 0.15f, 0f);

        /// <summary>All named tracks of one world, any mode (normal and endless), by name.</summary>
        public static List<TrackData> ListSaved(string env)
        {
            var list = new List<TrackData>();
            string current = FileOf(env, "");
            string prefix = Safe(env + "_");
            foreach (var f in Directory.GetFiles(Dir, "*.json"))
            {
                if (!Path.GetFileName(f).StartsWith(prefix, StringComparison.Ordinal) || f == current) continue;
                var t = Read(f);
                // ghost files have no name and are skipped here
                if (t != null && !string.IsNullOrEmpty(t.name) && t.environment == env) list.Add(t);
            }
            list.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        /// <summary>Saved tracks of all worlds (your room first).</summary>
        static List<TrackData> allCache;   // null = read the files again (after a save or a delete)

        public static List<TrackData> ListAll()
        {
            if (allCache == null)
            {
                allCache = new List<TrackData>();
                foreach (var w in WorldBuilder.Ids) allCache.AddRange(ListSaved(w));
            }
            return new List<TrackData>(allCache);
        }

        public static bool Exists(string env, string name) => File.Exists(FileOf(env, name.Trim()));

        /// <summary>"Strecke n" with the lowest free n.</summary>
        public static string SuggestName(string env)
        {
            var taken = new HashSet<string>();
            foreach (var s in ListSaved(env)) taken.Add(s.name);
            int n = 1;
            while (taken.Contains("Strecke " + n)) n++;
            return "Strecke " + n;
        }

        /// <summary>Saves a track under the given name (an existing track with that name is replaced).</summary>
        public static string SaveAs(TrackData t, string name)
        {
            name = (name ?? "").Trim();
            if (name.Length > MaxName) name = name.Substring(0, MaxName).TrimEnd();
            if (name.Length == 0) name = SuggestName(t.environment);
            if (string.Equals(name, "current", StringComparison.OrdinalIgnoreCase)) name = "current_";   // reserved: the working track
            var copy = TrackData.FromJson(t.ToJson());
            copy.name = name;
            copy.environment = t.environment;
            Write(FileOf(t.environment, name), copy);
            allCache = null;
            return name;
        }

        static string VoxFile(string env, string name) => Path.ChangeExtension(FileOf(env, name), ".vox");

        /// <summary>The voxel room that belongs to a track ("" = the working track).</summary>
        public static void SaveVoxels(string env, string name, byte[] data)
        {
            try { File.WriteAllBytes(VoxFile(env, name), data ?? new byte[0]); }
            catch (Exception e) { Debug.LogWarning("[FPV] voxel save failed: " + e.Message); }
        }

        public static byte[] LoadVoxels(string env, string name)
        {
            var p = VoxFile(env, name);
            if (!File.Exists(p)) return null;
            try { return File.ReadAllBytes(p); }
            catch (Exception e) { Debug.LogWarning("[FPV] voxel load failed: " + e.Message); return null; }
        }

        /// <summary>Deletes a named track, its voxels and its ghosts.</summary>
        public static void Delete(TrackData t)
        {
            allCache = null;
            string file = FileOf(t.environment, t.name);
            if (File.Exists(file)) File.Delete(file);
            if (File.Exists(VoxFile(t.environment, t.name))) File.Delete(VoxFile(t.environment, t.name));
            string prefix = Safe(t.environment + "_" + t.name) + "_";
            foreach (var g in Directory.GetFiles(Dir, "*.ghost.json"))
                if (Path.GetFileName(g).StartsWith(prefix, StringComparison.Ordinal)) File.Delete(g);
        }

        // ---- ghosts (per track + quad) ----
        public static string GhostPath(TrackData t, string quadId) =>
            Path.Combine(Dir, Safe(t.environment + "_" + (string.IsNullOrEmpty(t.name) ? "current" : t.name) + "_" + quadId) + ".ghost.json");

        public static void SaveGhost(TrackData t, GhostRecording g)
        {
            try { File.WriteAllText(GhostPath(t, g.quadId), JsonUtility.ToJson(g)); }
            catch (Exception e) { Debug.LogWarning("[FPV] ghost save failed: " + e.Message); }
        }

        public static GhostRecording LoadGhost(TrackData t, string quadId)
        {
            var p = GhostPath(t, quadId);
            if (!File.Exists(p)) return null;
            try { return JsonUtility.FromJson<GhostRecording>(File.ReadAllText(p)); }
            catch { return null; }
        }

        public static void DeleteGhost(TrackData t, string quadId)
        {
            var p = GhostPath(t, quadId);
            if (File.Exists(p)) File.Delete(p);
        }

        /// <summary>Copies the ghost of one track to another.</summary>
        public static void CopyGhost(TrackData from, TrackData to, string quadId)
        {
            var p = GhostPath(from, quadId);
            var q = GhostPath(to, quadId);
            if (p != q && File.Exists(p)) File.Copy(p, q, true);
        }
    }
}

using System.Collections.Generic;
using System.Net;
using FPVSim.Net;
using UnityEngine;

namespace FPVSim
{
    /// <summary>One game mode on top of the session (race or combat); never both at once.</summary>
    public interface IModeBridge
    {
        void Begin(NetSession session);
        void Tick();
        void End();
        /// <summary>Lines for the multiplayer page (players, results / score).</summary>
        IEnumerable<string> Lines();
    }

    /// <summary>
    /// Multiplayer front door. Created only when the player opens "Mehrspieler" - single player and offline never
    /// see it (Instance stays null). Holds the session, the LAN discovery and exactly one mode bridge; switching the
    /// mode or leaving ends the session cleanly (the others hear "bye" at once). Race and combat live in their own
    /// folders (and their net code in their own assemblies) and never reference each other.
    /// </summary>
    public class NetworkManager : MonoBehaviour
    {
        public static NetworkManager Instance { get; private set; }

        /// <summary>While a game runs everybody flies the same fixed track: no building, no other track or world.</summary>
        public static bool LocksBuilding => Instance != null && Instance.Session != null;
        /// <summary>Combat: the combat layer brings you back (after 3 s, or a new round); no own resets or auto-respawns.</summary>
        public static bool HostRespawns => Instance != null && Instance.Session != null && Instance.Mode != NetMode.Race;

        public FpvGame game;
        public NetSession Session { get; private set; }
        public NetDiscovery Discovery { get; private set; }
        public NetMode Mode { get; private set; }
        public string Note { get; private set; } = "";
        IModeBridge bridge;

        public static NetworkManager Ensure(FpvGame g)
        {
            if (Instance != null) return Instance;
            var nm = g.gameObject.AddComponent<NetworkManager>();
            nm.game = g;
            Instance = nm;
            return nm;
        }

        /// <summary>Your own name if you set one (Mehrspieler > Spielername), else "Pilot NN" as always. The host
        /// changes a name that is already taken in the game into "Pilot NN".</summary>
        string PilotName
        {
            get
            {
                string own = game != null && game.settings != null ? NetConst.CleanName(game.settings.playerName) : "";
                return own.Length > 0 ? own : "Pilot " + Random.Range(10, 100);
            }
        }

        /// <summary>LAN games heard (client side, while no session runs).</summary>
        public IReadOnlyList<FoundGame> Found => Discovery != null && Session == null ? Discovery.Games : (IReadOnlyList<FoundGame>)System.Array.Empty<FoundGame>();

        public void StartListening()
        {
            if (Session != null || Discovery != null) return;
            try { Discovery = NetDiscovery.Listen(); } catch (System.Exception e) { Note = "LAN-Suche nicht möglich (" + e.GetType().Name + ")"; }
        }

        public void Host(NetMode mode)
        {
            Leave(null);
            try
            {
                Session = NetSession.Host(mode, PilotName, game.drone.Preset.id);   // the host's quad: everybody flies it (fair)
                Discovery = NetDiscovery.Announce(Session);
            }
            catch (System.Exception e) { Fail("Hosten nicht möglich: " + e.Message); return; }
            StartMode(mode);
            QuestLog.Mark("Mehrspieler: hoste " + mode + " auf Port " + Session.Port);
        }

        /// <summary>mode 0: whatever the host plays (the mode starts with the host's welcome).</summary>
        public void Join(IPEndPoint host, NetMode mode = 0)
        {
            Leave(null);
            try { Session = NetSession.Join(mode, PilotName, host); }
            catch (System.Exception e) { Fail("Beitreten nicht möglich: " + e.Message); return; }
            Note = "";
            Session.Ended += OnEnded;
            // the mode layer starts the moment the welcome is in: the host sends the track right behind it
            Session.Joined += () => { if (bridge == null && Session != null && Session.Mode != 0) StartBridge(); };
            QuestLog.Mark("Mehrspieler: trete bei " + host);
        }

        /// <summary>Host: playing. Client: asked to join, the host has not answered yet.</summary>
        public bool Waiting => Session != null && !Session.Connected;

        void StartMode(NetMode mode)
        {
            Mode = mode;
            Note = "";
            Session.Ended += OnEnded;
            StartBridge();
        }

        void StartBridge()
        {
            Mode = Session.Mode;
            if (!Session.IsHost) game.ForceQuad(Session.HostInfo);   // one quad for all: the host's
            bridge = Mode == NetMode.Race ? new RaceBridge(game)
                   : Mode == NetMode.Combat ? new CombatBridge(game, true)
                   : (IModeBridge)new ComboBridge(new RaceBridge(game, false), new CombatBridge(game, false));
            bridge.Begin(Session);
        }

        void OnEnded(string reason)
        {
            Note = reason; game.race.Flash(reason); QuestLog.Mark("Mehrspieler beendet: " + reason); EndBridge();
        }

        void Fail(string why)
        {
            Note = why;
            QuestLog.Mark("Mehrspieler: " + why);
            Leave(null);
        }

        void EndBridge()
        {
            bridge?.End();
            bridge = null;
            game.ForceQuad(null);   // your own choice again
        }

        /// <summary>Ends the session (and the mode) cleanly; back to single player.</summary>
        public void Leave(string note)
        {
            EndBridge();
            Session?.Dispose();
            Session = null;
            Discovery?.Dispose();
            Discovery = null;
            if (note != null) Note = note;
        }

        /// <summary>Leaves and removes the manager: single player exactly as without multiplayer.</summary>
        public void Shutdown()
        {
            Leave(null);
            if (Instance == this) Instance = null;
            Destroy(this);
        }

        public IEnumerable<string> Lines() => bridge != null && Session != null && !Session.Closed ? bridge.Lines() : System.Array.Empty<string>();

        void Update()
        {
            Discovery?.Poll();
            if (Session == null) return;
            Session.Poll();
            if (Session != null && !Session.Closed && bridge == null && Session.Connected && Session.Mode != 0) StartBridge();
            if (Session != null && !Session.Closed) { bridge?.Tick(); Session.Flush(); }   // what the mode sent goes out now (bundled)
            if (Session != null && Session.Closed) { Discovery?.Dispose(); Discovery = null; Session = null; }
        }

        void OnDestroy()
        {
            Leave(null);
            if (Instance == this) Instance = null;
        }

        void OnApplicationQuit() => Leave(null);
    }
}


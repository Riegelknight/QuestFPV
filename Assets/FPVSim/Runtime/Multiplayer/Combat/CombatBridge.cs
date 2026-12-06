using System.Collections.Generic;
using System.Text;
using FPVSim.Core;
using FPVSim.Net;
using FPVSim.Net.Combat;
using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Multiplayer combat in the game: on a track everybody against everybody, capture the flag team against team.
    /// Capture the flag, team red against team blue: every world (the ones in the main menu) has its built-in combat
    /// layout - a flag in the middle and the two team bases facing each other, which are also the spawns; they exist
    /// only while a game runs.
    /// Played in the host's world without any track (the others switch to it, nothing is transferred but the world's
    /// name). Fetch the flag, bring it to your base.
    /// Combat race: the host's race track (the race bridge loads it and keeps the times), plus rockets; you come back
    /// on your start pad.
    /// Every headset plays its own game: your quad is flown and simulated here, the others are interpolated from what
    /// they send; every rocket flies on every headset and the one it hits decides that it was hit. Your health, death,
    /// respawn, flag pickup / drop / capture are decided here and reported; the host only hands the map to newcomers.
    /// </summary>
    public class CombatBridge : IModeBridge, ICombatLocal
    {
        /// <summary>Player colours (combat on a track, everybody for himself); capture the flag uses the first two as
        /// the team colours, red and blue.</summary>
        public static readonly Color[] SlotColor =
        {
            new Color(0.95f, 0.15f, 0.1f), new Color(0.15f, 0.4f, 1f), new Color(0.15f, 0.85f, 0.25f), new Color(1f, 0.8f, 0.1f),
            new Color(0.75f, 0.3f, 1f), new Color(0.1f, 0.85f, 0.9f), new Color(1f, 0.5f, 0.1f), new Color(1f, 0.45f, 0.75f),
            new Color(0.6f, 0.9f, 0.2f), new Color(0.9f, 0.9f, 0.9f), new Color(0.55f, 0.35f, 0.2f), new Color(0.4f, 0.45f, 0.95f)
        };
        static readonly float[] TeamAngle = { 45f, 225f };   // the two bases face each other across the middle
        static Color ColorOf(int id) => SlotColor[((id % SlotColor.Length) + SlotColor.Length) % SlotColor.Length];
        public static Color TeamColor(int t) => t == 1 ? SlotColor[1] : t == 0 ? SlotColor[0] : new Color(0.75f, 0.75f, 0.75f);

        readonly FpvGame game;
        readonly bool ctf;
        NetSession s;
        CombatNet net;
        GameObject map;
        Transform flag;
        readonly GameObject[] basePads = new GameObject[CombatNet.Teams];
        readonly Dictionary<int, RemoteDrone> drones = new Dictionary<int, RemoteDrone>();
        readonly List<int> goneTmp = new List<int>();   // reused every frame
        bool placed, hostKill;
        int lastHp = CombatNet.MaxHp;
        static readonly RaycastHit[] hits = new RaycastHit[16];

        // the layout of the current map
        string mapId;
        float scale = 1f;
        Vector3 flagHome;
        // capture the flag: one base per team; its players start on a ring around its centre
        readonly Vector3[] bases = new Vector3[CombatNet.Teams];
        readonly Quaternion[] baseRots = new Quaternion[CombatNet.Teams];
        const float BasePad = 10f;   // base plate diameter (m at world scale): room for 4 quads to start side by side

        public CombatBridge(FpvGame g, bool captureTheFlag) { game = g; ctf = captureTheFlag; }

        public void Begin(NetSession session)
        {
            s = session;
            Layout(game.view.World);
            if (ctf && s.IsHost) game.ClearTrack();   // capture the flag has no track (the menu warned about it)
            net = new CombatNet(s, this, ctf);
            net.News += m => game.race.Flash(m);
            // every rocket flies on every headset; one that hits your quad here counts (you decide that you were hit)
            net.RemoteShot += (id, o, d, sp, heavy) => { Rocket.Launch(o, d, sp, scale, null, game.settings.volume, heavy, id); if (drones.TryGetValue(id, out var rd) && rd) rd.SetCharging(false); };
            net.RemoteCharge += (id, on) => { if (drones.TryGetValue(id, out var rd) && rd) rd.SetCharging(on); };
            Arsenal.ChargeChanged += OnCharge;
            Rocket.HitLocalQuad += OnRocketHit;
            Rocket.RemoteProtected = net.Protected;
            DroneController.SpawnProtection = CombatNet.SpawnProtection;
            // barriers: yours go out to everybody, theirs are built here from their messages
            Barrier.Started += net.BarrierStart;
            Barrier.Placed += net.BarrierPlace;
            Barrier.Removed += net.BarrierGone;
            net.RemoteBarrierStart += (id, bi, o, d, sp, follow) => Barrier.RemoteStart(id, bi, o, d, sp, scale, follow);
            Barrier.RemoteQuad = id => drones.TryGetValue(id, out var rd) && rd && rd.gameObject.activeSelf ? (rd.transform, game.drone.Preset) : ((Transform)null, (QuadPreset)null);   // others are shown with your quad model
            net.RemoteBarrierPlace += (id, bi, p, r, sz) => Barrier.RemotePlace(id, bi, p, r, sz, scale);
            net.RemoteBarrierGone += Barrier.RemoteGone;
            net.RemoteBarriersAllGone += Barrier.RemoteGoneAll;
            net.Captured += Barrier.ClearAll;   // a point: every wall goes, everybody's
            net.Ended += OnEnded;
            Osd.Dead = () => net != null && net.RespawnIn > 0f ? "RESPAWN IN " + Mathf.CeilToInt(net.RespawnIn) : null;
            // a rocket hit flashes; the slow drain while carrying the flag does not (it shows in the OSD's health)
            net.LocalHit += hp => { if (hp > 0 && hp < lastHp - 5) game.race.Flash("Treffer · " + hp + " %", SlotColor[0]); lastHp = hp; };
            net.LocalDied += OnDied;
            net.LocalRespawn += (p, r) => { if (ctf) game.drone.SetSpawn(p, r); game.ResetDrone(false); };
            Rocket.Fired += OnFired;
            game.drone.Broke += OnBroke;
            raceBoard = Osd.Board;   // combat on a track: the race bridge's times go below the hits
            Osd.Board = Board;
        }

        System.Func<string> raceBoard;

        /// <summary>The game is won: the winner big for 15 s; then everybody just flies on (a new game = host again).</summary>
        void OnEnded()
        {
            int w = net.Winner;
            if (ctf) game.race.Flash("TEAM " + CombatNet.TeamName(w).ToUpperInvariant() + " GEWINNT", TeamColor(w), 15f);
            else game.race.Flash(s.PeerName(w).ToUpperInvariant() + " GEWINNT", ColorOf(w), 15f);
        }

        public void End()
        {
            if (net == null) return;
            Rocket.Fired -= OnFired;
            Arsenal.ChargeChanged -= OnCharge;
            Rocket.RemoteProtected = null;
            DroneController.SpawnProtection = 0f;
            Arsenal.NoWalls = false;
            Rocket.HitLocalQuad -= OnRocketHit;
            Barrier.Started -= net.BarrierStart;
            Barrier.Placed -= net.BarrierPlace;
            Barrier.Removed -= net.BarrierGone;
            Barrier.ClearAll();
            Osd.Dead = null;
            Barrier.RemoteQuad = null;
            Arsenal.Reset();
            game.drone.Broke -= OnBroke;
            game.drone.Physics.boost = 1f;
            net.Dispose();
            net = null;
            if (Osd.Board == (System.Func<string>)Board) Osd.Board = raceBoard;
            raceBoard = null;
            foreach (var d in drones.Values) if (d) Object.Destroy(d.gameObject);
            drones.Clear();
            if (map) Object.Destroy(map);
            if (ctf) { game.ClearTrack(); game.ResetDrone(); }   // the normal launch pad again; the flag and bases are gone
        }

        // ------------------------------------------------------------------ the built-in layout of each world
        /// <summary>Centre and base radius per world; the flag sits on whatever is in the middle (arena: the deck roof).</summary>
        static void Plan(string world, out Vector3 centre, out float radius, out float sc)
        {
            sc = 1f;
            switch (world)
            {
                case "city": centre = Vector3.zero; radius = 26f; break;      // the plaza, bases at its corners
                case "jungle": centre = Vector3.zero; radius = 18f; break;    // the clearing
                default: centre = Vector3.zero; radius = 38f; break;          // arena: around the parking deck
            }
        }

        void Layout(string world)
        {
            mapId = world;
            Physics.SyncTransforms();   // a world switched on just now must be in the physics scene for the ground checks
            Plan(world, out var c, out float radius, out scale);
            if (world == "valley")   // the valley has its own layout: flag on the high hill, the two base towers and two outposts
            {
                var hill = new Vector3(ValleyBuilder.HighHill.x, 0f, ValleyBuilder.HighHill.y);
                flagHome = Ground(hill) + Vector3.up * 1.5f;
                var vb = new[] { ValleyBuilder.RedBase, ValleyBuilder.BlueBase };   // the two base towers
                for (int i = 0; i < bases.Length; i++)
                {
                    var p = Ground(vb[i]);
                    bases[i] = p;
                    var look = hill - p; look.y = 0f;
                    baseRots[i] = Quaternion.LookRotation(look.sqrMagnitude > 1e-4f ? look : Vector3.forward, Vector3.up);
                }
                BuildMap();
                return;
            }
            flagHome = Ground(c) + Vector3.up * 1.5f * scale;
            for (int i = 0; i < bases.Length; i++)
            {
                float a = TeamAngle[i] * Mathf.Deg2Rad;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                var p = FreeSpot(c, dir, radius);
                bases[i] = p;
                var look = c - p; look.y = 0f;
                baseRots[i] = Quaternion.LookRotation(look.sqrMagnitude > 1e-4f ? look : Vector3.forward, Vector3.up);
            }
            BuildMap();
        }

        /// <summary>The highest surface under p (the floor if nothing is hit).</summary>
        Vector3 Ground(Vector3 p)
        {
            float up = 40f * scale;
            int n = Physics.RaycastNonAlloc(p + Vector3.up * up, Vector3.down, hits, up + 5f, Layers.WorldMask, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                if (IsQuad(hits[i])) continue;
                best = Mathf.Max(best, hits[i].point.y);
            }
            return new Vector3(p.x, float.IsNegativeInfinity(best) ? 0f : best, p.z);
        }

        /// <summary>A free spot along the direction, from the radius outwards (inwards if that does not help).</summary>
        Vector3 FreeSpot(Vector3 c, Vector3 dir, float radius)
        {
            float step = radius * 0.12f;
            for (int k = 0; k < 16; k++)
            {
                float r = radius + (k % 2 == 0 ? 1f : -1f) * (k / 2) * step;
                var g = Ground(c + dir * r);
                if (!Physics.CheckSphere(g + Vector3.up * 1.8f * scale, BasePad * 0.4f * scale, Layers.WorldMask, QueryTriggerInteraction.Ignore)) return g;   // room for the whole base
            }
            return Ground(c + dir * radius);
        }

        void BuildMap()
        {
            if (map) Object.Destroy(map);
            map = new GameObject("Combat Map");
            if (ctf)
            {
                for (int i = 0; i < basePads.Length; i++)
                    basePads[i] = Prims.Make(PrimitiveType.Cylinder, map.transform, bases[i] + Vector3.up * 0.02f * scale, new Vector3(BasePad, 0.03f, BasePad) * scale,
                                             MaterialLib.LitColor(TeamColor(i)), false, "Base " + CombatNet.TeamName(i));
                flag = new GameObject("Flag").transform;
                flag.SetParent(map.transform, false);
                Prims.Make(PrimitiveType.Cylinder, flag, new Vector3(0, 1.5f, 0), new Vector3(0.08f, 1.5f, 0.08f), MaterialLib.LitColor(new Color(0.9f, 0.9f, 0.9f)), false, "Pole");
                Prims.Make(PrimitiveType.Cube, flag, new Vector3(0.6f, 2.6f, 0), new Vector3(1.2f, 0.7f, 0.04f), MaterialLib.UnlitColor(Color.white), false, "Cloth");
                flag.localScale = Vector3.one * scale;
                // the carrier's beacon: a tall light column everyone sees from across the map
                beam = Prims.Make(PrimitiveType.Cylinder, map.transform, Vector3.zero, new Vector3(0.5f, 25f, 0.5f) * scale,
                                  MaterialLib.AdditiveColor(new Color(1f, 0.9f, 0.4f, 0.6f)), false, "CarrierBeam").transform;
                beam.gameObject.SetActive(false);
                var mark = Prims.Make(PrimitiveType.Cube, map.transform, Vector3.zero, Vector3.one * 0.7f * scale, MaterialLib.UnlitColor(new Color(1f, 0.15f, 0.1f)), false, "CarrierMark");
                var mr = mark.GetComponent<Renderer>();
                mr.sharedMaterials = new[] { mr.sharedMaterial, MaterialLib.XRay };
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                carrierMark = mark.transform;
                carrierMark.gameObject.SetActive(false);
                BuildGates();
            }
        }

        // ------------------------------------------------------------------ boost gates (capture the flag only)
        // A ring halfway between every base and the flag, facing along that way: flying through gives a few seconds
        // of extra thrust and a push - the quick way to the flag and on into an opponent's base. Purely local (your own
        // quad gets faster; the others just see it), so nothing goes over the net.
        const float BoostTime = 3f, BoostThrust = 1.6f, BoostKick = 4f, CarrierThrust = 0.8f;
        readonly List<(Vector3 c, Vector3 n, float r)> gates = new List<(Vector3, Vector3, float)>();
        readonly List<float> gateSide = new List<float>();
        float boostUntil;
        Transform beam, carrierMark;
        Vector3 flagShown;
        bool flagFlying;
        FlagState lastFlagState;

        void BuildGates()
        {
            gates.Clear(); gateSide.Clear();
            var glow = MaterialLib.AdditiveColor(new Color(0.2f, 0.9f, 1f, 0.9f));
            for (int i = 0; i < bases.Length; i++)
            {
                Vector3 a = bases[i], b = flagHome;
                Vector3 mid = Vector3.Lerp(a, b, 0.5f);
                var g = Ground(mid);
                float r = 3f * scale;
                var c = g + Vector3.up * (r + 2.5f * scale);
                var n = b - a; n.y = 0f;
                if (n.sqrMagnitude < 1e-4f) continue;
                n.Normalize();
                var rot = Quaternion.LookRotation(n, Vector3.up);
                var ring = new GameObject("BoostGate").transform;
                ring.SetParent(map.transform, false);
                ring.SetPositionAndRotation(c, rot);
                const int seg = 16;
                for (int k = 0; k < seg; k++)
                {
                    float ang = (k + 0.5f) / seg * Mathf.PI * 2f;
                    var lp = new Vector3(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r, 0f);
                    Prims.Make(PrimitiveType.Cube, ring, lp, new Vector3(2f * Mathf.PI * r / seg * 1.05f, 0.25f * scale, 0.25f * scale), glow, false, "Seg",
                               Quaternion.Euler(0f, 0f, ang * Mathf.Rad2Deg + 90f));
                }
                gates.Add((c, n, r));
                gateSide.Add(0f);
            }
        }

        /// <summary>Through a ring: boost. Carrying the flag: heavier (less thrust).</summary>
        void UpdateEffects()
        {
            var d = game.drone;
            Vector3 p = d.transform.position;
            for (int i = 0; i < gates.Count; i++)
            {
                var (c, n, r) = gates[i];
                float side = Vector3.Dot(p - c, n);
                float prev = gateSide[i];
                gateSide[i] = side;
                if (prev == 0f || Mathf.Sign(prev) == Mathf.Sign(side)) continue;
                Vector3 inPlane = (p - c) - n * side;
                if (inPlane.magnitude > r) continue;
                boostUntil = Time.time + BoostTime;
                if (d.Body != null && !d.Destroyed) d.Body.linearVelocity += d.transform.forward * BoostKick * scale;
                Haptics.Pulse(0.6f, 0.12f);
                game.race.Flash("BOOST", new Color(0.3f, 0.9f, 1f));
            }
            bool carrying = net.Flag.state == FlagState.Carried && net.Flag.carrier == s.LocalId;
            d.Physics.boost = (Time.time < boostUntil ? BoostThrust : 1f) * (carrying ? CarrierThrust : 1f);
        }

        static bool IsQuad(RaycastHit h)
        {
            var rb = h.rigidbody;
            return rb != null && (rb.GetComponent<DroneController>() != null || rb.GetComponentInParent<DroneDebris>() != null);
        }

        // ------------------------------------------------------------------ events
        void OnFired(Vector3 origin, Vector3 dir, float speed, bool heavy) { if (net != null && net.MapReady && !game.drone.Destroyed) net.Fire(origin, dir, speed, heavy); }

        void OnCharge(bool on) { if (net != null && net.MapReady) net.Charge(on); }

        void OnRocketHit(int shooter, int damage) { if (net != null && !game.drone.Destroyed) net.HitBy(shooter, damage); }

        void OnBroke() { if (!hostKill) net?.ReportCrash(); hostKill = false; }   // crashed into the map by yourself

        void OnDied(int killer)
        {
            if (game.drone.Destroyed) return;
            hostKill = true;
            game.drone.Break(Vector3.up, 2.2f);
        }

        public void Tick()
        {
            if (net == null) return;
            if (ctf && !placed && s.LocalId >= 0 && net.MapReady && net.HasTeam)   // map and team known: start at your base
            {
                placed = true;
                int t = net.TeamOf(s.LocalId);
                game.drone.SetSpawn(SpawnPosition(s.LocalId), SpawnRotation(s.LocalId));
                game.ResetDrone(false);
                game.race.Flash("Team " + CombatNet.TeamName(t), TeamColor(t));
            }
            Arsenal.NoWalls = net.GameOver;   // won: shooting stays (harms nobody else), no more walls
            // walls: at most about 100 on the map, shared by everybody (each wall is a few objects to draw)
            Barrier.MaxPerPlayer = Mathf.Clamp(100 / Mathf.Max(1, net.Players.Count), 10, 25);
            net.Tick();
            string quad = game.drone.Preset.id;
            foreach (var p in net.Players.Values)
            {
                if (p.id == s.LocalId) continue;
                if (!drones.TryGetValue(p.id, out var d) || d == null) { d = RemoteDrone.Create(p.name, ColorOf(p.id)); d.PlayerId = p.id; drones[p.id] = d; }
                d.SetTeamColor(ctf ? TeamColor(p.team) : ColorOf(p.id));   // capture the flag: the team's colour (known a moment after joining)
                d.SetProtected(net.Protected(p.id));
                d.ShowGun(true);
                d.Set(quad, p.pos, p.rot, p.visible);
                bool carries = ctf && net.Flag.state == FlagState.Carried && net.Flag.carrier == p.id;
                d.SetName(carries ? p.name + "  [FLAGGE]" : p.name);
                d.SetHighlight(carries);   // red outline, also seen through walls
            }
            var gone = goneTmp; gone.Clear();
            foreach (var id in drones.Keys) if (!net.Players.ContainsKey(id)) gone.Add(id);
            foreach (int id in gone) { if (drones[id]) Object.Destroy(drones[id].gameObject); drones.Remove(id); }
            if (!ctf) return;
            if (flag.gameObject.activeSelf == net.GameOver) flag.gameObject.SetActive(!net.GameOver);   // over: the flag is gone
            var f = net.Flag;
            bool carried = f.state == FlagState.Carried && net.Players.TryGetValue(f.carrier, out var c);
            Vector3 at = carried ? (f.carrier == s.LocalId ? game.drone.transform.position : net.Players[f.carrier].pos) + Vector3.up * 0.25f * scale
                                 : f.pos - Vector3.up * 1.5f * scale;
            // dropped: it hangs in the air where the carrier went down, gently bobbing. Back home (time up or a capture):
            // it flies there instead of jumping
            if (f.state == FlagState.Dropped) at += Vector3.up * Mathf.Sin(Time.time * 2f) * 0.15f * scale;
            if (f.state == FlagState.Home && lastFlagState == FlagState.Dropped) flagFlying = true;
            lastFlagState = f.state;
            if (flagFlying && f.state == FlagState.Home)
            {
                flagShown = Vector3.MoveTowards(flagShown, at, Mathf.Max(20f * scale, (flagShown - at).magnitude * 1.5f) * Time.deltaTime);
                if ((flagShown - at).sqrMagnitude < 0.01f * scale * scale) flagFlying = false;
                at = flagShown;
            }
            else flagFlying = false;
            flagShown = at;
            flag.position = at;
            flag.rotation = Quaternion.identity;   // upright above the quad, whatever it does
            flag.localScale = Vector3.one * scale * (carried ? 0.4f : 1f);
            // a red diamond over a carrier, seen through walls: where he is, from anywhere on the map
            bool showMark = carried && f.carrier != s.LocalId;
            if (carrierMark && carrierMark.gameObject.activeSelf != showMark) carrierMark.gameObject.SetActive(showMark);
            if (showMark)
            {
                carrierMark.position = at + Vector3.up * 2.2f * scale;
                carrierMark.rotation = Quaternion.Euler(45f, Time.time * 90f, 45f);
            }
            // the beam stands over a carrier (not over yourself: it would stand in your view)
            bool showBeam = carried && f.carrier != s.LocalId;
            if (beam && beam.gameObject.activeSelf != showBeam) beam.gameObject.SetActive(showBeam);
            if (showBeam) beam.position = at + Vector3.up * 25f * scale;
            UpdateEffects();
        }

        readonly List<CombatPlayer> boardTmp = new List<CombatPlayer>();

        string Board()
        {
            if (net == null) return "";
            var sb = new StringBuilder();
            var list = boardTmp; list.Clear();
            list.AddRange(net.Players.Values);
            if (ctf)
            {
                // the score, then each team with its players (team first, then points, then hits)
                sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(TeamColor(0))).Append(">ROT ").Append(net.TeamScore[0]).Append("</color> : <color=#")
                  .Append(ColorUtility.ToHtmlStringRGB(TeamColor(1))).Append('>').Append(net.TeamScore[1]).Append(" BLAU</color>");
                if (net.GameOver) sb.Append("\n<color=#").Append(ColorUtility.ToHtmlStringRGB(TeamColor(net.Winner))).Append(">TEAM ")
                                    .Append(CombatNet.TeamName(net.Winner).ToUpperInvariant()).Append(" HAT GEWONNEN</color>");
                list.Sort((a, b) => a.team != b.team ? a.team.CompareTo(b.team) : b.caps != a.caps ? b.caps.CompareTo(a.caps) : b.frags.CompareTo(a.frags));
            }
            else
            {
                sb.Append("ABSCHÜSSE");
                if (net.GameOver) sb.Append("\n<color=#").Append(ColorUtility.ToHtmlStringRGB(ColorOf(net.Winner))).Append('>')
                                    .Append(s.PeerName(net.Winner).ToUpperInvariant()).Append(" HAT GEWONNEN</color>");
                list.Sort((a, b) => b.frags.CompareTo(a.frags));
            }
            foreach (var p in list)
                sb.Append('\n').Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(ctf ? TeamColor(p.team) : ColorOf(p.id))).Append('>')
                  .Append(p.name).Append(p.id == s.LocalId ? " (du)" : "").Append("</color>  ").Append(ctf ? p.caps + " · " : "").Append(p.frags).Append(ctf ? " Abschüsse" : "")
                  .Append(net.Flag.state == FlagState.Carried && net.Flag.carrier == p.id ? "  + FLAGGE" : "");
            var me = net.Me;
            if (me != null) sb.Append("\nDein Leben: ").Append(me.alive ? me.hp + " %" : "zerstört");
            if (!net.MapReady) sb.Append("\nKarte wird geladen ...");
            if (ctf && net.Flag.state == FlagState.Carried && net.Flag.carrier == s.LocalId)
                sb.Append("\n\nDU HAST DIE FLAGGE\nschwerer, verlierst Leben - ab in die Basis von Team " + CombatNet.TeamName(1 - net.TeamOf(s.LocalId)));
            if (!ctf && raceBoard != null && game.race.Finished) sb.Append("\n\n").Append(raceBoard());
            return sb.ToString();
        }

        public IEnumerable<string> Lines()
        {
            yield return NetConst.ModeName(s.Mode) + " · " + (s.IsHost ? "Host" : "Mitspieler") + " · " + s.Status;
            if (net == null) yield break;
            if (ctf) yield return "Rot " + net.TeamScore[0] + " : " + net.TeamScore[1] + " Blau";
            foreach (var p in net.Players.Values)
                yield return (ctf ? "Team " + CombatNet.TeamName(p.team) + "   " : "") + p.name + (p.id == s.LocalId ? " (du)" : "") + "   " +
                             (ctf ? p.caps + " Flaggen · " : "") + p.frags + " Abschüsse · " + p.deaths + "× zerstört   " + (p.alive ? p.hp + " %" : "zerstört");
        }

        // ------------------------------------------------------------------ ICombatLocal
        public bool LocalState(out Vector3 pos, out Quaternion rot, out Vector3 vel)
        {
            var d = game.drone;
            pos = d.transform.position; rot = d.transform.rotation; vel = d.Body.linearVelocity;
            return !d.Destroyed;
        }

        /// <summary>A player's start: his team's base - the first in the middle, the others on a ring around it, in
        /// player-number order within the team.</summary>
        public Vector3 SpawnPosition(int id)
        {
            int t = Mathf.Clamp(net != null ? net.TeamOf(id) : 0, 0, CombatNet.Teams - 1);
            int k = 0;
            if (net != null) foreach (var p in net.Players.Values) if (p.id != id && p.team == t && p.id < id) k++;
            Vector3 c = bases[t];
            if (k > 0)
            {
                float a = (k - 1) * (360f / 7f) * Mathf.Deg2Rad;   // up to 7 around the middle one
                c = Ground(c + baseRots[t] * new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * BasePad * 0.3f * scale);
                if (Mathf.Abs(c.y - bases[t].y) > 0.5f * scale) c.y = bases[t].y;   // not onto something next to the plate
            }
            return c + Vector3.up * 0.6f * scale;
        }
        public Quaternion SpawnRotation(int id) => baseRots[Mathf.Clamp(net != null ? net.TeamOf(id) : 0, 0, CombatNet.Teams - 1)];
        public Vector3 BasePosition(int team) => bases[Mathf.Clamp(team, 0, CombatNet.Teams - 1)];
        public Vector3 FlagHome => flagHome;
        public float Scale => scale;
        public string MapId() => mapId;

        public void ApplyMap(string id)
        {
            if (game.view.World != id) game.SetWorld(id);
            if (ctf) game.ClearTrack();
            Layout(id);
        }
    }
}

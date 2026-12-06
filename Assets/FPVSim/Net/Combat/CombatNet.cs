using System;
using System.Collections.Generic;
using UnityEngine;

namespace FPVSim.Net.Combat
{
    /// <summary>What the combat layer needs from the game (implemented by the game, which this assembly never sees).</summary>
    public interface ICombatLocal
    {
        /// <summary>Your quad's state; false while it is wrecked.</summary>
        bool LocalState(out Vector3 pos, out Quaternion rot, out Vector3 vel);
        /// <summary>Where a player (id) starts on the current map: capture the flag at their team's base.</summary>
        Vector3 SpawnPosition(int id);
        Quaternion SpawnRotation(int id);
        /// <summary>Capture the flag: the centre of a team's base (0 red, 1 blue).</summary>
        Vector3 BasePosition(int team);
        /// <summary>Where the flag stands in the middle of the map.</summary>
        Vector3 FlagHome { get; }
        /// <summary>1 in the virtual worlds; smaller in your room (whoop scale): radii shrink with it.</summary>
        float Scale { get; }
        /// <summary>Host: the map (world id). Client: switch to the host's map.</summary>
        string MapId();
        void ApplyMap(string id);
    }

    public enum FlagState : byte { Home, Carried, Dropped }

    public sealed class CombatPlayer
    {
        public int id;
        public string name;
        public Vector3 pos, vel;
        public Quaternion rot = Quaternion.identity;
        public int hp = CombatNet.MaxHp;
        public bool alive = true;
        public bool visible;
        public int frags, deaths, caps;
        /// <summary>Capture the flag: 0 red, 1 blue (-1 = not told yet). Combat on a track: -1, everybody for himself.</summary>
        public int team = -1;
        internal float protectedUntil;
        public int Slot => id;
        internal readonly List<(float t, Vector3 p, Quaternion r)> samples = new List<(float, Vector3, Quaternion)>();
    }

    public sealed class CombatFlag
    {
        public FlagState state;
        public int carrier = -1;
        public Vector3 pos;
        internal float droppedAt;
    }

    /// <summary>
    /// Multiplayer combat on top of the session (on a track everybody against everybody, capture the flag in two teams) - every headset plays its own game:
    /// it flies its own quad, sends where it is (25 times a second, unreliable) and reports what happens TO IT as
    /// reliable events. Nobody decides for anyone else (friends playing; no anti-cheat):
    /// - a shot is sent once (origin, direction, speed); every headset flies the rocket itself, and the one it hits
    ///   decides that it was hit (its own quad, exactly where it really is), loses health and, at zero, reports its death;
    /// - capture the flag is team red against team blue: the host deals the teams (a newcomer joins the smaller one);
    ///   team mates' shots do no harm;
    /// - the flag: the one who touches it takes it and says so (two at once: the lower player number wins), the carrier
    ///   reports dropping it (down) and carrying it into the other team's base (touchdown, a point for the team) - then
    ///   everybody starts again from their base;
    ///   a dropped flag goes home after a while on every headset by itself;
    /// - score: everybody counts the same reported events. The host only sends the map and the current state to a
    ///   newcomer. Two kinds: capture the flag (one flag in the middle, a base per player) and combat on a race track.
    /// Message types 21+ (the race layer uses 1..7, both can run on one session).
    /// </summary>
    public sealed class CombatNet : IDisposable
    {
        public const int MaxHp = 100;
        // damage per hit comes from Rocket (shot 30 = 3-4 hits, rocket up to 100 over its blast, your own included)
        /// <summary>Health the flag carrier loses per second (the flag is heavy: hurry home).</summary>
        public const float CarrierDrain = 1f;
        public const int Teams = 2;
        /// <summary>Capture the flag: this many touchdowns win the game - then it is over (no flag; a new game = host again).</summary>
        public const int WinScore = 5;
        /// <summary>Combat, everybody for himself: this many kills win - then it is over (shots harm nobody else, no walls).</summary>
        public const int FragLimit = 10;
        /// <summary>Seconds after every spawn without damage (shots fly through); shooting works - against spawn campers.</summary>
        public const float SpawnProtection = 2f;
        const byte MsgState = 21, MsgShot = 22, MsgHp = 23, MsgDeath = 24, MsgRespawn = 25, MsgFlag = 26, MsgSnapshot = 27,
                   MsgCapture = 28, MsgMap = 29, MsgBarStart = 31, MsgBarPlace = 32, MsgBarGone = 33, MsgCharge = 34, MsgTeam = 35;
        const float StateHz = 25f, Delay = 0.1f, PickRadius = 3f, CaptureRadius = 4.5f, RespawnAfter = 3f, ReturnAfter = 15f;

        readonly NetSession s;
        readonly ICombatLocal local;
        public readonly bool Ctf;
        /// <summary>Where the flag scores: false = your own base (every man for himself), true = an opponent's base
        /// (touchdown). The host's choice; clients learn it with the map.</summary>
        // capture the flag scores by touchdown only: the flag into an opponent's base
        public readonly Dictionary<int, CombatPlayer> Players = new Dictionary<int, CombatPlayer>();
        public readonly CombatFlag Flag = new CombatFlag();
        /// <summary>Capture the flag: points per team (0 red, 1 blue).</summary>
        public readonly int[] TeamScore = new int[Teams];
        // teams as the host told them; kept apart from Players: a team can arrive before the player's join message
        readonly Dictionary<int, int> teamOf = new Dictionary<int, int>();
        /// <summary>A player's team (-1 = none / not told yet).</summary>
        public int TeamOf(int id) => teamOf.TryGetValue(id, out var t) ? t : -1;
        /// <summary>Capture the flag: your team is known (before, you do not play yet).</summary>
        public bool HasTeam => !Ctf || TeamOf(s.LocalId) >= 0;
        /// <summary>Client: the host's map is set up. Host: always.</summary>
        public bool MapReady { get; private set; }

        /// <summary>A rocket was fired by another player: shooter, origin, direction, speed (fly it here too).</summary>
        public event Action<int, Vector3, Vector3, float, bool> RemoteShot;
        /// <summary>Your health changed (rocket hit, the flag's weight, a new life).</summary>
        public event Action<int> LocalHit;
        /// <summary>You are down (killer id, -1 = crash / exhausted): break the quad.</summary>
        public event Action<int> LocalDied;
        /// <summary>You are back at your spawn.</summary>
        public event Action<Vector3, Quaternion> LocalRespawn;
        public event Action<string> News;
        /// <summary>Another player started / stopped charging a shot (their gun glows).</summary>
        public event Action<int, bool> RemoteCharge;
        /// <summary>Somebody scored: a new round (every headset clears all barriers itself).</summary>
        public event Action Captured;
        /// <summary>The game is won (capture the flag: WinScore touchdowns; combat: FragLimit kills) - it is over.</summary>
        public event Action Ended;
        /// <summary>Over: every headset counts the same events, so it ends everywhere alike; a newcomer sees it from the
        /// scores in the snapshot.</summary>
        public bool GameOver => Winner >= 0;
        /// <summary>Capture the flag: the winning team; combat: the winning player's number (-1 = still running).</summary>
        public int Winner
        {
            get
            {
                if (Ctf) return TeamScore[0] >= WinScore ? 0 : TeamScore[1] >= WinScore ? 1 : -1;
                int w = -1, best = FragLimit - 1;
                foreach (var p in Players.Values) if (p.frags > best || (p.frags == best && w >= 0 && p.id < w)) { best = p.frags; w = p.id; }
                return w;
            }
        }
        /// <summary>Another player's barrier: started (origin, direction, speed) / placed (position, rotation, size) / gone.</summary>
        /// <summary>Barrier messages: owner, the owner's number for that barrier, then the data.</summary>
        public event Action<int, int, Vector3, Vector3, float, bool> RemoteBarrierStart;
        public event Action<int, int, Vector3, Quaternion, float> RemoteBarrierPlace;
        public event Action<int, int> RemoteBarrierGone;
        /// <summary>A player left: all of their barriers go.</summary>
        public event Action<int> RemoteBarriersAllGone;
        /// <summary>Seconds until you are back after going down (0 while alive).</summary>
        public float RespawnIn => respawnAt > 0f ? Mathf.Max(0f, respawnAt - Time.unscaledTime) : 0f;

        float stateAt, respawnAt = -1f, drainAcc;

        public CombatPlayer Me => Players.TryGetValue(s.LocalId, out var p) ? p : null;

        public CombatNet(NetSession session, ICombatLocal game, bool ctf)
        {
            s = session; local = game; Ctf = ctf;
            s.Message += OnMessage;
            s.PeerJoined += OnJoined;
            s.PeerLeft += OnLeft;
            MapReady = s.IsHost || !ctf;
            Flag.pos = local.FlagHome;
            foreach (var p in s.Peers) OnJoined(p.id, p.name);
        }

        public void Dispose()
        {
            s.Message -= OnMessage;
            s.PeerJoined -= OnJoined;
            s.PeerLeft -= OnLeft;
        }

        float R(float r) => r * local.Scale;

        void OnJoined(int id, string name)
        {
            if (!Players.ContainsKey(id)) Players[id] = new CombatPlayer { id = id, name = name, team = TeamOf(id) };
            // capture the flag: the host puts everybody in a team - a newcomer into the smaller one, so the teams even
            // out again after players left (3 v 1 after two left: the next two both go to the one)
            if (Ctf && s.IsHost && TeamOf(id) < 0)
            {
                int t = id == s.LocalId ? 0 : SmallerTeam();
                SetTeam(id, t);
                if (id != s.LocalId) { s.Begin().Byte((byte)id).Byte((byte)t); s.Send(MsgTeam, true); }   // everybody, the newcomer too
            }
            if (s.IsHost && id != s.LocalId)   // the newcomer learns the map and how things stand right now
            {
                if (Ctf) { s.Begin().Str(local.MapId()).Byte(1); s.Send(MsgMap, true, id); }   // (the byte once chose the scoring; kept for the layout)
                var w = s.Begin().Byte((byte)Flag.state).Byte((byte)(Flag.carrier < 0 ? 255 : Flag.carrier)).Vec(Flag.pos)
                             .UShort((ushort)TeamScore[0]).UShort((ushort)TeamScore[1]).Byte((byte)Players.Count);
                foreach (var p in Players.Values)
                    w.Byte((byte)p.id).UShort((ushort)p.frags).UShort((ushort)p.deaths).UShort((ushort)p.caps).Byte((byte)p.hp).Byte((byte)(p.team < 0 ? 255 : p.team));
                s.Send(MsgSnapshot, true, id);
            }
        }

        int SmallerTeam()
        {
            int a = 0, b = 0;
            foreach (var kv in teamOf) if (Players.ContainsKey(kv.Key)) { if (kv.Value == 0) a++; else if (kv.Value == 1) b++; }
            return b < a ? 1 : 0;
        }

        void SetTeam(int id, int t)
        {
            if (t < 0 || t >= Teams) { teamOf.Remove(id); t = -1; }
            else teamOf[id] = t;
            if (Players.TryGetValue(id, out var p)) p.team = t;
        }

        void OnLeft(int id)
        {
            // the carrier left: the flag stays where it was seen last, free for everybody
            if (Flag.state == FlagState.Carried && Flag.carrier == id && Players.TryGetValue(id, out var p)) SetFlag(FlagState.Dropped, -1, p.pos, false);
            Players.Remove(id);
            teamOf.Remove(id);
            RemoteBarriersAllGone?.Invoke(id);
        }

        // ------------------------------------------------------------------ your own events
        /// <summary>You fired: everybody flies the rocket, whoever it hits decides.</summary>
        public void Fire(Vector3 origin, Vector3 dir, float speed, bool heavy)
        {
            s.Begin().Vec(origin).Vec(dir).Float(speed).Bool(heavy);
            s.Send(MsgShot, true);
        }

        // your barrier: every headset flies / places / removes it the same way
        public void BarrierStart(int id, Vector3 origin, Vector3 dir, float speed, bool follow) { s.Begin().UShort((ushort)id).Vec(origin).Vec(dir).Float(speed).Bool(follow); s.Send(MsgBarStart, true); }
        public void BarrierPlace(int id, Vector3 pos, Quaternion rot, float size) { s.Begin().UShort((ushort)id).Vec(pos).Rot(rot).Float(size); s.Send(MsgBarPlace, true); }
        public void Charge(bool on) { s.Begin().Bool(on); s.Send(MsgCharge, true); }
        public void BarrierGone(int id) { s.Begin().UShort((ushort)id); s.Send(MsgBarGone, true); }

        /// <summary>A shot or blast hit your quad (every rocket flies here too): who fired (-1 = your own) and how much.</summary>
        public void HitBy(int shooter, int damage)
        {
            var me = Me;
            if (me == null || !me.alive || damage <= 0) return;
            if (GameOver && shooter >= 0 && shooter != s.LocalId) return;   // over: shooting is just for fun, only your own rocket still hurts
            // capture the flag: a team mate's shot does nothing (your own rocket still hurts you)
            if (Ctf && shooter >= 0 && shooter != s.LocalId && TeamOf(shooter) >= 0 && TeamOf(shooter) == TeamOf(s.LocalId)) return;
            SetMyHp(me.hp - damage);
            if (me.hp <= 0) Die(shooter == s.LocalId ? -1 : shooter);   // your own rocket: no frag for anybody
        }

        /// <summary>Your quad broke on the map by itself.</summary>
        public void ReportCrash() { if (Me != null && Me.alive) Die(-1); }

        void SetMyHp(int hp)
        {
            var me = Me;
            if (me == null) return;
            me.hp = Mathf.Clamp(hp, 0, MaxHp);
            s.Begin().Byte((byte)me.hp);
            s.Send(MsgHp, true);
            LocalHit?.Invoke(me.hp);
        }

        void Die(int killer)
        {
            var me = Me;
            if (me == null || !me.alive) return;
            if (Flag.state == FlagState.Carried && Flag.carrier == s.LocalId) SetFlag(FlagState.Dropped, -1, me.pos, true);   // it stays in the air where you went down
            s.Begin().Byte((byte)(killer < 0 ? 255 : killer));
            s.Send(MsgDeath, true);
            OnDeath(s.LocalId, killer);
            respawnAt = Time.unscaledTime + RespawnAfter;
        }

        void Respawn()
        {
            respawnAt = -1f;
            var me = Me;
            if (me == null) return;
            me.alive = true;
            me.protectedUntil = Time.unscaledTime + SpawnProtection;
            s.Begin();
            s.Send(MsgRespawn, true);
            SetMyHp(MaxHp);
            LocalRespawn?.Invoke(local.SpawnPosition(me.id), local.SpawnRotation(me.id));
        }

        /// <summary>Changes the flag here and, if it is your doing, tells everybody.</summary>
        void SetFlag(FlagState st, int carrier, Vector3 pos, bool tell)
        {
            Flag.state = st; Flag.carrier = carrier; Flag.pos = pos;
            if (st == FlagState.Dropped) Flag.droppedAt = Time.unscaledTime;
            if (st == FlagState.Carried) drainAcc = 0f;
            if (!tell) return;
            s.Begin().Byte((byte)st).Byte((byte)(carrier < 0 ? 255 : carrier)).Vec(pos);
            s.Send(MsgFlag, true);
        }

        // ------------------------------------------------------------------ every frame
        public void Tick()
        {
            if (!s.Connected || s.Closed) return;
            float now = Time.unscaledTime;
            var me = Me;
            bool flying = local.LocalState(out var p, out var r, out var v);
            bool live = me != null && MapReady && flying && HasTeam;
            if (live)
            {
                me.pos = p; me.rot = r; me.vel = v;
                if (now >= stateAt)
                {
                    stateAt = now + 1f / StateHz;
                    s.Begin().Vec(p).RotQ(r).VecH(v);
                    s.Send(MsgState, false);
                }
            }
            foreach (var pl in Players.Values) if (pl.id != s.LocalId) Interpolate(pl, now - Delay);
            if (me != null && !me.alive && respawnAt > 0f && now >= respawnAt) Respawn();
            if (Ctf && MapReady) FlagRules(me, live, now);
        }

        void FlagRules(CombatPlayer me, bool live, float now)
        {
            // a dropped flag goes home by itself after a while (on every headset, nobody has to say it)
            if (GameOver) return;   // over: no flag any more
            if (Flag.state == FlagState.Dropped && now - Flag.droppedAt > ReturnAfter) { SetFlag(FlagState.Home, -1, local.FlagHome, false); News?.Invoke("Die Flagge ist wieder in der Mitte"); }
            if (me == null || !me.alive || !live) return;

            if (Flag.state == FlagState.Carried && Flag.carrier == s.LocalId)
            {
                Flag.pos = me.pos;
                // the flag is heavy: health runs out while you carry it
                drainAcc += CarrierDrain * Time.unscaledDeltaTime;
                if (drainAcc >= 1f)
                {
                    int d = Mathf.FloorToInt(drainAcc);
                    drainAcc -= d;
                    SetMyHp(me.hp - d);
                    if (me.hp <= 0) { Die(-1); return; }
                }
                // touchdown: the flag into the other team's base scores for your team
                int other = 1 - TeamOf(s.LocalId);
                if (other >= 0 && other < Teams && (me.pos - local.BasePosition(other)).magnitude < R(CaptureRadius))
                {
                    s.Begin().Byte((byte)other);
                    s.Send(MsgCapture, true);
                    OnCapture(s.LocalId, other);
                }
                return;
            }
            if (Flag.state != FlagState.Carried && (me.pos - Flag.pos).magnitude < R(PickRadius))
            {
                SetFlag(FlagState.Carried, s.LocalId, me.pos, true);
                News?.Invoke("Du hast die Flagge!");
            }
        }

        static void Interpolate(CombatPlayer pl, float t)
        {
            var sm = pl.samples;
            pl.visible = pl.alive && sm.Count > 0 && Time.unscaledTime - sm[sm.Count - 1].t < 2f;
            if (sm.Count == 0) return;
            if (t <= sm[0].t || sm.Count == 1) { pl.pos = sm[0].p; pl.rot = sm[0].r; return; }
            for (int i = sm.Count - 1; i > 0; i--)
            {
                if (sm[i - 1].t > t) continue;
                var a = sm[i - 1]; var b = sm[i];
                float k = b.t > a.t ? Mathf.Clamp01((t - a.t) / (b.t - a.t)) : 1f;
                pl.pos = Vector3.Lerp(a.p, b.p, k);
                pl.rot = Quaternion.Slerp(a.r, b.r, k);
                return;
            }
            pl.pos = sm[sm.Count - 1].p; pl.rot = sm[sm.Count - 1].r;
        }

        // ------------------------------------------------------------------ what everybody does with the events
        void OnDeath(int victim, int killer)
        {
            bool wasOver = GameOver;
            if (Players.TryGetValue(victim, out var v)) { v.alive = false; v.visible = false; v.hp = 0; v.deaths++; v.samples.Clear(); }
            if (killer >= 0 && Players.TryGetValue(killer, out var k)) k.frags++;
            if (victim == s.LocalId) LocalDied?.Invoke(killer);
            string vn = s.PeerName(victim);
            News?.Invoke(killer < 0 ? vn + " ist hinüber" : s.PeerName(killer) + " erwischt " + vn);
            if (!wasOver && GameOver) Ended?.Invoke();   // combat: the tenth kill
        }

        /// <summary>Just spawned (the respawn message came less than SpawnProtection ago): shots fly through him.</summary>
        public bool Protected(int id) => Players.TryGetValue(id, out var p) && Time.unscaledTime < p.protectedUntil;

        public static string TeamName(int t) => t == 0 ? "Rot" : t == 1 ? "Blau" : "-";

        /// <summary>A point for the scorer's team: the flag goes home and the round starts again - everybody resets themselves.</summary>
        void OnCapture(int who, int atBase)
        {
            if (GameOver) return;   // a late message after the end
            if (Players.TryGetValue(who, out var c)) c.caps++;
            int team = TeamOf(who);
            if (team >= 0) TeamScore[team]++;
            Flag.state = FlagState.Home; Flag.carrier = -1; Flag.pos = local.FlagHome;
            if (GameOver)
            {
                // won: the flag is gone for good, everybody just flies on
                Captured?.Invoke();
                Ended?.Invoke();
                return;
            }
            News?.Invoke("TOUCHDOWN " + TeamName(team).ToUpperInvariant() + ": " + s.PeerName(who) + "  ·  Rot " + TeamScore[0] + " : " + TeamScore[1] + " Blau");
            Captured?.Invoke();
            var me = Me;
            if (me != null) Respawn();   // also the ones down right now: full health, back to their base
        }

        void OnMessage(int from, byte type, NetReader r)
        {
            switch (type)
            {
                case MsgState:
                    if (!Players.TryGetValue(from, out var pl)) break;
                    var p = r.Vec(); var q = r.RotQ(); pl.vel = r.VecH();
                    // alive only comes with the respawn message: a late position from before a death must not bring a ghost back
                    pl.samples.Add((Time.unscaledTime, p, q));
                    if (pl.samples.Count > 10) pl.samples.RemoveAt(0);
                    break;
                case MsgShot:
                {
                    var o = r.Vec(); var d = r.Vec(); float sp = r.Float(); bool heavy = r.Bool();
                    RemoteShot?.Invoke(from, o, d, sp, heavy);
                    break;
                }
                case MsgHp:
                    if (Players.TryGetValue(from, out var h)) h.hp = r.Byte();
                    break;
                case MsgDeath:
                {
                    int killer = r.Byte();
                    OnDeath(from, killer == 255 ? -1 : killer);
                    break;
                }
                case MsgRespawn:
                    if (Players.TryGetValue(from, out var rp)) { rp.alive = true; rp.hp = MaxHp; rp.samples.Clear(); rp.protectedUntil = Time.unscaledTime + SpawnProtection; }
                    break;
                case MsgFlag:
                {
                    var st = (FlagState)r.Byte();
                    int c = r.Byte(); c = c == 255 ? -1 : c;
                    var pos = r.Vec();
                    if (GameOver) break;
                    // both took it at the same moment: the lower player number keeps it, the other lets go
                    if (st == FlagState.Carried && Flag.state == FlagState.Carried && Flag.carrier == s.LocalId && c != s.LocalId && s.LocalId < c) break;
                    SetFlag(st, c, pos, false);
                    if (st == FlagState.Carried) News?.Invoke(s.PeerName(c) + " hat die Flagge");
                    break;
                }
                case MsgCapture: OnCapture(from, r.Byte()); break;
                case MsgBarStart: { int bi = r.UShort(); var o = r.Vec(); var d = r.Vec(); float sp = r.Float(); RemoteBarrierStart?.Invoke(from, bi, o, d, sp, r.Bool()); break; }
                case MsgBarPlace: { int bi = r.UShort(); var bp = r.Vec(); var br = r.Rot(); RemoteBarrierPlace?.Invoke(from, bi, bp, br, r.Float()); break; }
                case MsgBarGone: RemoteBarrierGone?.Invoke(from, r.UShort()); break;
                case MsgCharge: RemoteCharge?.Invoke(from, r.Bool()); break;
                case MsgTeam:
                {
                    if (from != 0) break;   // only the host deals the teams
                    int id = r.Byte(), t = r.Byte();
                    SetTeam(id, t == 255 ? -1 : t);
                    break;
                }
                case MsgMap:
                    if (s.IsHost) break;
                    local.ApplyMap(r.Str());
                    r.Byte();
                    if (Flag.state == FlagState.Home) Flag.pos = local.FlagHome;
                    MapReady = true;
                    break;
                case MsgSnapshot:
                {
                    if (s.IsHost) break;
                    Flag.state = (FlagState)r.Byte();
                    int c = r.Byte(); Flag.carrier = c == 255 ? -1 : c;
                    Flag.pos = r.Vec();
                    if (Flag.state == FlagState.Dropped) Flag.droppedAt = Time.unscaledTime;
                    TeamScore[0] = r.UShort(); TeamScore[1] = r.UShort();
                    int n = r.Byte();
                    for (int i = 0; i < n; i++)
                    {
                        int id = r.Byte();
                        int fr = r.UShort(), de = r.UShort(), ca = r.UShort(), hp = r.Byte(), tm = r.Byte();
                        if (tm != 255) SetTeam(id, tm);
                        if (id == s.LocalId) continue;
                        if (Players.TryGetValue(id, out var sp)) { sp.frags = fr; sp.deaths = de; sp.caps = ca; sp.hp = hp; }
                    }
                    break;
                }
            }
        }
    }
}

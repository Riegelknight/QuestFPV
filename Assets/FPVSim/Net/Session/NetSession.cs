using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

namespace FPVSim.Net
{
    /// <summary>What a session is for. Race and combat never run at the same time.</summary>
    /// <summary>Race; capture the flag; combat (rockets in the host's world with its track, timed if it is finished).</summary>
    public enum NetMode : byte { Race = 1, Combat = 2, CombatRace = 3 }

    public static class NetConst
    {
        public static string ModeName(NetMode m) => m == 0 ? "Spiel" : m == NetMode.Race ? "Rennen" : m == NetMode.CombatRace ? "Combat" : "Capture the Flag";

        public const int Port = 47777;           // game traffic (host listens here)
        public const int DiscoveryPort = 47778;  // LAN beacons
        public const int MaxPlayers = 4;
        public const byte Version = 1;
        public const int MaxPayload = 1100;      // stays below the IPv6 minimum MTU with all headers
        public const int Broadcast = 255;        // "to everybody"
    }

    public sealed class NetPeer
    {
        public int id;
        public string name;
    }

    /// <summary>
    /// The shared session layer: 2-4 players over plain UDP, directly between the headsets (IPv6, also IPv4 in the
    /// LAN) - no relay, no server. Star topology: the host is player 0; clients talk to the host only, which passes
    /// messages on to the others. Two channels: unreliable (fire and forget, for positions) and reliable (resent
    /// until acknowledged, delivered in order, for events). Mode-agnostic: race and combat put their own message
    /// types on top. Sockets are read on a background thread; everything else happens in Poll() on the main thread.
    /// </summary>
    public sealed class NetSession : IDisposable
    {
        // packet: 'Q' 'F' version kind from to seq(2) | payload (msgType + body)
        const byte M0 = 0x51, M1 = 0x46;
        const int Header = 8;
        enum Kind : byte { Unreliable = 0, Reliable = 1, Ack = 2, Hello = 3, Welcome = 4, Reject = 5, Bye = 6, Ping = 7 }
        const byte MsgPeerJoined = 250, MsgPeerLeft = 251;
        const float ResendAfter = 0.2f, PingEvery = 1f, TimeoutAfter = 6f, HelloEvery = 0.5f, JoinGiveUp = 10f;

        /// <summary>Client joining with mode 0: "whatever the host plays" - set from the welcome.</summary>
        public NetMode Mode { get; private set; }
        public bool IsHost { get; }
        public int LocalId { get; private set; } = -1;
        public string LocalName { get; }
        public bool Connected => IsHost || LocalId >= 0;
        public bool Closed { get; private set; }
        public string Status { get; private set; } = "";
        public readonly List<NetPeer> Peers = new List<NetPeer>();   // everybody incl. yourself

        /// <summary>A player came (id, name) / left (id). Also for yourself once joined.</summary>
        public event Action<int, string> PeerJoined;
        public event Action<int> PeerLeft;
        /// <summary>A message for the mode layer: from, type, body.</summary>
        public event Action<int, byte, NetReader> Message;
        /// <summary>The session ended (reason for the player).</summary>
        public event Action<string> Ended;
        /// <summary>Client: the host's welcome arrived (Mode and LocalId are set). Raised inside Poll, before any
        /// later packet of the same Poll is handled - the mode layer must exist by then, or its messages are lost.</summary>
        public event Action Joined;

        sealed class Link
        {
            public int id;
            public EndPoint ep;
            public ushort sendSeq, recvNext;
            public readonly Dictionary<ushort, (byte[] data, int len, float sent)> unacked = new Dictionary<ushort, (byte[], int, float)>();
            public readonly Dictionary<ushort, byte[]> early = new Dictionary<ushort, byte[]>();
            public float lastHeard, lastPing;
        }

        readonly Socket sock;
        readonly Thread rxThread;
        readonly ConcurrentQueue<(byte[] data, int len, EndPoint ep)> inbox = new ConcurrentQueue<(byte[], int, EndPoint)>();
        readonly Dictionary<int, Link> links = new Dictionary<int, Link>();   // host: per client; client: [0] = host
        readonly NetWriter w = new NetWriter(), raw = new NetWriter();
        readonly NetReader r = new NetReader();
        volatile bool running = true;
        float helloAt, joinStarted;
        EndPoint hostEp;
        readonly int listenPort;

        public int Port => listenPort;

        NetSession(NetMode mode, bool host, string name, int port)
        {
            Mode = mode; IsHost = host; LocalName = string.IsNullOrEmpty(name) ? "Pilot" : name;
            try
            {
                sock = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp) { DualMode = true };
                sock.Bind(new IPEndPoint(IPAddress.IPv6Any, port));
            }
            catch (Exception)
            {
                sock?.Close();
                sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);   // no IPv6 on this network
                sock.Bind(new IPEndPoint(IPAddress.Any, port));
            }
            sock.ReceiveTimeout = 250;
            listenPort = ((IPEndPoint)sock.LocalEndPoint).Port;
            rxThread = new Thread(Receive) { IsBackground = true, Name = "FPV net" };
            rxThread.Start();
        }

        /// <summary>Opens a game as host (player 0) on the given port.</summary>
        public static NetSession Host(NetMode mode, string name, int port = NetConst.Port)
        {
            var s = new NetSession(mode, true, name, port) { LocalId = 0 };
            s.Peers.Add(new NetPeer { id = 0, name = s.LocalName });
            s.Status = "Warte auf Mitspieler";
            return s;
        }

        /// <summary>Joins the host at ep (IPv6 or IPv4); Connected once the host has answered.</summary>
        public static NetSession Join(NetMode mode, string name, IPEndPoint host)
        {
            var s = new NetSession(mode, false, name, 0);
            s.hostEp = host.AddressFamily == AddressFamily.InterNetwork && s.sock.AddressFamily == AddressFamily.InterNetworkV6
                ? new IPEndPoint(host.Address.MapToIPv6(), host.Port) : host;
            s.joinStarted = Time.unscaledTime;
            s.helloAt = 0f;
            s.Status = "Verbinde ...";
            return s;
        }

        // ------------------------------------------------------------------ sending
        /// <summary>Starts a message body: write the content into the returned writer, then Send.</summary>
        public NetWriter Begin() => w.Reset();

        /// <summary>Sends the body from Begin() as message type to one player or everybody (NetConst.Broadcast).</summary>
        public void Send(byte type, bool reliable, int to = NetConst.Broadcast)
        {
            if (Closed || !Connected) return;
            Route(LocalId, to, type, w.Buffer, w.Length, reliable);
        }

        void Route(int from, int to, byte type, byte[] body, int len, bool reliable)
        {
            if (IsHost)
            {
                foreach (var l in links.Values)
                    if (l.id != from && (to == NetConst.Broadcast || to == l.id)) Out(l, from, to, type, body, len, reliable);
            }
            else if (links.TryGetValue(0, out var h)) Out(h, from, to, type, body, len, reliable);
        }

        void Out(Link l, int from, int to, byte type, byte[] body, int len, bool reliable)
        {
            raw.Reset().Byte(M0).Byte(M1).Byte(NetConst.Version).Byte((byte)(reliable ? Kind.Reliable : Kind.Unreliable))
               .Byte((byte)from).Byte((byte)to).UShort(reliable ? l.sendSeq : (ushort)0).Byte(type);
            for (int i = 0; i < len; i++) raw.Byte(body[i]);
            var copy = new byte[raw.Length];
            Buffer.BlockCopy(raw.Buffer, 0, copy, 0, raw.Length);
            if (reliable) { l.unacked[l.sendSeq] = (copy, copy.Length, Time.unscaledTime); l.sendSeq++; }
            SendRaw(copy, copy.Length, l.ep);
        }

        void Control(Kind k, EndPoint ep, int from, int to, Action<NetWriter> body = null, ushort seq = 0)
        {
            raw.Reset().Byte(M0).Byte(M1).Byte(NetConst.Version).Byte((byte)k).Byte((byte)from).Byte((byte)to).UShort(seq);
            body?.Invoke(raw);
            SendRaw(raw.Buffer, raw.Length, ep);
        }

        void SendRaw(byte[] b, int n, EndPoint ep)
        {
            try { sock.SendTo(b, 0, n, SocketFlags.None, ep); } catch (Exception) { /* unreachable network: the timeout handles it */ }
        }

        // ------------------------------------------------------------------ receiving
        void Receive()
        {
            var buf = new byte[2048];
            while (running)
            {
                try
                {
                    EndPoint ep = sock.AddressFamily == AddressFamily.InterNetworkV6 ? new IPEndPoint(IPAddress.IPv6Any, 0) : new IPEndPoint(IPAddress.Any, 0);
                    int n = sock.ReceiveFrom(buf, ref ep);
                    if (n < Header || buf[0] != M0 || buf[1] != M1 || buf[2] != NetConst.Version) continue;
                    var copy = new byte[n];
                    Buffer.BlockCopy(buf, 0, copy, 0, n);
                    inbox.Enqueue((copy, n, ep));
                }
                catch (SocketException) { }
                catch (ObjectDisposedException) { return; }
                catch (Exception) { }
            }
        }

        /// <summary>Call every frame: handles what came in, resends, keeps the connection alive.</summary>
        public void Poll()
        {
            if (Closed) return;
            float now = Time.unscaledTime;
            while (inbox.TryDequeue(out var p)) Handle(p.data, p.len, p.ep, now);
            if (Closed) return;

            if (!IsHost && LocalId < 0)
            {
                if (now >= helloAt) { helloAt = now + HelloEvery; Control(Kind.Hello, hostEp, 255, 0, b => b.Byte((byte)Mode).Str(LocalName)); }
                if (now - joinStarted > JoinGiveUp) { End("Host antwortet nicht"); return; }
                return;
            }
            var drop = new List<int>();
            foreach (var l in links.Values)
            {
                foreach (var kv in l.unacked)
                    if (now - kv.Value.sent > ResendAfter) { SendRaw(kv.Value.data, kv.Value.len, l.ep); }
                var keys = new List<ushort>(l.unacked.Keys);
                foreach (var k in keys) { var e = l.unacked[k]; if (now - e.sent > ResendAfter) l.unacked[k] = (e.data, e.len, now); }
                if (now - l.lastPing > PingEvery) { l.lastPing = now; Control(Kind.Ping, l.ep, LocalId, l.id); }
                if (now - l.lastHeard > TimeoutAfter) drop.Add(l.id);
            }
            foreach (int id in drop)
            {
                if (IsHost) RemovePeer(id, true);
                else { End("Verbindung zum Host verloren"); return; }
            }
        }

        void Handle(byte[] d, int n, EndPoint ep, float now)
        {
            var kind = (Kind)d[3];
            int from = d[4], to = d[5];
            ushort seq = (ushort)(d[6] | (d[7] << 8));

            if (IsHost && kind == Kind.Hello) { OnHello(d, n, ep, now); return; }
            if (!IsHost && kind == Kind.Welcome) { OnWelcome(d, n, ep, now); return; }
            if (!IsHost && kind == Kind.Reject)
            {
                r.Set(d, Header, n - Header);
                End(r.Str());
                return;
            }

            var l = Find(ep);
            if (l == null) return;
            l.lastHeard = now;
            switch (kind)
            {
                case Kind.Bye:
                    if (IsHost) RemovePeer(l.id, true); else End("Host hat beendet");
                    return;
                case Kind.Ping: return;
                case Kind.Ack: l.unacked.Remove(seq); return;
                case Kind.Unreliable:
                    Deliver(from, to, d, n, false);
                    return;
                case Kind.Reliable:
                    Control(Kind.Ack, l.ep, LocalId, from, null, seq);
                    short diff = (short)(seq - l.recvNext);
                    if (diff < 0) return;                              // already had it
                    if (diff > 0) { if (!l.early.ContainsKey(seq)) l.early[seq] = d; return; }
                    Deliver(from, to, d, n, true);
                    l.recvNext++;
                    while (l.early.TryGetValue(l.recvNext, out var next))   // anything that came early is now in order
                    {
                        l.early.Remove(l.recvNext);
                        Deliver(next[4], next[5], next, next.Length, true);
                        l.recvNext++;
                    }
                    return;
            }
        }

        void Deliver(int from, int to, byte[] d, int n, bool reliable)
        {
            if (n <= Header) return;
            byte type = d[Header];
            if (IsHost && to != 0)   // pass it on to the other clients
                Route(from, to, type, Sub(d, Header + 1, n - Header - 1), n - Header - 1, reliable);
            if (to != NetConst.Broadcast && to != LocalId) return;
            r.Set(d, Header + 1, n - Header - 1);
            if (type == MsgPeerJoined) { int id = r.Byte(); string nm = r.Str(); AddPeer(id, nm); return; }
            if (type == MsgPeerLeft) { int id = r.Byte(); RemovePeer(id, false); return; }
            Message?.Invoke(from, type, r);
        }

        static byte[] Sub(byte[] d, int off, int len) { var b = new byte[len]; Buffer.BlockCopy(d, off, b, 0, len); return b; }

        Link Find(EndPoint ep)
        {
            foreach (var l in links.Values) if (l.ep.Equals(ep)) return l;
            return null;
        }

        // ------------------------------------------------------------------ joining
        void OnHello(byte[] d, int n, EndPoint ep, float now)
        {
            var known = Find(ep);
            if (known != null) { SendWelcome(known); return; }   // our welcome got lost
            r.Set(d, Header, n - Header);
            var mode = (NetMode)r.Byte();
            string name = r.Str();
            if (mode != 0 && mode != Mode) { Control(Kind.Reject, ep, 0, 255, b => b.Str("Host spielt " + NetConst.ModeName(Mode))); return; }
            int id = -1;
            for (int i = 1; i < NetConst.MaxPlayers; i++) if (!links.ContainsKey(i)) { id = i; break; }
            if (id < 0) { Control(Kind.Reject, ep, 0, 255, b => b.Str("Spiel ist voll")); return; }
            var l = new Link { id = id, ep = ep, lastHeard = now, lastPing = now };
            links[id] = l;
            SendWelcome(l);
            AddPeer(id, string.IsNullOrEmpty(name) ? "Pilot " + (id + 1) : name);
            w.Reset().Byte((byte)id).Str(PeerName(id));
            Route(0, NetConst.Broadcast, MsgPeerJoined, w.Buffer, w.Length, true);   // the others learn about the new one
        }

        void SendWelcome(Link l)
        {
            Control(Kind.Welcome, l.ep, 0, l.id, b =>
            {
                b.Byte((byte)Mode).Byte((byte)l.id).Byte((byte)Peers.Count);
                foreach (var p in Peers) b.Byte((byte)p.id).Str(p.name);
            });
        }

        void OnWelcome(byte[] d, int n, EndPoint ep, float now)
        {
            if (LocalId >= 0) return;
            r.Set(d, Header, n - Header);
            var mode = (NetMode)r.Byte();
            if (Mode != 0 && mode != Mode) { End("Host spielt " + NetConst.ModeName(mode)); return; }
            Mode = mode;
            LocalId = r.Byte();
            links[0] = new Link { id = 0, ep = ep, lastHeard = now, lastPing = now };
            int count = r.Byte();
            for (int i = 0; i < count; i++) { int id = r.Byte(); AddPeer(id, r.Str()); }
            AddPeer(LocalId, LocalName);
            Status = "Verbunden";
            Joined?.Invoke();
        }

        void AddPeer(int id, string name)
        {
            foreach (var p in Peers) if (p.id == id) return;
            Peers.Add(new NetPeer { id = id, name = name });
            Peers.Sort((a, b) => a.id.CompareTo(b.id));
            if (IsHost) Status = (Peers.Count - 1) + " Mitspieler";
            PeerJoined?.Invoke(id, name);
        }

        void RemovePeer(int id, bool tellOthers)
        {
            links.Remove(id);
            if (Peers.RemoveAll(p => p.id == id) == 0) return;
            if (IsHost && tellOthers)
            {
                w.Reset().Byte((byte)id);
                Route(0, NetConst.Broadcast, MsgPeerLeft, w.Buffer, w.Length, true);
                Status = Peers.Count > 1 ? (Peers.Count - 1) + " Mitspieler" : "Warte auf Mitspieler";
            }
            PeerLeft?.Invoke(id);
        }

        public string PeerName(int id)
        {
            foreach (var p in Peers) if (p.id == id) return p.name;
            return "Pilot " + (id + 1);
        }

        // ------------------------------------------------------------------ end
        void End(string reason)
        {
            if (Closed) return;
            Status = reason;
            Dispose();
            Ended?.Invoke(reason);
        }

        /// <summary>Leaves cleanly: the others hear "bye" at once instead of waiting for the timeout.</summary>
        public void Dispose()
        {
            if (Closed) return;
            Closed = true;
            foreach (var l in links.Values) for (int i = 0; i < 3; i++) Control(Kind.Bye, l.ep, LocalId < 0 ? 255 : LocalId, l.id);
            running = false;
            try { sock.Close(); } catch (Exception) { }
            links.Clear();
        }
    }
}

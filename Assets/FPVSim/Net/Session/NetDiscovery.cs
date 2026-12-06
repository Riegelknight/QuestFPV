using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

namespace FPVSim.Net
{
    /// <summary>A game found in the LAN.</summary>
    public sealed class FoundGame
    {
        public IPEndPoint endPoint;
        public NetMode mode;
        public string name;
        public int players;
        public float seen;
    }

    /// <summary>
    /// LAN discovery: the host shouts a small beacon once a second (IPv4 broadcast - every home network passes it);
    /// clients listen and list what they hear, and join over that LAN address. Android filters such packets unless a Wi-Fi multicast lock is held,
    /// so both sides take one while discovery runs.
    /// </summary>
    public sealed class NetDiscovery : IDisposable
    {
        const byte B0 = 0x51, B1 = 0x42;   // 'QB'
        readonly Socket sock;
        readonly Thread rx;
        volatile bool running = true;
        readonly ConcurrentQueue<(byte[] d, IPEndPoint ep)> inbox = new ConcurrentQueue<(byte[], IPEndPoint)>();
        readonly NetWriter w = new NetWriter();
        readonly NetReader r = new NetReader();
        readonly NetSession host;   // null when listening
        float beaconAt;
        AndroidJavaObject mcLock;

        /// <summary>Games heard in the last few seconds (client side).</summary>
        public readonly List<FoundGame> Games = new List<FoundGame>();

        NetDiscovery(NetSession hostSession)
        {
            host = hostSession;
            AcquireMulticastLock();
            sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            sock.EnableBroadcast = true;
            sock.Bind(new IPEndPoint(IPAddress.Any, host == null ? NetConst.DiscoveryPort : 0));
            sock.ReceiveTimeout = 250;
            if (host == null) { rx = new Thread(Receive) { IsBackground = true, Name = "FPV discovery" }; rx.Start(); }
        }

        /// <summary>Host: announces the session in the LAN.</summary>
        public static NetDiscovery Announce(NetSession session) => new NetDiscovery(session);

        /// <summary>Client: listens for announced sessions.</summary>
        public static NetDiscovery Listen() => new NetDiscovery(null);

        public void Poll()
        {
            float now = Time.unscaledTime;
            if (host != null)
            {
                if (now < beaconAt || host.Closed) return;
                beaconAt = now + 1f;
                w.Reset().Byte(B0).Byte(B1).Byte(NetConst.Version).Byte((byte)host.Mode).UShort((ushort)host.Port)
                 .Byte((byte)host.Peers.Count).Str(host.LocalName);
                Shout(new IPEndPoint(IPAddress.Broadcast, NetConst.DiscoveryPort));
                return;
            }
            while (inbox.TryDequeue(out var p))
            {
                r.Set(p.d, 0, p.d.Length);
                if (r.Byte() != B0 || r.Byte() != B1 || r.Byte() != NetConst.Version) continue;
                var mode = (NetMode)r.Byte();
                int port = r.UShort(), players = r.Byte();
                string name = r.Str();
                var ep = new IPEndPoint(p.ep.Address, port);
                var g = Games.Find(x => x.endPoint.Equals(ep));
                if (g == null) { g = new FoundGame { endPoint = ep }; Games.Add(g); }
                g.mode = mode; g.players = players; g.name = name; g.seen = now;
            }
            Games.RemoveAll(x => now - x.seen > 4f);
        }

        void Shout(IPEndPoint to)
        {
            try { sock.SendTo(w.Buffer, 0, w.Length, SocketFlags.None, to); } catch (Exception) { }
        }

        void Receive()
        {
            var buf = new byte[512];
            while (running)
            {
                try
                {
                    EndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                    int n = sock.ReceiveFrom(buf, ref ep);
                    var d = new byte[n];
                    Buffer.BlockCopy(buf, 0, d, 0, n);
                    inbox.Enqueue((d, (IPEndPoint)ep));
                }
                catch (ObjectDisposedException) { return; }
                catch (Exception) { }
            }
        }

        void AcquireMulticastLock()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var act = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var wifi = act.Call<AndroidJavaObject>("getSystemService", "wifi"))
                {
                    mcLock = wifi.Call<AndroidJavaObject>("createMulticastLock", "questfpv");
                    mcLock.Call("setReferenceCounted", false);
                    mcLock.Call("acquire");
                }
            }
            catch (Exception) { mcLock = null; }
#endif
        }

        public void Dispose()
        {
            running = false;
            try { sock.Close(); } catch (Exception) { }
            try { mcLock?.Call("release"); mcLock?.Dispose(); } catch (Exception) { }
            mcLock = null;
        }
    }

    /// <summary>Addresses for the "join over the internet" field.</summary>
    public static class NetAddress
    {
        /// <summary>This headset's addresses others can use: global IPv6 first (internet), then LAN IPv4.</summary>
        public static List<string> Local(int port)
        {
            var v6 = new List<string>(); var v4 = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        var a = ua.Address;
                        if (a.AddressFamily == AddressFamily.InterNetworkV6)
                        {
                            if (a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || IPAddress.IsLoopback(a)) continue;
                            var b = a.GetAddressBytes();
                            if ((b[0] & 0xE0) != 0x20) continue;   // global unicast 2000::/3 only
                            v6.Add("[" + new IPAddress(b) + "]:" + port);
                        }
                        else if (a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)) v4.Add(a + ":" + port);
                    }
                }
            }
            catch (Exception) { }
            v6.AddRange(v4);
            return v6;
        }

        /// <summary>"[2001:db8::1]:47777", "2001:db8::1", "192.168.0.5:47777" or "192.168.0.5" (default port).</summary>
        public static bool TryParse(string s, out IPEndPoint ep)
        {
            ep = null;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim();
            int port = NetConst.Port;
            string host = s;
            if (s.StartsWith("["))
            {
                int close = s.IndexOf(']');
                if (close < 0) return false;
                host = s.Substring(1, close - 1);
                if (close + 1 < s.Length && s[close + 1] == ':' && !int.TryParse(s.Substring(close + 2), out port)) return false;
            }
            else if (s.Split(':').Length == 2)   // IPv4 with port
            {
                var parts = s.Split(':');
                host = parts[0];
                if (!int.TryParse(parts[1], out port)) return false;
            }
            if (!IPAddress.TryParse(host, out var addr) || port <= 0 || port > 65535) return false;
            ep = new IPEndPoint(addr, port);
            return true;
        }
    }
}

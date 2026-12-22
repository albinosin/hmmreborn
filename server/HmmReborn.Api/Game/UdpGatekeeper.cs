using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HmmReborn.Api.Rooms;
using Microsoft.Extensions.Options;

namespace HmmReborn.Api.Game;

/// <summary>
/// UDP "porteiro" in front of the match servers. It listens on every public game port and relays packets to the
/// match server on 127.0.0.1:(port + offset), but only for IPs that knocked first:
///   launcher → "AHKNOCK1 &lt;ticket&gt;" → gatekeeper → "AHOK1" (or "AHNO1")
/// The ticket comes from the room's connection info, so only players of that match get in. Everything else is dropped.
/// Each client address gets its own upstream socket, so the match server still sees one peer per player.
/// </summary>
public sealed class UdpGatekeeper(IOptions<GameOptions> options, RoomService rooms, ILogger<UdpGatekeeper> log) : BackgroundService
{
    public const string KnockPrefix = "AHKNOCK1 ";
    private static readonly byte[] Ok = Encoding.ASCII.GetBytes("AHOK1");
    private static readonly byte[] No = Encoding.ASCII.GetBytes("AHNO1");
    private readonly GameOptions _o = options.Value;
    private readonly ConcurrentDictionary<(int Port, IPEndPoint Client), Session> _sessions = new();
    private long _dropped;

    private sealed class Session(UdpClient upstream)
    {
        public readonly UdpClient Upstream = upstream;
        public DateTime LastSeen = DateTime.UtcNow;
        public readonly CancellationTokenSource Stop = new();
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!_o.GatekeeperEnabled)
        {
            log.LogWarning("Porteiro UDP desligado (Game:GatekeeperEnabled=false): as portas de partida aceitam qualquer um.");
            return;
        }
        var tasks = new List<Task>();
        for (int port = _o.PortRangeStart; port <= _o.PortRangeEnd; port++)
        {
            UdpClient listener;
            try
            {
                listener = new UdpClient(new IPEndPoint(IPAddress.Any, port));
                IgnoreConnReset(listener);
            }
            catch (SocketException e)
            {
                log.LogError("Porteiro: porta UDP {Port} ocupada ({Msg}).", port, e.Message);
                continue;
            }
            tasks.Add(Listen(port, listener, stop));
        }
        tasks.Add(Sweep(stop));
        log.LogInformation("Porteiro UDP nas portas {From}-{To}, servidores em +{Offset}", _o.PortRangeStart, _o.PortRangeEnd, _o.InternalPortOffset);
        await Task.WhenAll(tasks);
    }

    private async Task Listen(int port, UdpClient listener, CancellationToken stop)
    {
        using (listener)
        {
            while (!stop.IsCancellationRequested)
            {
                UdpReceiveResult r;
                try { r = await listener.ReceiveAsync(stop); }
                catch (OperationCanceledException) { break; }
                catch (SocketException) { continue; } // e.g. ICMP from a client that went away

                var key = (port, r.RemoteEndPoint);
                if (_sessions.TryGetValue(key, out var s))
                {
                    s.LastSeen = DateTime.UtcNow;
                    try { await s.Upstream.SendAsync(r.Buffer, r.Buffer.Length); } catch (SocketException) { }
                    continue;
                }

                string ip = r.RemoteEndPoint.Address.MapToIPv4().ToString();
                if (r.Buffer.Length < 128 && StartsWith(r.Buffer, KnockPrefix))
                {
                    string ticket = Encoding.ASCII.GetString(r.Buffer, KnockPrefix.Length, r.Buffer.Length - KnockPrefix.Length).Trim();
                    bool ok = rooms.TryKnock(port, ticket, ip);
                    log.LogInformation("Porteiro: knock de {Ip} na porta {Port}: {Result}", ip, port, ok ? "liberado" : "recusado");
                    try { await listener.SendAsync(ok ? Ok : No, r.RemoteEndPoint, stop); } catch (SocketException) { }
                    continue;
                }

                if (!rooms.IsAllowed(port, ip))
                {
                    if (Interlocked.Increment(ref _dropped) % 500 == 1)
                        log.LogInformation("Porteiro: descartando pacotes não autorizados (ex.: {Ip} → {Port}); total {N}", ip, port, _dropped);
                    continue;
                }

                var session = Open(port, listener, r.RemoteEndPoint, stop);
                if (session == null) continue;
                try { await session.Upstream.SendAsync(r.Buffer, r.Buffer.Length); } catch (SocketException) { }
            }
        }
    }

    private Session? Open(int port, UdpClient listener, IPEndPoint client, CancellationToken stop)
    {
        var upstream = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        IgnoreConnReset(upstream);
        upstream.Connect(IPAddress.Loopback, _o.ServerPortFor(port));
        var s = new Session(upstream);
        if (!_sessions.TryAdd((port, client), s)) { upstream.Dispose(); return _sessions.GetValueOrDefault((port, client)); }
        log.LogInformation("Porteiro: {Client} conectado à partida na porta {Port}", client, port);
        _ = Relay(s, listener, client, CancellationTokenSource.CreateLinkedTokenSource(stop, s.Stop.Token).Token);
        return s;
    }

    /// <summary>Server → client direction.</summary>
    private static async Task Relay(Session s, UdpClient listener, IPEndPoint client, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var r = await s.Upstream.ReceiveAsync(ct);
                await listener.SendAsync(r.Buffer, client, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { /* server not up yet or gone: keep the session until it idles out */ }
        }
    }

    /// <summary>Closes idle sessions and those whose player is no longer allowed (match over, kicked).</summary>
    private async Task Sweep(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                DateTime now = DateTime.UtcNow;
                foreach (var (key, s) in _sessions)
                {
                    bool idle = now - s.LastSeen > TimeSpan.FromSeconds(_o.GatekeeperIdleSeconds);
                    if (!idle && rooms.IsAllowed(key.Port, key.Client.Address.MapToIPv4().ToString())) continue;
                    if (_sessions.TryRemove(key, out _)) Close(s);
                }
            }
        }
        catch (OperationCanceledException) { }
        foreach (var s in _sessions.Values) Close(s);
    }

    private static void Close(Session s)
    {
        try { s.Stop.Cancel(); } catch { }
        s.Upstream.Dispose();
    }

    public int SessionCount => _sessions.Count;

    private static bool StartsWith(byte[] data, string prefix)
    {
        if (data.Length < prefix.Length) return false;
        for (int i = 0; i < prefix.Length; i++) if (data[i] != (byte)prefix[i]) return false;
        return true;
    }

    /// <summary>On Windows an ICMP "port unreachable" makes the next ReceiveFrom throw; turn that off.</summary>
    private static void IgnoreConnReset(UdpClient c)
    {
        if (!OperatingSystem.IsWindows()) return;
        const int SIO_UDP_CONNRESET = -1744830452;
        try { c.Client.IOControl(SIO_UDP_CONNRESET, new byte[] { 0 }, null); } catch { }
    }
}

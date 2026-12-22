// Fake HMM.exe for tests: UDP echo on [Server] Port=N for a few seconds, then the mod's result line, then exit.
using System.Net; using System.Net.Sockets; using System.Text;
if (!args.Contains("--reborn-server")) {
    // client mode: record how the launcher started us
    File.WriteAllText(Path.Combine(Environment.CurrentDirectory, "fake-client-args.txt"), string.Join(Environment.NewLine, args));
    await Task.Delay(4000);
    return;
}
int port = int.Parse(args.First(a => a.StartsWith("Port=")).Substring(5));
string winner = Environment.GetEnvironmentVariable("FAKE_WINNER") ?? "blue";
int seconds = int.Parse(Environment.GetEnvironmentVariable("FAKE_SECONDS") ?? "12");
string log = Path.Combine(Environment.CurrentDirectory, $"hmmreborn-server-{port}.log");
File.AppendAllText(log, $"[fake] server on {port}, args: {string.Join(' ', args)}\n");
using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, port));
var end = DateTime.UtcNow.AddSeconds(seconds);
Task<UdpReceiveResult>? t = null;
while (DateTime.UtcNow < end) {
    t ??= udp.ReceiveAsync();
    if (await Task.WhenAny(t, Task.Delay(200)) != t) continue;
    var r = t.Result; t = null;
    var reply = Encoding.ASCII.GetBytes("ECHO:" + Encoding.ASCII.GetString(r.Buffer));
    await udp.SendAsync(reply, reply.Length, r.RemoteEndPoint);
    File.AppendAllText(log, $"[fake] packet from {r.RemoteEndPoint}\n");
}
File.AppendAllText(log, $"[00:00:00.000] [INFO] MATCH RESULT: winner={winner} state=MatchOver\n");

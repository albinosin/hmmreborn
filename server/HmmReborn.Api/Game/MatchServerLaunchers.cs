using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Rooms;
using Microsoft.Extensions.Options;

namespace HmmReborn.Api.Game;

/// <param name="ServerPort">Port the HMM.exe server listens on (the public port, or public + offset behind the gatekeeper).</param>
/// <param name="Equipped">Username → "slot=itemTypeId" entries: what each player wears (garage), applied by the match server.</param>
public record MatchLaunch(int MatchId, StartPlan Plan, int ServerPort, Dictionary<string, List<string>>? Equipped = null,
    Dictionary<string, string>? Missions = null)
{
    public int HumanPlayers => Plan.Players.Count(p => Teams.IsPlaying(p.Team));
}

public interface IMatchServerLauncher
{
    Task StartAsync(MatchLaunch launch, CancellationToken ct = default);
    /// <summary>Stops a running match server (the host ended the match). No-op if it's not running.</summary>
    void Stop(int matchId);
    /// <summary>The players' numbers so far (the match server logs them every 30 s): car and stats of who abandons.</summary>
    List<MatchPlayerResult> LiveStats(int matchId) => new();
    /// <summary>Match servers running now, with CPU and memory (server panel).</summary>
    List<PanelServerDto> Running() => new();
    /// <summary>The mod's log file of a running match (server panel).</summary>
    string? ModLogOf(int matchId) => null;
}

/// <summary>The headless match server command line (Steam build).</summary>
public static class RebornArgs
{
    public static List<string> Server(MatchLaunch l, string logFile, int endQuitSeconds, bool reactors = false, bool upgrades = false)
    {
        var p = l.Plan;
        var a = new List<string> { "-batchmode", "-nographics", "--reborn-end-quit=" + endQuitSeconds };
        if (reactors) a.Add("--reborn-reactors");
        if (upgrades) a.Add("--reborn-upgrades");
        if (p.ScoreToWin != 3) a.Add("--reborn-score=" + p.ScoreToWin);
        if (p.BlueBots > 0 && p.BotDifficulty != "auto") a.Add("--reborn-difficulty-blue=" + p.BotDifficulty);
        if (p.RedBots > 0 && p.BotDifficulty != "auto") a.Add("--reborn-difficulty-red=" + p.BotDifficulty);
        a.AddRange(new[]
        {
            "-logFile", logFile, "--reborn-server", "--Drafter=0",
            "BeginConfig",
            "[Debug]", "SkipSwordfish=true", "IsDebug=true",
            // PlayerCount = humans in the two teams; the server waits for all of them before the match begins.
            "[Game]", "PlayerCount=" + l.HumanPlayers, "ArenaIndex=" + p.Arena,
            "RedTeamBotsCount=" + p.RedBots, "BluTeamBotsCount=" + p.BlueBots, "AllPlayersOnBluTeam=false",
            "[Server]", "Port=" + l.ServerPort,
            "EndConfig",
        });
        return a;
    }

    public static string Quote(string s) => s.Contains(' ') ? "\"" + s + "\"" : s;

    /// <summary>The mod's own log for a server port (written next to HMM.exe).</summary>
    public static string ModLogFile(string instanceDir, int serverPort) => Path.Combine(instanceDir, $"hmmreborn-server-{serverPort}.log");
}

/// <summary>
/// Reads the winner from the mod's server log (game/mod MatchEnd.cs),
/// which logs "MATCH RESULT: winner=red|blue|none" when the match ends.
/// </summary>
public static partial class MatchLogParser
{
    [GeneratedRegex(@"MATCH RESULT: winner=(red|blue|none)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ResultLine();

    /// <summary>"red", "blue", "none" (tie), or null when the log has no result (old mod, crash, match not finished).</summary>
    public static string? Winner(IEnumerable<string> lines)
    {
        string? winner = null;
        foreach (string line in lines)
        {
            var m = ResultLine().Match(line);
            if (m.Success) winner = m.Groups[1].Value.ToLowerInvariant(); // the last one wins
        }
        return winner;
    }

    public static string? WinnerFromFile(string path) => Winner(ReadLines(path));

    [GeneratedRegex(@"MATCH RESULT: winner=\w+(?<abandoned> state=Abandoned)?")]
    private static partial Regex ResultState();

    /// <summary>The last result line says every human left the match (the mod's own abandon check).</summary>
    public static bool AbandonedFromFile(string path)
    {
        bool abandoned = false;
        foreach (string line in ReadLines(path))
            if (ResultState().Match(line) is { Success: true } m) abandoned = m.Groups["abandoned"].Success;
        return abandoned;
    }

    [GeneratedRegex(@"MATCH STATS: (?<kv>(?:\w+=-?\d+ |team=\w+ )+)name=(?<name>.+)$")]
    private static partial Regex StatsLine();

    /// <summary>The players' numbers from the "MATCH STATS" lines (the last line per name wins).</summary>
    public static List<MatchPlayerResult> Stats(IEnumerable<string> lines)
    {
        var byName = new Dictionary<string, MatchPlayerResult>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines)
        {
            var m = StatsLine().Match(line);
            if (!m.Success) continue;
            var kv = m.Groups["kv"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Split('=', 2)).Where(x => x.Length == 2).ToDictionary(x => x[0], x => x[1]);
            int? N(string k) => kv.TryGetValue(k, out var v) && int.TryParse(v, out int n) ? Math.Max(0, n) : null;
            string name = m.Groups["name"].Value.Trim();
            string? car = kv.TryGetValue("car", out var c) && c != "-1" ? c : null;
            byName[name] = new MatchPlayerResult(0, N("kills"), N("deaths"), N("delivered"), N("damage"), N("repair"),
                N("distance"), N("boosts"), N("tackled"), N("dropped"), car, name, Left: N("left") == 1);
        }
        return byName.Values.ToList();
    }

    [GeneratedRegex(@"MISSION PROGRESS: (?<report>.*?) name=(?<name>.+)$")]
    private static partial Regex MissionLine();

    public static List<MatchPlayerResult> StatsFromFile(string path)
    {
        var lines = ReadLines(path);
        var stats = Stats(lines);
        // Metal Pass missions measured by the mod (game/mod/Missions.cs), one line per player.
        var missions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines)
            if (MissionLine().Match(line) is { Success: true } m) missions[m.Groups["name"].Value.Trim()] = m.Groups["report"].Value.Trim();
        return stats.Select(s => s.Username != null && missions.TryGetValue(s.Username, out var r) ? s with { Missions = r } : s).ToList();
    }

    private static List<string> ReadLines(string path)
    {
        var lines = new List<string>();
        try
        {
            if (!File.Exists(path)) return lines;
            // The mod may still hold the file open; share it.
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            while (sr.ReadLine() is { } l) lines.Add(l);
        }
        catch (IOException) { }
        return lines;
    }
}

/// <summary>Test mode: logs the command line instead of starting a server.</summary>
public class LoggingMatchServerLauncher(ILogger<LoggingMatchServerLauncher> log) : IMatchServerLauncher
{
    public Task StartAsync(MatchLaunch launch, CancellationToken ct = default)
    {
        var args = RebornArgs.Server(launch, $"server_unity_{launch.ServerPort}.log", 30);
        log.LogWarning("[modo log] partida {Match}: porta pública {Port}, servidor na porta {ServerPort}. Inicie o servidor manualmente:\n  HMM.exe {Args}",
            launch.MatchId, launch.Plan.Port, launch.ServerPort, string.Join(" ", args.Select(RebornArgs.Quote)));
        return Task.CompletedTask;
    }

    public void Stop(int matchId) => log.LogWarning("[modo log] partida {Match} encerrada: pare o servidor manualmente, se estiver rodando.", matchId);
}

/// <summary>Starts HMM.exe headless (patched game copy) for each match and reports the result when it exits.</summary>
public sealed class ProcessMatchServerLauncher(IOptions<GameOptions> options, IServiceProvider services,
    ILogger<ProcessMatchServerLauncher> log) : IMatchServerLauncher, IDisposable
{
    private readonly GameOptions _o = options.Value;
    private readonly ConcurrentDictionary<int, Process> _running = new();
    private readonly ConcurrentDictionary<int, string> _modLogs = new();
    private readonly ConcurrentDictionary<int, (int Port, int PublicPort, DateTime Started)> _info = new();
    private readonly ConcurrentDictionary<int, (DateTime At, TimeSpan Cpu)> _cpu = new();

    public string? ModLogOf(int matchId) => _modLogs.GetValueOrDefault(matchId);

    public List<PanelServerDto> Running()
    {
        var list = new List<PanelServerDto>();
        foreach (var (id, p) in _running)
        {
            try
            {
                if (p.HasExited || !_info.TryGetValue(id, out var info)) continue;
                p.Refresh();
                var now = DateTime.UtcNow;
                var cpuTime = p.TotalProcessorTime;
                double cpu = 0;
                if (_cpu.TryGetValue(p.Id, out var last) && now > last.At)
                    cpu = Math.Round(100.0 * (cpuTime - last.Cpu).TotalMilliseconds / (now - last.At).TotalMilliseconds / Environment.ProcessorCount, 1);
                _cpu[p.Id] = (now, cpuTime);
                list.Add(new PanelServerDto(id, p.Id, info.Port, info.PublicPort, info.Started, cpu, p.WorkingSet64 >> 20));
            }
            catch (InvalidOperationException) { }
        }
        return list.OrderBy(s => s.MatchId).ToList();
    }

    public List<MatchPlayerResult> LiveStats(int matchId) =>
        _modLogs.TryGetValue(matchId, out var f) ? MatchLogParser.StatsFromFile(f) : new();

    public Task StartAsync(MatchLaunch launch, CancellationToken ct = default)
    {
        string exe = Path.Combine(_o.InstanceDir, "HMM.exe");
        if (!File.Exists(exe)) throw new InvalidOperationException($"HMM.exe não encontrado em '{_o.InstanceDir}' (Game:InstanceDir).");
        string unityLog = Path.Combine(_o.InstanceDir, $"server_unity_{launch.ServerPort}.log");
        string modLog = RebornArgs.ModLogFile(_o.InstanceDir, launch.ServerPort);
        foreach (string f in new[] { unityLog, modLog }) { try { File.Delete(f); } catch (IOException) { } } // no stale result

        var args = RebornArgs.Server(launch, unityLog, _o.EndQuitSeconds, _o.Reactors, _o.Upgrades);
        var psi = new ProcessStartInfo(exe, string.Join(" ", args.Select(RebornArgs.Quote)))
        {
            WorkingDirectory = _o.InstanceDir,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // What each player wears (sprays, emotes, effects...): "username TAB slot=id;slot=id" per line, read by the mod.
        string equippedFile = Path.Combine(_o.InstanceDir, $"arenahub-equipped-{launch.ServerPort}.txt");
        File.WriteAllLines(equippedFile, (launch.Equipped ?? new()).Select(e => e.Key + "	" + string.Join(";", e.Value)));
        psi.Environment["ARENAHUB_EQUIPPED_FILE"] = equippedFile;
        // Each player's active Metal Pass missions: "username TAB index:v0,v1;index:v0", measured by the mod at the end.
        string missionsFile = Path.Combine(_o.InstanceDir, $"arenahub-missions-{launch.ServerPort}.txt");
        File.WriteAllLines(missionsFile, (launch.Missions ?? new()).Select(e => e.Key + "	" + e.Value));
        psi.Environment["ARENAHUB_MISSIONS_FILE"] = missionsFile;
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        DateTime started = DateTime.UtcNow;
        p.Exited += (_, _) =>
        {
            _running.TryRemove(launch.MatchId, out _);
            _modLogs.TryRemove(launch.MatchId, out _);
            _info.TryRemove(launch.MatchId, out _);
            try { _cpu.TryRemove(p.Id, out _); } catch (InvalidOperationException) { }
            string? winner = MatchLogParser.WinnerFromFile(modLog);
            var stats = MatchLogParser.StatsFromFile(modLog);
            services.GetRequiredService<PassTable>().TakeFromLog(modLog);
            services.GetRequiredService<FreeItems>().TakeFromLog(modLog);
            services.GetRequiredService<StoreCatalog>().TakeFromLog(modLog);
            services.GetRequiredService<MissionTable>().TakeFromLog(modLog);
            bool tooSoon = DateTime.UtcNow - started < TimeSpan.FromSeconds(45);
            log.LogInformation("match server {Match} (port {Port}) exited, code {Code}, winner {Winner}",
                launch.MatchId, launch.ServerPort, SafeExitCode(p), winner ?? "?");
            // Resolved lazily: MatchCoordinator itself depends on this launcher.
            var coordinator = services.GetRequiredService<MatchCoordinator>();
            _ = winner == null ? coordinator.ServerExitedAsync(launch.MatchId, failedToStart: tooSoon)
                : MatchLogParser.AbandonedFromFile(modLog)
                    ? coordinator.ReportAbandonedAsync(launch.MatchId, new(winner == "none" ? null : winner, stats))
                    : coordinator.ReportResultAsync(launch.MatchId, new(winner == "none" ? null : winner, stats));
        };
        if (!p.Start()) throw new InvalidOperationException("O processo do servidor não iniciou.");
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        _running[launch.MatchId] = p;
        _modLogs[launch.MatchId] = modLog;
        _info[launch.MatchId] = (launch.ServerPort, launch.Plan.Port, started);
        log.LogInformation("match server {Match} started: pid {Pid}, server port {ServerPort} (public {Port})",
            launch.MatchId, p.Id, launch.ServerPort, launch.Plan.Port);
        return Task.CompletedTask;
    }

    public void Stop(int matchId)
    {
        if (!_running.TryGetValue(matchId, out var p)) return;
        log.LogInformation("stopping match server {Match} (pid {Pid})", matchId, p.Id);
        try { if (!p.HasExited) p.Kill(); } catch { }
    }

    private static string SafeExitCode(Process p)
    {
        try { return p.ExitCode.ToString(); } catch { return "?"; }
    }

    public void Dispose()
    {
        foreach (var p in _running.Values)
        {
            try { if (!p.HasExited) p.Kill(); } catch { }
        }
    }
}

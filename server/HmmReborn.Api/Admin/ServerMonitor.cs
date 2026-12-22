using System.Runtime.InteropServices;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Admin;

/// <summary>The machine's CPU and memory, for the server panel.</summary>
public sealed class MachineStats
{
    private readonly object _gate = new();
    private long _idle, _total;
    private double _cpu;

    public (double Cpu, long MemTotalMb, long MemUsedMb) Sample()
    {
        if (!OperatingSystem.IsWindows()) return (0, 0, 0);
        lock (_gate)
        {
            if (GetSystemTimes(out long idle, out long kernel, out long user))
            {
                long total = kernel + user; // kernel time includes idle time
                if (_total != 0 && total > _total)
                    _cpu = Math.Round(100.0 * (1 - (double)(idle - _idle) / (total - _total)), 1);
                _idle = idle; _total = total;
            }
        }
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref m)) return (_cpu, 0, 0);
        return (_cpu, (long)(m.TotalPhys >> 20), (long)((m.TotalPhys - m.AvailPhys) >> 20));
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }
}

/// <summary>The most players with the game open today (sampled every 15 s), for the server panel.</summary>
public sealed class PeakTracker(SessionStore sessions) : BackgroundService
{
    private DateTime _day = DateTime.Now.Date;
    public int Today { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (DateTime.Now.Date != _day) { _day = DateTime.Now.Date; Today = 0; }
            Today = Math.Max(Today, sessions.Active().Count);
            try { await Task.Delay(TimeSpan.FromSeconds(15), ct); } catch (TaskCanceledException) { }
        }
    }
}

/// <summary>
/// Daily copy of the database (SQLite: VACUUM INTO, a consistent copy while the API runs) at Backup:Hour, keeping the
/// last Backup:Keep copies in Backup:Dir (default: the "backups" folder next to the API's). Also on demand from the panel.
/// With MySQL it does nothing: use mysqldump on the VPS.
/// </summary>
public sealed class BackupService(IServiceScopeFactory scopes, IConfiguration cfg, ILogger<BackupService> log) : BackgroundService
{
    private readonly SemaphoreSlim _one = new(1, 1);
    public string Dir => cfg["Backup:Dir"] is { Length: > 0 } d ? d : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "backups"));
    public string? Last => Directory.Exists(Dir) ? new DirectoryInfo(Dir).GetFiles("arenahub-*.db").OrderByDescending(f => f.Name).FirstOrDefault()?.Name : null;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        int hour = cfg.GetValue("Backup:Hour", 4);
        while (!ct.IsCancellationRequested)
        {
            var now = DateTime.Now;
            var next = now.Date.AddHours(hour);
            if (next <= now) next = next.AddDays(1);
            try { await Task.Delay(next - now, ct); } catch (TaskCanceledException) { return; }
            try { await RunAsync(); } catch (Exception ex) { log.LogError(ex, "backup failed"); }
        }
    }

    /// <summary>Makes a copy now; returns its file name (null with MySQL).</summary>
    public async Task<string?> RunAsync()
    {
        await _one.WaitAsync();
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!db.Database.IsSqlite()) { log.LogWarning("backup: MySQL database, use mysqldump"); return null; }
            Directory.CreateDirectory(Dir);
            string name = $"arenahub-{DateTime.Now:yyyyMMdd-HHmm}.db";
            string path = Path.Combine(Dir, name);
            if (File.Exists(path)) File.Delete(path);
            await db.Database.ExecuteSqlRawAsync("VACUUM INTO {0}", path);
            int keep = Math.Max(1, cfg.GetValue("Backup:Keep", 14));
            foreach (var old in new DirectoryInfo(Dir).GetFiles("arenahub-*.db").OrderByDescending(f => f.Name).Skip(keep)) old.Delete();
            log.LogInformation("backup: {File} ({Kb} KB)", name, new FileInfo(path).Length / 1024);
            return name;
        }
        finally { _one.Release(); }
    }
}

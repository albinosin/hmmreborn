namespace HmmReborn.Api.Admin;

public record LogLine(long Seq, DateTime Time, string Level, string Source, string Message);

/// <summary>
/// Keeps the API's last log lines in memory for the server panel (GET /internal/panel/logs). As a Windows service
/// nobody reads the console, so there it also writes them to a file per day (logs\api-yyyyMMdd.log, 30 kept).
/// </summary>
public sealed class LiveLog : ILoggerProvider
{
    private const int Max = 3000;
    private readonly LogLine?[] _ring = new LogLine?[Max];
    private readonly object _gate = new();
    private readonly string? _dir;
    private long _next = 1;
    private StreamWriter? _file;
    private string _day = "";

    public LiveLog(string? fileDir)
    {
        _dir = fileDir;
        if (_dir != null) Directory.CreateDirectory(_dir);
    }

    public long Last { get { lock (_gate) return _next - 1; } }

    public ILogger CreateLogger(string category) => new Logger(this, category[(category.LastIndexOf('.') + 1)..]);

    /// <summary>Lines after <paramref name="after"/> (at most <paramref name="max"/>, the newest ones).</summary>
    public List<LogLine> Since(long after, int max = 500)
    {
        lock (_gate)
        {
            long from = Math.Max(Math.Max(after + 1, _next - Max), _next - max);
            var list = new List<LogLine>();
            for (long s = Math.Max(from, 1); s < _next; s++) if (_ring[(s - 1) % Max] is { } l) list.Add(l);
            return list;
        }
    }

    private void Add(LogLevel level, string source, string message)
    {
        var now = DateTime.Now;
        string lvl = level switch
        {
            LogLevel.Critical or LogLevel.Error => "erro",
            LogLevel.Warning => "aviso",
            LogLevel.Debug or LogLevel.Trace => "debug",
            _ => "info",
        };
        lock (_gate)
        {
            var line = new LogLine(_next, now, lvl, source, message);
            _ring[(_next - 1) % Max] = line;
            _next++;
            if (_dir == null) return;
            try
            {
                string day = now.ToString("yyyyMMdd");
                if (day != _day || _file == null)
                {
                    _file?.Dispose();
                    _file = new StreamWriter(new FileStream(Path.Combine(_dir, $"api-{day}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
                    _day = day;
                    foreach (var old in new DirectoryInfo(_dir).GetFiles("api-*.log").OrderByDescending(f => f.Name).Skip(30)) old.Delete();
                }
                _file.WriteLine($"{now:yyyy-MM-dd HH:mm:ss} {lvl,-5} {source}: {message}");
            }
            catch (IOException) { }
        }
    }

    public void Dispose()
    {
        lock (_gate) { _file?.Dispose(); _file = null; }
    }

    private sealed class Logger(LiveLog owner, string source) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
        {
            if (!IsEnabled(level)) return;
            string msg = format(state, ex);
            if (ex != null) msg += $" ({ex.GetType().Name}: {ex.Message})";
            owner.Add(level, source, msg);
        }
    }
}

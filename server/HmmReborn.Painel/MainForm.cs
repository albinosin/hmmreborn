using System.Diagnostics;

namespace HmmReborn.Painel;

/// <summary>
/// The server panel: who is online, the queue, rooms and running matches (with CPU and memory of each match server),
/// the API's live log and the reports. Reads the API every 2 s; closing it changes nothing on the server.
/// </summary>
public sealed class MainForm : Form
{
    private static readonly Color Bg = Color.FromArgb(16, 18, 20), Panel = Color.FromArgb(29, 33, 38), Line = Color.FromArgb(45, 50, 57),
        Text1 = Color.FromArgb(225, 225, 225), Muted = Color.FromArgb(154, 160, 166), Orange = Color.FromArgb(255, 127, 1),
        Green = Color.FromArgb(34, 197, 94), Red = Color.FromArgb(239, 68, 68), Yellow = Color.FromArgb(250, 204, 21);

    private Connection _conn;
    private readonly System.Windows.Forms.Timer _statusTimer = new() { Interval = 2000 }, _logTimer = new() { Interval = 1000 };
    private bool _statusBusy, _logBusy;
    private long _lastLog;
    private StatusDto? _status;
    private readonly List<LogLine> _logs = new();
    private const int MaxLogs = 5000;

    private readonly Label _conState = new() { AutoSize = true, ForeColor = Muted };
    private readonly Dictionary<string, Label> _cards = new();
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly ListView _online = NewList(("Jogador", 180), ("Estado", 110), ("Sala", 260), ("Último sinal", 100));
    private readonly ListView _rooms = NewList(("Código", 70), ("Nome", 200), ("Host", 120), ("Estado", 90), ("Arena", 55), ("Jogadores", 80),
        ("Porta", 60), ("Partida", 65), ("CPU", 60), ("Memória", 75), ("Tempo", 70));
    private readonly ListView _members = NewList(("Jogador", 180), ("Time", 90), ("Pronto", 70));
    private readonly ListView _queue = NewList(("Jogador", 180), ("Estado", 110), ("Esperando", 90), ("Grupo de", 140), ("MMR", 70));
    private readonly ListView _log = NewList(("Hora", 75), ("Nível", 55), ("Origem", 160), ("Mensagem", 900));
    private readonly ListView _reported = NewList(("Jogador", 160), ("Denúncias", 80), ("Pessoas", 70), ("Banido", 65), ("Última", 130));
    private readonly ListView _reports = NewList(("Quando", 130), ("Denunciante", 130), ("Denunciado", 130), ("Partida", 65), ("Motivos", 200), ("Texto", 400));
    private readonly ComboBox _logFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly TextBox _logSearch = new() { Width = 220, PlaceholderText = "Procurar no log..." };
    private readonly CheckBox _logFollow = new() { Text = "Rolar sozinho", Checked = true, AutoSize = true, ForeColor = Text1 };

    private static readonly (string Name, Func<LogLine, bool> Match)[] LogFilters =
    {
        ("Tudo", _ => true),
        ("Erros e avisos", l => l.Level is "erro" or "aviso"),
        ("Partidas", l => l.Source is "MatchCoordinator" or "ProcessMatchServerLauncher" or "RoomService" or "TrainingEndpoints"
            || l.Message.Contains("match", StringComparison.OrdinalIgnoreCase)),
        ("Fila e grupos", l => l.Source is "QueueService" or "PartyService" || l.Message.StartsWith("queue", StringComparison.OrdinalIgnoreCase)),
        ("Contas e logins", l => l.Source.Contains("Auth", StringComparison.OrdinalIgnoreCase) || l.Message.Contains("login", StringComparison.OrdinalIgnoreCase)),
        ("Denúncias", l => l.Source == "Reports"),
        ("Painel e backup", l => l.Source is "Panel" or "BackupService"),
    };

    public MainForm(Connection conn)
    {
        _conn = conn;
        Text = "HmmReborn — Painel do servidor";
        Size = new Size(1280, 800);
        MinimumSize = new Size(900, 560);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Bg;
        ForeColor = Text1;
        Font = new Font("Segoe UI", 9.5f);

        // ---- header: title, connection, buttons ----
        var header = new TableLayoutPanel { Dock = DockStyle.Top, Height = 46, ColumnCount = 3, BackColor = Panel, Padding = new Padding(12, 8, 12, 4) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Controls.Add(new Label { Text = "HMM REBORN  ·  SERVIDOR", AutoSize = true, ForeColor = Orange, Font = new Font("Segoe UI Semibold", 13f), Margin = new Padding(0, 2, 16, 0) }, 0, 0);
        _conState.Margin = new Padding(0, 8, 0, 0);
        header.Controls.Add(_conState, 1, 0);
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
        buttons.Controls.Add(Button("Backup agora", async () =>
        {
            var r = await _conn.PostJson("internal/panel/backup");
            MessageBox.Show(this, "Backup feito: " + (string?)r?["file"], Text);
        }));
        buttons.Controls.Add(Button("Pasta do servidor", () =>
        {
            string dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
            if (Directory.Exists(Path.Combine(dir, "api"))) Process.Start("explorer.exe", dir);
            else MessageBox.Show(this, "O painel não está na pasta do servidor.", Text);
            return Task.CompletedTask;
        }));
        buttons.Controls.Add(Button("Conexão...", () =>
        {
            if (ConnectionForm.Ask(_conn.Api) is { } c) { _conn = c; _logs.Clear(); _lastLog = 0; _log.Items.Clear(); }
            return Task.CompletedTask;
        }));
        header.Controls.Add(buttons, 2, 0);

        // ---- cards ----
        string[] cardNames = { "Online", "Na fila", "Salas", "Partidas agora", "Pico hoje", "Partidas hoje", "CPU", "Memória", "API no ar há", "Último backup" };
        var cards = new TableLayoutPanel { Dock = DockStyle.Top, Height = 76, BackColor = Bg, Padding = new Padding(8, 8, 8, 0), ColumnCount = cardNames.Length, RowCount = 1 };
        foreach (string name in cardNames)
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, name is "Memória" or "Último backup" or "API no ar há" ? 13 : 8.5f));
        foreach (string name in cardNames)
        {
            var card = new Panel { Dock = DockStyle.Fill, BackColor = Panel, Margin = new Padding(4) };
            card.Controls.Add(new Label { Text = name.ToUpperInvariant(), ForeColor = Muted, Font = new Font("Segoe UI", 7.5f, FontStyle.Bold), Location = new Point(8, 6), AutoSize = true });
            var value = new Label { Text = "–", ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 13f), Location = new Point(7, 24), AutoSize = true };
            card.Controls.Add(value);
            _cards[name] = value;
            cards.Controls.Add(card);
        }

        // ---- tabs ----
        _tabs.TabPages.Add(Page("Jogadores online", _online));
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, BackColor = Line, SplitterWidth = 4 };
        split.Panel1.Controls.Add(_rooms);
        split.Panel2.Controls.Add(_members);
        var roomsPage = Page("Salas e partidas", split);
        roomsPage.Controls.Add(Hint("Clique com o botão direito numa sala para encerrar a partida ou ver o log do servidor dela."));
        _tabs.TabPages.Add(roomsPage);
        _tabs.TabPages.Add(Page("Fila", _queue));
        var logBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, BackColor = Bg, Padding = new Padding(4, 4, 4, 0) };
        foreach (var f in LogFilters) _logFilter.Items.Add(f.Name);
        _logFilter.SelectedIndex = 0;
        logBar.Controls.Add(_logFilter);
        logBar.Controls.Add(_logSearch);
        logBar.Controls.Add(_logFollow);
        logBar.Controls.Add(Button("Limpar", () => { _logs.Clear(); _log.Items.Clear(); return Task.CompletedTask; }));
        var logPage = Page("Logs", _log);
        logPage.Controls.Add(logBar);
        _tabs.TabPages.Add(logPage);
        var reportsSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, BackColor = Line, SplitterWidth = 4 };
        reportsSplit.Panel1.Controls.Add(_reported);
        reportsSplit.Panel2.Controls.Add(_reports);
        var reportsPage = Page("Denúncias", reportsSplit);
        reportsPage.Controls.Add(Hint("Em cima: os mais denunciados nos últimos 30 dias (por pessoas diferentes). Botão direito para banir ou desbanir."));
        _tabs.TabPages.Add(reportsPage);

        Controls.Add(_tabs);
        Controls.Add(cards);
        Controls.Add(header);

        // ---- menus ----
        _online.ContextMenuStrip = Menu(("Desconectar", () => UserAction(_online, "kick", "Desconectar {0}? O jogo dele volta para o login.")),
            ("Banir", () => UserAction(_online, "ban", "Banir {0}? Ele é desconectado e não consegue mais entrar.")));
        _members.ContextMenuStrip = Menu(("Desconectar", () => UserAction(_members, "kick", "Desconectar {0}? O jogo dele volta para o login.")),
            ("Banir", () => UserAction(_members, "ban", "Banir {0}? Ele é desconectado e não consegue mais entrar.")));
        _rooms.ContextMenuStrip = Menu(("Encerrar partida", EndMatch), ("Ver log da partida", ShowMatchLog));
        _reported.ContextMenuStrip = Menu(("Banir", () => UserAction(_reported, "ban", "Banir {0}? Ele é desconectado e não consegue mais entrar.")),
            ("Desbanir", () => UserAction(_reported, "unban", "Desbanir {0}?")),
            ("Atualizar", LoadReports));
        _rooms.SelectedIndexChanged += (_, _) => ShowMembers();
        _logFilter.SelectedIndexChanged += (_, _) => RenderLogs();
        _logSearch.TextChanged += (_, _) => RenderLogs();
        _tabs.SelectedIndexChanged += async (_, _) => { if (_tabs.SelectedTab == reportsPage) await Safe(LoadReports); };

        _statusTimer.Tick += async (_, _) => await RefreshStatus();
        _logTimer.Tick += async (_, _) => await RefreshLogs();
        Shown += async (_, _) => { _statusTimer.Start(); _logTimer.Start(); await RefreshStatus(); await RefreshLogs(); };
        FormClosed += (_, _) => { _statusTimer.Stop(); _logTimer.Stop(); };
    }

    // ---- refresh ----

    private async Task RefreshStatus()
    {
        if (_statusBusy) return;
        _statusBusy = true;
        try
        {
            var s = await _conn.Get<StatusDto>("internal/panel/status");
            _status = s;
            _conState.Text = $"● Conectado a {_conn.Api}   ·   atualizado {DateTime.Now:HH:mm:ss}";
            _conState.ForeColor = Green;
            _cards["Online"].Text = s.Online.Count.ToString();
            _cards["Na fila"].Text = s.Queue.Count(q => q.State == "waiting").ToString();
            _cards["Salas"].Text = s.Rooms.Count.ToString();
            _cards["Partidas agora"].Text = s.Servers.Count.ToString();
            _cards["Pico hoje"].Text = s.PeakToday.ToString();
            _cards["Partidas hoje"].Text = s.MatchesToday.ToString();
            _cards["CPU"].Text = $"{s.Cpu:0}%";
            _cards["CPU"].ForeColor = s.Cpu >= 85 ? Red : s.Cpu >= 60 ? Yellow : Color.White;
            _cards["Memória"].Text = s.MemTotalMb > 0 ? $"{s.MemUsedMb / 1024.0:0.0}/{s.MemTotalMb / 1024.0:0} GB" : "–";
            _cards["Memória"].ForeColor = s.MemTotalMb > 0 && s.MemUsedMb > s.MemTotalMb * 0.9 ? Red : Color.White;
            _cards["API no ar há"].Text = Duration(s.UptimeSeconds);
            _cards["Último backup"].Text = BackupLabel(s.LastBackup);
            // The API restarted (its log numbering starts over): read its log from the start instead of waiting for a
            // number the new process may take long to reach.
            if (s.LastLog < _lastLog) { _lastLog = 0; _logs.Clear(); _log.Items.Clear(); }

            Fill(_online, s.Online.Select(o => (o.Id.ToString(), new[] { o.Username, o.State, o.Room ?? "", o.IdleSeconds < 5 ? "agora" : $"{o.IdleSeconds}s" },
                o.State.StartsWith("partida") || o.State == "treino" ? Green : o.State.StartsWith("fila") ? Orange : (Color?)null)));
            var servers = s.Servers.ToDictionary(x => x.MatchId);
            Fill(_rooms, s.Rooms.Select(r =>
            {
                servers.TryGetValue(r.MatchId ?? -1, out var srv);
                int playing = r.Members.Count(m => m.Team is "blue" or "red");
                string kind = r.Training ? " (treino)" : r.Private ? " (privada)" : "";
                return (r.Code, new[]
                {
                    r.Code, r.Name + kind, r.Host, StatusName(r.Status), r.Arena.ToString(), $"{playing}/8",
                    r.Port?.ToString() ?? "", r.MatchId?.ToString() ?? "", srv != null ? $"{srv.Cpu:0}%" : "", srv != null ? $"{srv.MemoryMb} MB" : "",
                    Duration((long)(s.Time - (srv?.StartedAt ?? r.CreatedAt)).TotalSeconds),
                }, r.Status == "playing" ? Green : r.Status == "starting" ? Orange : (Color?)null);
            }));
            ShowMembers();
            var names = s.Queue.ToDictionary(q => q.Id, q => q.Username);
            Fill(_queue, s.Queue.Select(q => (q.Id.ToString(), new[]
            {
                q.Username, q.State, Duration(q.WaitedSeconds), q.PartyOwner is int o ? names.GetValueOrDefault(o, $"#{o}") : "", q.Mmr.ToString(),
            }, q.State == "waiting" ? (Color?)null : Orange)));
            _tabs.TabPages[0].Text = $"Jogadores online ({s.Online.Count})";
            _tabs.TabPages[1].Text = $"Salas e partidas ({s.Rooms.Count})";
            _tabs.TabPages[2].Text = $"Fila ({s.Queue.Count})";
        }
        catch (Exception ex)
        {
            _conState.Text = $"● Sem resposta da API ({_conn.Api}): {ex.Message}";
            _conState.ForeColor = Red;
        }
        finally { _statusBusy = false; }
    }

    private async Task RefreshLogs()
    {
        if (_logBusy) return;
        _logBusy = true;
        try
        {
            var lines = await _conn.Get<List<LogLine>>($"internal/panel/logs?after={_lastLog}");
            if (lines.Count == 0) return;
            _lastLog = lines[^1].Seq;
            _logs.AddRange(lines);
            bool trimmed = _logs.Count > MaxLogs;
            if (trimmed) _logs.RemoveRange(0, _logs.Count - MaxLogs);
            if (trimmed) RenderLogs();
            else AddLogItems(lines.Where(LogVisible));
        }
        catch { }
        finally { _logBusy = false; }
    }

    private bool LogVisible(LogLine l)
    {
        var f = LogFilters[Math.Max(0, _logFilter.SelectedIndex)].Match;
        string q = _logSearch.Text.Trim();
        return f(l) && (q.Length == 0 || l.Message.Contains(q, StringComparison.OrdinalIgnoreCase) || l.Source.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    private void RenderLogs()
    {
        _log.BeginUpdate();
        _log.Items.Clear();
        AddLogItems(_logs.Where(LogVisible), update: false);
        _log.EndUpdate();
    }

    private void AddLogItems(IEnumerable<LogLine> lines, bool update = true)
    {
        var items = lines.Select(l => new ListViewItem(new[] { l.Time.ToString("HH:mm:ss"), l.Level, l.Source, l.Message })
        {
            ForeColor = l.Level == "erro" ? Red : l.Level == "aviso" ? Yellow : Text1,
        }).ToArray();
        if (items.Length == 0) return;
        if (update) _log.BeginUpdate();
        _log.Items.AddRange(items);
        while (_log.Items.Count > MaxLogs) _log.Items.RemoveAt(0);
        if (update) _log.EndUpdate();
        if (_logFollow.Checked) _log.EnsureVisible(_log.Items.Count - 1);
    }

    private async Task LoadReports()
    {
        var r = await _conn.Get<ReportsDto>("internal/reports?top=200");
        Fill(_reported, r.MostReported.Select(p => (p.Id.ToString(), new[]
        {
            p.Username, p.Reports.ToString(), p.Reporters.ToString(), p.Banned ? "sim" : "", p.Last.ToLocalTime().ToString("dd/MM HH:mm"),
        }, p.Banned ? Muted : p.Reporters >= 3 ? Red : (Color?)null)));
        Fill(_reports, r.Latest.Select(x => (x.Id.ToString(), new[]
        {
            x.CreatedAt.ToLocalTime().ToString("dd/MM HH:mm"), x.Reporter, x.Target, x.MatchId?.ToString() ?? "", string.Join(", ", x.Motives), x.Text,
        }, (Color?)null)));
    }

    private void ShowMembers()
    {
        var room = _status?.Rooms.FirstOrDefault(r => _rooms.SelectedItems.Count > 0 && r.Code == (string)_rooms.SelectedItems[0].Tag!);
        Fill(_members, (room?.Members ?? new()).Select(m => (m.Id.ToString(), new[] { m.Username, TeamName(m.Team), m.Ready ? "sim" : "" },
            m.Team == "blue" ? Color.FromArgb(96, 165, 250) : m.Team == "red" ? Color.FromArgb(248, 113, 113) : (Color?)null)));
    }

    // ---- actions ----

    private async Task UserAction(ListView list, string action, string question)
    {
        if (list.SelectedItems.Count == 0) return;
        var item = list.SelectedItems[0];
        string name = item.SubItems[0].Text;
        if (MessageBox.Show(this, string.Format(question, name), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        await _conn.Post($"internal/panel/users/{item.Tag}/{action}");
        await RefreshStatus();
        if (list == _reported) await LoadReports();
    }

    private async Task EndMatch()
    {
        var room = SelectedRoom();
        if (room?.MatchId is not int id) { MessageBox.Show(this, "Essa sala não está em partida.", Text); return; }
        if (MessageBox.Show(this, $"Encerrar a partida {id} da sala {room.Code}? Ninguém ganha nada por ela.", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        await _conn.Post($"internal/panel/matches/{id}/end");
        await RefreshStatus();
    }

    private Task ShowMatchLog()
    {
        var room = SelectedRoom();
        if (room?.MatchId is not int id) { MessageBox.Show(this, "Essa sala não está em partida.", Text); return Task.CompletedTask; }
        new MatchLogForm(_conn, id, room.Name).Show(this);
        return Task.CompletedTask;
    }

    private RoomDto? SelectedRoom() =>
        _rooms.SelectedItems.Count == 0 ? null : _status?.Rooms.FirstOrDefault(r => r.Code == (string)_rooms.SelectedItems[0].Tag!);

    // ---- helpers ----

    private static string StatusName(string s) => s switch { "playing" => "em partida", "starting" => "iniciando", "lobby" => "sala", _ => s };
    private static string TeamName(string t) => t switch { "blue" => "azul", "red" => "vermelho", "spec" => "espectador", _ => t };

    private static string Duration(long seconds)
    {
        if (seconds < 0) seconds = 0;
        if (seconds < 60) return $"{seconds}s";
        if (seconds < 3600) return $"{seconds / 60}min {seconds % 60:00}s";
        if (seconds < 86400) return $"{seconds / 3600}h {seconds % 3600 / 60:00}min";
        return $"{seconds / 86400}d {seconds % 86400 / 3600}h";
    }

    private static string BackupLabel(string? file)
    {
        // arenahub-yyyyMMdd-HHmm.db
        if (file == null) return "nenhum";
        var p = file.Replace("arenahub-", "").Replace(".db", "").Split('-');
        return p.Length == 2 && p[0].Length == 8 && p[1].Length == 4 ? $"{p[0][6..8]}/{p[0][4..6]} {p[1][..2]}:{p[1][2..]}" : file;
    }

    private static ListView NewList(params (string Name, int Width)[] cols)
    {
        var lv = new BufferedList
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
            BackColor = Panel, ForeColor = Text1, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable,
        };
        foreach (var (name, width) in cols) lv.Columns.Add(name, width);
        return lv;
    }

    /// <summary>Replaces the rows, keeping the selected one (by key) and the scroll position.</summary>
    private static void Fill(ListView lv, IEnumerable<(string Key, string[] Cols, Color? Color)> rows)
    {
        string? selected = lv.SelectedItems.Count > 0 ? (string?)lv.SelectedItems[0].Tag : null;
        int top = lv.TopItem?.Index ?? 0;
        lv.BeginUpdate();
        lv.Items.Clear();
        foreach (var (key, cols, color) in rows)
        {
            var item = new ListViewItem(cols) { Tag = key, ForeColor = color ?? Text1 };
            lv.Items.Add(item);
            if (key == selected) item.Selected = true;
        }
        if (lv.Items.Count > 0 && top < lv.Items.Count) { try { lv.TopItem = lv.Items[top]; } catch { } }
        lv.EndUpdate();
    }

    private static TabPage Page(string title, Control content)
    {
        var p = new TabPage(title) { BackColor = Bg, Padding = new Padding(6) };
        p.Controls.Add(content);
        return p;
    }

    private static Label Hint(string text) =>
        new() { Text = text, Dock = DockStyle.Top, Height = 24, ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft };

    private Button Button(string text, Func<Task> click)
    {
        var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Line, ForeColor = Text1, Margin = new Padding(4, 0, 0, 0) };
        b.FlatAppearance.BorderColor = Color.FromArgb(72, 74, 75);
        b.Click += async (_, _) => await Safe(click);
        return b;
    }

    private ContextMenuStrip Menu(params (string Text, Func<Task> Click)[] items)
    {
        var m = new ContextMenuStrip();
        foreach (var (text, click) in items) m.Items.Add(text, null, async (_, _) => await Safe(click));
        return m;
    }

    private async Task Safe(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private sealed class BufferedList : ListView
    {
        public BufferedList() { DoubleBuffered = true; }
    }
}

/// <summary>The mod's log of one running match server, refreshed every 3 s.</summary>
public sealed class MatchLogForm : Form
{
    public MatchLogForm(Connection conn, int matchId, string room)
    {
        Text = $"Log da partida {matchId} — {room}";
        Size = new Size(1000, 640);
        StartPosition = FormStartPosition.CenterParent;
        var box = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new Font("Consolas", 9f), BackColor = Color.FromArgb(16, 18, 20), ForeColor = Color.FromArgb(225, 225, 225),
        };
        Controls.Add(box);
        var timer = new System.Windows.Forms.Timer { Interval = 3000 };
        string last = "";
        async Task Load()
        {
            try
            {
                var lines = await conn.Get<List<string>>($"internal/panel/matches/{matchId}/log?lines=1000");
                string text = string.Join(Environment.NewLine, lines);
                if (text == last) return;
                last = text;
                box.Text = text;
                box.SelectionStart = box.TextLength;
                box.ScrollToCaret();
            }
            catch (Exception ex) { Text = $"Log da partida {matchId} — {ex.Message}"; timer.Stop(); }
        }
        timer.Tick += async (_, _) => await Load();
        Shown += async (_, _) => { await Load(); timer.Start(); };
        FormClosed += (_, _) => timer.Dispose();
    }
}

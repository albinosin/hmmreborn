namespace HmmReborn.Painel;

/// <summary>Asks for the API address and the server key (when the panel runs away from the server's folder).</summary>
public sealed class ConnectionForm : Form
{
    private readonly TextBox _api = new() { Width = 360, Text = "http://127.0.0.1:5080" };
    private readonly TextBox _key = new() { Width = 360, UseSystemPasswordChar = true };
    public Connection? Result { get; private set; }

    private ConnectionForm(string? api)
    {
        Text = "HmmReborn — conectar ao servidor";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        if (api != null) _api.Text = api;
        var ok = new Button { Text = "Conectar", AutoSize = true };
        var cancel = new Button { Text = "Cancelar", AutoSize = true, DialogResult = DialogResult.Cancel };
        var status = new Label { AutoSize = true, ForeColor = Color.Firebrick, MaximumSize = new Size(380, 0) };
        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        layout.Controls.Add(new Label { Text = "Endereço da API (no próprio servidor: http://127.0.0.1:5080)", AutoSize = true });
        layout.Controls.Add(_api);
        layout.Controls.Add(new Label { Text = "Chave do servidor (Game:ServerKey em api\\appsettings.Production.json)", AutoSize = true, Margin = new Padding(3, 10, 3, 3) });
        layout.Controls.Add(_key);
        layout.Controls.Add(status);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += async (_, _) =>
        {
            ok.Enabled = false;
            status.Text = "Testando...";
            try
            {
                var c = new Connection(_api.Text.Trim(), _key.Text.Trim());
                await c.Get<StatusDto>("internal/panel/status");
                Connection.Save(_api.Text.Trim(), _key.Text.Trim());
                Result = c;
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { status.Text = ex is ApiException ? ex.Message : "Não consegui falar com a API: " + ex.Message; }
            finally { ok.Enabled = true; }
        };
    }

    public static Connection? Ask(string? api)
    {
        using var f = new ConnectionForm(api);
        return f.ShowDialog() == DialogResult.OK ? f.Result : null;
    }
}

namespace HmmReborn.Painel;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        var conn = Connection.Load() ?? ConnectionForm.Ask(null);
        if (conn == null) return;
        Application.Run(new MainForm(conn));
    }
}

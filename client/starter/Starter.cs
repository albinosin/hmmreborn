// "HMM Reborn.exe" at the top of the setup folder: the one file a player clicks. It only opens the launcher
// (Launcher\HMM Reborn.exe next to it), so the folder can move anywhere (a shortcut would keep an absolute path).
// Built by build.ps1 with the .NET Framework compiler that comes with Windows (no SDK needed to run it).
using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("HMM Reborn")]
[assembly: System.Reflection.AssemblyProduct("HMM Reborn")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

static class Starter
{
    [STAThread]
    static int Main(string[] args)
    {
        string here = AppDomain.CurrentDomain.BaseDirectory;
        string launcher = Path.Combine(Path.Combine(here, "Launcher"), "HMM Reborn.exe");
        if (!File.Exists(launcher))
        {
            MessageBox.Show("Não achei o launcher em:\n" + launcher + "\n\nExtraia o HMM Reborn de novo, sem tirar nada da pasta.",
                "HMM Reborn", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        var psi = new ProcessStartInfo(launcher) { WorkingDirectory = Path.GetDirectoryName(launcher), UseShellExecute = true };
        if (args.Length > 0) psi.Arguments = string.Join(" ", Array.ConvertAll(args, a => "\"" + a.Replace("\"", "") + "\""));
        try { Process.Start(psi); return 0; }
        catch (Exception e)
        {
            MessageBox.Show("Não consegui abrir o launcher: " + e.Message, "HMM Reborn", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}

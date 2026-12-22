using System.Security.Cryptography;
using Mono.Cecil;

namespace HmmReborn.Patcher;

/// <summary>
/// Patcher &lt;gameDir&gt; &lt;instanceDir&gt; &lt;modDir&gt; [--side=client|server|all]
/// Builds a game instance from the Steam install: hard links every file, copies the mod DLLs and writes patched
/// copies of Assembly-CSharp-firstpass.dll (all sides) and Assembly-CSharp.dll (client and all).
/// Exit codes: 0 ok, 1 patch or I/O failure, 2 usage, 3 unsupported game copy.
/// </summary>
static class Program
{
    const string Usage = "usage: Patcher <gameDir> <instanceDir> <modDir> [--side=client|server|all]";
    const string ModDll = "HmmReborn.dll";

    /// <summary>SHA-256 prefixes of Assembly-CSharp-firstpass.dll in old game builds (no longer supported).</summary>
    static readonly (string Prefix, string Id, string Build)[] OldBuilds =
    {
        ("0c5527141b81820e", "2017", "2017"),
        ("6b253add011d2318", "2017sep", "September 2017"),
        ("1c5bd4c1219a9229", "2016", "2016"),
    };

    static int Main(string[] args)
    {
        string sideText = "all";
        var positional = new List<string>();
        foreach (var a in args)
        {
            if (a.StartsWith("--side=", StringComparison.OrdinalIgnoreCase)) sideText = a.Substring("--side=".Length).ToLowerInvariant();
            else positional.Add(a);
        }
        bool client, server;
        switch (sideText)
        {
            case "client": client = true; server = false; break;
            case "server": client = false; server = true; break;
            case "all": client = true; server = true; break;
            default: return Fail(Usage, 2);
        }
        if (positional.Count != 3) return Fail(Usage, 2);

        try
        {
            var gameDir = Path.GetFullPath(positional[0]);
            var instanceDir = Path.GetFullPath(positional[1]);
            var modDir = Path.GetFullPath(positional[2]);
            return Run(gameDir, instanceDir, modDir, client, server);
        }
        catch (PatchException e)
        {
            return Fail("error: " + e.Message, 1);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Fail("error: " + e.Message, 1);
        }
        catch (Exception e)
        {
            return Fail("error: " + e, 1);
        }
    }

    static int Fail(string message, int code)
    {
        Console.Out.Flush();
        Console.Error.WriteLine(message);
        return code;
    }

    static int Run(string gameDir, string instanceDir, string modDir, bool client, bool server)
    {
        var originalFirstpass = Path.Combine(gameDir, InstanceBuilder.Firstpass);
        if (!File.Exists(originalFirstpass) || !File.Exists(Path.Combine(gameDir, "HMM.exe")))
            throw new PatchException("not a Heavy Metal Machines install (HMM.exe / " + InstanceBuilder.Firstpass + " missing): " + gameDir);

        // ---- build detection ----
        string hash;
        using (var s = File.OpenRead(originalFirstpass)) hash = Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
        var old = OldBuilds.FirstOrDefault(b => hash.StartsWith(b.Prefix, StringComparison.Ordinal));
        Console.WriteLine("build: " + (old.Id ?? "steam"));
        if (old.Build != null)
        {
            Console.Error.WriteLine($"This copy of the game isn't supported. (the {old.Build} build; only the current Steam build is)");
            return 3;
        }
        if (File.Exists(Path.Combine(gameDir, InstanceBuilder.Managed, ModDll)))
        {
            Console.Error.WriteLine($"This copy of the game isn't supported. ({gameDir} is an already patched instance; pass the original Steam install)");
            return 3;
        }

        // ---- sanity checks on the paths ----
        if (IsSameOrInside(instanceDir, gameDir) || IsSameOrInside(gameDir, instanceDir))
            return Fail("error: the instance folder must not be the game folder, inside it or contain it", 2);
        if (!File.Exists(Path.Combine(modDir, ModDll)))
            throw new PatchException($"{ModDll} not found in {modDir}");

        // ---- instance folder ----
        Directory.CreateDirectory(instanceDir);
        InstanceBuilder.Mirror(gameDir, instanceDir);
        InstanceBuilder.CopyMod(modDir, instanceDir);

        var gameManaged = Path.Combine(gameDir, InstanceBuilder.Managed);
        var instanceManaged = Path.Combine(instanceDir, InstanceBuilder.Managed);
        using var resolver = new Resolver();
        resolver.AddSearchDirectory(gameManaged);
        resolver.AddSearchDirectory(instanceManaged);
        var read = new ReaderParameters { AssemblyResolver = resolver, ReadingMode = ReadingMode.Immediate, InMemory = true };

        // ---- Assembly-CSharp-firstpass.dll ----
        var firstpass = AssemblyDefinition.ReadAssembly(originalFirstpass, read);
        resolver.Register(firstpass);
        var mod = AssemblyDefinition.ReadAssembly(Path.Combine(instanceManaged, ModDll), read);
        resolver.Register(mod);

        var cx = new PatchContext(firstpass.MainModule, mod.MainModule);
        var applier = new HookApplier(cx, Console.WriteLine);
        int applied = 0, common = 0, clientRows = 0, serverRows = 0;
        var failures = new List<string>();
        foreach (var row in HookTable.Rows)
        {
            bool wanted = row.Side switch { Side.Common => true, Side.Client => client, Side.Server => server, _ => false };
            if (!wanted) continue;
            try
            {
                applier.Apply(row);
            }
            catch (PatchException e)
            {
                // Keep going so one run reports every broken row; nothing is written if any row failed.
                failures.Add(e.Message);
                Console.Error.WriteLine("error: " + e.Message);
                continue;
            }
            applied++;
            if (row.Side == Side.Common) common++; else if (row.Side == Side.Client) clientRows++; else serverRows++;
        }
        if (failures.Count > 0)
            throw new PatchException($"{failures.Count} hook row(s) failed; Assembly-CSharp-firstpass.dll was not written");
        Console.WriteLine($"  {applied} hook rows applied to firstpass ({common} common, {clientRows} client, {serverRows} server)");
        Console.WriteLine("hooks: common" + (client ? " + client" : "") + (server ? " + server" : ""));
        if (TraceBuild.Enabled)
            Console.WriteLine($"  TRACE build: instrumented {TraceBuild.Apply(cx)} methods");
        cx.Finish();
        WriteAssembly(firstpass, Path.Combine(instanceDir, InstanceBuilder.Firstpass));
        Console.WriteLine("patched Assembly-CSharp-firstpass.dll");

        // ---- Assembly-CSharp.dll ----
        if (client)
        {
            var csharp = AssemblyDefinition.ReadAssembly(Path.Combine(gameDir, InstanceBuilder.CSharp), read);
            InvitesBinding.Apply(csharp.MainModule, Console.WriteLine);
            WriteAssembly(csharp, Path.Combine(instanceDir, InstanceBuilder.CSharp));
            Console.WriteLine("patched Assembly-CSharp.dll");
        }
        else
        {
            // A server instance runs the original; undo a client patch left by an earlier run on this folder.
            InstanceBuilder.Relink(gameDir, instanceDir, InstanceBuilder.CSharp);
        }
        return 0;
    }

    static void WriteAssembly(AssemblyDefinition assembly, string path)
    {
        // Delete first: the destination may be a hard link to the original install.
        InstanceBuilder.DeleteIfExists(path);
        var temp = path + ".tmp";
        InstanceBuilder.DeleteIfExists(temp);
        assembly.Write(temp);
        File.Move(temp, path);
    }

    static bool IsSameOrInside(string path, string folder)
    {
        var p = Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar;
        var f = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        return p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Resolver that serves the in-memory game and mod assemblies instead of loading second copies.</summary>
    sealed class Resolver : DefaultAssemblyResolver
    {
        public void Register(AssemblyDefinition assembly) => RegisterAssembly(assembly);
    }
}

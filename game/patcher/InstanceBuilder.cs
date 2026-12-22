using System.ComponentModel;
using System.Runtime.InteropServices;

namespace HmmReborn.Patcher;

/// <summary>Mirrors the game install into the instance folder with hard links (copies across drives).
/// Never writes into the original install: replaced files are always deleted first, then written anew.</summary>
static class InstanceBuilder
{
    public const string Managed = @"HMM_Data\Managed";
    public const string Firstpass = @"HMM_Data\Managed\Assembly-CSharp-firstpass.dll";
    public const string CSharp = @"HMM_Data\Managed\Assembly-CSharp.dll";
    const int ErrorNotSameDevice = 17;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLinkW(string newFile, string existingFile, IntPtr security);

    public static void Mirror(string gameDir, string instanceDir)
    {
        int linked = 0, copied = 0;
        bool announced = false;
        foreach (var src in Directory.EnumerateFiles(gameDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(gameDir, src);
            if (rel.StartsWith(@"logs\", StringComparison.OrdinalIgnoreCase)) continue;
            if (rel.Equals(Firstpass, StringComparison.OrdinalIgnoreCase)) continue;
            var dst = Path.Combine(instanceDir, rel);
            if (File.Exists(dst)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            if (CreateHardLinkW(dst, src, IntPtr.Zero)) { linked++; continue; }
            int err = Marshal.GetLastWin32Error();
            if (err != ErrorNotSameDevice) throw new IOException($"CreateHardLink failed ({err}) for {rel}");
            if (!announced)
            {
                Console.WriteLine("instance is on another drive than the game: copying files instead of hardlinking (~9 GB)...");
                announced = true;
            }
            File.Copy(src, dst);
            copied++;
        }
        Console.WriteLine($"hardlinked {linked} new files, copied {copied}");
    }

    /// <summary>Restores one instance file as a link (or copy) of the original, e.g. Assembly-CSharp.dll on a
    /// server refresh of an instance that was patched for the client before.</summary>
    public static void Relink(string gameDir, string instanceDir, string rel)
    {
        var src = Path.Combine(gameDir, rel);
        var dst = Path.Combine(instanceDir, rel);
        DeleteIfExists(dst);
        if (CreateHardLinkW(dst, src, IntPtr.Zero)) return;
        int err = Marshal.GetLastWin32Error();
        if (err != ErrorNotSameDevice) throw new IOException($"CreateHardLink failed ({err}) for {rel}");
        File.Copy(src, dst);
    }

    public static void CopyMod(string modDir, string instanceDir)
    {
        var managed = Path.Combine(instanceDir, Managed);
        Directory.CreateDirectory(managed);
        foreach (var dll in Directory.GetFiles(modDir, "*.dll", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(dll);
            var dst = Path.Combine(managed, name);
            DeleteIfExists(dst); // never write through a hard link into the original install
            File.Copy(dll, dst);
            Console.WriteLine("copied mod " + name);
        }
    }

    public static void DeleteIfExists(string path)
    {
        if (!File.Exists(path)) return;
        File.Delete(path);
    }
}

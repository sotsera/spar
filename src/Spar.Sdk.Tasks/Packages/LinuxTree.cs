using Microsoft.Build.Framework;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>
/// The staged trees the Linux packages are built from (<see cref="SparLinuxLayout"/> for the deb and the rpm,
/// <see cref="SparFlatpakLayout"/> for the Flatpak): files copied or written with the modes the packages install them
/// with, 0755 for folders and the executable and 0644 for every other file, and their sizes in KiB.
/// </summary>
internal static class LinuxTree
{
    public const UnixFileMode Executable755 =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    public const UnixFileMode File644 =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    private static readonly string[] SymbolExtensions = [".pdb", ".dbg"];

    /// <summary>Every published file but the debug symbols, in the same folders; their sizes in KiB.</summary>
    public static long CopyPublication(AbsolutePath publish, AbsolutePath folder, string executable)
    {
        long kib = 0;
        foreach (var file in Directory.EnumerateFiles(publish, "*", SearchOption.AllDirectories))
        {
            if (SymbolExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var relative = Path.GetRelativePath(publish, file);
            var target = new AbsolutePath(relative, folder);
            Directory.CreateDirectory(new AbsolutePath(Path.GetDirectoryName(target.Value)!));
            File.Copy(new AbsolutePath(file), target);
            SetMode(target, relative == executable ? Executable755 : File644);
            kib += KiB(new FileInfo(target).Length);
        }

        return kib;
    }

    /// <summary>Writes a file of the tree, 0644; its size in KiB.</summary>
    public static long WriteFile(AbsolutePath path, byte[] bytes)
    {
        Directory.CreateDirectory(new AbsolutePath(Path.GetDirectoryName(path.Value)!));
        File.WriteAllBytes(path, bytes);
        SetMode(path, File644);
        return KiB(bytes.Length);
    }

    /// <summary>A path of the installed tree, such as <c>/usr/lib/…</c>, inside the staged root.</summary>
    public static AbsolutePath Under(AbsolutePath root, string installedPath) => new(installedPath.TrimStart('/'), root);

    /// <summary>Empties a staged folder the task owns, so no file of an earlier publish is packed.</summary>
    public static void Clear(AbsolutePath folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>0755 on <paramref name="root"/> and every folder below it.</summary>
    public static void SetFolderModes(AbsolutePath root)
    {
        SetMode(root, Executable755);
        foreach (var folder in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
        {
            SetMode(new AbsolutePath(folder), Executable755);
        }
    }

    /// <summary>The mode the package installs the file with; Windows, where only the tests lay a tree out, has none.</summary>
    public static void SetMode(AbsolutePath path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, mode);
        }
    }

    /// <summary>Installed-Size counts KiB, each file rounded up, as dpkg-gencontrol does.</summary>
    private static long KiB(long bytes) => (bytes + 1023) / 1024;
}

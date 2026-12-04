using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Microsoft.Win32;

namespace DistProbe;

/// <summary>
/// The per-user registration of a single executable, all under HKCU and the user's Start menu: a URL protocol, a file
/// type with its ProgID, the AppUserModelID's display name (what a notification shows), a Start menu shortcut carrying
/// the AppUserModelID, and an uninstall entry in Settings' installed apps.
/// </summary>
internal static class Registration
{
    public const string Protocol = "sparprobe";
    public const string Extension = ".sparnote";

    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";

    public static string Register(string exe, string aumid, string version)
    {
        var progId = aumid + ".sparnote";
        var open = $"\"{exe}\" \"%1\"";
        using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Protocol}"))
        {
            key.SetValue("", "URL:DistProbe");
            key.SetValue("URL Protocol", "");
            using var command = key.CreateSubKey(@"shell\open\command");
            command.SetValue("", open);
        }

        using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Extension}"))
        {
            key.SetValue("", progId);
            using var with = key.CreateSubKey("OpenWithProgids");
            with.SetValue(progId, "");
        }

        using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}"))
        {
            key.SetValue("", "DistProbe note");
            key.SetValue("AppUserModelID", aumid);
            using var icon = key.CreateSubKey("DefaultIcon");
            icon.SetValue("", exe + ",0");
            using var command = key.CreateSubKey(@"shell\open\command");
            command.SetValue("", open);
        }

        using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{aumid}"))
        {
            key.SetValue("DisplayName", "DistProbe");
        }

        var shortcut = ShortcutPath();
        Shortcut.Create(shortcut, exe, aumid);

        using (var key = Registry.CurrentUser.CreateSubKey(Uninstall + aumid))
        {
            key.SetValue("DisplayName", "DistProbe");
            key.SetValue("DisplayVersion", version);
            key.SetValue("Publisher", "Spar spike");
            key.SetValue("DisplayIcon", exe);
            key.SetValue("InstallLocation", Path.GetDirectoryName(exe) ?? "");
            key.SetValue("UninstallString", $"\"{exe}\" unregister {aumid}");
            key.SetValue("QuietUninstallString", $"\"{exe}\" unregister {aumid}");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
        }

        Native.SHChangeNotify(0x08000000, 0, 0, 0);
        return $"protocol, {Extension} -> {progId}, AppUserModelId, {shortcut}, uninstall entry";
    }

    public static string Unregister(string aumid)
    {
        var progId = aumid + ".sparnote";
        string[] keys =
        [
            $@"Software\Classes\{Protocol}", $@"Software\Classes\{Extension}", $@"Software\Classes\{progId}",
            $@"Software\Classes\AppUserModelId\{aumid}", Uninstall + aumid,
        ];
        foreach (var key in keys)
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        }

        File.Delete(ShortcutPath());
        Native.SHChangeNotify(0x08000000, 0, 0, 0);
        return string.Join(", ", keys) + ", the shortcut";
    }

    private static string ShortcutPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "DistProbe.lnk");
}

/// <summary>A Start menu shortcut with System.AppUserModel.ID set, through IShellLinkW and its IPropertyStore.</summary>
internal static unsafe partial class Shortcut
{
    private static readonly Guid ShellLinkClass = new("00021401-0000-0000-C000-000000000046");

    public static void Create(string path, string target, string aumid)
    {
        // No CoInitializeEx: the main thread is already in the MTA (an STA request fails with RPC_E_CHANGED_MODE), and the
        // shell link object works from either apartment.
        var shellLinkId = typeof(IShellLinkW).GUID;
        Marshal.ThrowExceptionForHR(Native.CoCreateInstance(ShellLinkClass, 0, 1, shellLinkId, out var unknown));
        var wrappers = new StrategyBasedComWrappers();
        var link = (IShellLinkW)wrappers.GetOrCreateObjectForComInstance(unknown, CreateObjectFlags.None);
        Marshal.Release(unknown);

        link.SetPath(target);
        link.SetWorkingDirectory(Path.GetDirectoryName(target) ?? "");
        link.SetDescription("DistProbe");

        var store = (IPropertyStore)link;
        var key = new PropertyKey { FormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), PropertyId = 5 };
        var text = Marshal.StringToCoTaskMemUni(aumid);
        var value = new PropVariant { Type = 31, Pointer = text };
        try
        {
            store.SetValue(&key, &value);
            store.Commit();
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ((IPersistFile)link).Save(path, 1);
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
    public Guid FormatId;
    public uint PropertyId;
}

/// <summary>PROPVARIANT: 24 bytes on 64-bit, here only the VT_LPWSTR form.</summary>
[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PropVariant
{
    [FieldOffset(0)]
    public ushort Type;

    [FieldOffset(8)]
    public nint Pointer;
}

[GeneratedComInterface]
[Guid("000214F9-0000-0000-C000-000000000046")]
internal partial interface IShellLinkW
{
    void GetPath(nint file, int size, nint data, uint flags);
    void GetIDList(out nint list);
    void SetIDList(nint list);
    void GetDescription(nint name, int size);
    void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
    void GetWorkingDirectory(nint directory, int size);
    void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
    void GetArguments(nint arguments, int size);
    void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
    void GetHotkey(out ushort hotkey);
    void SetHotkey(ushort hotkey);
    void GetShowCmd(out int show);
    void SetShowCmd(int show);
    void GetIconLocation(nint path, int size, out int icon);
    void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
    void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
    void Resolve(nint window, uint flags);
    void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
}

[GeneratedComInterface]
[Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
internal unsafe partial interface IPropertyStore
{
    void GetCount(out uint count);
    void GetAt(uint index, PropertyKey* key);
    void GetValue(PropertyKey* key, PropVariant* value);
    void SetValue(PropertyKey* key, PropVariant* value);
    void Commit();
}

[GeneratedComInterface]
[Guid("0000010B-0000-0000-C000-000000000046")]
internal partial interface IPersistFile
{
    void GetClassID(out Guid id);
    [PreserveSig]
    int IsDirty();
    void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
    void Save([MarshalAs(UnmanagedType.LPWStr)] string file, int remember);
    void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string file);
    void GetCurFile(out nint file);
}

internal static unsafe partial class Native
{
    [LibraryImport("ole32.dll")]
    public static partial int CoInitializeEx(nint reserved, uint model);

    [LibraryImport("ole32.dll")]
    public static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    [LibraryImport("shell32.dll")]
    public static partial void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);

    [LibraryImport("kernel32.dll")]
    public static partial int GetCurrentPackageFullName(ref uint length, char* name);

    [LibraryImport("shell32.dll")]
    public static partial int GetCurrentProcessExplicitAppUserModelID(out nint id);
}

/// <summary>The process's package identity (MSIX) and explicit AppUserModelID, if any.</summary>
internal static unsafe class Identity
{
    public static string? PackageFullName()
    {
        uint length = 0;
        var result = Native.GetCurrentPackageFullName(ref length, null);
        if (result == 15700)
        {
            return null;
        }

        var name = stackalloc char[(int)length];
        return Native.GetCurrentPackageFullName(ref length, name) == 0 ? new string(name, 0, (int)length - 1) : $"error {result}";
    }

    public static string? ProcessAumid()
    {
        if (Native.GetCurrentProcessExplicitAppUserModelID(out var id) != 0)
        {
            return null;
        }

        var text = Marshal.PtrToStringUni(id);
        Marshal.FreeCoTaskMem(id);
        return text;
    }
}

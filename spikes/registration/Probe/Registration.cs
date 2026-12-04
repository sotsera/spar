using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security.Principal;
using Microsoft.Win32;

namespace RegProbe;

/// <summary>
/// The bare executable's own per-user registration, all under HKCU and the user's Start menu, in parts the driver picks:
/// a URL protocol, a file type ("Open with" only, or also the default), the AppUserModelId key (what a notification
/// shows, and its CustomActivator), the toast activator's COM server, a Start menu shortcut, an installed-apps entry.
/// </summary>
internal static class Registration
{
    public const string Protocol = "sparreg";
    public const string Extension = ".sparreg";

    /// <summary>The toast activator's class (the probe's own, fixed).</summary>
    public static readonly Guid ActivatorClsid = new("4E8F2B61-9C3A-4D5E-8A7B-1C2D3E4F5A6B");

    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";

    public static string Register(string exe, string aumid, string[] parts)
    {
        var written = new List<string>();
        var progId = aumid + Extension;
        var open = $"\"{exe}\" \"%1\"";
        var activator = "{" + ActivatorClsid.ToString().ToUpperInvariant() + "}";

        if (parts.Contains("protocol"))
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Protocol}");
            key.SetValue("", "URL:RegProbe");
            key.SetValue("URL Protocol", "");
            using var command = key.CreateSubKey(@"shell\open\command");
            command.SetValue("", open);
            written.Add("protocol");
        }

        if (parts.Contains("file") || parts.Contains("default"))
        {
            using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Extension}"))
            {
                if (parts.Contains("default"))
                {
                    key.SetValue("", progId);
                }

                using var with = key.CreateSubKey("OpenWithProgids");
                with.SetValue(progId, "");
            }

            using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}"))
            {
                key.SetValue("", "RegProbe file");
                key.SetValue("AppUserModelID", aumid);
                using var icon = key.CreateSubKey("DefaultIcon");
                icon.SetValue("", exe + ",0");
                using var command = key.CreateSubKey(@"shell\open\command");
                command.SetValue("", open);
            }

            written.Add(parts.Contains("default") ? "file (default)" : "file (Open with)");
        }

        if (parts.Contains("aumid"))
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{aumid}");
            key.SetValue("DisplayName", "RegProbe");
            var png = Path.Combine(Path.GetDirectoryName(exe) ?? "", "RegProbe.png");
            if (File.Exists(png))
            {
                key.SetValue("IconUri", png);
            }

            if (parts.Contains("activator"))
            {
                key.SetValue("CustomActivator", activator);
            }

            written.Add("aumid");
        }

        if (parts.Contains("activator"))
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\CLSID\{activator}\LocalServer32");
            key.SetValue("", $"\"{exe}\" -ToastActivated");
            written.Add("activator");
        }

        if (parts.Contains("shortcut"))
        {
            Shortcut.Create(ShortcutPath(), exe, aumid, parts.Contains("activator") ? ActivatorClsid : null);
            written.Add("shortcut");
        }

        if (parts.Contains("entry"))
        {
            using var key = Registry.CurrentUser.CreateSubKey(Uninstall + aumid);
            key.SetValue("DisplayName", "RegProbe");
            key.SetValue("DisplayVersion", "1.0.0");
            key.SetValue("Publisher", "Spar spike");
            key.SetValue("DisplayIcon", exe);
            key.SetValue("InstallLocation", Path.GetDirectoryName(exe) ?? "");
            key.SetValue("UninstallString", $"\"{exe}\" unregister {aumid}");
            key.SetValue("QuietUninstallString", $"\"{exe}\" unregister {aumid}");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
            written.Add("entry");
        }

        Native.SHChangeNotify(0x08000000, 0, 0, 0);
        return string.Join(", ", written);
    }

    public static string Unregister(string aumid)
    {
        var progId = aumid + Extension;
        var activator = "{" + ActivatorClsid.ToString().ToUpperInvariant() + "}";
        string[] keys =
        [
            $@"Software\Classes\{Protocol}", $@"Software\Classes\{Extension}", $@"Software\Classes\{progId}",
            $@"Software\Classes\AppUserModelId\{aumid}", $@"Software\Classes\CLSID\{activator}", Uninstall + aumid,
        ];
        var removed = new List<string>();
        foreach (var key in keys)
        {
            using var existing = Registry.CurrentUser.OpenSubKey(key);
            if (existing is not null)
            {
                removed.Add(key);
            }

            Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        }

        if (File.Exists(ShortcutPath()))
        {
            File.Delete(ShortcutPath());
            removed.Add("shortcut");
        }

        Native.SHChangeNotify(0x08000000, 0, 0, 0);
        return string.Join(", ", removed);
    }

    private static string ShortcutPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "RegProbe.lnk");
}

/// <summary>
/// A Start menu shortcut with System.AppUserModel.ID and, for a toast activator, System.AppUserModel.ToastActivatorCLSID,
/// through IShellLinkW and its IPropertyStore.
/// </summary>
internal static unsafe partial class Shortcut
{
    private static readonly Guid ShellLinkClass = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid AppUserModelProperties = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    public static void Create(string path, string target, string aumid, Guid? activator)
    {
        var shellLinkId = typeof(IShellLinkW).GUID;
        Marshal.ThrowExceptionForHR(Native.CoCreateInstance(ShellLinkClass, 0, 1, shellLinkId, out var unknown));
        var wrappers = new StrategyBasedComWrappers();
        var link = (IShellLinkW)wrappers.GetOrCreateObjectForComInstance(unknown, CreateObjectFlags.None);
        Marshal.Release(unknown);

        link.SetPath(target);
        link.SetWorkingDirectory(Path.GetDirectoryName(target) ?? "");
        link.SetDescription("RegProbe");

        var store = (IPropertyStore)link;
        var idKey = new PropertyKey { FormatId = AppUserModelProperties, PropertyId = 5 };
        var text = Marshal.StringToCoTaskMemUni(aumid);
        var idValue = new PropVariant { Type = 31, Pointer = text };
        var clsid = (Guid*)Marshal.AllocCoTaskMem(sizeof(Guid));
        try
        {
            store.SetValue(&idKey, &idValue);
            if (activator is { } id)
            {
                *clsid = id;
                var activatorKey = new PropertyKey { FormatId = AppUserModelProperties, PropertyId = 26 };
                var activatorValue = new PropVariant { Type = 72, Pointer = (nint)clsid };
                store.SetValue(&activatorKey, &activatorValue);
            }

            store.Commit();
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
            Marshal.FreeCoTaskMem((nint)clsid);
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

/// <summary>PROPVARIANT: 24 bytes on 64-bit, here only its pointer forms (VT_LPWSTR, VT_CLSID).</summary>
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
    public static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    [LibraryImport("ole32.dll")]
    public static partial int CoRegisterClassObject(in Guid clsid, nint unknown, uint context, uint flags, out uint cookie);

    [LibraryImport("ole32.dll")]
    public static partial int CoRevokeClassObject(uint cookie);

    [LibraryImport("shell32.dll")]
    public static partial void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int SetCurrentProcessExplicitAppUserModelID(string id);

    [LibraryImport("kernel32.dll")]
    public static partial int GetCurrentPackageFullName(ref uint length, char* name);

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int WindowsCreateString(string text, uint length, out nint hstring);

    [LibraryImport("combase.dll")]
    public static partial int WindowsDeleteString(nint hstring);

    [LibraryImport("combase.dll")]
    public static partial int RoActivateInstance(nint classId, out nint instance);

    [LibraryImport("combase.dll")]
    public static partial int RoGetActivationFactory(nint classId, in Guid iid, out nint factory);
}

/// <summary>The process's package identity (MSIX), and whether it runs as an administrator.</summary>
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

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}

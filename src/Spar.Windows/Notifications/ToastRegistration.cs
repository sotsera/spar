using System.Buffers.Binary;
using Microsoft.Win32;
using Windows.Win32;

namespace Spar.Windows.Notifications;

/// <summary>
/// What a bare executable writes for its toasts (decision "The registration spike's proposals", item 3), in the current
/// user's <c>Software\Classes</c>: the <c>AppUserModelId</c> key, with the app's name, its icon and its activator, and the
/// activator's <c>CLSID\{…}\LocalServer32</c>, <c>"exe" -ToastActivated</c>. Written only when a value differs, so a
/// start that finds them as they should be writes nothing; written again when the executable moves. The MSI writes the
/// same keys under <c>HKMU</c>, and an MSIX declares them in its manifest, so neither run writes these.
/// </summary>
internal sealed class ToastRegistration(string appUserModelId, Guid clsid, RegistryKey user)
{
    /// <summary>The file under the app's data root that holds the icon the toasts show.</summary>
    public const string IconFile = "notification-icon.png";

    private static ReadOnlySpan<byte> PngSignature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    private string AppKey => $@"Software\Classes\AppUserModelId\{appUserModelId}";

    private string ClassKey => $@"Software\Classes\CLSID\{clsid:B}";

    /// <summary>Writes the keys that differ; true when it wrote any.</summary>
    public bool Write(string executable, string displayName, string? iconPath)
    {
        var activator = clsid.ToString("B");
        var server = $"\"{executable}\" {Hosting.OpenArguments.ToastActivated}";
        using (var app = user.OpenSubKey(AppKey))
        using (var local = user.OpenSubKey(ClassKey + @"\LocalServer32"))
        {
            if (app?.GetValue("DisplayName") as string == displayName
                && app.GetValue("IconUri") as string == iconPath
                && app.GetValue("CustomActivator") as string == activator
                && local?.GetValue("") as string == server)
            {
                return false;
            }
        }

        using (var app = user.CreateSubKey(AppKey))
        {
            app.SetValue("DisplayName", displayName);
            app.SetValue("CustomActivator", activator);
            if (iconPath is null)
            {
                app.DeleteValue("IconUri", throwOnMissingValue: false);
            }
            else
            {
                app.SetValue("IconUri", iconPath);
            }
        }

        using (var local = user.CreateSubKey(ClassKey + @"\LocalServer32"))
        {
            local.SetValue("", server);
        }

        return true;
    }

    /// <summary>Deletes both keys; true when either existed.</summary>
    public bool Remove()
    {
        var existed = false;
        foreach (var key in new[] { AppKey, ClassKey })
        {
            using (var found = user.OpenSubKey(key))
            {
                existed |= found is not null;
            }

            user.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        }

        return existed;
    }

    /// <summary>
    /// The executable's 256 px icon, which Spar's build stores as a PNG in its <c>.ico</c> (<c>SparAppIcon</c>), written to
    /// <paramref name="path"/> when it differs; null when the executable has none, as an app without <c>SparAppIcon</c>.
    /// </summary>
    public static string? WriteIcon(string path)
    {
        if (ReadIconPng() is not { } png)
        {
            return null;
        }

        if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(png))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".tmp";
            File.WriteAllBytes(temporary, png);
            File.Move(temporary, path, overwrite: true);
        }

        return path;
    }

    /// <summary>
    /// The PNG entry of the executable's own icon group (<c>RT_GROUP_ICON</c> 32512, which the compiler makes from
    /// <c>ApplicationIcon</c>): the <c>GRPICONDIR</c> lists each image's size and the <c>RT_ICON</c> id that holds it.
    /// </summary>
    private static unsafe byte[]? ReadIconPng()
    {
        const ushort AppIconId = 32512;
        const ushort GroupIcon = 14;
        const ushort Icon = 3;

        var module = PInvoke.GetModuleHandle((char*)null);
        var group = Resource(module, AppIconId, GroupIcon);
        if (group.Length < 6)
        {
            return null;
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(group[4..]);
        for (var i = 0; i < count && 6 + (i + 1) * 14 <= group.Length; i++)
        {
            var entry = group.Slice(6 + i * 14, 14);

            // A width byte of 0 means 256 px; Spar's build stores only that size as a PNG.
            if (entry[0] != 0)
            {
                continue;
            }

            var id = BinaryPrimitives.ReadUInt16LittleEndian(entry[12..]);
            var image = Resource(module, id, Icon);
            if (image.Length > 8 && image[..8].SequenceEqual(PngSignature))
            {
                return image.ToArray();
            }
        }

        return null;
    }

    /// <summary>A resource of the executable's image, which stays mapped for the process's life; null when it has none.</summary>
    private static unsafe ReadOnlySpan<byte> Resource(global::Windows.Win32.Foundation.HMODULE module, ushort id, ushort type)
    {
        var found = PInvoke.FindResource(module, (char*)id, (char*)type);
        if (found.IsNull)
        {
            return default;
        }

        var loaded = PInvoke.LoadResource(module, found);
        var data = PInvoke.LockResource(loaded);
        var size = PInvoke.SizeofResource(module, found);
        return data is null || size == 0 ? default : new ReadOnlySpan<byte>(data, (int)size);
    }
}

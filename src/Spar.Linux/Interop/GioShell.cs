using System.Runtime.InteropServices;

namespace Spar.Linux.Interop;

/// <summary>
/// GIO's content types and default handlers, checked against GLib 2.80's <c>gio/gcontenttype.h</c>,
/// <c>gio/gappinfo.h</c> and <c>gio/gfile.h</c> (Ubuntu 24.04), and GLib's string-array variant. Any thread.
/// </summary>
internal static unsafe partial class GLib
{
    /// <summary>The content type a file's name suggests (no data is read); owned, <see cref="g_free"/>.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint g_content_type_guess(string fileName, byte* data, nuint size, int* uncertain);

    /// <summary>Whether <paramref name="type"/> is <paramref name="supertype"/> or one of its subclasses.</summary>
    [LibraryImport(Gio)]
    public static partial int g_content_type_is_a(nint type, nint supertype);

    /// <summary>The default program for a content type, owned (<see cref="g_object_unref"/>), or 0 when there is none.</summary>
    [LibraryImport(Gio)]
    public static partial nint g_app_info_get_default_for_type(nint contentType, int mustSupportUris);

    /// <summary>A <c>GFile</c> for a path, owned; nothing is read.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint g_file_new_for_path(string path);

    /// <summary>The file's <c>file://</c> URI, escaped; owned, <see cref="g_free"/>.</summary>
    [LibraryImport(Gio)]
    public static partial nint g_file_get_uri(nint file);

    /// <summary>A floating string-array variant (<c>as</c>) of <paramref name="length"/> UTF-8 strings, copied.</summary>
    [LibraryImport(Glib)]
    public static partial nint g_variant_new_strv(nint* strings, nint length);
}

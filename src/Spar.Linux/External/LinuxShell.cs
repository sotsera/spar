using System.Runtime.InteropServices;
using Spar.External;
using Spar.Linux.Interop;

namespace Spar.Linux;

/// <summary>
/// Opening things outside the app on Linux (decision "M3e's decide-first questions", item 7), off the main loop: a link
/// or a file with GIO's default handler (the desktop's, or the OpenURI portal in a sandbox), a type with no program
/// answering <see cref="ShellError.NoHandler"/>; a file shown selected in its folder, or a folder opened, through the
/// file manager's <c>org.freedesktop.FileManager1</c> interface, the folder opened by its default handler where no file
/// manager answers. A file can run code when it has an execute bit, is a <c>.desktop</c> file, or its content type is an
/// executable's (<c>application/x-executable</c>, <c>x-sharedlib</c>, <c>x-desktop</c>; shared-mime-info counts shell
/// scripts among them). GIO's own <c>g_content_type_can_be_executable</c> is true for every text type (GLib counts text
/// as a possible script), which would refuse a <c>.csv</c>, so the execute bit stands for it.
/// </summary>
internal sealed class LinuxShell : INativeShell, IFileDanger
{
    private const int BusTimeoutMilliseconds = 5_000;

    private static readonly string[] ExecutableTypes = ["application/x-executable", "application/x-sharedlib", "application/x-desktop"];

    public string Origin => SchemeServer.Origin;

    public bool IsDangerous(string path)
    {
        if (string.Equals(Path.GetExtension(path), ".desktop", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        const UnixFileMode Execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        if (File.Exists(path) && (File.GetUnixFileMode(path) & Execute) != 0)
        {
            return true;
        }

        var type = ContentType(path);
        try
        {
            return ExecutableTypes.Any(executable => IsA(type, executable));
        }
        finally
        {
            GLib.g_free(type);
        }
    }

    public Task<Result<ShellError>> OpenUriAsync(string uri, CancellationToken cancellationToken) =>
        Task.Run(() => Launch(uri, "open the address"), CancellationToken.None);

    public Task<Result<ShellError>> OpenFileAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(() => OpenFile(path), CancellationToken.None);

    public Task<Result<ShellError>> RevealAsync(string path, bool isFolder, CancellationToken cancellationToken) =>
        Task.Run(() => Reveal(path, isFolder), CancellationToken.None);

    private static bool IsA(nint type, string supertype)
    {
        var name = Marshal.StringToCoTaskMemUTF8(supertype);
        try
        {
            return GLib.g_content_type_is_a(type, name) != 0;
        }
        finally
        {
            Marshal.FreeCoTaskMem(name);
        }
    }

    private static Result<ShellError> OpenFile(string path)
    {
        if (!File.Exists(path))
        {
            return new ShellError.Failed("the file no longer exists");
        }

        var type = ContentType(path);
        var program = GLib.g_app_info_get_default_for_type(type, 0);
        GLib.g_free(type);
        if (program == 0)
        {
            return new ShellError.NoHandler();
        }

        GLib.g_object_unref(program);
        return Launch(UriOf(path), "open the file");
    }

    private static unsafe Result<ShellError> Launch(string uri, string what)
    {
        nint error = 0;
        if (GLib.g_app_info_launch_default_for_uri(uri, 0, &error) != 0)
        {
            return Result.Success;
        }

        var message = error == 0 ? "no reason given" : GLib.ErrorMessage(error);
        if (error != 0)
        {
            GLib.g_error_free(error);
        }

        return new ShellError.Failed($"the desktop could not {what}: {message}");
    }

    /// <summary>The file manager's view of the file or folder; the folder opened by its default handler when none answers.</summary>
    private static Result<ShellError> Reveal(string path, bool isFolder)
    {
        if (isFolder ? !Directory.Exists(path) : !File.Exists(path))
        {
            return new ShellError.Failed(isFolder ? "the folder no longer exists" : "the file no longer exists");
        }

        if (ShowInFileManager(UriOf(path), isFolder))
        {
            return Result.Success;
        }

        var folder = isFolder ? path : Path.GetDirectoryName(path) ?? path;
        return Launch(UriOf(folder), "open the folder");
    }

    /// <summary><c>ShowItems</c> or <c>ShowFolders</c> on the session bus; false when no file manager answers.</summary>
    private static unsafe bool ShowInFileManager(string uri, bool isFolder)
    {
        nint error = 0;
        var bus = GLib.g_bus_get_sync(GLib.BusSession, 0, &error);
        if (bus == 0)
        {
            GLib.g_error_free(error);
            return false;
        }

        var text = Marshal.StringToCoTaskMemUTF8(uri);
        try
        {
            var strings = stackalloc nint[2] { text, 0 };
            var children = stackalloc nint[2] { GLib.g_variant_new_strv(strings, 1), GLib.g_variant_new_string("") };
            var parameters = GLib.g_variant_new_tuple(children, 2);
            var reply = GLib.g_dbus_connection_call_sync(
                bus, "org.freedesktop.FileManager1", "/org/freedesktop/FileManager1", "org.freedesktop.FileManager1",
                isFolder ? "ShowFolders" : "ShowItems", parameters, 0, 0, BusTimeoutMilliseconds, 0, &error);
            if (reply == 0)
            {
                GLib.g_error_free(error);
                return false;
            }

            GLib.g_variant_unref(reply);
            return true;
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
            GLib.g_object_unref(bus);
        }
    }

    /// <summary>The content type the file's name suggests; owned, <see cref="GLib.g_free"/>.</summary>
    private static unsafe nint ContentType(string path) => GLib.g_content_type_guess(path, null, 0, null);

    private static string UriOf(string path)
    {
        var file = GLib.g_file_new_for_path(path);
        var uri = GLib.g_file_get_uri(file);
        try
        {
            return Marshal.PtrToStringUTF8(uri) ?? "file://" + path;
        }
        finally
        {
            GLib.g_free(uri);
            GLib.g_object_unref(file);
        }
    }
}

using System.Globalization;
using Spar.AppWindows;
using Spar.Hosting;
using Spar.Linux.Interop;

namespace Spar.Linux.SystemServices;

/// <summary>
/// The app's launcher entry on Linux (decision "M3f's decide-first questions", item 5): the
/// <c>com.canonical.Unity.LauncherEntry</c> signal <c>Update</c> on the session bus, for the desktop file named by the
/// app's id, which docks and panels that support it (Dash to Dock, Plank, KDE's task manager) show as a count and a
/// progress bar. The entry is the app's, not a window's, so the newest change of any window shows. It is available
/// only when a desktop file with that id is installed (<c>applications/&lt;id&gt;.desktop</c> under
/// <c>XDG_DATA_HOME</c> or one of <c>XDG_DATA_DIRS</c>): before M4's installer, a development run has none. The
/// launcher has no paused or indeterminate bar: a paused bar shows its value, an indeterminate one none, and a failed one
/// its value with the entry marked urgent. Any thread.
/// </summary>
internal sealed class LauncherEntry
{
    private const string Interface = "com.canonical.Unity.LauncherEntry";

    private readonly HostLog _log;
    private readonly string _uri;
    private readonly string _path;
    private readonly Lock _gate = new();

    // The session bus, kept for the app's life. GLib keeps the bus connection only while someone holds it: one taken
    // and released for each update closed with the update still queued, and of a pause's three updates (progress,
    // paused, count) only the first reached the dock (M3's second CI run).
    private nint _bus;

    public LauncherEntry(string desktopId, HostLog log, IReadOnlyList<string>? dataFolders = null)
    {
        _log = log;
        _uri = "application://" + desktopId + ".desktop";

        // Any object path does: the dock matches the entry by its application URI.
        _path = "/com/canonical/unity/launcherentry/" + ((uint)StringComparer.Ordinal.GetHashCode(desktopId)).ToString(CultureInfo.InvariantCulture);
        DesktopFile = (dataFolders ?? DataFolders())
            .Select(folder => Path.Combine(folder, "applications", desktopId + ".desktop"))
            .FirstOrDefault(File.Exists);
    }

    /// <summary>The installed desktop file the entry belongs to, or null when there is none.</summary>
    public string? DesktopFile { get; }

    public bool IsAvailable => DesktopFile is not null;

    /// <summary>
    /// Sends the window's state as the entry's count and progress; nothing when there is no desktop file. The state is read
    /// under the lock, so of two windows' or calls' changes the newest one is sent last.
    /// </summary>
    public void Show(WindowTaskbar taskbar)
    {
        if (!IsAvailable)
        {
            return;
        }

        lock (_gate)
        {
            if (_bus == 0)
            {
                _bus = DBus.Bus(GLib.BusSession, out var noBus);
                if (_bus == 0)
                {
                    _log.Warn($"Launcher entry: no session bus ({noBus}).");
                    return;
                }
            }

            Emit(_bus, taskbar.State);
        }
    }

    /// <summary><c>XDG_DATA_HOME</c> (or <c>~/.local/share</c>), then <c>XDG_DATA_DIRS</c> (or the standard two).</summary>
    internal static List<string> DataFolders()
    {
        var home = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } dataHome
            ? dataHome
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        var others = Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } dataDirs
            ? dataDirs.Split(':', StringSplitOptions.RemoveEmptyEntries)
            : ["/usr/local/share", "/usr/share"];
        return [home, .. others];
    }

    private unsafe void Emit(nint bus, TaskbarState state)
    {
        var progressShown = state.Progress is TaskbarProgressKind.Normal or TaskbarProgressKind.Paused or TaskbarProgressKind.Error;
        var count = state.Count ?? 0;
        var entries = stackalloc nint[5]
        {
            Entry("count", GLib.g_variant_new_int64(count)),
            Entry("count-visible", GLib.g_variant_new_boolean(count > 0 ? 1 : 0)),
            Entry("progress", GLib.g_variant_new_double(progressShown ? state.Value : 0)),
            Entry("progress-visible", GLib.g_variant_new_boolean(progressShown ? 1 : 0)),
            Entry("urgent", GLib.g_variant_new_boolean(state.Progress == TaskbarProgressKind.Error ? 1 : 0)),
        };
        var children = stackalloc nint[2] { GLib.g_variant_new_string(_uri), GLib.g_variant_new_array(0, entries, 5) };
        nint error = 0;
        if (!GLib.g_dbus_connection_emit_signal(bus, null, _path, Interface, "Update", GLib.g_variant_new_tuple(children, 2), &error))
        {
            _log.Warn($"Launcher entry: the update was not sent ({DBus.TakeError(error)}).");
            return;
        }

        _log.Step($"launcher entry: {state.Describe()}");
    }

    private static nint Entry(string key, nint value) =>
        GLib.g_variant_new_dict_entry(GLib.g_variant_new_string(key), GLib.g_variant_new_variant(value));
}

using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32.SafeHandles;
using Spar.Machine;

namespace Spar.Linux.SystemServices;

/// <summary>
/// WebKit's processes for <see cref="IResourceUsage"/> (<c>docs/evidence/resource-usage</c>). WebKitGTK has no API that
/// gives their ids, so they are found under the app's process in <c>/proc</c>: WebKit's network, web and GPU processes,
/// and the sandbox's <c>bwrap</c> and <c>xdg-dbus-proxy</c> that start the web process, with everything under those. A
/// process the app starts itself is not the engine's and is not counted. The tree is found again every few seconds, or
/// as soon as a process ended, about 0.2 ms; in between, a sample reads each process's <c>statm</c> through a handle kept
/// open, 4.6 µs for seven processes. Everything runs on the thread pool, never on the GLib main loop.
/// </summary>
internal sealed class WebKitProcesses(int appProcess = 0) : IEngineProcesses
{
    /// <summary>How long a found tree is used before it is found again: WebKit gives no event for a new process.</summary>
    internal const int FindEveryMilliseconds = 5_000;

    private readonly int _appProcess = appProcess == 0 ? Environment.ProcessId : appProcess;
    private readonly Lock _gate = new();
    private readonly SortedDictionary<int, Opened> _opened = [];
    private long _foundAt;
    private bool _stale = true;

    public void Read(List<EngineProcess> into)
    {
        lock (_gate)
        {
            if (_stale || Stopwatch.GetElapsedTime(_foundAt).TotalMilliseconds > FindEveryMilliseconds)
            {
                Find();
            }

            foreach (var opened in _opened.Values)
            {
                var bytes = PrivateMemory.OfStatm(opened.Statm);
                if (bytes < 0)
                {
                    // The process ended: find the tree again at the next sample.
                    _stale = true;
                    continue;
                }

                into.Add(new EngineProcess(opened.Kind, bytes));
            }
        }
    }

    /// <summary>The kind of a process from its <c>comm</c>, which the kernel cuts at 15 characters.</summary>
    internal static string KindOf(string comm) => comm switch
    {
        _ when comm.StartsWith("WebKitWebProces", StringComparison.Ordinal) => ProcessMemory.Renderer,
        _ when comm.StartsWith("WebKitNetworkPr", StringComparison.Ordinal) => ProcessMemory.Network,
        _ when comm.StartsWith("WebKitGPUProces", StringComparison.Ordinal) => ProcessMemory.Gpu,
        _ => ProcessMemory.Other,
    };

    /// <summary>Whether a child of the app's tree belongs to the engine: WebKit's own processes and the sandbox's.</summary>
    internal static bool IsEngine(string comm) =>
        comm.StartsWith("WebKit", StringComparison.Ordinal) || comm is "bwrap" or "xdg-dbus-proxy";

    /// <summary>
    /// The engine's processes under <paramref name="root"/> in a parent-to-children map, by id: an engine process's own
    /// children are the engine's whatever their name (the sandbox's processes start WebKit's).
    /// </summary>
    internal static List<(int Id, string Comm)> EngineUnder(int root, Dictionary<int, List<(int Id, string Comm)>> children)
    {
        var found = new List<(int Id, string Comm)>();
        var pending = new Stack<(int Id, bool Engine)>();
        pending.Push((root, false));
        while (pending.TryPop(out var parent))
        {
            if (!children.TryGetValue(parent.Id, out var list))
            {
                continue;
            }

            foreach (var child in list)
            {
                var engine = parent.Engine || IsEngine(child.Comm);
                if (engine)
                {
                    found.Add(child);
                    pending.Push((child.Id, true));
                }
            }
        }

        return found;
    }

    /// <summary>Every process's parent and <c>comm</c> from <c>/proc/&lt;id&gt;/stat</c>, by parent.</summary>
    private static Dictionary<int, List<(int Id, string Comm)>> ReadTree()
    {
        var children = new Dictionary<int, List<(int Id, string Comm)>>();
        foreach (var folder in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(folder), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || ReadStat(folder) is not { } stat)
            {
                continue;
            }

            if (!children.TryGetValue(stat.Parent, out var list))
            {
                list = [];
                children[stat.Parent] = list;
            }

            list.Add((id, stat.Comm));
        }

        return children;
    }

    /// <summary>"id (comm) state parent …": the comm may hold spaces and parentheses, so it ends at the last ')'.</summary>
    private static (int Parent, string Comm)? ReadStat(string folder)
    {
        string text;
        try
        {
            text = File.ReadAllText(Path.Combine(folder, "stat"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var open = text.IndexOf('(', StringComparison.Ordinal);
        var close = text.LastIndexOf(')');
        if (open < 0 || close < open)
        {
            return null;
        }

        var after = text.AsSpan(close + 1).Trim();
        var fields = after.Split(' ');
        if (!fields.MoveNext() || !fields.MoveNext()
            || !int.TryParse(after[fields.Current], NumberStyles.None, CultureInfo.InvariantCulture, out var parent))
        {
            return null;
        }

        return (parent, text[(open + 1)..close]);
    }

    private void Find()
    {
        var engine = EngineUnder(_appProcess, ReadTree());
        var kept = new HashSet<int>();
        foreach (var (id, comm) in engine)
        {
            var kind = KindOf(comm);
            if (_opened.TryGetValue(id, out var opened) && opened.Kind == kind)
            {
                kept.Add(id);
                continue;
            }

            Close(id);
            if (PrivateMemory.OpenStatm("/proc/" + id.ToString(CultureInfo.InvariantCulture)) is { } statm)
            {
                _opened[id] = new Opened(kind, statm);
                kept.Add(id);
            }
        }

        foreach (var id in _opened.Keys.Where(id => !kept.Contains(id)).ToArray())
        {
            Close(id);
        }

        _foundAt = Stopwatch.GetTimestamp();
        _stale = false;
    }

    private void Close(int id)
    {
        if (_opened.Remove(id, out var opened))
        {
            opened.Statm.Dispose();
        }
    }

    private sealed record Opened(string Kind, SafeFileHandle Statm);
}

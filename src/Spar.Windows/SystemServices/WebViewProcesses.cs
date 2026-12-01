using Microsoft.Win32.SafeHandles;
using Spar.Machine;
using Spar.Windows.Interop;

namespace Spar.Windows.SystemServices;

/// <summary>
/// The WebView2 browser's processes for <see cref="IResourceUsage"/> (<c>docs/evidence/resource-usage</c>). Each window's
/// view lists them on its UI thread, the only thread <c>GetProcessInfos</c> answers on, whenever
/// <c>ProcessInfosChanged</c> fires, and publishes the list here without a lock. A sample reads each process's private
/// working set on the thread pool through handles kept open between samples: 2.5 µs for five processes. Every window's
/// environment is on the app's one profile folder, so each lists the same browser; the lists are merged by process id.
/// The crashpad handler is not in WebView2's list, so its memory is not counted.
/// </summary>
internal sealed class WebViewProcesses : IEngineProcesses
{
    private readonly Lock _readGate = new();
    private readonly Dictionary<int, Opened> _opened = [];
    private readonly HashSet<int> _seen = [];
    private Published[] _published = [];

    /// <summary>A view's newest list (its UI thread): replaces the one it published before.</summary>
    public void Publish(object view, Listed[] processes)
    {
        while (true)
        {
            var current = Volatile.Read(ref _published);
            var next = new List<Published>(current.Length + 1) { new(view, processes) };
            next.AddRange(current.Where(entry => !ReferenceEquals(entry.View, view)));
            if (ReferenceEquals(Interlocked.CompareExchange(ref _published, [.. next], current), current))
            {
                return;
            }
        }
    }

    /// <summary>A view's list removed (its UI thread), when its environment is released.</summary>
    public void Withdraw(object view)
    {
        while (true)
        {
            var current = Volatile.Read(ref _published);
            var next = current.Where(entry => !ReferenceEquals(entry.View, view)).ToArray();
            if (next.Length == current.Length
                || ReferenceEquals(Interlocked.CompareExchange(ref _published, next, current), current))
            {
                return;
            }
        }
    }

    /// <summary>Reads the newest lists' processes, opening a handle for a new one and closing those no list has.</summary>
    public void Read(List<EngineProcess> into)
    {
        var published = Volatile.Read(ref _published);
        lock (_readGate)
        {
            _seen.Clear();
            foreach (var entry in published)
            {
                foreach (var process in entry.Processes)
                {
                    if (!_seen.Add(process.Id))
                    {
                        continue;
                    }

                    if (Open(process) is { } opened)
                    {
                        into.Add(new EngineProcess(opened.Kind, PrivateMemory.OfWindowsProcess(opened.Handle)));
                    }
                }
            }

            CloseUnseen();
        }
    }

    /// <summary>
    /// The processes in <paramref name="collection"/> from <c>GetProcessInfos</c> (UI thread, inside the call that
    /// returned it).
    /// </summary>
    internal static Listed[] List(ICoreWebView2ProcessInfoCollection collection)
    {
        var count = collection.GetCount();
        var listed = new Listed[count];
        for (uint index = 0; index < count; index++)
        {
            var info = Com.Take<ICoreWebView2ProcessInfo>(collection.GetValueAtIndex(index));
            try
            {
                listed[index] = new Listed(info.GetProcessId(), KindName(info.GetKind()));
            }
            finally
            {
                Com.Release(info);
            }
        }

        return listed;
    }

    /// <summary><c>COREWEBVIEW2_PROCESS_KIND</c> as a <see cref="ProcessMemory"/> kind.</summary>
    internal static string KindName(int kind) => kind switch
    {
        WebView2Values.BrowserProcess => ProcessMemory.Browser,
        WebView2Values.RendererProcess => ProcessMemory.Renderer,
        WebView2Values.UtilityProcess => ProcessMemory.Utility,
        WebView2Values.GpuProcess => ProcessMemory.Gpu,
        _ => ProcessMemory.Other,
    };

    private Opened? Open(Listed process)
    {
        if (_opened.TryGetValue(process.Id, out var opened))
        {
            return opened.Kind == process.Kind ? opened : Reopen(process, opened);
        }

        if (PrivateMemory.OpenWindowsProcess(process.Id) is not { } handle)
        {
            return null;
        }

        opened = new Opened(process.Kind, handle);
        _opened[process.Id] = opened;
        return opened;
    }

    /// <summary>A process id the browser now lists with another kind: a new process with a reused id.</summary>
    private Opened? Reopen(Listed process, Opened stale)
    {
        stale.Handle.Dispose();
        _ = _opened.Remove(process.Id);
        return Open(process);
    }

    private void CloseUnseen()
    {
        if (_opened.Count == _seen.Count)
        {
            return;
        }

        foreach (var id in _opened.Keys.Where(id => !_seen.Contains(id)).ToArray())
        {
            _opened[id].Handle.Dispose();
            _ = _opened.Remove(id);
        }
    }

    /// <summary>A listed process: its id and its <see cref="ProcessMemory"/> kind.</summary>
    internal readonly record struct Listed(int Id, string Kind);

    private sealed record Published(object View, Listed[] Processes);

    private sealed record Opened(string Kind, SafeProcessHandle Handle);
}

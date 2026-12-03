using System.Diagnostics;
using System.Runtime.Versioning;
using Spar.Hosting;
using Spar.Machine;

namespace Spar.Tests.Machine;

/// <summary>
/// M3f's resource usage (decision "Resource usage API", <c>docs/evidence/resource-usage</c>): the app's own process read
/// for real on both OSes; a watch yields its first sample and then only changes over 1 % or 1 MiB, or a changed set of
/// engine processes; the interval's floor; the disk walk over the profile, data and cache folders; and each host's
/// engine reader, Windows' on published process lists and Linux's on a process of the test's own named as WebKit's.
/// </summary>
public sealed class ResourceUsageTests : IDisposable
{
    private const long MiB = 1024 * 1024;

    private readonly string _root = Path.Combine(TestFolders.Artifacts(), "test-host", "resource-usage", Guid.NewGuid().ToString("N")[..12]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task The_app_process_is_read_for_real_and_is_the_whole_total_without_an_engine()
    {
        var usage = Usage(new HostMemory(engine: null));

        var memory = await usage.GetMemoryAsync(Token);

        // A .NET test process holds well over a megabyte of private memory on both OSes.
        Assert.InRange(memory.AppBytes, MiB, 64L * 1024 * MiB);
        Assert.Equal((memory.AppBytes, 0L), (memory.TotalBytes, memory.EngineBytes));
        Assert.Empty(memory.Engine);
    }

    [Fact]
    public void A_change_counts_over_one_percent_or_one_mebibyte_whichever_is_larger()
    {
        var last = new MemoryUsage(250 * MiB, 200 * MiB, 50 * MiB, [new(ProcessMemory.Browser, 200 * MiB)]);

        // 1 % of 200 MiB is 2 MiB: 1.5 MiB more on the engine is not a change, 2.5 MiB is.
        Assert.False(SparResourceUsage.Changed(last, Sample(50 * MiB, (ProcessMemory.Browser, 200 * MiB + (MiB * 3 / 2)))));
        Assert.True(SparResourceUsage.Changed(last, Sample(50 * MiB, (ProcessMemory.Browser, 200 * MiB + (MiB * 5 / 2)))));

        // 1 % of 50 MiB is under 1 MiB, so 1 MiB is the threshold: 0.9 MiB is not a change, 1.1 MiB is.
        Assert.False(SparResourceUsage.Changed(last, Sample(50 * MiB - (MiB * 9 / 10), (ProcessMemory.Browser, 200 * MiB))));
        Assert.True(SparResourceUsage.Changed(last, Sample(50 * MiB + (MiB * 11 / 10), (ProcessMemory.Browser, 200 * MiB))));

        // A process more, or one of another kind, is a change whatever the bytes.
        Assert.True(SparResourceUsage.Changed(last, Sample(50 * MiB, (ProcessMemory.Browser, 200 * MiB), (ProcessMemory.Renderer, 0))));
        Assert.True(SparResourceUsage.Changed(last, Sample(50 * MiB, (ProcessMemory.Renderer, 200 * MiB))));
    }

    [Fact]
    public async Task A_watch_yields_its_first_sample_then_only_changes()
    {
        var source = new ScriptedMemory();
        source.Set(40 * MiB, (ProcessMemory.Browser, 100 * MiB));
        var usage = Usage(source);
        await using var watch = usage.WatchMemory(IResourceUsage.MinimumInterval, Token).GetAsyncEnumerator(Token);

        Assert.True(await watch.MoveNextAsync());
        Assert.Equal(140 * MiB, watch.Current.TotalBytes);

        // A small move is read and not yielded; the renderer that starts is. The watch samples while its reader waits.
        source.Set(40 * MiB + 1024, (ProcessMemory.Browser, 100 * MiB));
        var next = watch.MoveNextAsync();
        await source.ReadAsync(2);
        Assert.False(next.IsCompleted);
        var started = Stopwatch.GetTimestamp();
        source.Set(40 * MiB, (ProcessMemory.Browser, 100 * MiB), (ProcessMemory.Renderer, 20 * MiB));
        Assert.True(await next);

        Assert.Equal((160 * MiB, 120 * MiB, 40 * MiB), (watch.Current.TotalBytes, watch.Current.EngineBytes, watch.Current.AppBytes));
        Assert.Equal([ProcessMemory.Browser, ProcessMemory.Renderer], watch.Current.Engine.Select(process => process.Kind));
        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void A_watch_refuses_an_interval_under_the_floor_at_the_call()
    {
        var usage = Usage(new ScriptedMemory());

        var refused = Assert.Throws<ArgumentOutOfRangeException>(() => usage.WatchMemory(TimeSpan.FromMilliseconds(100), Token));

        Assert.Equal("interval", refused.ParamName);
    }

    [Fact]
    public async Task Disk_is_the_profile_in_use_data_and_cache_with_hidden_files_and_none_missing()
    {
        var folders = SparFolders.ForTest(_root);
        Write(Path.Combine(folders.Data, "notes", "a.bin"), 3000);
        Write(Path.Combine(folders.Data, "b.bin"), 1000);
        var hidden = Path.Combine(folders.Cache, "h.bin");
        Write(hidden, 500);
        File.SetAttributes(hidden, FileAttributes.Hidden);

        // The profile the browser reported is walked, not the one asked for.
        var used = Path.Combine(_root, "moved-profile");
        Write(Path.Combine(used, "Default", "IndexedDB", "x.bin"), 7000);
        var profile = new BrowserProfile(folders.Profile);
        _ = profile.RecordInUse(used);

        var disk = await new SparResourceUsage(new ScriptedMemory(), folders, profile, TimeProvider.System).GetDiskAsync(Token);

        Assert.True(disk.TryGetValue(out var sizes));
        Assert.Equal(new DiskUsage(7000, 4000, 500), sizes);
    }

    [Fact]
    public async Task Disk_counts_no_profile_when_the_browser_keeps_its_data_in_memory()
    {
        var folders = SparFolders.ForTest(_root);
        Write(Path.Combine(folders.Profile, "left.bin"), 100);
        var profile = new BrowserProfile(folders.Profile) { InMemory = true };

        var disk = await new SparResourceUsage(new ScriptedMemory(), folders, profile, TimeProvider.System).GetDiskAsync(Token);

        Assert.True(disk.TryGetValue(out var sizes));
        Assert.Equal(new DiskUsage(0, 0, 0), sizes);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Windows_reads_the_published_processes_and_closes_those_withdrawn()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "WebView2's process list is Windows'.");
        var processes = new Windows.SystemServices.WebViewProcesses();
        var view = new object();
        var read = new List<EngineProcess>();

        // This test process stands in for the browser's; an id that no process has is skipped.
        processes.Publish(view, [new(Environment.ProcessId, ProcessMemory.Browser), new(int.MaxValue - 1, ProcessMemory.Gpu)]);
        processes.Read(read);

        var browser = Assert.Single(read);
        Assert.Equal(ProcessMemory.Browser, browser.Kind);
        Assert.True(browser.Bytes > MiB);

        read.Clear();
        processes.Withdraw(view);
        processes.Read(read);
        Assert.Empty(read);
        Assert.Equal(
            [ProcessMemory.Browser, ProcessMemory.Renderer, ProcessMemory.Utility, ProcessMemory.Other, ProcessMemory.Gpu, ProcessMemory.Other],
            Enumerable.Range(0, 6).Select(Windows.SystemServices.WebViewProcesses.KindName));
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public void Linux_counts_the_engines_processes_and_what_they_start_but_not_the_apps_own()
    {
        var children = new Dictionary<int, List<(int Id, string Comm)>>
        {
            [1] = [(2, "WebKitNetworkPr"), (3, "bwrap"), (9, "sqlcmd")],
            [3] = [(4, "bwrap")],
            [4] = [(5, "WebKitWebProces"), (6, "xdg-dbus-proxy")],
            [9] = [(10, "WebKitWebProces")],
        };

        var engine = Linux.SystemServices.WebKitProcesses.EngineUnder(1, children);

        Assert.Equal([2, 3, 4, 5, 6], engine.Select(process => process.Id).Order());
        Assert.Equal(
            [ProcessMemory.Renderer, ProcessMemory.Network, ProcessMemory.Gpu, ProcessMemory.Other],
            new[] { "WebKitWebProces", "WebKitNetworkPr", "WebKitGPUProces", "bwrap" }.Select(Linux.SystemServices.WebKitProcesses.KindOf));
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task Linux_finds_a_child_named_as_WebKits_network_process_and_drops_it_once_it_ends()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The /proc reader is Linux's.");

        // A script named as WebKit's network process: the kernel takes a script's comm from its own name, so it is
        // "WebKitNetworkPr", and the shell's built-in read waits on standard input without starting a child. Not a
        // renamed copy of sleep: on Ubuntu 26.04 that is a multicall binary, which exits at once under a name it does
        // not know (pitfall "A renamed system binary").
        Directory.CreateDirectory(_root);
        var named = Path.Combine(_root, "WebKitNetworkProcess");
        File.WriteAllText(named, "#!/bin/sh\nread line\n");
        File.SetUnixFileMode(named, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        using var child = Process.Start(new ProcessStartInfo(named) { RedirectStandardInput = true })!;
        try
        {
            var processes = new Linux.SystemServices.WebKitProcesses();
            var read = new List<EngineProcess>();
            processes.Read(read);

            var network = Assert.Single(read);
            Assert.Equal(ProcessMemory.Network, network.Kind);
            Assert.True(network.Bytes > 0);

            child.Kill();
            await child.WaitForExitAsync(Token);
            read.Clear();
            processes.Read(read);
            read.Clear();
            processes.Read(read);
            Assert.Empty(read);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
            }
        }
    }

    private static MemorySample Sample(long appBytes, params (string Kind, long Bytes)[] engine)
    {
        var sample = new MemorySample { AppBytes = appBytes };
        sample.Engine.AddRange(engine.Select(process => new EngineProcess(process.Kind, process.Bytes)));
        return sample;
    }

    private static void Write(string path, int bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
    }

    private SparResourceUsage Usage(IMemorySource source)
    {
        var folders = SparFolders.ForTest(_root);
        return new SparResourceUsage(source, folders, new BrowserProfile(folders.Profile), TimeProvider.System);
    }

    /// <summary>A memory source the test sets, which counts its reads so a test can wait for a tick.</summary>
    private sealed class ScriptedMemory : IMemorySource
    {
        private readonly SemaphoreSlim _reads = new(0);
        private readonly Lock _gate = new();
        private (long App, (string Kind, long Bytes)[] Engine) _now = (0, []);

        public void Set(long appBytes, params (string Kind, long Bytes)[] engine)
        {
            lock (_gate)
            {
                _now = (appBytes, engine);
            }
        }

        public async Task ReadAsync(int count)
        {
            for (var read = 0; read < count; read++)
            {
                await _reads.WaitAsync(Token);
            }
        }

        public void Read(MemorySample sample)
        {
            (long App, (string Kind, long Bytes)[] Engine) now;
            lock (_gate)
            {
                now = _now;
            }

            sample.AppBytes = now.App;
            sample.Engine.Clear();
            sample.Engine.AddRange(now.Engine.Select(process => new EngineProcess(process.Kind, process.Bytes)));
            _ = _reads.Release();
        }
    }
}

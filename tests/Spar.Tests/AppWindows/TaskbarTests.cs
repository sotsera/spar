using System.Runtime.Versioning;
using System.Text;
using Spar.AppWindows;
using Spar.Files;
using Spar.Runtime;
using Spar.Windows.SystemServices;

namespace Spar.Tests.AppWindows;

/// <summary>
/// The taskbar's shared part (decision "M3f's decide-first questions", items 3 and 5): a window's state, kept and sent
/// to its sink only when it changes; the scoped service on the calling window, or the test host's fake with none; the
/// page's commands; and on Windows the drawn badge's text and pixels.
/// </summary>
public sealed class TaskbarTests
{
    [Fact]
    public void A_windows_state_is_kept_sent_once_per_change_and_checked()
    {
        var sink = new RecordingSink();
        var taskbar = new WindowTaskbar("main", () => sink);

        taskbar.SetProgress(1.7);
        taskbar.SetProgress(1.0);
        taskbar.SetProgressState(TaskbarProgress.Paused);
        taskbar.SetBadge(3);
        taskbar.SetBadge(0);
        taskbar.ClearProgress();

        Assert.Equal(
            ["progress 100 %, no badge", "progress paused at 100 %, no badge", "progress paused at 100 %, badge 3", "progress paused at 100 %, no badge", "no progress, no badge"],
            sink.Seen);
        Assert.Throws<ArgumentOutOfRangeException>(() => taskbar.SetProgress(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => taskbar.SetProgressState((TaskbarProgress)7));
        Assert.Throws<ArgumentOutOfRangeException>(() => taskbar.SetBadge(-1));
        Assert.Throws<ArgumentException>(() => taskbar.SetBadge(ReadOnlyMemory<byte>.Empty, "Mail"));
        Assert.Throws<ArgumentException>(() => taskbar.SetBadge(new byte[] { 1 }, " "));
        Assert.True(taskbar.IsAvailable);
    }

    [Fact]
    public void A_window_not_made_yet_keeps_its_state_and_gets_it_when_its_control_attaches()
    {
        var handle = new AppWindowHandle("note-1", "note");
        handle.Taskbar.SetBadge(5);
        Assert.False(handle.Taskbar.IsAvailable);

        var sink = new RecordingSink();
        var empty = new WindowTaskbar("main", () => sink);
        empty.Reapply();
        Assert.Empty(sink.Seen);

        handle.WindowTaskbar.SetProgress(0.5);
        Assert.Equal(new TaskbarState(TaskbarProgressKind.Normal, 0.5, 5, default, null), handle.WindowTaskbar.State);
    }

    [Fact]
    public void The_service_acts_on_the_calling_window_and_with_none_on_the_test_hosts_fake()
    {
        var recorder = new Recorder();
        var handle = new AppWindowHandle("note-1", "note");
        var window = new HostWindow(TimeProvider.System, null) { Handle = handle };
        var call = new SparCall();
        call.Start(1, "host", "pause", SparCaller.Page, CancellationToken.None, window);

        new SparTaskbar(call, new NoWindows(), recorder).SetBadge(2);
        new SparTaskbar(new SparCall(), new NoWindows(), recorder).SetProgress(0.25);
        new SparTaskbar(new SparCall(), new NoWindows(), recorder: null).SetProgress(0.75);

        Assert.Equal(2, handle.WindowTaskbar.State.Count);
        Assert.Equal(["main: progress 25 %, no badge"], recorder.Seen);
        Assert.False(new SparTaskbar(new SparCall(), new NoWindows(), recorder: null).IsAvailable);
    }

    [Fact]
    public void The_pages_commands_reach_its_window_and_a_request_not_of_their_shape_is_refused()
    {
        var handle = new AppWindowHandle("main", "main");
        var window = new HostWindow(TimeProvider.System, null) { Handle = handle };

        var progress = TaskbarCommands.Invoke(window, TaskbarCommands.SetProgress, Json("""{"value":0.4}"""));
        var paused = TaskbarCommands.Invoke(window, TaskbarCommands.SetProgress, Json("""{"state":"paused"}"""));
        var badge = TaskbarCommands.Invoke(window, TaskbarCommands.SetBadge, Json("""{"count":12}"""));
        var cleared = TaskbarCommands.Invoke(window, TaskbarCommands.SetBadge, Json("""{"count":null}"""));
        var browser = TaskbarCommands.Invoke(null, TaskbarCommands.ClearProgress, Json("{}"));

        Assert.All([progress, paused, badge, cleared, browser], outcome => Assert.Null(outcome.Failure));
        Assert.Equal(new TaskbarState(TaskbarProgressKind.Paused, 0.4, null, default, null), handle.WindowTaskbar.State);
        foreach (var (command, payload) in new[]
        {
            (TaskbarCommands.SetProgress, """{"value":"half"}"""),
            (TaskbarCommands.SetProgress, """{"state":"stopped"}"""),
            (TaskbarCommands.SetBadge, """{"count":-1}"""),
            (TaskbarCommands.SetBadge, """{"count":2.5}"""),
            (TaskbarCommands.SetBadge, "[]"),
        })
        {
            var refused = TaskbarCommands.Invoke(window, command, Json(payload));
            Assert.Equal("invalid-request", refused.Failure?.Code);
        }

        Assert.Equal("""{"available":false}""", Encoding.UTF8.GetString(TaskbarCommands.Payload(false).Span));
    }

    [Theory]
    [InlineData(3, 16, "3")]
    [InlineData(10, 16, "9+")]
    [InlineData(99, 20, "99")]
    [InlineData(100, 20, "99+")]
    [InlineData(250, 32, "99+")]
    [SupportedOSPlatform("windows10.0.17763")]
    public void The_badges_text_fits_its_size(int count, int size, string text) => Assert.Equal(text, BadgeIcon.Text(count, size));

    [Theory]
    [InlineData("3", 16)]
    [InlineData("9+", 16)]
    [InlineData("99+", 24)]
    [InlineData("99+", 32)]
    [SupportedOSPlatform("windows10.0.17763")]
    public void The_drawn_badge_is_a_disc_in_the_accent_with_its_text_on_it(string text, int size)
    {
        Assert.SkipUnless(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763), "The badge is drawn with GDI, on Windows.");
        const uint accent = 0x0067C0;

        var pixels = BadgeIcon.Render(text, size, accent);

        Assert.NotNull(pixels);
        Assert.Equal(0u, pixels[0] >> 24);
        Assert.Equal(0u, pixels[(size * size) - 1] >> 24);
        Assert.Equal(0xFFu, pixels[size / 2] >> 24);
        var inked = pixels.Count(pixel => pixel >> 24 == 0xFF && (pixel & 0xFFFFFF) != accent);
        Assert.InRange(inked, size, size * size / 2);
        Assert.Contains(pixels, pixel => (pixel & 0xFFFFFF) == 0xFFFFFF);
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public void The_launcher_entry_is_available_only_with_a_desktop_file_of_the_app_id()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The launcher entry is the Linux host's.");
        var data = Directory.CreateTempSubdirectory("spar-launcher-").FullName;
        try
        {
            var log = new Spar.Hosting.HostLog(standardError: false);
            var before = new Spar.Linux.SystemServices.LauncherEntry("com.example.Tool", log, [data]);
            Directory.CreateDirectory(Path.Combine(data, "applications"));
            File.WriteAllText(Path.Combine(data, "applications", "com.example.Other.desktop"), "[Desktop Entry]\n");
            var other = new Spar.Linux.SystemServices.LauncherEntry("com.example.Tool", log, [data]);
            File.WriteAllText(Path.Combine(data, "applications", "com.example.Tool.desktop"), "[Desktop Entry]\n");
            var installed = new Spar.Linux.SystemServices.LauncherEntry("com.example.Tool", log, ["/nowhere", data]);

            Assert.False(before.IsAvailable);
            Assert.False(other.IsAvailable);
            Assert.True(installed.IsAvailable);
            Assert.Equal(Path.Combine(data, "applications", "com.example.Tool.desktop"), installed.DesktopFile);
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }

    private static ReadOnlyMemory<byte> Json(string text) => Encoding.UTF8.GetBytes(text);

    private sealed class RecordingSink : ITaskbarSink
    {
        public List<string> Seen { get; } = [];

        public bool TaskbarAvailable => true;

        public void TaskbarChanged(WindowTaskbar taskbar) => Seen.Add(taskbar.State.Describe());
    }

    private sealed class Recorder : ITaskbarRecorder
    {
        public Recorder() => Windowless = new WindowTaskbar(WindowRoutes.Main, () => this);

        public List<string> Seen { get; } = [];

        public WindowTaskbar Windowless { get; }

        public bool TaskbarAvailable => true;

        public void TaskbarChanged(WindowTaskbar taskbar) => Seen.Add($"{taskbar.WindowId}: {taskbar.State.Describe()}");
    }

    private sealed class NoWindows : IWindows
    {
        public IAppWindow Main => throw new InvalidOperationException("No main window in this test.");

        public IReadOnlyList<IAppWindow> All => [];

        public event EventHandler<IAppWindow>? Opened { add { } remove { } }

        public event EventHandler<IAppWindow>? Closed { add { } remove { } }

        public Task<Result<IAppWindow, WindowOpenError>> OpenAsync(string kind, string? parameters = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}

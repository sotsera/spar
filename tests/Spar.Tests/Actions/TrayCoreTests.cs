using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using Spar.Runtime;
using Spar.TrayIcons;

namespace Spar.Tests.Actions;

/// <summary>
/// The tray's own rules, whatever the host (<c>docs/app-model.md</c> 3.5; decision "M3e's decide-first questions",
/// item 8): the menu as the user sees it, a C# action named by id taking its label; a choice runs the item's work, a
/// disabled or unknown one nothing; <see cref="ITray"/> changes reach the host's icon only while it is shown; the start
/// checks the icon, the menu's actions and close to tray. With them, each host's pure parts: Windows' icon identity and
/// structure, Linux's pixels and GVariant text.
/// </summary>
public sealed class TrayCoreTests
{
    private static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10];

    [Fact]
    public async Task The_menu_reads_as_declared_and_a_choice_runs_its_item()
    {
        var (tray, native, services) = Start(spar =>
        {
            spar.Action<Notes>("pause", "Pause monitoring", notes => notes.Add("pause"));
            spar.Tray(t => t.Icon("tray.png").Tooltip("Tool").Menu(m => m
                .Item("Open", TrayAction.ShowWindow)
                .Item("pause")
                .Item<Notes>("note", "Note it", notes => notes.Add("note"))
                .Separator()
                .Item("Quit", TrayAction.Quit)));
        });
        var notes = services.GetRequiredService<Notes>();

        Assert.Equal(["#0 Open", "pause Pause monitoring", "note Note it", "-", "#4 Quit"], tray.Menu().Select(Shown));
        Assert.True(tray.Choose("note"));
        Assert.True(tray.Choose("pause"));
        await Until(() => notes.Count == 2);
        tray.SetEnabled("note", false);
        Assert.False(tray.Choose("note"));
        Assert.False(tray.Choose("nothing"));
        Assert.Equal(["note", "pause"], notes.Sorted());
        Assert.Equal(1, native.Shows);
    }

    [Fact]
    public void ITray_changes_reach_the_icon_only_while_it_is_shown()
    {
        var (tray, native, _) = Start(spar => spar.Tray(t => t.Icon("tray.png").Menu(m => m.Item<Notes>("note", "Note", _ => { }))));

        tray.SetTooltip("Busy");
        tray.SetChecked("note", true);
        tray.Stop();
        tray.SetTooltip("Idle");

        Assert.Equal((2, 1), (native.Updates, native.Removes));
        Assert.Equal("Idle", tray.Tooltip);
        Assert.True(tray.Menu().Single().Checked);
        Assert.False(tray.IsAvailable);
        Assert.Throws<ArgumentException>(() => tray.SetEnabled("missing", true));
        Assert.Throws<ArgumentException>(() => tray.SetTooltip(new string('x', 128)));
        tray.Stop();
        Assert.Equal(1, native.Removes);
    }

    [Fact]
    public void Without_a_declared_tray_nothing_shows_and_it_is_unavailable()
    {
        var (tray, native, _) = Start(_ => { });

        Assert.False(tray.IsDeclared);
        Assert.False(tray.IsAvailable);
        Assert.Equal(0, native.Shows);
        Assert.Throws<ArgumentException>(() => tray.SetChecked("x", true));
    }

    [Fact]
    public void The_start_checks_the_icon_the_menus_actions_and_close_to_tray()
    {
        Assert.Contains("has no icon", Resolve(spar => spar.Tray(t => t.Tooltip("x"))), StringComparison.Ordinal);
        Assert.Contains("is not in the app", Resolve(spar => spar.Tray(t => t.Icon("tray.png")), icon: false), StringComparison.Ordinal);
        Assert.Contains("names the action 'later'", Resolve(spar => spar.Tray(t => t.Icon("tray.png").Menu(m => m.Item("later")))), StringComparison.Ordinal);
        Assert.Contains("declares none", Resolve(spar => spar.Window(w => w.CloseToTray())), StringComparison.Ordinal);
        Assert.Contains("only the main window does", Resolve(spar =>
        {
            spar.Tray(t => t.Icon("tray.png"));
            spar.Window("notes", w => w.Route("/notes").CloseToTray());
        }), StringComparison.Ordinal);
        Assert.Contains("declared twice", Assert.Throws<InvalidOperationException>(() =>
        {
            var builder = new SparBuilder([]);
            builder.Tray(t => t.Icon("a.png")).Tray(t => t.Icon("b.png"));
        }).Message, StringComparison.Ordinal);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Windows_keeps_one_identity_per_app_in_production_and_one_per_executable_otherwise()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The Windows host's icon.");

        var production = Spar.Windows.WindowsTray.IdentityOf("com.example.tool", null);
        var again = Spar.Windows.WindowsTray.IdentityOf("com.example.tool", null);
        var debug = Spar.Windows.WindowsTray.IdentityOf("com.example.tool", @"C:\src\tool\bin\Debug\tool.exe");
        var moved = Spar.Windows.WindowsTray.IdentityOf("com.example.tool", @"C:\src\copy\bin\Debug\tool.exe");
        var bytes = production.ToByteArray(bigEndian: true);

        Assert.Equal(production, again);
        Assert.NotEqual(production, debug);
        Assert.NotEqual(debug, moved);
        Assert.Equal((0x50, 0x80), (bytes[6] & 0xF0, bytes[8] & 0xC0));
        Assert.Equal(976, Marshal.SizeOf<Spar.Windows.Interop.NotifyIcon.Data>());
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public void Linux_sends_unpremultiplied_ARGB_and_quoted_text()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's tray.");

        // Cairo's premultiplied B, G, R, A: half-transparent pure red, then a transparent pixel.
        var argb = Spar.Linux.LinuxTray.NetworkArgb([0, 0, 128, 128, 9, 9, 9, 0]);

        Assert.Equal([128, 255, 0, 0, 0, 0, 0, 0], argb);
        Assert.Equal("'it\\'s a \\\\ \\u000a'", Spar.Linux.LinuxTray.Quote("it's a \\ \n"));
    }

    private static string Shown(Spar.AppWindows.MenuItem item) => item.IsSeparator ? "-" : $"{item.Id} {item.Label}";

    private static (SparTray Tray, FakeNativeTray Native, ServiceProvider Services) Start(Action<SparBuilder> configure)
    {
        var builder = new SparBuilder([]);
        builder.Services.AddSingleton<Notes>();
        configure(builder);
        if (builder.TrayOptions is { } options)
        {
            options.IconPng = Png;
        }

        builder.ResolveTray(Catalog());
        var native = new FakeNativeTray();
        builder.Services.AddSingleton<INativeTray>(native);
        builder.Services.AddSingleton(provider => new SparTray(
            provider.GetService<TrayOptions>(), builder.Actions, provider, provider.GetService<INativeTray>()));
        var services = builder.Services.BuildServiceProvider();
        var tray = services.GetRequiredService<SparTray>();
        tray.Start();
        return (tray, native, services);
    }

    private static string Resolve(Action<SparBuilder> configure, bool icon = true)
    {
        var builder = new SparBuilder([]);
        configure(builder);
        if (icon && builder.TrayOptions is { } options)
        {
            options.IconPng = Png;
        }

        return Assert.Throws<InvalidOperationException>(() =>
        {
            builder.ResolveWindows(Catalog());
            builder.ResolveTray(Catalog());
        }).Message;
    }

    private static SparCatalog Catalog() => new("0000000000000000", [], _ => { });

    private static async Task Until(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private sealed class Notes
    {
        private readonly List<string> _notes = [];

        public int Count
        {
            get
            {
                lock (_notes)
                {
                    return _notes.Count;
                }
            }
        }

        public void Add(string note)
        {
            lock (_notes)
            {
                _notes.Add(note);
            }
        }

        public List<string> Sorted()
        {
            lock (_notes)
            {
                return [.. _notes.Order(StringComparer.Ordinal)];
            }
        }
    }

    private sealed class FakeNativeTray : INativeTray
    {
        public int Shows { get; private set; }

        public int Updates { get; private set; }

        public int Removes { get; private set; }

        public bool IsAvailable => true;

        public void Show(SparTray tray) => Shows++;

        public void Update() => Updates++;

        public void Remove() => Removes++;
    }
}

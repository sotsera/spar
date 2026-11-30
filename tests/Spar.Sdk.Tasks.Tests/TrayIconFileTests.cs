namespace Spar.Sdk.Tasks.Tests;

/// <summary>
/// The tray icon's path for the build to embed (decision "M3e's decide-first questions", item 8): read from every
/// <c>Icon</c> call; none without a tray; two calls naming different files stop the step with SPAR109.
/// </summary>
public sealed class TrayIconFileTests
{
    [Fact]
    public void The_icons_path_is_read_wherever_the_tray_is_declared()
    {
        var read = ClientHarness.ReadApp("""
            using System.Linq;
            using Spar;

            var app = SparApplication.Create(args, spar =>
            {
                if (args.Contains("--tray"))
                {
                    spar.Tray(t => t.Icon("assets/tray.png"));
                }
            });
            return app.Run();
            """);

        Assert.Empty(read.Problems);
        Assert.Equal("assets/tray.png", read.TrayIcon);
    }

    [Fact]
    public void Without_a_tray_there_is_no_icon_and_two_files_stop_the_step()
    {
        var none = ClientHarness.ReadApp("""
            using Spar;

            var app = SparApplication.Create(args, spar => spar.Window(w => w.Size(800, 600)));
            return app.Run();
            """);
        var two = ClientHarness.ReadApp("""
            using Spar;

            var app = SparApplication.Create(args, spar =>
            {
                spar.Tray(t => t.Icon("assets/a.png"));
                spar.Tray(t => t.Icon("assets/b.png"));
            });
            return app.Run();
            """);

        Assert.Null(none.TrayIcon);
        Assert.Equal(["SPAR109"], two.Problems.Select(p => p.Id));
    }
}

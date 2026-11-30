namespace Spar.Generator.Tests;

/// <summary>
/// The tray icon's path as the build reads it, to embed the PNG (decision "M3e's decide-first questions", item 8):
/// a constant wherever <c>Icon</c> is called, a tray declared only on request included; SPAR109 at the argument for one
/// that is not a constant.
/// </summary>
public sealed class TrayIconTests
{
    private const string Usings = """
        using System;
        using System.Linq;
        using Spar;

        """;

    [Fact]
    public async Task A_constant_path_is_fine_even_in_a_condition()
    {
        const string source = Usings + """
            const string Icon = "assets/tray.png";
            var app = SparApplication.Create(args, spar =>
            {
                if (args.Contains("--tray"))
                {
                    spar.Tray(t => t.Icon(Icon).Tooltip("Tool " + args.Length));
                }
            });
            return app.Run();
            """;

        Assert.Empty(await GeneratorHarness.AnalyzeAsync(source));
    }

    [Fact]
    public async Task A_path_that_is_not_a_constant_is_SPAR109_at_the_argument()
    {
        const string source = Usings + """
            var app = SparApplication.Create(args, spar => spar.Tray(t => t.Icon(args[0])));
            return app.Run();
            """;

        Assert.Equal(["SPAR109: args[0]"], await GeneratorHarness.AnalyzeAsync(source));
    }
}

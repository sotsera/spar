namespace Spar.Generator.Tests;

/// <summary>
/// The C# actions <c>Program.cs</c> declares, as the build reads them for the page's <c>backendActions</c> (decision
/// "M3e's decide-first questions", item 4): SPAR108 at its location for an id, a label or a shortcut that is not a
/// constant, an id that is not an action's, and an <c>Action</c> call the build cannot read where it sits; nothing for
/// the readable shapes, named arguments and both shortcut forms included.
/// </summary>
public sealed class BackendActionsTests
{
    private const string Usings = """
        using System;
        using System.Threading.Tasks;
        using Spar;

        public sealed class Clock
        {
            public void Pause() { }

            public Task ResetAsync(System.Threading.CancellationToken token) => Task.CompletedTask;
        }

        """;

    [Fact]
    public async Task Constant_ids_labels_and_shortcuts_directly_in_Create_are_fine()
    {
        const string source = Usings + """
            const string Pause = "pause";
            var app = SparApplication.Create(args, spar =>
            {
                spar.Action<Clock>(Pause, "Pause the clock", clock => clock.Pause(), "Ctrl+Shift+P");
                spar.Action<Clock>("reset", "Reset", (clock, token) => clock.ResetAsync(token), shortcut: new Shortcut(Windows: "Ctrl+Y", Linux: "Ctrl+Shift+Z"));
                spar.Action<Clock>(label: "Quiet", id: "quiet", run: clock => clock.Pause());
                spar.Action<Clock>("later", "Later", clock => clock.Pause(), null);
            });
            return app.Run();
            """;

        Assert.Empty(await GeneratorHarness.AnalyzeAsync(source));
    }

    [Fact]
    public async Task Values_that_are_not_constants_and_ids_that_are_not_an_actions_are_SPAR108_at_the_argument()
    {
        const string source = Usings + """
            var label = args[0];
            var key = args[1];
            var app = SparApplication.Create(args, spar =>
            {
                spar.Action<Clock>("pause", label, clock => clock.Pause());
                spar.Action<Clock>("Pause", "Pause", clock => clock.Pause());
                spar.Action<Clock>("reset", "Reset", clock => clock.Pause(), key);
                spar.Action<Clock>("redo", "Redo", clock => clock.Pause(), new Shortcut(Windows: key));
            });
            return app.Run();
            """;

        Assert.Equal(
            ["SPAR108: label", "SPAR108: \"Pause\"", "SPAR108: key", "SPAR108: Windows: key"],
            await GeneratorHarness.AnalyzeAsync(source));
    }

    [Fact]
    public async Task An_action_the_build_cannot_read_where_it_sits_is_SPAR108()
    {
        const string source = Usings + """
            var app = SparApplication.Create(args, spar =>
            {
                if (args.Length > 0)
                {
                    spar.Action<Clock>("pause", "Pause", clock => clock.Pause());
                }
            });
            return app.Run();
            """;

        Assert.Equal(["SPAR108: Action<Clock>"], await GeneratorHarness.AnalyzeAsync(source));
    }
}

using Spar.Sdk.Tasks.Client;

namespace Spar.Sdk.Tasks.Tests;

/// <summary>
/// <c>actions.js</c> and <c>actions.d.ts</c> in the generated package (decision "M3e's decide-first questions", item 4):
/// the C# actions Program.cs declares, read by the client step without running the app, as <c>backendActions</c> in
/// declaration order with their labels and shortcuts; an empty one without any; the package marking that module, and
/// only it, as having an effect when imported; and a value the build cannot read stopping the step with SPAR108.
/// </summary>
public sealed class BackendActionsFileTests
{
    [Fact]
    public void The_actions_become_backendActions_with_their_labels_and_shortcuts()
    {
        var read = ClientHarness.ReadApp("""
            using Spar;

            const string Pause = "pause";
            var app = SparApplication.Create(args, spar =>
            {
                spar.Action<Clock>(Pause, "Pause the \"clock\"", clock => clock.Stop(), "Ctrl+Shift+P");
                spar.Action<Clock>("redo", "Redo", clock => clock.Stop(), new Shortcut(Windows: "Ctrl+Y", Linux: "Ctrl+Shift+Z"));
                spar.Action<Clock>("refresh", "Refresh", clock => clock.Stop());
            });
            return app.Run();

            public sealed class Clock
            {
                public void Stop() { }
            }
            """);

        Assert.Empty(read.Problems);
        Assert.Equal(["pause", "redo", "refresh"], read.Actions!.Select(action => action.Id));

        var module = ModuleEmitter.Actions(read.Actions);
        Assert.Contains("import { defineBackendActions } from \"./sdk/backendActions.js\";\n", module, StringComparison.Ordinal);
        Assert.Contains("  pause: { label: \"Pause the \\\"clock\\\"\", shortcut: \"Ctrl+Shift+P\" },\n", module, StringComparison.Ordinal);
        Assert.Contains("  redo: { label: \"Redo\", shortcut: { windows: \"Ctrl+Y\", linux: \"Ctrl+Shift+Z\" } },\n", module, StringComparison.Ordinal);
        Assert.Contains("  refresh: { label: \"Refresh\" },\n", module, StringComparison.Ordinal);

        var declaration = DeclarationEmitter.Actions(read.Actions);
        Assert.Contains("export interface BackendActions {\n  /** Pause the \"clock\". */\n  readonly pause: Action;\n", declaration, StringComparison.Ordinal);
        Assert.Contains("export declare const backendActions: BackendActions;\n", declaration, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_actions_backendActions_is_empty()
    {
        var read = ClientHarness.ReadApp("""
            using Spar;

            var app = SparApplication.Create(args, spar => spar.Window(w => w.Size(800, 600)));
            return app.Run();
            """);

        Assert.Empty(read.Actions!);
        Assert.Contains("export const backendActions = defineBackendActions({\n});\n", ModuleEmitter.Actions(read.Actions), StringComparison.Ordinal);
        Assert.Contains("export interface BackendActions {}\n", DeclarationEmitter.Actions(read.Actions), StringComparison.Ordinal);
    }

    [Fact]
    public void A_value_the_build_cannot_read_stops_the_step_with_SPAR108()
    {
        var read = ClientHarness.ReadApp("""
            using Spar;

            var app = SparApplication.Create(args, spar =>
            {
                spar.Action<Clock>("pause", args[0], clock => clock.Stop());
            });
            return app.Run();

            public sealed class Clock
            {
                public void Stop() { }
            }
            """);

        Assert.Equal(["SPAR108"], read.Problems.Select(p => p.Id));
        Assert.True(read.Problems[0].Location.IsInSource);
    }
}

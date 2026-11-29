using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Spar.WindowTests;

/// <summary>
/// Actions and their shortcuts in real windows (<c>docs/app-model.md</c> 6.4; decision "M3e's decide-first questions",
/// item 3), with trusted keys: WindowHost declares Ctrl+K, F2 and Ctrl+A as app-wide actions, has a text field, and a
/// scope whose Ctrl+K comes first while it lives. Both hosts.
/// </summary>
[Trait("Surface", "Window")]
public sealed class ActionTests
{
    [Fact]
    public async Task A_shortcut_runs_its_action_anywhere_in_the_page()
    {
        await using var host = await HostPage.OpenAsync();
        var status = host.Page.GetByText("Action:");

        await host.Page.GetByRole(SparRole.Heading, new() { Name = "Actions" }).ClickAsync();
        await host.Page.Keyboard.PressAsync("Control+k");
        await Expect(status).ToHaveTextAsync("Action: search");
        await host.Page.Keyboard.PressAsync("F2");
        await Expect(status).ToHaveTextAsync("Action: rename");
        await host.Page.Keyboard.PressAsync("Control+a");
        await Expect(status).ToHaveTextAsync("Action: select all rows");
        host.AssertClean();
    }

    [Fact]
    public async Task A_text_field_keeps_its_editing_keys_and_still_takes_other_shortcuts()
    {
        await using var host = await HostPage.OpenAsync();
        var status = host.Page.GetByText("Action:");
        var field = host.Page.GetByLabel("Shortcut field");

        await field.FillAsync("hello");
        await field.PressAsync("Control+a");
        await host.Page.Keyboard.TypeAsync("x");

        // Ctrl+A selected the field's text, which the next key replaced; the action did not run.
        await Expect(field).ToHaveValueAsync("x");
        await Expect(status).ToHaveTextAsync("Action: none");
        await field.PressAsync("Control+k");
        await Expect(status).ToHaveTextAsync("Action: search");
        await field.PressAsync("F2");
        await Expect(status).ToHaveTextAsync("Action: rename");
        await Expect(field).ToHaveValueAsync("x");
        host.AssertClean();
    }

    [Fact]
    public async Task A_scope_comes_first_while_it_lives()
    {
        await using var host = await HostPage.OpenAsync();
        var status = host.Page.GetByText("Action:");

        await host.ClickAsync("Scope the search");
        await Expect(status).ToHaveTextAsync("Action: scope on (Ctrl+K)");
        await host.Page.Keyboard.PressAsync("Control+k");
        await Expect(status).ToHaveTextAsync("Action: scoped search");
        await host.ClickAsync("End the scope");
        await host.Page.Keyboard.PressAsync("Control+k");
        await Expect(status).ToHaveTextAsync("Action: search");
        host.AssertClean();
    }
}

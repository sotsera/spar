using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Spar.WindowTests;

/// <summary>
/// Message dialogs in real windows (<c>docs/app-model.md</c> 6.5): WindowHost asks from its page
/// (<c>dialogs.message</c>) and from C# (<c>IDialogs</c>, over the calling window); a window test shows no native dialog,
/// and answers each with <c>app.Dialogs</c>. The browser's own <c>alert</c>, <c>confirm</c> and <c>prompt</c> stay the
/// page's to answer in a test window (<c>app.Page.AcceptDialogs</c>); an app's window shows them natively, which the
/// Sandbox and Xvfb tests check with real input. Both hosts.
/// </summary>
[Trait("Surface", "Window")]
public sealed class DialogTests
{
    [Fact]
    public async Task The_page_asks_and_the_test_answers_with_a_button_or_a_dismissal()
    {
        await using var host = await HostPage.OpenAsync();
        var status = host.Page.GetByText("Dialog:");

        host.App.Dialogs.Choose("Delete").Dismiss();
        await host.ClickAsync("Ask with a message");
        await Expect(status).ToHaveTextAsync("Dialog: Delete");
        await host.ClickAsync("Ask with a message");
        await Expect(status).ToHaveTextAsync("Dialog: dismissed");

        var shown = host.App.Dialogs.Shown[0];
        Assert.Equal(("Delete the order?", "The order and its lines are deleted.", MessageKind.Warning), (shown.Title, shown.Text, shown.Kind));
        Assert.Equal(["Delete", "Keep"], shown.Buttons);
        Assert.Equal(("Keep", "Keep"), (shown.Default, shown.Cancel));
        host.AssertClean();
    }

    [Fact]
    public async Task Csharp_asks_over_the_calling_window()
    {
        await using var host = await HostPage.OpenAsync();
        var status = host.Page.GetByText("Dialog:");

        host.App.Dialogs.Choose("Discard");
        await host.ClickAsync("Ask from C#");
        await Expect(status).ToHaveTextAsync("Dialog: C# Discard");

        var shown = Assert.Single(host.App.Dialogs.Shown);
        Assert.Equal(("Save the report?", MessageKind.Warning, "Save", "Cancel"), (shown.Title, shown.Kind, shown.Default, shown.Cancel));
        host.AssertClean();
    }

    [Fact]
    public async Task The_browsers_dialogs_stay_the_pages_to_answer_in_a_test_window()
    {
        await using var host = await HostPage.OpenAsync();
        var status = host.Page.GetByText("Dialog:");

        await host.ClickAsync("Script alert");
        await Expect(status).ToHaveTextAsync("Dialog: alert closed");
        await host.ClickAsync("Script confirm");
        await Expect(status).ToHaveTextAsync("Dialog: confirm Cancel");
        host.Page.AcceptDialogs = true;
        await host.ClickAsync("Script prompt");
        await Expect(status).ToHaveTextAsync("Dialog: prompt \"Order 7\"");

        Assert.Equal(["alert", "confirm", "prompt"], host.Page.Dialogs.Select(dialog => dialog.Type));
        Assert.Empty(host.App.Dialogs.Shown);
        host.AssertClean();
    }
}

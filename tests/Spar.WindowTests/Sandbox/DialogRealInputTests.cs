using System.Runtime.Versioning;
using Spar.Testing;
using static Spar.WindowTests.FocusAndDialogTests;

namespace Spar.WindowTests;

/// <summary>
/// The native dialogs with real input, on WindowHost's Production executable in the guest's user session
/// (<c>docs/app-model.md</c> 6.5; decision "The menus and tray design, from the menus-tray spike", item 7): the page's
/// <c>dialogs.message</c> and C#'s <c>IDialogs</c> as task dialogs with the app's buttons, read by UI Automation and
/// answered with a real click; the browser's <c>alert</c> and <c>confirm</c> as task dialogs with Windows' own OK and
/// Cancel, and <c>prompt</c> as the input box, answered with real keys. The window keeps its thread meanwhile: its
/// page's answer arrives only once the dialog is answered.
/// </summary>
[Trait(SandboxLane.Trait, "UserSession")]
[Collection(nameof(UserSessionCollection))]
[SupportedOSPlatform("windows10.0.17763")]
public sealed class DialogRealInputTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task Messages_and_the_browsers_dialogs_are_native_and_answered_with_real_input()
    {
        SandboxLane.SkipUnlessUserSession();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, cancellationToken: Token);
        await app.Window.GetByText("Ready", new() { Exact = true }).WaitForAsync();

        // The dialogs section is near the page's end: End scrolls it into view, where its buttons can be clicked.
        await app.Window.ActivateAsync();
        await app.Window.PressAsync("End");
        var status = (string text) => app.Window.GetByText(text, new() { Exact = true }).WaitForAsync(new() { Timeout = 5_000 });
        var button = (string name) => app.Window.GetByRole(SparRole.Button, new() { Name = name, Exact = true });

        // The page's message: the app's buttons, Keep the default; a real click on Delete.
        await button("Ask with a message").ClickAsync();
        var message = await app.WaitForDialogAsync(TimeSpan.FromSeconds(10), Token);
        await SandboxLane.EvidenceAsync(app, "dialog-message");
        Assert.Contains("Delete the order?", message.Text, StringComparison.Ordinal);
        Assert.Contains("Delete", message.Buttons);
        Assert.Contains("Keep", message.Buttons);
        await message.ClickAsync("Delete");
        await status("Dialog: Delete");

        // C#'s message, over the window its call came from: Escape is its cancel button.
        await button("Ask from C#").ClickAsync();
        var fromCsharp = await app.WaitForDialogAsync(TimeSpan.FromSeconds(10), Token);
        Assert.Contains("Save the report?", fromCsharp.Text, StringComparison.Ordinal);
        await app.Window.PressAsync("Escape");
        await status("Dialog: C# Cancel");

        // alert: Windows' own OK, which Enter presses.
        await button("Script alert").ClickAsync();
        var alert = await app.WaitForDialogAsync(TimeSpan.FromSeconds(10), Token);
        await SandboxLane.EvidenceAsync(app, "dialog-alert");
        Assert.Contains("The order went out.", alert.Text, StringComparison.Ordinal);
        await app.Window.PressAsync("Enter");
        await status("Dialog: alert closed");

        // confirm: Escape is Cancel, Enter is OK.
        await button("Script confirm").ClickAsync();
        _ = await app.WaitForDialogAsync(TimeSpan.FromSeconds(10), Token);
        await app.Window.PressAsync("Escape");
        await status("Dialog: confirm Cancel");
        await button("Script confirm").ClickAsync();
        _ = await app.WaitForDialogAsync(TimeSpan.FromSeconds(10), Token);
        await app.Window.PressAsync("Enter");
        await status("Dialog: confirm OK");

        // prompt: the input box with its default text selected, which typing replaces; Escape cancels.
        await button("Script prompt").ClickAsync();
        await UntilAsync(async () => (await app.Window.TopLevelWindowsAsync()).Any(window => window.ClassName == "#32770"), "the input box opens");
        await SandboxLane.EvidenceAsync(app, "dialog-prompt");
        RealInput.Type("Order 8");
        await app.Window.PressAsync("Enter");
        await status("Dialog: prompt \"Order 8\"");
        await button("Script prompt").ClickAsync();
        await UntilAsync(async () => (await app.Window.TopLevelWindowsAsync()).Any(window => window.ClassName == "#32770"), "the input box opens again");
        await app.Window.PressAsync("Escape");
        await status("Dialog: prompt cancelled");
    }
}

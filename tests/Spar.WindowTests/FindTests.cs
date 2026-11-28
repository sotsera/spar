using Microsoft.Extensions.DependencyInjection;
using Spar.Hosting;
using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Spar.WindowTests;

/// <summary>
/// Find in page in real windows (<c>docs/app-model.md</c> 6.8), on WebView2's find API and WebKitFindController.
/// WindowHost's Find section holds "quokka Quokka quokka quokkas wombat quokka", a word no label of its page has: five
/// matches without case, one for "Quokka" with case. Its buttons drive <c>find</c> and show the matches as
/// "Find: index of count". The kind <c>searchable</c> sets <c>FindInPage()</c>, so Ctrl+F there opens the SDK's bar.
/// </summary>
[Trait("Surface", "Window")]
public sealed class FindTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_page_finds_counts_and_moves_through_the_matches_with_or_without_case_and_stops()
    {
        await using var host = await HostPage.OpenAsync();
        var status = host.Page.GetByText("Find:");

        await host.ClickAsync("Find the animal");
        await Expect(status).ToHaveTextAsync("Find: 1 of 5");
        await host.ClickAsync("Move to the next match");
        await Expect(status).ToHaveTextAsync("Find: 2 of 5");
        await host.ClickAsync("Move to the previous match");
        await Expect(status).ToHaveTextAsync("Find: 1 of 5");
        await host.ClickAsync("Move to the previous match");
        await Expect(status).ToHaveTextAsync("Find: 5 of 5");
        await host.ClickAsync("Move to the next match");
        await Expect(status).ToHaveTextAsync("Find: 1 of 5");
        await host.ClickAsync("Find the capitalised animal");
        await Expect(status).ToHaveTextAsync("Find: 1 of 1");
        await host.ClickAsync("Find nothing");
        await Expect(status).ToHaveTextAsync("Find: none");
        await host.ClickAsync("Find the animal");
        await Expect(status).ToHaveTextAsync("Find: 1 of 5");
        await host.ClickAsync("Stop finding");
        await Expect(status).ToHaveTextAsync("Find: none");

        host.AssertClean();
    }

    [Fact]
    public async Task Ctrl_F_opens_the_SDKs_bar_only_in_a_window_with_find_in_page()
    {
        await using var host = await HostPage.OpenAsync();
        _ = await host.App.Services.GetRequiredService<IWindows>().OpenAsync("searchable", "{}", Token);
        var searchable = await host.App.WindowAsync("searchable", cancellationToken: Token);
        await Expect(searchable.Page.GetByText("This window: /searchable")).ToBeVisibleAsync();

        await host.Page.Keyboard.PressAsync("Control+f");
        var mainBars = await host.Page.Locator("[data-spar-find]").CountAsync();
        await searchable.Page.Keyboard.PressAsync("Control+f");
        var bar = searchable.Page.GetByRole(SparRole.Search, new() { Name = "Find in page", Exact = true });
        var field = bar.GetByRole(SparRole.Textbox, new() { Name = "Find in page", Exact = true });
        await Expect(field).ToBeFocusedAsync();
        await searchable.Page.Keyboard.TypeAsync("quokka");
        var count = searchable.Page.Locator("[data-spar-find-count]");
        await Expect(count).ToHaveAttributeAsync("data-spar-find-status", "1 of 5");
        await searchable.Page.Keyboard.PressAsync("Enter");
        await Expect(count).ToHaveAttributeAsync("data-spar-find-status", "2 of 5");
        await searchable.Page.Keyboard.PressAsync("Shift+Enter");
        await Expect(count).ToHaveAttributeAsync("data-spar-find-status", "1 of 5");
        await searchable.Page.Keyboard.PressAsync("Shift+Enter");
        await Expect(count).ToHaveAttributeAsync("data-spar-find-status", "5 of 5");
        await bar.GetByRole(SparRole.Button, new() { Name = "Next match", Exact = true }).ClickAsync();
        await Expect(count).ToHaveAttributeAsync("data-spar-find-status", "1 of 5");
        await bar.GetByRole(SparRole.Button, new() { Name = "Previous match", Exact = true }).ClickAsync();
        await Expect(count).ToHaveAttributeAsync("data-spar-find-status", "5 of 5");
        await searchable.Page.Keyboard.PressAsync("Escape");
        await Expect(bar).ToBeHiddenAsync();

        Assert.Equal(0, mainBars);
        await Expect(searchable.Page.GetByText("Find:")).ToHaveTextAsync("Find: none");
        host.AssertClean();
    }
}

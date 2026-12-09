using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;

namespace Board.E2E.Tests;

/// <summary>Real browser against the real host: keyboard flows, axe, reduced motion, network log.</summary>
[Collection(BoardCollection.Name)]
public sealed class BoardE2ETests(BoardFixture fx)
{
    public static TheoryData<string> Views => new() { "/", "/timeline", "/tiles", "/unmatched", "/unmatched/demo-unmatched-1" };

    private string Origin => $"http://127.0.0.1:{fx.Host.Port}";

    [Theory]
    [MemberData(nameof(Views))]
    public async Task Axe_finds_no_serious_or_critical_violations(string path)
    {
        var (context, page, _, _) = await fx.OpenAsync();
        await using var _c = context;
        await page.GotoAsync(Origin + path);

        var result = await page.RunAxe(new AxeRunOptions
        {
            RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"] },
        });

        var bad = result.Violations.Where(v => v.Impact is "serious" or "critical").ToList();
        Assert.True(bad.Count == 0, string.Join("\n", bad.Select(v => $"{v.Id} ({v.Impact}): {v.Help} x{v.Nodes.Length} e.g. {v.Nodes.FirstOrDefault()?.Target}")));
    }

    [Fact]
    public async Task Axe_passes_on_client_page_and_lock_page()
    {
        var (context, page, _, _) = await fx.OpenAsync();
        await using var _c = context;
        var first = await page.Locator("main a.name").First.GetAttributeAsync("href");
        await page.GotoAsync(Origin + first);
        var client = await page.RunAxe();
        Assert.DoesNotContain(client.Violations, v => v.Impact is "serious" or "critical");

        await page.Keyboard.PressAsync("l");
        await page.WaitForSelectorAsync("text=Board locked");
        try
        {
            var locked = await page.RunAxe();
            Assert.DoesNotContain(locked.Violations, v => v.Impact is "serious" or "critical");
        }
        finally
        {
            fx.SessionLock.Unlock();
        }
    }

    [Fact]
    public async Task Keyboard_reaches_every_view_client_palette_and_snooze()
    {
        var (context, page, _, _) = await fx.OpenAsync();
        await using var _c = context;

        // Each wait is armed before its key press: the keydown handler navigates synchronously, so the navigation can
        // commit before PressAsync returns, and a waiter started afterwards can miss it (C04, D127).
        var navigation1 = page.WaitForURLAsync(Origin + "/timeline");
        await page.Keyboard.PressAsync("2");
        await navigation1;
        var navigation2 = page.WaitForURLAsync(Origin + "/tiles");
        await page.Keyboard.PressAsync("3");
        await navigation2;
        var navigation3 = page.WaitForURLAsync(Origin + "/");
        await page.Keyboard.PressAsync("1");
        await navigation3;

        await page.Keyboard.PressAsync("j");
        await page.Keyboard.PressAsync("j");
        await page.Keyboard.PressAsync("k");
        var selectedName = await page.Locator(".row.is-selected a.name").InnerTextAsync();
        var navigation4 = page.WaitForURLAsync(new System.Text.RegularExpressions.Regex("/clients/"));
        await page.Keyboard.PressAsync("Enter");
        await navigation4;
        Assert.StartsWith(selectedName, await page.Locator("h1").InnerTextAsync(), StringComparison.Ordinal);

        await page.Keyboard.PressAsync("/");
        await page.Keyboard.TypeAsync("view: tiles");
        var navigation5 = page.WaitForURLAsync(Origin + "/tiles");
        await page.Keyboard.PressAsync("Enter");
        await navigation5;

        await page.Keyboard.PressAsync("/");
        var target = (await page.Locator("#palette-list a[href^='/clients/']").First.InnerTextAsync()).Trim();
        await page.Keyboard.TypeAsync(target);
        var navigation6 = page.WaitForURLAsync(new System.Text.RegularExpressions.Regex("/clients/"));
        await page.Keyboard.PressAsync("Enter");
        await navigation6;
        Assert.StartsWith(target, await page.Locator("h1").InnerTextAsync(), StringComparison.Ordinal);

        if (await page.Locator("#snooze-reason").CountAsync() == 1)
        {
            await page.Locator("#snooze-hours").FocusAsync();
            await page.Keyboard.PressAsync("Tab");
            await page.Keyboard.TypeAsync("Waiting on parts");
            await page.Keyboard.PressAsync("Enter");
            await page.WaitForSelectorAsync("text=End snooze");
            await page.Locator("button:has-text('End snooze')").FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await page.WaitForSelectorAsync("#snooze-reason");
        }

        await page.Locator("#note-text").FocusAsync();
        await page.Keyboard.TypeAsync("Called the office manager");
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForSelectorAsync("text=Called the office manager");
    }

    [Fact]
    public async Task Lock_key_hides_data_and_unlock_button_restores_it()
    {
        var (context, page, _, _) = await fx.OpenAsync();
        await using var _c = context;

        await page.Keyboard.PressAsync("l");
        await page.WaitForSelectorAsync("text=Board locked");
        Assert.True(fx.SessionLock.IsLocked);
        Assert.Equal(0, await page.Locator("a.name").CountAsync());

        await page.Locator("button:has-text('Unlock')").FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForSelectorAsync("text=Needs me today");
        Assert.False(fx.SessionLock.IsLocked);
    }

    [Fact]
    public async Task Reduced_motion_turns_transitions_off()
    {
        var (context, page, _, _) = await fx.OpenAsync(reducedMotion: true);
        await using var _c = context;

        var duration = await page.Locator(".row").First.EvaluateAsync<string>("e => getComputedStyle(e).transitionDuration");

        Assert.Equal("0s", duration);
    }

    [Fact]
    public async Task Only_loopback_requests_and_no_csp_violations_during_a_session()
    {
        var (context, page, requests, csp) = await fx.OpenAsync();
        await using var _c = context;

        // The client link below is clicked on the last page visited, so a board view comes last.
        foreach (var path in new[] { "/unmatched", "/unmatched/demo-unmatched-1", "/", "/timeline", "/timeline?noise=1", "/tiles" })
        {
            await page.GotoAsync(Origin + path);
        }

        await page.Locator("main a.name").First.ClickAsync();
        await page.WaitForURLAsync(new System.Text.RegularExpressions.Regex("/clients/"));
        await page.Keyboard.PressAsync("/");
        await page.Keyboard.PressAsync("Escape");

        Assert.NotEmpty(requests);
        Assert.All(requests, u => Assert.StartsWith(Origin + "/", u, StringComparison.Ordinal));
        Assert.Empty(csp);
    }
}

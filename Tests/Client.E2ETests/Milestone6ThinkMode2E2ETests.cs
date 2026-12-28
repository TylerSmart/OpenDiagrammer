using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Milestone6ThinkMode2E2ETests : E2ETestBase
{
    private async Task CreateBoardAsync(string boardName)
    {
        await Page.Locator("button", new() { HasText = "New Board" }).ClickAsync();
        var createDialog = Page.Locator("app-create-board-dialog");
        await Expect(createDialog).ToBeVisibleAsync();

        await createDialog.Locator("input[formcontrolname='name']").FillAsync(boardName);
        await createDialog.Locator("button", new() { HasText = "Create Board" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/board/.*"), new() { Timeout = 10000 });
        await Expect(Page.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();
    }

    private async Task CreateStickyWithTextAsync(float x, float y, string text)
    {
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Sticky Note']").ClickAsync();
        await Page.Mouse.ClickAsync(x, y);
        var lastShape = Page.Locator("app-canvas-shape").Last;
        await lastShape.DblClickAsync();
        var editor = Page.Locator(".shape-rich-text-editor");
        await Expect(editor).ToBeVisibleAsync();
        await editor.FillAsync(text);
        await editor.PressAsync("Escape");
        await Expect(editor).ToHaveCountAsync(0);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task ThinkMode2_GuidedPhasesAnonymousStickiesDotVotingAndSynthesis()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M6 Think {Guid.NewGuid():N}"[..16]);

        // 1. Start Think Mode with Anonymous Sticky Notes ON
        await Page.Locator("button[aria-label='Start Think Mode']").ClickAsync();
        var thinkDialog = Page.Locator("app-think-mode-dialog");
        await Expect(thinkDialog).ToBeVisibleAsync();
        await thinkDialog.Locator("[data-testid='think-anonymous-toggle'] button").ClickAsync();
        await thinkDialog.Locator("button", new() { HasText = "Start Think Mode" }).ClickAsync();
        await Expect(Page.Locator(".think-mode-bar")).ToBeVisibleAsync();

        // 2. Create 3 sticky notes -> author badges must be hidden
        await CreateStickyWithTextAsync(160, 220, "Redis caching latency");
        await CreateStickyWithTextAsync(340, 220, "API caching layer");
        await CreateStickyWithTextAsync(520, 220, "Mobile dark mode");
        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(3);
        await Expect(Page.Locator(".sticky-author-badge")).ToHaveCountAsync(0);
        await Expect(Page.Locator(".save-status-indicator.status-saved")).ToBeVisibleAsync();

        // 3. Advance to Cluster phase & run one-click Cluster Ideas
        await Page.Locator("[data-testid='think-phase-cluster']").ClickAsync();
        var synthBtn = Page.Locator("[data-testid='think-synthesize-btn']");
        await Expect(synthBtn).ToBeVisibleAsync();
        await synthBtn.ClickAsync();
        await Expect(Page.Locator(".frame-header-tab").First).ToBeVisibleAsync();

        // 4. Advance to Vote phase & cast dot votes (2 on first sticky, 1 on second)
        await Page.Locator("[data-testid='think-phase-vote']").ClickAsync();
        var votesPill = Page.Locator("[data-testid='think-votes-remaining']");
        await Expect(votesPill).ToContainTextAsync("5 / 5 votes");

        var voteButtons = Page.Locator("[data-testid='sticky-vote-btn']");
        await Expect(voteButtons).ToHaveCountAsync(3);
        await voteButtons.Nth(0).ClickAsync();
        await voteButtons.Nth(0).ClickAsync();
        await voteButtons.Nth(1).ClickAsync();

        await Expect(votesPill).ToContainTextAsync("2 / 5 votes");
        await Expect(Page.Locator("[data-testid='top-voted-badge']")).ToHaveCountAsync(1);

        // 5. Advance to Discuss phase -> leaderboard strip visible, vote-editing + buttons hidden
        await Page.Locator("[data-testid='think-phase-discuss']").ClickAsync();
        await Expect(Page.Locator("[data-testid='think-leaderboard-strip']")).ToBeVisibleAsync();
        await Expect(Page.Locator("[data-testid='sticky-vote-btn']")).ToHaveCountAsync(0);
    }
}

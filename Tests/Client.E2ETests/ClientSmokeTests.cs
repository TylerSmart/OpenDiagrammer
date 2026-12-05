using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class ClientSmokeTests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task RegisterCreateBoardNavigateAndThemePersistence_WorksEndToEnd()
    {
        await RegisterAndLoginAsync();

        await Expect(Page.Locator("h1")).ToContainTextAsync("My Boards");

        var profileBtn = Page.Locator("[aria-label='User profile and account options']");
        await Expect(profileBtn).ToBeVisibleAsync();
        await Expect(profileBtn.Locator("mat-icon")).ToHaveTextAsync("account_circle");
        var profileBox = await profileBtn.BoundingBoxAsync();
        Assert.IsNotNull(profileBox);
        Assert.IsLessThanOrEqualTo(
            44,
            profileBox.Width,
            $"User profile button width ({profileBox.Width}) should be <= 44px"
        );

        // Verify zero horizontal overflow at desktop and mobile widths on dashboard
        foreach (var (width, height) in new[] { (1280, 720), (360, 640) })
        {
            await Page.SetViewportSizeAsync(width, height);
            await Page.WaitForTimeoutAsync(200);
            var overflow = await Page.EvaluateAsync<bool>(
                "() => document.documentElement.scrollWidth > window.innerWidth + 1"
            );
            Assert.IsFalse(
                overflow,
                $"Horizontal overflow detected on dashboard at {width}x{height}"
            );
        }
        await Page.SetViewportSizeAsync(1280, 720);

        // Switch theme to dark and verify DB persistence across reload
        await Page.Locator("button[aria-label^='Theme:']").ClickAsync();
        var themeWaitResponse = Page.WaitForResponseAsync(r =>
            r.Url.Contains("/api/account/theme") && r.Request.Method == "PUT"
        );
        await Page.Locator("button[mat-menu-item]", new() { HasText = "Dark" }).ClickAsync();
        await themeWaitResponse;

        await Page.ReloadAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("My Boards");
        var isDark = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.getAttribute('data-theme') === 'dark' && document.documentElement.style.colorScheme === 'dark'"
        );
        Assert.IsTrue(isDark, "Expected dark theme preference to persist across reload.");

        // Create a board via UI dialog -> automatically navigates to /board/:id
        await Page.Locator("button", new() { HasText = "New Board" }).ClickAsync();
        var dialog = Page.Locator("app-create-board-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        var boardName = $"E2E Board {Guid.NewGuid():N}"[..20];
        await dialog.Locator("input[formcontrolname='name']").FillAsync(boardName);
        await dialog
            .Locator("textarea[formcontrolname='description']")
            .FillAsync("Verify full-stack board creation flow.");
        await dialog.Locator("button", new() { HasText = "Create Board" }).ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/board/.*"), new() { Timeout = 10000 });
        await Expect(Page.Locator("body")).ToContainTextAsync(boardName, new() { Timeout = 10000 });

        // Navigate back to dashboard and verify board card + deletion confirmation
        await Page.GotoAsync($"{ServerUrl}/dashboard");
        var card = Page.Locator("mat-card.board-card", new() { HasText = boardName });
        await Expect(card).ToBeVisibleAsync();

        await card.Locator("button[aria-label^='Options for']").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Delete" }).ClickAsync();
        var deleteDialog = Page.Locator("mat-dialog-container");
        await Expect(deleteDialog).ToBeVisibleAsync();
        await deleteDialog.Locator("button", new() { HasText = "Delete" }).ClickAsync();
        await Expect(card).Not.ToBeVisibleAsync();
    }
}

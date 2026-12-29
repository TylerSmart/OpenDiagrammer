using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Milestone7AWorkspaceAndPresenceE2ETests : E2ETestBase
{
    private static async Task AssertNoHorizontalOverflowAsync(IPage page, string context)
    {
        var overflow = await page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > document.documentElement.clientWidth + 1"
        );
        Assert.IsFalse(overflow, $"Horizontal overflow detected in {context} at 360px viewport.");
    }

    private async Task RegisterOnPageAsync(
        IPage targetPage,
        string username,
        string email,
        string password = "Password123!"
    )
    {
        await targetPage.GotoAsync($"{ServerUrl}/login");
        await targetPage.Locator(".mat-mdc-tab", new() { HasText = "Create Account" }).ClickAsync();

        var registerForm = targetPage.Locator("form[aria-label='Create account form']");
        await registerForm.Locator("input[formcontrolname='username']").FillAsync(username);
        await registerForm.Locator("input[formcontrolname='email']").FillAsync(email);
        await registerForm.Locator("input[formcontrolname='password']").FillAsync(password);
        await registerForm.Locator("input[formcontrolname='confirmPassword']").FillAsync(password);
        await registerForm.Locator("button[type='submit']").ClickAsync();
        await Expect(targetPage)
            .ToHaveURLAsync(new Regex(".*/dashboard.*"), new() { Timeout = 15000 });
    }

    private async Task<string> CreateBoardFromNewButtonAsync(string boardName)
    {
        await Page.Locator("button", new() { HasText = "New Board" }).ClickAsync();
        var createDialog = Page.Locator("app-create-board-dialog");
        await Expect(createDialog).ToBeVisibleAsync();

        await createDialog.Locator("input[formcontrolname='name']").FillAsync(boardName);
        await createDialog.Locator("button", new() { HasText = "Create Board" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/board/.*"), new() { Timeout = 10000 });
        await Expect(Page.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();
        return Page.Url;
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task Dashboard_TemplatesThumbnailsFavoritesDuplicateAndUrlPersistence()
    {
        await RegisterAndLoginAsync();

        // 1. Verify Starter Templates quick gallery is visible & create from Database ERD template
        await Expect(Page.Locator("[data-testid='templates-gallery']")).ToBeVisibleAsync();
        await Page.Locator("[data-testid='dashboard-template-database-erd']").ClickAsync();
        var createDialog = Page.Locator("app-create-board-dialog");
        await Expect(createDialog).ToBeVisibleAsync();
        var tplName = $"M7A ERD {Guid.NewGuid():N}"[..16];
        await createDialog.Locator("input[formcontrolname='name']").FillAsync(tplName);
        await createDialog.Locator("button", new() { HasText = "Create Board" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/board/.*"), new() { Timeout = 10000 });
        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(4);

        // 2. Return to Dashboard -> verify live SVG thumbnail renders
        await Page.Locator("button[aria-label='Back to Dashboard']").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/dashboard"), new() { Timeout = 10000 });
        var card = Page.Locator("mat-card.board-card", new() { HasText = tplName });
        await Expect(card).ToBeVisibleAsync();
        await Expect(card.Locator("[data-testid='board-card-thumbnail']")).ToBeVisibleAsync();

        // 3. Star board -> filter Starred -> confirm URL persists on reload
        await card.Locator("[data-testid='toggle-favorite-btn']").ClickAsync();
        await Expect(card.Locator("[data-testid='toggle-favorite-btn']"))
            .ToHaveAttributeAsync("aria-pressed", "true");
        await Page.Locator("[data-testid='favorites-filter-btn']").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex("starred=1"));
        await Page.ReloadAsync();
        await Expect(Page.Locator("[data-testid='favorites-filter-btn'] button[role='option']"))
            .ToHaveAttributeAsync("aria-selected", "true");
        await Expect(Page.Locator("mat-card.board-card", new() { HasText = tplName }))
            .ToBeVisibleAsync();

        // Clear filter so duplicate is visible regardless of favorite state
        await Page.Locator("[data-testid='favorites-filter-btn']").ClickAsync();

        // 4. Duplicate board from card menu
        var originalCard = Page.Locator("mat-card.board-card", new() { HasText = tplName }).First;
        await originalCard.Locator("button.card-menu-btn").ClickAsync();
        await Page.Locator("[data-testid='duplicate-board-menu-item']").ClickAsync();
        await Expect(Page.Locator("mat-card.board-card", new() { HasText = $"{tplName} (Copy)" }))
            .ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task Revisions_SvgPreviewRestoreAsNew_And_ThinkModeAutoCheckpoint()
    {
        await RegisterAndLoginAsync();
        var boardName = $"M7A Rev {Guid.NewGuid():N}"[..16];
        var originalUrl = await CreateBoardFromNewButtonAsync(boardName);

        // Add a shape so SVG preview is non-empty
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Sticky Note']").ClickAsync();
        await Page.Mouse.ClickAsync(300, 260);
        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(1);
        await Expect(Page.Locator(".save-status-indicator.status-saved")).ToBeVisibleAsync();

        // Start then End Think Mode -> automatic checkpoint revision
        await Page.Locator("button[aria-label='Start Think Mode']").ClickAsync();
        var thinkDialog = Page.Locator("app-think-mode-dialog");
        await Expect(thinkDialog).ToBeVisibleAsync();
        await thinkDialog.Locator("button", new() { HasText = "Start Think Mode" }).ClickAsync();
        await Expect(Page.Locator(".think-mode-bar")).ToBeVisibleAsync();

        await Page.RunAndWaitForResponseAsync(
            () => Page.Locator("button.end-think-mode-btn").ClickAsync(),
            resp =>
                resp.Request.Method == "POST"
                && resp.Url.Contains("/revisions", StringComparison.OrdinalIgnoreCase)
                && resp.Ok
        );
        await Expect(Page.Locator(".think-mode-bar")).ToHaveCountAsync(0);

        // Open Revision History, verify checkpoint, preview SVG, restore as new board
        await Page.Locator("button[aria-label='Revision history']").ClickAsync();
        var revDialog = Page.Locator("app-revision-history-dialog");
        await Expect(revDialog).ToBeVisibleAsync();
        await Expect(revDialog).ToContainTextAsync("Think Mode Checkpoint");

        await revDialog.Locator("[data-testid='preview-revision-btn']").First.ClickAsync();
        await Expect(revDialog.Locator("[data-testid='revision-svg-preview']")).ToBeVisibleAsync();

        await revDialog.Locator("[data-testid='restore-as-new-btn']").First.ClickAsync();
        await Expect(Page).Not.ToHaveURLAsync(originalUrl, new() { Timeout = 10000 });
        await Expect(Page).ToHaveURLAsync(new Regex(".*/board/.*"), new() { Timeout = 10000 });
        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(1);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task PresenceOutlines_FollowMe_And_BoardNotificationBell()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var ownerEmail = $"m7a_own_{suffix}@example.com";
        var ownerUser = $"m7aown{suffix}";
        var editorEmail = $"m7a_ed_{suffix}@example.com";
        var editorUser = $"m7aed{suffix}";

        await RegisterAndLoginAsync(ownerUser, ownerEmail, "Password123!");
        var boardUrl = await CreateBoardFromNewButtonAsync($"M7A Collab {suffix}");

        // Notification bell is visible inside Board header
        await Expect(Page.Locator("app-board-view app-notification-bell")).ToBeVisibleAsync();

        // Add one shape
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.ClickAsync(340, 260);
        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(1);
        await Expect(Page.Locator(".save-status-indicator.status-saved")).ToBeVisibleAsync();

        // Check mobile 360px overflow on board header
        await Page.SetViewportSizeAsync(360, 780);
        await Expect(Page.Locator("app-board-view app-notification-bell")).ToBeVisibleAsync();
        await AssertNoHorizontalOverflowAsync(Page, "Board header with notification bell");
        await Page.SetViewportSizeAsync(1280, 720);

        // Create second user context and invite as Editor
        var (_, editorPage) = await CreateIsolatedPageAsync("editor");
        await RegisterOnPageAsync(editorPage, editorUser, editorEmail, "Password123!");

        await Page.Locator("button[aria-label='Manage board members']").ClickAsync();
        var membersDialog = Page.Locator("app-board-members-dialog");
        await Expect(membersDialog).ToBeVisibleAsync();
        var memberSearch = membersDialog.GetByTestId("board-member-search-input");
        await memberSearch.ClickAsync();
        await memberSearch.FillAsync(editorUser);
        var editorOption = Page.GetByTestId($"user-search-option-{editorUser}");
        await Expect(editorOption).ToBeVisibleAsync();
        await editorOption.ClickAsync();
        await membersDialog.GetByTestId("add-member-submit-btn").ClickAsync();
        await Expect(membersDialog).ToContainTextAsync(editorUser);
        await membersDialog.Locator("button[aria-label='Close dialog']").ClickAsync();

        // Editor opens the same board
        await editorPage.GotoAsync(boardUrl);
        await Expect(editorPage.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();
        await Expect(editorPage.Locator("app-canvas-shape")).ToHaveCountAsync(1);

        // Wait for presence avatars to show both users on Owner side
        await Expect(Page.Locator("[data-testid='presence-avatar']")).ToHaveCountAsync(2);

        // Editor selects shape -> Owner sees collaborator selection ring
        await editorPage.Locator("app-canvas-shape").First.ClickAsync();
        await Expect(Page.Locator("[data-testid='collaborator-selection-ring']"))
            .ToBeVisibleAsync();

        // Owner clicks Editor's presence avatar -> Follow-Me banner appears -> Stop Following
        var editorAvatar = Page.Locator(
            $"[data-testid='presence-avatar'][aria-label='Follow {editorUser}']"
        );
        await editorAvatar.ClickAsync();
        await Expect(Page.Locator("[data-testid='follow-mode-banner']")).ToBeVisibleAsync();
        await Expect(Page.Locator("[data-testid='follow-mode-banner']"))
            .ToContainTextAsync(editorUser);
        await Page.Locator("[data-testid='stop-following-btn']").ClickAsync();
        await Expect(Page.Locator("[data-testid='follow-mode-banner']")).ToHaveCountAsync(0);
    }
}

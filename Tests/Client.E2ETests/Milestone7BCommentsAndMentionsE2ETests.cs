using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Milestone7BCommentsAndMentionsE2ETests : E2ETestBase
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

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task CanvasComments_PinThreadReplyResolve_And_MentionNotificationDeepLink()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var ownerUser = $"m7bown{suffix}";
        var ownerEmail = $"m7b_own_{suffix}@example.com";
        var editorUser = $"m7bed{suffix}";
        var editorEmail = $"m7b_ed_{suffix}@example.com";

        // 1. Register Owner and Editor, Owner creates board & invites Editor
        await RegisterAndLoginAsync(ownerUser, ownerEmail, "Password123!");
        var (_, editorPage) = await CreateIsolatedPageAsync("editor");
        await RegisterOnPageAsync(editorPage, editorUser, editorEmail, "Password123!");

        await Page.Locator("button", new() { HasText = "New Board" }).ClickAsync();
        var createDialog = Page.Locator("app-create-board-dialog");
        await Expect(createDialog).ToBeVisibleAsync();
        await createDialog.Locator("input[formcontrolname='name']").FillAsync($"M7B {suffix}");
        await createDialog.Locator("button", new() { HasText = "Create Board" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/board/.*"), new() { Timeout = 10000 });
        await Expect(Page.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();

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

        // 2. Owner activates Comment Pin tool, places pin, @mentions editor, and posts
        await Page.Locator("[data-testid='comment-tool-btn']").ClickAsync();
        await Page.Mouse.ClickAsync(420, 300);

        var ownerPopover = Page.Locator("[data-testid='comment-thread-popover']");
        await Expect(ownerPopover).ToBeVisibleAsync();
        var input = ownerPopover.Locator("[data-testid='comment-body-input']");
        await input.FillAsync($"Please review @{editorUser}");
        await Expect(ownerPopover.Locator($"[data-testid='mention-suggestion-{editorUser}']"))
            .ToBeVisibleAsync();
        await ownerPopover.Locator("[data-testid='comment-submit-btn']").ClickAsync();

        await Expect(Page.Locator("[data-testid='canvas-comment-pin']")).ToHaveCountAsync(1);
        await Expect(ownerPopover).ToContainTextAsync($"Please review @{editorUser}");

        // 3. Editor opens Notification Bell on Dashboard and clicks the @mention deep-link
        await editorPage.ReloadAsync();
        var bellBtn = editorPage.Locator("app-notification-bell button").First;
        await Expect(bellBtn).ToBeVisibleAsync();
        await bellBtn.ClickAsync();
        var notifItem = editorPage
            .Locator("button, [role='menuitem']")
            .Filter(new() { HasText = "mentioned you" })
            .First;
        await Expect(notifItem).ToBeVisibleAsync();
        await notifItem.ClickAsync();

        // Editor lands directly on board with ?comment= and thread popover open
        await Expect(editorPage)
            .ToHaveURLAsync(new Regex(@".*/board/.*\?comment=.*"), new() { Timeout = 10000 });
        var editorPopover = editorPage.Locator("[data-testid='comment-thread-popover']");
        await Expect(editorPopover).ToBeVisibleAsync();
        await Expect(editorPopover).ToContainTextAsync($"Please review @{editorUser}");

        // 4. Editor replies -> Owner sees reply live via SignalR without reloading
        await editorPopover.Locator("[data-testid='comment-body-input']").FillAsync("Looks good!");
        await editorPopover.Locator("[data-testid='comment-submit-btn']").ClickAsync();
        await Expect(editorPopover).ToContainTextAsync("Looks good!");
        await Expect(ownerPopover).ToContainTextAsync("Looks good!");

        // 5. Mobile 360px zero-overflow check with comment popover open
        await Page.SetViewportSizeAsync(360, 780);
        await Expect(ownerPopover).ToBeVisibleAsync();
        await AssertNoHorizontalOverflowAsync(Page, "Comment thread popover at 360px");
        await Page.SetViewportSizeAsync(1280, 720);

        // 6. Owner resolves thread -> pin hides when Show Resolved is off
        await ownerPopover.Locator("[data-testid='comment-resolve-btn']").ClickAsync();
        await Expect(Page.Locator("[data-testid='canvas-comment-pin']")).ToHaveCountAsync(0);
    }
}

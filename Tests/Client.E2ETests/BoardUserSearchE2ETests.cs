using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class BoardUserSearchE2ETests : E2ETestBase
{
    private async Task RegisterOnPageAsync(
        IPage targetPage,
        string username,
        string email,
        string password = "AppSecret123!"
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
    [Timeout(DefaultTestTimeoutMs)]
    public async Task BoardDialogs_LiveUserSearch_WorksForMembersOwnershipAndThinkModeAndMobile()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var ownerUser = $"od_own_{suffix}";
        var collabUser = $"od_col_{suffix}";
        var collabEmail = $"collab_{suffix}@example.com";
        var nextOwnerUser = $"od_nxt_{suffix}";
        var nextOwnerEmail = $"next_{suffix}@example.com";

        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync(ownerUser, $"{ownerUser}@example.com");

        var (_, collabPage) = await CreateIsolatedPageAsync("collab");
        await RegisterOnPageAsync(collabPage, collabUser, collabEmail);

        var (_, nextOwnerPage) = await CreateIsolatedPageAsync("nextOwner");
        await RegisterOnPageAsync(nextOwnerPage, nextOwnerUser, nextOwnerEmail);

        // Create a board
        await Page.Locator("button", new() { HasText = "New Board" }).ClickAsync();
        var createDialog = Page.Locator("app-create-board-dialog");
        await Expect(createDialog).ToBeVisibleAsync();
        await createDialog.Locator("input[formcontrolname='name']").FillAsync($"Search {suffix}");
        await createDialog.Locator("button", new() { HasText = "Create Board" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/board/.*"), new() { Timeout = 10000 });

        // 1. Manage Members dialog: live search by partial email, pick option, add, verify excluded afterward
        await Page.Locator("button[aria-label='Manage board members']").ClickAsync();
        var membersDialog = Page.GetByTestId("board-members-dialog");
        await Expect(membersDialog).ToBeVisibleAsync();

        var memberSearch = membersDialog.GetByTestId("board-member-search-input");
        await memberSearch.ClickAsync();
        await memberSearch.FillAsync($"collab_{suffix}");

        var collabOption = Page.GetByTestId($"user-search-option-{collabUser}");
        await Expect(collabOption).ToBeVisibleAsync();
        await collabOption.ClickAsync();
        await Expect(memberSearch).ToHaveValueAsync(collabUser);

        await membersDialog.GetByTestId("add-member-submit-btn").ClickAsync();
        await Expect(membersDialog).ToContainTextAsync(collabUser);

        // Already-added member should be excluded from subsequent search results
        await memberSearch.ClickAsync();
        await memberSearch.FillAsync($"collab_{suffix}");
        await Expect(Page.GetByTestId("user-search-empty")).ToBeVisibleAsync();

        // Mobile 360px overflow check for Manage Members
        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(150);
        await AssertNoHorizontalOverflowAsync("Manage Members dialog at 360px");
        await membersDialog.Locator("button[aria-label='Close dialog']").ClickAsync();
        await Expect(membersDialog).Not.ToBeVisibleAsync();

        // 2. Think Mode dialog: add group, pick member via live user search, verify chip & mobile layout
        await Page.SetViewportSizeAsync(1280, 800);
        await Page.Locator("button[aria-label='Start Think Mode']").ClickAsync();
        var thinkDialog = Page.Locator("app-think-mode-dialog");
        await Expect(thinkDialog).ToBeVisibleAsync();

        await thinkDialog.Locator("button", new() { HasText = "Add Group" }).ClickAsync();
        var groupMemberInput = thinkDialog
            .Locator("input[data-testid^='think-group-member-input-']")
            .First;
        await groupMemberInput.ClickAsync();
        await groupMemberInput.FillAsync($"od_col_{suffix}");

        var thinkCollabOpt = Page.GetByTestId($"user-search-option-{collabUser}");
        await Expect(thinkCollabOpt).ToBeVisibleAsync();
        await thinkCollabOpt.ClickAsync();

        await Expect(thinkDialog.GetByTestId($"think-group-chip-{collabUser}")).ToBeVisibleAsync();
        await Expect(groupMemberInput).ToHaveValueAsync("");

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(150);
        await AssertNoHorizontalOverflowAsync("Think Mode dialog at 360px");

        await thinkDialog.Locator("button", new() { HasText = "Start Think Mode" }).ClickAsync();
        await Expect(thinkDialog).Not.ToBeVisibleAsync();

        // 3. Board Settings dialog: Ownership Transfer live search by partial username & transfer
        await Page.SetViewportSizeAsync(1280, 800);
        await Page.Locator("button[aria-label='Board settings']").ClickAsync();
        var settingsDialog = Page.Locator("app-board-settings-dialog");
        await Expect(settingsDialog).ToBeVisibleAsync();

        var transferInput = settingsDialog.GetByTestId("transfer-owner-input");
        await transferInput.ClickAsync();
        await transferInput.FillAsync($"od_nxt_{suffix}");

        var nextOwnerOpt = Page.GetByTestId($"user-search-option-{nextOwnerUser}");
        await Expect(nextOwnerOpt).ToBeVisibleAsync();
        await nextOwnerOpt.ClickAsync();
        await Expect(transferInput).ToHaveValueAsync($"{nextOwnerUser} ({nextOwnerEmail})");

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(150);
        await AssertNoHorizontalOverflowAsync("Board Settings dialog at 360px");

        await settingsDialog.GetByTestId("transfer-owner-btn").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/dashboard.*"), new() { Timeout = 10000 });
    }

    private async Task AssertNoHorizontalOverflowAsync(string context)
    {
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, $"Horizontal overflow detected on {context}.");
    }
}

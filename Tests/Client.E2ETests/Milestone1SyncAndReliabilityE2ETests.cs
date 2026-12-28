using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Milestone1SyncAndReliabilityE2ETests : E2ETestBase
{
    private async Task<(string Username, string Email)> RegisterAndLoginOnPageAsync(
        IPage page,
        string? username = null,
        string? email = null,
        string password = "AppSecret123!"
    )
    {
        username ??= $"user_{Guid.NewGuid():N}"[..12];
        email ??= $"user_{Guid.NewGuid():N}@example.com";

        await page.GotoAsync($"{ServerUrl}/login");
        await page.Locator(".mat-mdc-tab", new() { HasText = "Create Account" }).ClickAsync();

        var registerForm = page.Locator("form[aria-label='Create account form']");
        await registerForm.Locator("input[formcontrolname='username']").FillAsync(username);
        await registerForm.Locator("input[formcontrolname='email']").FillAsync(email);
        await registerForm.Locator("input[formcontrolname='password']").FillAsync(password);
        await registerForm.Locator("input[formcontrolname='confirmPassword']").FillAsync(password);

        await registerForm.Locator("button[type='submit']").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex(".*/dashboard.*"), new() { Timeout = 15000 });

        return (username, email);
    }

    private async Task<Guid> CreateBoardAsync(IPage page, string boardName)
    {
        await page.Locator("button", new() { HasText = "New Board" }).ClickAsync();
        var createDialog = page.Locator("app-create-board-dialog");
        await Expect(createDialog).ToBeVisibleAsync();

        await createDialog.Locator("input[formcontrolname='name']").FillAsync(boardName);
        await createDialog.Locator("button", new() { HasText = "Create Board" }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex(".*/board/.*"), new() { Timeout = 10000 });
        await Expect(page.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();

        var match = Regex.Match(page.Url, @"/board/([0-9a-fA-F-]+)");
        Assert.IsTrue(match.Success, $"Expected board URL, got {page.Url}");
        return Guid.Parse(match.Groups[1].Value);
    }

    private async Task ShareBoardAsync(IPage ownerPage, string targetUsername, string roleLabel)
    {
        await ownerPage.Locator("button[aria-label='Manage board members']").ClickAsync();
        var membersDialog = ownerPage.Locator("app-board-members-dialog");
        await Expect(membersDialog).ToBeVisibleAsync();

        var memberSearch = membersDialog.GetByTestId("board-member-search-input");
        await memberSearch.ClickAsync();
        await memberSearch.FillAsync(targetUsername);

        var option = ownerPage.GetByTestId($"user-search-option-{targetUsername}");
        await Expect(option).ToBeVisibleAsync();
        await option.ClickAsync();

        if (!string.Equals(roleLabel, "Editor", StringComparison.Ordinal))
        {
            await membersDialog.Locator("mat-select[formcontrolname='role']").ClickAsync();
            await ownerPage.Locator("mat-option", new() { HasText = roleLabel }).ClickAsync();
        }

        await membersDialog.GetByTestId("add-member-submit-btn").ClickAsync();
        await Expect(membersDialog.Locator(".members-list")).ToContainTextAsync(targetUsername);
        await membersDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(membersDialog).ToHaveCountAsync(0);
    }

    private async Task DrawShapeAsync(
        IPage page,
        string toolAriaLabel,
        float x1,
        float y1,
        float x2,
        float y2,
        string? dockSelector = ".canvas-tools-dock"
    )
    {
        var shapes = page.Locator("app-canvas-shape");
        var initialCount = await shapes.CountAsync();

        await page.Locator($"{dockSelector} button[aria-label='{toolAriaLabel}']").ClickAsync();
        await page.Mouse.MoveAsync(x1, y1);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(x2, y2, new() { Steps = 6 });
        await page.Mouse.UpAsync();

        await Expect(shapes).ToHaveCountAsync(initialCount + 1);
    }

    private async Task EditShapeTextAsync(
        IPage page,
        ILocator shapeLocator,
        string text,
        float blurX = 950,
        float blurY = 560
    )
    {
        var editor = page.Locator(".shape-rich-text-editor");
        if (await editor.CountAsync() == 0)
        {
            var container = shapeLocator.Locator(".shape-container");
            var box = await container.BoundingBoxAsync();
            Assert.IsNotNull(
                box,
                "Target shape container must have a bounding box before editing."
            );

            await page.Mouse.DblClickAsync(box.X + (box.Width / 2f), box.Y + (box.Height / 2f));
        }

        await Expect(editor).ToBeVisibleAsync();

        await editor.PressAsync("Control+a");
        await editor.PressSequentiallyAsync(text);
        await page.Mouse.ClickAsync(blurX, blurY);

        await Expect(editor).ToHaveCountAsync(0);
        await Expect(shapeLocator).ToContainTextAsync(text);
    }

    private async Task WaitForPersistenceFlushAsync(IPage page)
    {
        await page.WaitForTimeoutAsync(1800);
        await Expect(page.Locator(".save-status-indicator[aria-label='Save status: saved']"))
            .ToBeVisibleAsync(new() { Timeout = 10000 });
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task Canvas_CrdtUndoRedoAndNoSnapBack_PersistsAcrossReload()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync(Page, $"M1 Undo {Guid.NewGuid():N}"[..16]);

        await DrawShapeAsync(Page, "Add Rectangle", 320, 220, 500, 310);
        var shape = Page.Locator("app-canvas-shape").First;
        await EditShapeTextAsync(Page, shape, "Undoable Node");

        // Wait past debounced autosave and CRDT flush to confirm no snap-back occurs
        await WaitForPersistenceFlushAsync(Page);
        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(1);
        await Expect(shape).ToContainTextAsync("Undoable Node");

        var undoBtn = Page.Locator("button[aria-label='Undo']");
        var redoBtn = Page.Locator("button[aria-label='Redo']");
        await Expect(undoBtn).ToBeEnabledAsync();

        // First undo reverts text edit
        await undoBtn.ClickAsync();
        await Expect(shape).Not.ToContainTextAsync("Undoable Node");

        // Second undo removes rectangle
        await Expect(undoBtn).ToBeEnabledAsync();
        await undoBtn.ClickAsync();
        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(0);

        // Redo restores rectangle and then restores text edit
        await Expect(redoBtn).ToBeEnabledAsync();
        await redoBtn.ClickAsync();
        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(1);

        await Expect(redoBtn).ToBeEnabledAsync();
        await redoBtn.ClickAsync();
        await Expect(Page.Locator("app-canvas-shape").First).ToContainTextAsync("Undoable Node");

        await WaitForPersistenceFlushAsync(Page);
        await Page.ReloadAsync();
        await Expect(Page.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();

        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(1);
        await Expect(Page.Locator("app-canvas-shape").First).ToContainTextAsync("Undoable Node");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task FrameTitle_PressEnterCommitsPlainTextWithoutHtmlArtifacts()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync(Page, $"M1 Frame {Guid.NewGuid():N}"[..16]);

        await DrawShapeAsync(Page, "Add Frame", 260, 180, 680, 480);
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.Locator(".selection-tools-dock")).ToHaveCountAsync(0);

        var frameTitle = Page.Locator(".frame-title-text").First;
        await Expect(frameTitle).ToBeVisibleAsync();
        await frameTitle.DblClickAsync();

        var frameEditor = Page.Locator(".shape-rich-text-editor.frame-title-editor");
        await Expect(frameEditor).ToBeVisibleAsync();
        await frameEditor.PressAsync("Control+a");
        await frameEditor.PressSequentiallyAsync("API Gateway Boundary");
        await frameEditor.PressAsync("Enter");

        await Expect(frameEditor).ToHaveCountAsync(0);
        await Expect(frameTitle).ToContainTextAsync("API Gateway Boundary");

        var titleText = (await frameTitle.InnerTextAsync()).Trim();
        Assert.AreEqual("API Gateway Boundary", titleText);
        StringAssert.DoesNotMatch(titleText, new Regex(@"<[^>]+>"));

        await WaitForPersistenceFlushAsync(Page);
        await Page.ReloadAsync();
        await Expect(Page.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();
        await Expect(Page.Locator(".frame-title-text").First)
            .ToHaveTextAsync("API Gateway Boundary");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task ThinkMode_ViewerParticipationAndSyncedPauseReveal_WorkAcrossClientsAndReload()
    {
        await RegisterAndLoginAsync();
        var boardId = await CreateBoardAsync(Page, $"M1 Think {Guid.NewGuid():N}"[..16]);

        var (_, viewerPage) = await CreateIsolatedPageAsync("viewer");
        var (viewerUsername, _) = await RegisterAndLoginOnPageAsync(viewerPage);

        await ShareBoardAsync(Page, viewerUsername, "Viewer");

        await viewerPage.GotoAsync($"{ServerUrl}/board/{boardId}");
        await Expect(viewerPage.Locator(".board-header")).ToBeVisibleAsync();
        await Expect(viewerPage.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();
        await Expect(viewerPage.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']"))
            .ToHaveCountAsync(0);
        await Expect(viewerPage.Locator(".viewer-think-dock")).ToHaveCountAsync(0);

        // Start Think Mode with defaults (5 min timer, Viewer Participation ON, Blind Ideation ON)
        await Page.Locator("button[aria-label='Start Think Mode']").ClickAsync();
        var thinkDialog = Page.Locator("app-think-mode-dialog");
        await Expect(thinkDialog).ToBeVisibleAsync();
        await thinkDialog.Locator("button", new() { HasText = "Start Think Mode" }).ClickAsync();
        await Expect(thinkDialog).ToHaveCountAsync(0);

        await Expect(Page.Locator(".think-mode-bar")).ToBeVisibleAsync();
        await Expect(viewerPage.Locator(".think-mode-bar")).ToBeVisibleAsync();
        await Expect(viewerPage.Locator(".viewer-think-dock button[aria-label='Add Sticky Note']"))
            .ToBeVisibleAsync();

        // Viewer creates and edits a sticky note
        await DrawShapeAsync(
            viewerPage,
            "Add Sticky Note",
            360,
            240,
            520,
            370,
            ".viewer-think-dock"
        );
        var viewerNote = viewerPage.Locator("app-canvas-shape").First;
        await EditShapeTextAsync(viewerPage, viewerNote, "Viewer Brainstorm Idea");
        await WaitForPersistenceFlushAsync(viewerPage);

        // Owner sees the concealed note under Blind Ideation before reveal
        var ownerNote = Page.Locator("app-canvas-shape").First;
        await Expect(ownerNote).ToBeVisibleAsync();
        await Expect(ownerNote.Locator("[aria-label='Hidden note']")).ToBeVisibleAsync();

        // Owner pauses timer and verifies Viewer's timer stops ticking down
        await Page.Locator("button[aria-label='Pause timer']").ClickAsync();
        await Expect(Page.Locator("button[aria-label='Resume timer']")).ToBeVisibleAsync();
        var pausedDisplay = (
            await viewerPage.Locator(".think-timer-pill .timer-display").InnerTextAsync()
        ).Trim();
        await viewerPage.WaitForTimeoutAsync(1500);
        await Expect(viewerPage.Locator(".think-timer-pill .timer-display"))
            .ToHaveTextAsync(pausedDisplay);

        // Owner toggles Facilitator Reveal and sees concealed sticky note content
        await Page.Locator("button[aria-label='Facilitator Reveal']").ClickAsync();
        await Expect(Page.Locator("button[aria-label='Hide Others']")).ToBeVisibleAsync();
        await Expect(ownerNote).ToContainTextAsync("Viewer Brainstorm Idea");

        // Reload both clients and verify sticky note + paused timer + reveal persisted
        await Page.ReloadAsync();
        await viewerPage.ReloadAsync();

        await Expect(Page.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();
        await Expect(viewerPage.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();
        await Expect(Page.Locator("button[aria-label='Resume timer']")).ToBeVisibleAsync();
        await Expect(Page.Locator("button[aria-label='Hide Others']")).ToBeVisibleAsync();
        await Expect(Page.Locator("app-canvas-shape").First)
            .ToContainTextAsync("Viewer Brainstorm Idea");
        await Expect(viewerPage.Locator("app-canvas-shape").First)
            .ToContainTextAsync("Viewer Brainstorm Idea");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task RevisionHistory_ViewerCannotCaptureOrRestore_AndOwnerRestoreRemovesPostSnapshotShapesViaCrdt()
    {
        await RegisterAndLoginAsync();
        var boardId = await CreateBoardAsync(Page, $"M1 Revisions {Guid.NewGuid():N}"[..16]);

        var (_, viewerPage) = await CreateIsolatedPageAsync("viewer");
        var (viewerUsername, _) = await RegisterAndLoginOnPageAsync(viewerPage);
        await ShareBoardAsync(Page, viewerUsername, "Viewer");

        await viewerPage.GotoAsync($"{ServerUrl}/board/{boardId}");
        await Expect(viewerPage.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();

        // Owner draws Baseline Node and captures Snapshot V1
        await DrawShapeAsync(Page, "Add Rectangle", 240, 220, 420, 310);
        await EditShapeTextAsync(Page, Page.Locator("app-canvas-shape").First, "Baseline Node");
        await WaitForPersistenceFlushAsync(Page);

        await Page.Locator("button[aria-label='Revision history']").ClickAsync();
        var revDialog = Page.Locator("app-revision-history-dialog");
        await Expect(revDialog).ToBeVisibleAsync();
        await revDialog.Locator("input[formcontrolname='title']").FillAsync("Snapshot V1");
        await revDialog.Locator("button", new() { HasText = "Take Snapshot" }).ClickAsync();
        await Expect(revDialog).ToContainTextAsync("Snapshot V1");
        await revDialog.Locator("button[aria-label='Close dialog']").ClickAsync();
        await Expect(revDialog).ToHaveCountAsync(0);

        // Owner draws Post Snapshot Node
        await DrawShapeAsync(Page, "Add Rectangle", 520, 220, 700, 310);
        await EditShapeTextAsync(Page, Page.Locator("app-canvas-shape").Last, "Post Snapshot Node");
        await WaitForPersistenceFlushAsync(Page);
        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(2);
        await Expect(viewerPage.Locator("app-canvas-shape")).ToHaveCountAsync(2);

        // Viewer opens Revision History and verifies capture form + Restore action are hidden
        await viewerPage.Locator("button[aria-label='Revision history']").ClickAsync();
        var viewerRevDialog = viewerPage.Locator("app-revision-history-dialog");
        await Expect(viewerRevDialog).ToBeVisibleAsync();
        await Expect(viewerRevDialog).ToContainTextAsync("Snapshot V1");
        await Expect(viewerRevDialog.Locator("input[formcontrolname='title']")).ToHaveCountAsync(0);
        await Expect(viewerRevDialog.Locator("button", new() { HasText = "Restore" }))
            .ToHaveCountAsync(0);
        await viewerRevDialog.Locator("button[aria-label='Close dialog']").ClickAsync();
        await Expect(viewerRevDialog).ToHaveCountAsync(0);

        // Owner restores Snapshot V1 and verifies CRDT sync removes Post Snapshot Node on both clients
        await Page.Locator("button[aria-label='Revision history']").ClickAsync();
        await Expect(revDialog).ToBeVisibleAsync();
        await revDialog.Locator("button", new() { HasText = "Restore" }).First.ClickAsync();
        await Expect(revDialog).ToHaveCountAsync(0);

        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(1);
        await Expect(Page.Locator("app-canvas-shape").First).ToContainTextAsync("Baseline Node");
        await Expect(viewerPage.Locator("app-canvas-shape")).ToHaveCountAsync(1);
        await Expect(viewerPage.Locator("app-canvas-shape").First)
            .ToContainTextAsync("Baseline Node");

        await Page.WaitForTimeoutAsync(1500);
        await Page.ReloadAsync();
        await Expect(Page.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();
        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(1);
        await Expect(Page.Locator("app-canvas-shape").First).ToContainTextAsync("Baseline Node");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task NotificationShare_DeepLinksDirectlyToBoardRoute()
    {
        var boardTitle = $"M1 Notify {Guid.NewGuid():N}"[..16];
        await RegisterAndLoginAsync();
        var boardId = await CreateBoardAsync(Page, boardTitle);

        var (_, recipientPage) = await CreateIsolatedPageAsync("recipient");
        var (recipientUsername, _) = await RegisterAndLoginOnPageAsync(recipientPage);

        await ShareBoardAsync(Page, recipientUsername, "Viewer");

        await recipientPage.ReloadAsync();
        await Expect(recipientPage.GetByTestId("notification-unread-badge")).ToBeVisibleAsync();
        await recipientPage.GetByTestId("notification-bell-btn").ClickAsync();

        var shareNotif = recipientPage
            .GetByTestId("notification-feed-item")
            .Filter(new() { HasText = boardTitle });
        await Expect(shareNotif).ToBeVisibleAsync();
        await shareNotif.ClickAsync();

        await Expect(recipientPage)
            .ToHaveURLAsync(new Regex($".*/board/{boardId}$"), new() { Timeout = 10000 });
        await Expect(recipientPage.Locator(".board-header")).ToContainTextAsync(boardTitle);
    }
}

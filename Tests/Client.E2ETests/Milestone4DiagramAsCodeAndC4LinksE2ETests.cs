using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Milestone4DiagramAsCodeAndC4LinksE2ETests : E2ETestBase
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

    private async Task AddFrameViaNavigatorAsync(string presetName)
    {
        await Page.Locator(".frames-navigator-sidebar button[aria-label='Add Frame']").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = presetName }).ClickAsync();
        await Expect(Page.Locator(".cdk-overlay-backdrop")).ToHaveCountAsync(0);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task MermaidDrawer_BidirectionalSyncAndPasteAutoDetect()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M4 Mermaid {Guid.NewGuid():N}"[..16]);

        // 1. Open Mermaid drawer and apply a 3-node flowchart
        await Page.Locator("[data-testid='toggle-mermaid-drawer-btn']").ClickAsync();
        var textarea = Page.Locator("[data-testid='mermaid-code-textarea']");
        await Expect(textarea).ToBeVisibleAsync();

        await textarea.FillAsync(
            "flowchart LR\n  gw([\"Gateway\"]) --> api[\"Orders API\"]\n  api --> db[(\"Orders DB\")]"
        );
        await Page.Locator("[data-testid='mermaid-apply-btn']").ClickAsync();

        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(3);
        await Expect(Page.Locator(".connection-group")).ToHaveCountAsync(2);

        // 2. Close drawer and paste a 2-node Mermaid snippet onto the canvas
        await Page.Locator("button[aria-label='Close Mermaid drawer']").ClickAsync();
        await Expect(textarea).ToHaveCountAsync(0);

        await Page.EvaluateAsync(
            @"() => {
                (document.activeElement)?.blur?.();
                const dt = new DataTransfer();
                dt.setData('text/plain', 'flowchart TD\n  cache[Redis] --> worker[Worker]');
                const target = document.querySelector('.canvas-viewport-area');
                target.dispatchEvent(new ClipboardEvent('paste', { clipboardData: dt, bubbles: true, cancelable: true }));
            }"
        );

        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(5);

        // 3. Re-open Mermaid drawer and verify live exported Mermaid reflects canvas
        await Page.Locator("[data-testid='toggle-mermaid-drawer-btn']").ClickAsync();
        await Expect(textarea).ToBeVisibleAsync();
        await Expect(textarea).ToHaveValueAsync(new Regex("flowchart", RegexOptions.IgnoreCase));
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task ImportDiagramDialog_SqlErdAndDockerComposeArchitecture()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M4 Import {Guid.NewGuid():N}"[..16]);

        // 1. Import SQL DDL -> ER tables with crow's-foot FK relationship
        await Page.Locator("[data-testid='board-import-menu-btn']").ClickAsync();
        await Page.Locator("[data-testid='open-import-diagram-btn']").ClickAsync();
        await Expect(Page.Locator("app-import-diagram-dialog")).ToBeVisibleAsync();

        await Page.Locator("[data-testid='import-tab-sql']").ClickAsync();
        await Page.Locator("[data-testid='import-sql-textarea']")
            .FillAsync(
                """
                CREATE TABLE users (
                    id uuid PRIMARY KEY,
                    email varchar(255) UNIQUE NOT NULL
                );
                CREATE TABLE orders (
                    id uuid PRIMARY KEY,
                    user_id uuid NOT NULL REFERENCES users(id)
                );
                """
            );
        await Page.Locator("[data-testid='import-submit-btn']").ClickAsync();
        await Expect(Page.Locator("app-import-diagram-dialog")).ToHaveCountAsync(0);

        await Expect(Page.Locator(".er-table-container")).ToHaveCountAsync(2);
        await Expect(Page.Locator(".connection-label-text", new() { HasText = "user_id" }))
            .ToBeVisibleAsync();

        // 2. Replace board with docker-compose architecture diagram
        await Page.Locator("[data-testid='board-import-menu-btn']").ClickAsync();
        await Page.Locator("[data-testid='open-import-diagram-btn']").ClickAsync();
        await Expect(Page.Locator("app-import-diagram-dialog")).ToBeVisibleAsync();

        await Page.Locator("[data-testid='import-tab-architecture']").ClickAsync();
        await Page.Locator("[data-testid='import-arch-textarea']")
            .FillAsync(
                """
                services:
                  nginx:
                    image: nginx:alpine
                    depends_on:
                      - api
                  api:
                    build: ./api
                    depends_on:
                      - postgres
                  postgres:
                    image: postgres:16
                """
            );
        await Page.Locator("[data-testid='import-replace-checkbox'] input").CheckAsync();
        await Page.Locator("[data-testid='import-submit-btn']").ClickAsync();
        await Expect(Page.Locator("app-import-diagram-dialog")).ToHaveCountAsync(0);

        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(6);
        await Expect(Page.Locator(".frame-header-tab", new() { HasText = "Edge & Ingress" }))
            .ToBeVisibleAsync();
        await Expect(Page.Locator(".frame-header-tab", new() { HasText = "Application Services" }))
            .ToBeVisibleAsync();
        await Expect(Page.Locator(".frame-header-tab", new() { HasText = "Data & Messaging" }))
            .ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task C4DrillDownLinks_CrossBoardFrameNavigationAndUrlValidation()
    {
        await RegisterAndLoginAsync();

        // 1. Create child board with a frame and capture its board ID + frame ID
        var childName = $"C4 Child {Guid.NewGuid():N}"[..16];
        await CreateBoardAsync(childName);
        var childBoardId = Page.Url.Split("/board/").Last().Split('?')[0];

        await Page.Locator(".board-header button[aria-label='Frames and Pages']").ClickAsync();
        await Expect(Page.Locator(".frames-navigator-sidebar")).ToBeVisibleAsync();
        await AddFrameViaNavigatorAsync("Custom Frame");
        var childFrameId = await Page.Locator("app-canvas-shape")
            .First.GetAttributeAsync("data-shape-id");
        Assert.IsFalse(string.IsNullOrWhiteSpace(childFrameId));

        // 2. Navigate to dashboard and create parent board with a rectangle
        await Page.Locator(".board-header button[aria-label='Back to Dashboard']").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/dashboard$"));
        await CreateBoardAsync($"C4 Parent {Guid.NewGuid():N}"[..16]);

        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(200, 220);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(360, 300, new() { Steps = 5 });
        await Page.Mouse.UpAsync();

        var parentShape = Page.Locator("app-canvas-shape").First;
        await parentShape.Locator(".shape-container").ClickAsync();
        await Expect(Page.Locator(".selection-tools-dock")).ToBeVisibleAsync();

        // 3. Open Shape Link Dialog, verify javascript: URL validation, then link child board + frame
        await Page.Locator("[data-testid='shape-link-btn']").ClickAsync();
        var linkDialog = Page.Locator("app-shape-link-dialog");
        await Expect(linkDialog).ToBeVisibleAsync();

        var urlInput = linkDialog.Locator("[data-testid='shape-link-url-input']");
        await urlInput.FillAsync("javascript:alert(1)");
        await Expect(linkDialog.Locator("[data-testid='shape-link-url-error']")).ToBeVisibleAsync();
        await Expect(linkDialog.Locator("[data-testid='save-shape-link-btn']")).ToBeDisabledAsync();

        await urlInput.FillAsync("");
        await linkDialog.Locator("[data-testid='shape-link-board-select']").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = childName }).ClickAsync();
        await linkDialog.Locator("[data-testid='shape-link-frame-input']").FillAsync(childFrameId!);
        await linkDialog.Locator("[data-testid='save-shape-link-btn']").ClickAsync();
        await Expect(linkDialog).ToHaveCountAsync(0);

        // 4. Click C4 link badge on shape -> navigates to child board & frame query param
        var badge = parentShape.Locator("[data-testid='shape-link-badge']");
        await Expect(badge).ToBeVisibleAsync();
        await badge.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex($".*/board/{Regex.Escape(childBoardId)}.*"));
        await Expect(Page.Locator(".board-name")).ToHaveTextAsync(childName);
        await Expect(Page.Locator($"app-canvas-shape[data-shape-id='{childFrameId}']"))
            .ToBeVisibleAsync();
    }
}

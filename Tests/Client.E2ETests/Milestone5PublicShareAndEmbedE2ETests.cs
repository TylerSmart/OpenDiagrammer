using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Milestone5PublicShareAndEmbedE2ETests : E2ETestBase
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

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task PublicShareLink_CreateViewAnonymouslyFetchSvgAndRevoke()
    {
        await RegisterAndLoginAsync();
        var boardName = $"M5 Share {Guid.NewGuid():N}"[..16];
        await CreateBoardAsync(boardName);

        // Draw a labeled rectangle and wait for autosave
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(200, 220);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(380, 310, new() { Steps = 5 });
        await Page.Mouse.UpAsync();

        var shape = Page.Locator("app-canvas-shape").First;
        await shape.DblClickAsync();
        var editor = Page.Locator(".shape-rich-text-editor");
        await Expect(editor).ToBeVisibleAsync();
        await editor.FillAsync("Public API Node");
        await editor.PressAsync("Escape");
        await Expect(editor).ToHaveCountAsync(0);
        await Expect(Page.Locator(".save-status-indicator.status-saved")).ToBeVisibleAsync();

        // Open Manage Members -> Public Links & Embed tab -> create link
        await Page.Locator("button[aria-label='Manage board members']").ClickAsync();
        var membersDialog = Page.GetByTestId("board-members-dialog");
        await Expect(membersDialog).ToBeVisibleAsync();

        await membersDialog.Locator("[data-testid='share-links-tab']").ClickAsync();
        await membersDialog
            .Locator("[data-testid='share-link-label-input']")
            .FillAsync("Docs Public Link");
        await membersDialog.Locator("[data-testid='create-share-link-btn']").ClickAsync();

        var card = membersDialog.Locator("[data-testid='share-link-card']").First;
        await Expect(card).ToBeVisibleAsync();
        var shareUrl = (await card.Locator(".snippet-code").First.TextContentAsync())?.Trim() ?? "";
        StringAssert.Contains(shareUrl, "/share/");
        var token = shareUrl.Split("/share/").Last().Trim();
        Assert.IsFalse(string.IsNullOrWhiteSpace(token));

        // Open a brand-new unauthenticated browser context
        await using var anonContext = await Browser.NewContextAsync();
        var anonPage = await anonContext.NewPageAsync();
        anonPage.SetDefaultTimeout(10000);

        await anonPage.GotoAsync($"{AssemblyInitializer.ServerUrl}/share/{token}");
        await Expect(anonPage.Locator("[data-testid='public-share-title']"))
            .ToHaveTextAsync(boardName);
        await Expect(anonPage.Locator("app-canvas-shape")).ToContainTextAsync(["Public API Node"]);
        await Expect(anonPage.Locator(".canvas-tools-dock")).ToHaveCountAsync(0);

        // Fetch SVG and PNG anonymously + verify 304 ETag
        var apiReq = await anonContext.APIRequest.GetAsync(
            $"{AssemblyInitializer.ServerUrl}/api/public/share/{token}/svg"
        );
        Assert.AreEqual(200, apiReq.Status);
        var svgBody = await apiReq.TextAsync();
        StringAssert.Contains(svgBody, "Public API Node");
        var etag = apiReq.Headers["etag"];
        Assert.IsFalse(string.IsNullOrWhiteSpace(etag));

        var notModifiedReq = await anonContext.APIRequest.GetAsync(
            $"{AssemblyInitializer.ServerUrl}/api/public/share/{token}/svg",
            new() { Headers = new Dictionary<string, string> { ["If-None-Match"] = etag } }
        );
        Assert.AreEqual(304, notModifiedReq.Status);

        var pngReq = await anonContext.APIRequest.GetAsync(
            $"{AssemblyInitializer.ServerUrl}/api/public/share/{token}/png"
        );
        Assert.AreEqual(200, pngReq.Status);
        var pngBytes = await pngReq.BodyAsync();
        Assert.IsGreaterThan(8, pngBytes.Length);
        Assert.AreEqual(0x89, pngBytes[0]);
        Assert.AreEqual((byte)'P', pngBytes[1]);
        Assert.AreEqual((byte)'N', pngBytes[2]);
        Assert.AreEqual((byte)'G', pngBytes[3]);

        // Verify /embed/{token} hides header and shows watermark
        await anonPage.GotoAsync($"{AssemblyInitializer.ServerUrl}/embed/{token}");
        await Expect(anonPage.Locator("[data-testid='public-share-header']")).ToHaveCountAsync(0);
        await Expect(anonPage.Locator("[data-testid='embed-watermark']")).ToBeVisibleAsync();
        await Expect(anonPage.Locator("app-canvas-shape")).ToContainTextAsync(["Public API Node"]);

        // Revoke link and confirm anonymous access now returns 404 / error state
        await card.Locator("[data-testid='revoke-share-link-btn']").ClickAsync();
        await Expect(card).ToContainTextAsync("Revoked");

        await anonPage.GotoAsync($"{AssemblyInitializer.ServerUrl}/share/{token}");
        await Expect(anonPage.Locator("[data-testid='public-share-error']")).ToBeVisibleAsync();

        var revokedSvg = await anonContext.APIRequest.GetAsync(
            $"{AssemblyInitializer.ServerUrl}/api/public/share/{token}/svg"
        );
        Assert.AreEqual(404, revokedSvg.Status);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task PublicShareLink_EmbedDisabledAndMobile360NoOverflow()
    {
        await RegisterAndLoginAsync();
        var boardName = $"M5 NoEmbed {Guid.NewGuid():N}"[..16];
        await CreateBoardAsync(boardName);

        await Page.Locator("button[aria-label='Manage board members']").ClickAsync();
        var membersDialog = Page.GetByTestId("board-members-dialog");
        await Expect(membersDialog).ToBeVisibleAsync();

        await membersDialog.Locator("[data-testid='share-links-tab']").ClickAsync();
        await membersDialog
            .Locator("[data-testid='share-link-embed-checkbox'] input")
            .UncheckAsync();
        await membersDialog.Locator("[data-testid='create-share-link-btn']").ClickAsync();

        var card = membersDialog.Locator("[data-testid='share-link-card']").First;
        await Expect(card).ToBeVisibleAsync();
        await Expect(card).ToContainTextAsync("Embed Off");

        var shareUrl = (await card.Locator(".snippet-code").First.TextContentAsync())?.Trim() ?? "";
        var token = shareUrl.Split("/share/").Last().Trim();

        // Mobile 360px overflow check on Public Links & Embed tab
        await Page.SetViewportSizeAsync(360, 800);
        await AssertNoHorizontalOverflowAsync("Public Links & Embed tab at 360px");

        // Verify /embed shows disabled notice while /share works
        await using var anonContext = await Browser.NewContextAsync();
        var anonPage = await anonContext.NewPageAsync();
        anonPage.SetDefaultTimeout(10000);

        await anonPage.GotoAsync($"{AssemblyInitializer.ServerUrl}/embed/{token}");
        await Expect(anonPage.Locator("[data-testid='embed-disabled-notice']")).ToBeVisibleAsync();

        await anonPage.GotoAsync($"{AssemblyInitializer.ServerUrl}/share/{token}");
        await Expect(anonPage.Locator("[data-testid='public-share-title']"))
            .ToHaveTextAsync(boardName);
    }

    private async Task AssertNoHorizontalOverflowAsync(string context)
    {
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, $"Horizontal overflow detected on {context}.");
    }
}

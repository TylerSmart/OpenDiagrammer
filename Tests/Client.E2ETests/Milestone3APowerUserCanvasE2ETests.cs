using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Milestone3APowerUserCanvasE2ETests : E2ETestBase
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
    public async Task GranularShapeStyling_AppliesTransparentFillBorderStyleAndTextColor()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M3A Style {Guid.NewGuid():N}"[..16]);

        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(260, 240);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(420, 340, new() { Steps = 6 });
        await Page.Mouse.UpAsync();

        var shape = Page.Locator("app-canvas-shape").First;
        await Expect(shape).ToBeVisibleAsync();

        // Double click to add text so text color can be verified visually & in DOM
        await shape.DblClickAsync();
        var editor = Page.Locator(".shape-rich-text-editor");
        await Expect(editor).ToBeVisibleAsync();
        await editor.PressSequentiallyAsync("Styled Node");
        await Page.Mouse.ClickAsync(820, 520);
        await Expect(editor).ToHaveCountAsync(0);

        await shape.ClickAsync();
        var dock = Page.Locator(".selection-tools-dock");
        await Expect(dock).ToBeVisibleAsync();

        // Transparent fill
        await dock.Locator("button[aria-label='Change shape color']").ClickAsync();
        await Page.Locator("button[aria-label='Set fill transparent']").ClickAsync();
        await Expect(shape.Locator("svg.shape-svg rect"))
            .ToHaveAttributeAsync("fill", "transparent");

        // Border width 4px + dashed style
        await dock.Locator("button[aria-label='Border style']").ClickAsync();
        await Page.Locator("button[aria-label='Border width 4px']").ClickAsync();
        await dock.Locator("button[aria-label='Border style']").ClickAsync();
        await Page.Locator("button[aria-label='Border style dashed']").ClickAsync();

        await Expect(shape.Locator("svg.shape-svg rect")).ToHaveAttributeAsync("stroke-width", "4");
        await Expect(shape.Locator("svg.shape-svg rect"))
            .ToHaveAttributeAsync("stroke-dasharray", "6,4");

        // Text color Red
        await dock.Locator("button[aria-label='Text color']").ClickAsync();
        await Page.Locator("button[aria-label='Set text color Red']").ClickAsync();
        var overlayStyle = await shape.Locator(".shape-text-overlay").GetAttributeAsync("style");
        Assert.IsNotNull(overlayStyle);
        StringAssert.Contains(overlayStyle, "--canvas-color-red-stroke");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task UmlErdMarkersAndErTable_RendersCustomMarkersAndEntityRows()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M3A ERD {Guid.NewGuid():N}"[..16]);

        // Create ER Table from catalog
        await Page.Locator(".canvas-tools-dock button[aria-label='Shapes Catalog']").ClickAsync();
        await Page.Locator("button[aria-label='ER Table']").ClickAsync();
        await Expect(Page.Locator(".cdk-overlay-backdrop")).ToHaveCountAsync(0);
        await Page.Mouse.ClickAsync(260, 280);

        var erShape = Page.Locator("app-canvas-shape").First;
        await Expect(erShape.Locator(".er-table-container")).ToBeVisibleAsync();
        await Expect(erShape.Locator(".er-table-row")).ToHaveCountAsync(3);
        await Expect(erShape.Locator(".er-key-badge", new() { HasText = "PK" })).ToBeVisibleAsync();

        await Page.Keyboard.PressAsync("Escape");

        // Create second rectangle
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(560, 240);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(680, 320, new() { Steps = 5 });
        await Page.Mouse.UpAsync();
        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(2);

        await Page.Keyboard.PressAsync("Escape");

        var box1 = await Page.Locator("app-canvas-shape")
            .Nth(0)
            .Locator(".shape-container")
            .BoundingBoxAsync();
        var box2 = await Page.Locator("app-canvas-shape")
            .Nth(1)
            .Locator(".shape-container")
            .BoundingBoxAsync();
        Assert.IsNotNull(box1);
        Assert.IsNotNull(box2);

        // Connect box1 -> box2
        await Page.Locator(".canvas-tools-dock button[aria-label='Connection Tool']").ClickAsync();
        await Page.Mouse.MoveAsync(box1.X + box1.Width + 8f, box1.Y + box1.Height / 2f);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(box2.X - 8f, box2.Y + box2.Height / 2f, new() { Steps = 6 });
        await Page.Mouse.UpAsync();

        var connPath = Page.Locator("svg.canvas-connections-layer path.connection-path").First;
        await Expect(connPath).ToBeAttachedAsync();

        var connDock = Page.Locator(".connection-tools-dock");
        await Expect(connDock).ToBeVisibleAsync();

        // Apply UML aggregation start marker + ERD crow-many end marker + swap
        await connDock.Locator("button[aria-label='Start marker']").ClickAsync();
        await Page.Locator("button[aria-label='Start marker Aggregation (Hollow Diamond)']")
            .ClickAsync();

        await connDock.Locator("button[aria-label='End marker']").ClickAsync();
        await Page.Locator("button[aria-label='End marker Many (<)']").ClickAsync();

        await Expect(connPath).ToHaveAttributeAsync("marker-start", "url(#marker-hollow-diamond)");
        await Expect(connPath).ToHaveAttributeAsync("marker-end", "url(#marker-crow-many)");

        await connDock.Locator("button[aria-label='Swap markers']").ClickAsync();
        await Expect(connPath).ToHaveAttributeAsync("marker-start", "url(#marker-crow-many)");
        await Expect(connPath).ToHaveAttributeAsync("marker-end", "url(#marker-hollow-diamond)");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task PowerUserSelection_LocksShapesMultiResizesMatchesSizeAndOpensContextMenu()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M3A Power {Guid.NewGuid():N}"[..16]);

        // Shape 1: smaller (140x80)
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(160, 220);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(300, 300, new() { Steps = 5 });
        await Page.Mouse.UpAsync();

        // Deselect shape 1 before drawing shape 2 so its selection toolbar never intercepts
        await Page.Keyboard.PressAsync("Escape");

        // Shape 2: larger (220x140)
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(420, 300);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(640, 440, new() { Steps = 5 });
        await Page.Mouse.UpAsync();

        var shape1 = Page.Locator("app-canvas-shape").Nth(0).Locator(".shape-container");
        var shape2 = Page.Locator("app-canvas-shape").Nth(1).Locator(".shape-container");
        var beforeLockBox = await shape2.BoundingBoxAsync();
        Assert.IsNotNull(beforeLockBox);

        // Lock shape2 with Ctrl+Shift+L
        await Page.Keyboard.PressAsync("Control+Shift+L");
        await Expect(Page.Locator(".selection-tools-dock button[aria-label='Unlock selection']"))
            .ToBeVisibleAsync();

        // Attempt drag on locked shape2 -> must stay put
        await Page.Mouse.MoveAsync(
            beforeLockBox.X + beforeLockBox.Width / 2f,
            beforeLockBox.Y + beforeLockBox.Height / 2f
        );
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(
            beforeLockBox.X + 120f,
            beforeLockBox.Y + 80f,
            new() { Steps = 5 }
        );
        await Page.Mouse.UpAsync();
        var afterAttemptBox = await shape2.BoundingBoxAsync();
        Assert.IsNotNull(afterAttemptBox);
        Assert.IsLessThanOrEqualTo(
            2.0,
            Math.Abs(afterAttemptBox.X - beforeLockBox.X),
            $"Locked shape moved horizontally from {beforeLockBox.X} to {afterAttemptBox.X}"
        );

        // Unlock shape2, select all, Match Width
        await Page.Keyboard.PressAsync("Control+Shift+L");
        await Page.Keyboard.PressAsync("Control+a");
        var matchWidthBtn = Page.Locator(".selection-tools-dock button[aria-label='Match width']");
        await Expect(matchWidthBtn).ToBeVisibleAsync();
        await matchWidthBtn.ClickAsync();

        var box1Matched = await shape1.BoundingBoxAsync();
        var box2Matched = await shape2.BoundingBoxAsync();
        Assert.IsNotNull(box1Matched);
        Assert.IsNotNull(box2Matched);
        Assert.IsLessThanOrEqualTo(
            2.0,
            Math.Abs(box1Matched.Width - box2Matched.Width),
            $"Expected matched widths, got {box1Matched.Width} vs {box2Matched.Width}"
        );

        // Multi-select resize from bottom-right handle
        var seHandle = Page.Locator(".selection-box .resize-handle.handle-se");
        await Expect(seHandle).ToBeVisibleAsync();
        var seBox = await seHandle.BoundingBoxAsync();
        Assert.IsNotNull(seBox);
        await Page.Mouse.MoveAsync(seBox.X + seBox.Width / 2f, seBox.Y + seBox.Height / 2f);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(seBox.X + 80f, seBox.Y + 60f, new() { Steps = 6 });
        await Page.Mouse.UpAsync();

        var box1Scaled = await shape1.BoundingBoxAsync();
        Assert.IsNotNull(box1Scaled);
        Assert.IsGreaterThan(box1Matched.Width + 15, box1Scaled.Width);

        // Right-click empty canvas -> Context menu -> Add Rectangle Here
        await Page.Mouse.ClickAsync(860, 220, new() { Button = MouseButton.Right });
        var ctxMenu = Page.Locator(".canvas-context-menu");
        await Expect(ctxMenu).ToBeVisibleAsync();
        await ctxMenu
            .Locator("button[role='menuitem']", new() { HasText = "Add Rectangle Here" })
            .ClickAsync();
        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(3);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task ImageAndSvgPaste_InsertsSanitizedImageShapeWithoutScripts()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M3A Image {Guid.NewGuid():N}"[..16]);

        const string dirtySvg =
            "<svg width=\"180\" height=\"120\" xmlns=\"http://www.w3.org/2000/svg\"><script>window.__xss = 1;</script><circle cx=\"60\" cy=\"60\" r=\"40\" fill=\"#2563eb\" /></svg>";

        await Page.EvaluateAsync(
            @"(svgText) => {
                const target = document.querySelector('app-canvas');
                const dt = new DataTransfer();
                dt.setData('text/plain', svgText);
                const ev = new ClipboardEvent('paste', { bubbles: true, cancelable: true, clipboardData: dt });
                target.dispatchEvent(ev);
            }",
            dirtySvg
        );

        var imgElement = Page.Locator("app-canvas-shape .shape-image-element").First;
        await Expect(imgElement).ToBeVisibleAsync();

        var src = await imgElement.GetAttributeAsync("src");
        Assert.IsNotNull(src);
        Assert.StartsWith("data:image/svg+xml;base64,", src);

        var decoded = Encoding.UTF8.GetString(
            Convert.FromBase64String(src["data:image/svg+xml;base64,".Length..])
        );
        Assert.IsFalse(decoded.Contains("<script", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(decoded, "<circle");

        var hasXssGlobal = await Page.EvaluateAsync<bool>("() => Boolean(window.__xss)");
        Assert.IsFalse(hasXssGlobal);
    }
}

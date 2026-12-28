using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Milestone2CanvasErgonomicsE2ETests : E2ETestBase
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
    public async Task FrameUxAndDragToSize_HidesFrameFormattingAndPlacesShapesInsideFrame()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M2 Frame UX {Guid.NewGuid():N}"[..16]);

        // Drag-to-size a custom frame
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Frame']").ClickAsync();
        await Page.Mouse.MoveAsync(200, 140);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(720, 520, new() { Steps = 8 });
        await Page.Mouse.UpAsync();

        var shapes = Page.Locator("app-canvas-shape");
        await Expect(shapes).ToHaveCountAsync(1);

        var frameContainer = shapes.First.Locator(".shape-container");
        var frameBox = await frameContainer.BoundingBoxAsync();
        Assert.IsNotNull(frameBox);
        Assert.IsGreaterThan(
            380,
            frameBox.Width,
            $"Expected drag-sized frame width > 380, got {frameBox.Width}"
        );
        Assert.IsGreaterThan(
            280,
            frameBox.Height,
            $"Expected drag-sized frame height > 280, got {frameBox.Height}"
        );

        // Frame selection toolbar hides inapplicable B/I/U controls and clears .frame-title-text
        var selectionDock = Page.Locator(".selection-tools-dock");
        await Expect(selectionDock).ToBeVisibleAsync();
        await Expect(selectionDock.Locator("button[aria-label='Bold text']")).ToHaveCountAsync(0);
        await Expect(selectionDock.Locator("button[aria-label='Italic text']")).ToHaveCountAsync(0);
        await Expect(selectionDock.Locator("button[aria-label='Underline text']"))
            .ToHaveCountAsync(0);

        var dockBox = await selectionDock.BoundingBoxAsync();
        var titleBox = await Page.Locator(".frame-title-text").First.BoundingBoxAsync();
        Assert.IsNotNull(dockBox);
        Assert.IsNotNull(titleBox);
        var clearAboveTitle = dockBox.Y + dockBox.Height <= titleBox.Y + 1;
        var flippedBelowFrame = dockBox.Y >= frameBox.Y + frameBox.Height - 1;
        Assert.IsTrue(
            clearAboveTitle || flippedBelowFrame,
            $"Selection dock ({dockBox.Y}..{dockBox.Y + dockBox.Height}) should clear frame title ({titleBox.Y}) or flip below frame ({frameBox.Y + frameBox.Height})."
        );

        // Single-click inside the Frame with Add Rectangle places a shape inside it
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.ClickAsync(340, 290);
        await Expect(shapes).ToHaveCountAsync(2);

        // Drag-to-size a rounded rectangle inside the Frame
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rounded Rectangle']")
            .ClickAsync();
        await Page.Mouse.MoveAsync(480, 240);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(660, 400, new() { Steps = 6 });
        await Page.Mouse.UpAsync();
        await Expect(shapes).ToHaveCountAsync(3);

        var draggedBox = await shapes.Last.Locator(".shape-container").BoundingBoxAsync();
        Assert.IsNotNull(draggedBox);
        Assert.IsGreaterThan(140, draggedBox.Width);
        Assert.IsGreaterThan(110, draggedBox.Height);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task TextToolAndAutoGrowTextBlock_CreatesAndExpandsHeightWithContent()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M2 TextBlock {Guid.NewGuid():N}"[..16]);

        await Page.Locator(".canvas-tools-dock button[aria-label='Add Text']").ClickAsync();
        await Page.Mouse.ClickAsync(380, 220);

        var textShape = Page.Locator("app-canvas-shape").First;
        await Expect(textShape).ToBeVisibleAsync();

        var editor = Page.Locator(".shape-rich-text-editor");
        await Expect(editor).ToBeVisibleAsync();

        var container = textShape.Locator(".shape-container");
        var initialBox = await container.BoundingBoxAsync();
        Assert.IsNotNull(initialBox);

        await editor.PressAsync("Control+a");
        await editor.PressSequentiallyAsync("Heading Line");
        await editor.PressAsync("Shift+Enter");
        await editor.PressSequentiallyAsync("Second Detail");
        await editor.PressAsync("Shift+Enter");
        await editor.PressSequentiallyAsync("Third Detail");
        await editor.PressAsync("Shift+Enter");
        await editor.PressSequentiallyAsync("Fourth Detail");

        await Page.Mouse.ClickAsync(920, 560);
        await Expect(editor).ToHaveCountAsync(0);

        var grownBox = await container.BoundingBoxAsync();
        Assert.IsNotNull(grownBox);
        Assert.IsGreaterThan(
            initialBox.Height + 20,
            grownBox.Height,
            $"Expected text-block height to auto-grow above {initialBox.Height}, got {grownBox.Height}."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task ConnectorToolbar_SnapsNearAnchorsChangesStrokeWidthAndDeletes()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M2 Connect {Guid.NewGuid():N}"[..16]);

        // Create two separated rectangles with known coordinates
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(180, 240);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(300, 320, new() { Steps = 5 });
        await Page.Mouse.UpAsync();

        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(480, 240);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(600, 320, new() { Steps = 5 });
        await Page.Mouse.UpAsync();

        await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(2);

        // Deselect shapes so hover anchors don't mask snapping behavior
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.Locator(".selection-tools-dock")).ToHaveCountAsync(0);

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

        await Page.Locator(".canvas-tools-dock button[aria-label='Connection Tool']").ClickAsync();

        // Hover near box1 right anchor (within 14px) and verify snap indicator appears
        var nearRight1X = box1.X + box1.Width + 12f;
        var midRight1Y = box1.Y + box1.Height / 2f;
        await Page.Mouse.MoveAsync(nearRight1X, midRight1Y);
        await Expect(Page.Locator(".connection-snap-indicator")).ToBeVisibleAsync();

        // Drag to near box2 left anchor (within 14px)
        var nearLeft2X = box2.X - 12f;
        var midLeft2Y = box2.Y + box2.Height / 2f;
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(nearLeft2X, midLeft2Y, new() { Steps = 6 });
        await Page.Mouse.UpAsync();

        var conns = Page.Locator("svg.canvas-connections-layer g.connection-group");
        await Expect(conns).ToHaveCountAsync(1);

        // Select connection by clicking midpoint
        var midX = (box1.X + box1.Width + box2.X) / 2f;
        var midY = (midRight1Y + midLeft2Y) / 2f;
        await Page.Mouse.ClickAsync(midX, midY);

        var connDock = Page.Locator(".connection-tools-dock");
        await Expect(connDock).ToBeVisibleAsync();

        // Change stroke width to 4px
        await connDock.Locator("button[aria-label='Line thickness']").ClickAsync();
        await Page.Locator("button[aria-label='Line width 4px']").ClickAsync();
        await Expect(Page.Locator("svg.canvas-connections-layer path.connection-path").First)
            .ToHaveAttributeAsync("stroke-width", "4");

        // Delete connector via toolbar Delete button
        await connDock.Locator("button[aria-label='Delete connection']").ClickAsync();
        await Expect(conns).ToHaveCountAsync(0);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task DarkModeSnackbar_RendersDarkSurfaceContrast()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M2 Dark Snack {Guid.NewGuid():N}"[..16]);

        // Switch theme to Dark via board header theme menu
        await Page.Locator("button[aria-label*='Theme:']").ClickAsync();
        await Page.Locator("button[mat-menu-item]", new() { HasText = "Dark" }).ClickAsync();
        await Expect(Page.Locator("html[data-theme='dark']")).ToHaveCountAsync(1);

        // Trigger a Material snackbar via Start Think Mode -> End Think Mode
        await Page.Locator("button[aria-label='Start Think Mode']").ClickAsync();
        var thinkDialog = Page.Locator("app-think-mode-dialog");
        await Expect(thinkDialog).ToBeVisibleAsync();
        await thinkDialog.Locator("button", new() { HasText = "Start Think Mode" }).ClickAsync();
        await Expect(thinkDialog).ToHaveCountAsync(0);

        await Page.Locator(".end-think-mode-btn").ClickAsync();
        var snackSurface = Page.Locator(".cdk-overlay-container .mat-mdc-snack-bar-container")
            .Filter(new() { HasText = "Think Mode ended" })
            .Locator(".mat-mdc-snackbar-surface");
        await Expect(snackSurface).ToBeVisibleAsync();

        var bgColor = await snackSurface.EvaluateAsync<string>(
            "el => getComputedStyle(el).backgroundColor"
        );
        var match = Regex.Match(bgColor, @"rgba?\(\s*(\d+),\s*(\d+),\s*(\d+)");
        Assert.IsTrue(match.Success, $"Expected rgb(...) snackbar background, got {bgColor}");
        var r = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var g = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var b = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        Assert.IsLessThan(
            110,
            (r + g + b) / 3,
            $"Expected dark-mode snackbar surface (avg < 110), got {bgColor}"
        );
    }
}

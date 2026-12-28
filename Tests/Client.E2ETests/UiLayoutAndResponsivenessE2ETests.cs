using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class UiLayoutAndResponsivenessE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task DashboardAndBoard_DesktopAndMobile_RenderWithCompactButtonsAndRedDestructiveActions()
    {
        await RegisterAndLoginAsync();

        // Create a board to enter Board View
        await Page.Locator("button", new() { HasText = "New Board" }).ClickAsync();
        var createDialog = Page.Locator("app-create-board-dialog");
        await Expect(createDialog).ToBeVisibleAsync();

        var boardName = $"UI Check {Guid.NewGuid():N}"[..18];
        await createDialog.Locator("input[formcontrolname='name']").FillAsync(boardName);
        await createDialog.Locator("button", new() { HasText = "Create Board" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/board/.*"), new() { Timeout = 10000 });

        // Verify compact canvas tool buttons (not blown out to 44px)
        var toolBtnBox = await Page.Locator(".canvas-tools-dock .tool-btn")
            .First.BoundingBoxAsync();
        Assert.IsNotNull(toolBtnBox, "Canvas tools dock button should have a bounding box.");
        Assert.IsLessThanOrEqualTo(
            38,
            toolBtnBox.Height,
            $"Expected compact tool button <= 38px tall, found {toolBtnBox.Height}px."
        );

        var diamondBtn = Page.Locator(".canvas-tools-dock button[aria-label='Add Diamond']");
        await AssertButtonCircularAndCenteredAsync(diamondBtn, 1280, "diamond toolbar button");
        var diamondPathBox = await diamondBtn
            .Locator("svg.shape-diamond-svg path")
            .BoundingBoxAsync();
        Assert.IsNotNull(diamondPathBox, "Diamond toolbar SVG path should have a bounding box.");
        Assert.IsGreaterThanOrEqualTo(
            13.5,
            diamondPathBox.Width,
            $"Expected diamond icon width >= 13.5px to match sibling shapes, got {diamondPathBox.Width}px."
        );
        Assert.IsGreaterThanOrEqualTo(
            13.5,
            diamondPathBox.Height,
            $"Expected diamond icon height >= 13.5px to match sibling shapes, got {diamondPathBox.Height}px."
        );

        // Open Board Settings and verify Delete Board button uses red/error color (R > B)
        await Page.Locator("button[aria-label='Board settings']").ClickAsync();
        var settingsDialog = Page.Locator("app-board-settings-dialog");
        await Expect(settingsDialog).ToBeVisibleAsync();

        var deleteBtnBg = await settingsDialog
            .Locator("button", new() { HasText = "Delete Board" })
            .EvaluateAsync<string>("el => getComputedStyle(el).backgroundColor");
        AssertRgbIsRedDominant(deleteBtnBg, "Delete Board");

        await settingsDialog.Locator("button[aria-label='Close dialog']").ClickAsync();
        await Expect(settingsDialog).Not.ToBeVisibleAsync();

        // Start Think Mode and verify End Think Mode button is red (R > B)
        await Page.Locator("button[aria-label='Start Think Mode']").ClickAsync();
        var thinkDialog = Page.Locator("app-think-mode-dialog");
        await Expect(thinkDialog).ToBeVisibleAsync();
        await thinkDialog.Locator("button", new() { HasText = "Start Think Mode" }).ClickAsync();
        await Expect(thinkDialog).Not.ToBeVisibleAsync();

        var endThinkBtn = Page.Locator(".end-think-mode-btn");
        await Expect(endThinkBtn).ToBeVisibleAsync();
        var endThinkBg = await endThinkBtn.EvaluateAsync<string>(
            "el => getComputedStyle(el).backgroundColor"
        );
        AssertRgbIsRedDominant(endThinkBg, "End Think Mode");

        // Verify 360px mobile layout on Board View (zero overflow, Back visible, docks within [0, 360])
        await Page.SetViewportSizeAsync(360, 640);
        await Page.WaitForTimeoutAsync(200);

        var boardOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(boardOverflow, "Horizontal overflow detected on board view at 360x640.");

        var backBtn = Page.Locator("button[aria-label='Back to Dashboard']");
        await Expect(backBtn).ToBeVisibleAsync();
        var backBox = await backBtn.BoundingBoxAsync();
        Assert.IsNotNull(backBox);
        Assert.IsGreaterThan(0, backBox.Width, "Back button must not collapse at 360px.");

        var toolsDockBox = await Page.Locator(".canvas-tools-dock").BoundingBoxAsync();
        Assert.IsNotNull(toolsDockBox);
        Assert.IsGreaterThanOrEqualTo(0, toolsDockBox.X);
        Assert.IsLessThanOrEqualTo(360.5, toolsDockBox.X + toolsDockBox.Width);

        var controlsDockBox = await Page.Locator(".canvas-controls-dock").BoundingBoxAsync();
        Assert.IsNotNull(controlsDockBox);
        Assert.IsGreaterThanOrEqualTo(0, controlsDockBox.X);
        Assert.IsLessThanOrEqualTo(360.5, controlsDockBox.X + controlsDockBox.Width);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task SharedShellDialogsAndCanvasEdgeClamping_MobileTabletDesktop_StayCircularAndInBounds()
    {
        await Page.SetViewportSizeAsync(360, 800);
        await Page.GotoAsync($"{ServerUrl}/login");
        await Expect(Page.Locator(".auth-card")).ToBeVisibleAsync();
        await AssertNoHorizontalOverflowAsync("login at 360x800");
        await AssertButtonCircularAndCenteredAsync(
            Page.Locator("button.theme-toggle-btn"),
            360,
            "login theme toggle"
        );

        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        foreach (var (width, height) in new[] { (360, 800), (1280, 800) })
        {
            await Page.SetViewportSizeAsync(width, height);
            await Page.WaitForTimeoutAsync(150);
            await AssertNoHorizontalOverflowAsync($"dashboard at {width}x{height}");
            await AssertVisibleIconButtonsCircularAsync(
                Page.Locator("app-shell .top-actions button[mat-icon-button]"),
                width,
                $"shell navbar at {width}x{height}"
            );
        }

        await Page.SetViewportSizeAsync(1280, 800);
        await Expect(Page.GetByTestId("global-search-btn")).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Control+k");
        var searchDialog = Page.GetByTestId("global-search-dialog");
        await Expect(searchDialog).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Control+k");
        await Expect(searchDialog).Not.ToBeVisibleAsync();

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(150);

        await Page.Locator("app-shell button.user-profile-btn").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Account Settings" })
            .ClickAsync();
        var accountDialog = Page.Locator("app-account-settings-dialog");
        await Expect(accountDialog).ToBeVisibleAsync();
        await AssertDialogMobileHeaderAndBoundsAsync(accountDialog, 360, "account dialog");
        await accountDialog.Locator("button.close-btn").ClickAsync();
        await Expect(accountDialog).Not.ToBeVisibleAsync();

        await Page.Locator("app-shell button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Customize Theme" })
            .ClickAsync();
        var themeDialog = Page.Locator("app-theme-customizer-dialog");
        await Expect(themeDialog).ToBeVisibleAsync();
        await AssertDialogMobileHeaderAndBoundsAsync(themeDialog, 360, "theme dialog");
        await themeDialog.Locator("button.close-btn").ClickAsync();
        await Expect(themeDialog).Not.ToBeVisibleAsync();

        await Page.Locator("button", new() { HasText = "New Board" }).ClickAsync();
        var createDialog = Page.Locator("app-create-board-dialog");
        await Expect(createDialog).ToBeVisibleAsync();
        await AssertDialogMobileHeaderAndBoundsAsync(createDialog, 360, "create board dialog");

        var boardName = $"Resp {Guid.NewGuid():N}"[..16];
        await createDialog.Locator("input[formcontrolname='name']").FillAsync(boardName);
        await createDialog.Locator("button", new() { HasText = "Create Board" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/board/.*"), new() { Timeout = 10000 });
        await Expect(Page.Locator(".board-header")).ToBeVisibleAsync();

        await Page.Locator("button[aria-label='More board options']").ClickAsync();
        await Page.GetByTestId("mobile-board-search-item").ClickAsync();
        await Expect(Page.GetByTestId("global-search-dialog")).ToBeVisibleAsync();
        await Page.GetByTestId("global-search-input").FillAsync(boardName);
        await Expect(
                Page.GetByTestId("global-search-board-hit").Filter(new() { HasText = boardName })
            )
            .ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.GetByTestId("global-search-dialog")).Not.ToBeVisibleAsync();

        await AssertButtonCircularAndCenteredAsync(
            Page.Locator(".board-header button.user-profile-btn"),
            360,
            "board header profile button"
        );
        await AssertVisibleIconButtonsCircularAsync(
            Page.Locator(".canvas-tools-dock .tool-btn"),
            360,
            "canvas tools dock"
        );

        // Place a rectangle near the left edge of the 360px canvas and assert .selection-tools-dock clamps cleanly
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(16, 260);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(96, 330, new() { Steps = 5 });
        await Page.Mouse.UpAsync();

        var selectionDock = Page.Locator(".selection-tools-dock");
        await Expect(selectionDock).ToBeVisibleAsync();
        var selectionDockBox = await selectionDock.BoundingBoxAsync();
        Assert.IsNotNull(selectionDockBox);
        Assert.IsTrue(
            selectionDockBox.X >= -0.5f && selectionDockBox.X + selectionDockBox.Width <= 360.5f,
            $"Selection tools dock exceeded 360px mobile viewport ({selectionDockBox.X}..{selectionDockBox.X + selectionDockBox.Width})."
        );

        // Tablet 768x1024: verify FramesNavigator sidebar sits cleanly below board header without overlap
        await Page.SetViewportSizeAsync(768, 1024);
        await Page.WaitForTimeoutAsync(200);
        await Page.Locator("button[aria-label='More board options']").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Frames & Pages" })
            .ClickAsync();

        var sidebar = Page.Locator(".frames-navigator-sidebar");
        await Expect(sidebar).ToBeVisibleAsync();
        var headerBox = await Page.Locator(".board-header").BoundingBoxAsync();
        var sidebarBox = await sidebar.BoundingBoxAsync();
        Assert.IsNotNull(headerBox);
        Assert.IsNotNull(sidebarBox);
        Assert.IsTrue(
            sidebarBox.Y >= headerBox.Y + headerBox.Height - 2,
            $"Frames navigator ({sidebarBox.Y}) must not overlap board header bottom ({headerBox.Y + headerBox.Height})."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task MobileBoardTouchGesturesAndPanTool_SingleFingerPanPinchZoomAndHandTool_WorkSmoothlyAt360px()
    {
        await RegisterAndLoginAsync();

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(150);

        await Page.Locator("button", new() { HasText = "New Board" }).ClickAsync();
        var createDialog = Page.Locator("app-create-board-dialog");
        await Expect(createDialog).ToBeVisibleAsync();

        var boardName = $"Touch Pan {Guid.NewGuid():N}"[..18];
        await createDialog.Locator("input[formcontrolname='name']").FillAsync(boardName);
        await createDialog.Locator("button", new() { HasText = "Create Board" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/board/.*"), new() { Timeout = 10000 });

        var panToolBtn = Page.Locator(".canvas-tools-dock button[aria-label='Pan Tool']");
        await Expect(panToolBtn).ToBeVisibleAsync();
        await AssertButtonCircularAndCenteredAsync(panToolBtn, 360, "pan tool button");
        await AssertVisibleIconButtonsCircularAsync(
            Page.Locator(".canvas-tools-dock .tool-btn"),
            360,
            "mobile canvas tools dock with pan tool"
        );
        await AssertNoHorizontalOverflowAsync("mobile board with pan tool at 360x800");

        // Stamp a rectangle at viewport center via Add Rectangle double-click
        var addRectBtn = Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']");
        await addRectBtn.ClickAsync();
        await addRectBtn.ClickAsync();

        var shapeLocator = Page.Locator("app-canvas-shape .shape-container").First;
        await Expect(shapeLocator).ToBeVisibleAsync();

        // 1. Single-finger touch swipe on empty canvas in Select mode should pan the board (no marquee)
        var initialTransform = await GetCanvasTransformAsync();
        await Page.EvaluateAsync(
            @"() => {
                const canvas = document.querySelector('app-canvas');
                const viewport = document.querySelector('.canvas-viewport-area');
                if (!canvas || !viewport) throw new Error('Missing canvas');
                const rect = canvas.getBoundingClientRect();
                const startX = rect.left + 40;
                const startY = rect.top + 180;
                viewport.dispatchEvent(new PointerEvent('pointerdown', {
                    bubbles: true, cancelable: true, pointerId: 1, pointerType: 'touch', button: 0,
                    clientX: startX, clientY: startY
                }));
                viewport.dispatchEvent(new PointerEvent('pointermove', {
                    bubbles: true, cancelable: true, pointerId: 1, pointerType: 'touch',
                    clientX: startX + 75, clientY: startY + 55
                }));
                viewport.dispatchEvent(new PointerEvent('pointerup', {
                    bubbles: true, cancelable: true, pointerId: 1, pointerType: 'touch', button: 0,
                    clientX: startX + 75, clientY: startY + 55
                }));
            }"
        );

        var afterSinglePan = await GetCanvasTransformAsync();
        Assert.AreEqual(
            initialTransform.PanX + 75,
            afterSinglePan.PanX,
            2.0,
            "1-finger touch swipe should pan X."
        );
        Assert.AreEqual(
            initialTransform.PanY + 55,
            afterSinglePan.PanY,
            2.0,
            "1-finger touch swipe should pan Y."
        );
        await Expect(Page.Locator(".marquee-rectangle")).Not.ToBeVisibleAsync();

        // 2. Two-finger pinch-zoom + pan starting with one finger on the rectangle shape
        var shapeBox = await shapeLocator.BoundingBoxAsync();
        Assert.IsNotNull(shapeBox);
        var shapeStyleBefore = await shapeLocator.GetAttributeAsync("style");

        await Page.EvaluateAsync(
            @"() => {
                const shape = document.querySelector('app-canvas-shape .shape-container');
                const viewport = document.querySelector('.canvas-viewport-area');
                if (!shape || !viewport) throw new Error('Missing shape or viewport');
                const rect = shape.getBoundingClientRect();
                const sx = rect.left + rect.width / 2;
                const sy = rect.top + rect.height / 2;
                const p1x = sx;
                const p1y = sy;
                const p2x = sx + 60;
                const p2y = sy;

                shape.dispatchEvent(new PointerEvent('pointerdown', {
                    bubbles: true, cancelable: true, pointerId: 10, pointerType: 'touch', button: 0,
                    clientX: p1x, clientY: p1y
                }));
                viewport.dispatchEvent(new PointerEvent('pointerdown', {
                    bubbles: true, cancelable: true, pointerId: 11, pointerType: 'touch', button: 0,
                    clientX: p2x, clientY: p2y
                }));
                // Spread fingers 2x (60 -> 120) and shift midpoint by (+20, +30)
                viewport.dispatchEvent(new PointerEvent('pointermove', {
                    bubbles: true, cancelable: true, pointerId: 10, pointerType: 'touch',
                    clientX: p1x - 10, clientY: p1y + 30
                }));
                viewport.dispatchEvent(new PointerEvent('pointermove', {
                    bubbles: true, cancelable: true, pointerId: 11, pointerType: 'touch',
                    clientX: p2x + 50, clientY: p2y + 30
                }));
                viewport.dispatchEvent(new PointerEvent('pointerup', {
                    bubbles: true, cancelable: true, pointerId: 10, pointerType: 'touch', button: 0,
                    clientX: p1x - 10, clientY: p1y + 30
                }));
                viewport.dispatchEvent(new PointerEvent('pointerup', {
                    bubbles: true, cancelable: true, pointerId: 11, pointerType: 'touch', button: 0,
                    clientX: p2x + 50, clientY: p2y + 30
                }));
            }"
        );

        var afterPinch = await GetCanvasTransformAsync();
        Assert.IsGreaterThan(
            afterSinglePan.Zoom + 0.4,
            afterPinch.Zoom,
            "2-finger pinch should zoom in."
        );
        var shapeStyleAfterPinch = await shapeLocator.GetAttributeAsync("style");
        Assert.AreEqual(
            shapeStyleBefore,
            shapeStyleAfterPinch,
            "2-finger gesture should not move the underlying shape."
        );

        // 3. Activate Pan Tool and drag directly across the shape -> pans canvas without moving shape
        await panToolBtn.ClickAsync();
        await Expect(Page.Locator(".canvas-viewport-area.is-pan-tool")).ToBeVisibleAsync();

        var shapeBoxForHand = await shapeLocator.BoundingBoxAsync();
        Assert.IsNotNull(shapeBoxForHand);
        var beforeHandPan = await GetCanvasTransformAsync();

        await Page.Mouse.MoveAsync(
            shapeBoxForHand.X + shapeBoxForHand.Width / 2,
            shapeBoxForHand.Y + shapeBoxForHand.Height / 2
        );
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(
            shapeBoxForHand.X + shapeBoxForHand.Width / 2 - 40,
            shapeBoxForHand.Y + shapeBoxForHand.Height / 2 - 30,
            new() { Steps = 4 }
        );
        await Page.Mouse.UpAsync();

        var afterHandPan = await GetCanvasTransformAsync();
        Assert.AreEqual(
            beforeHandPan.PanX - 40,
            afterHandPan.PanX,
            2.0,
            "Pan tool drag should pan X even over shapes."
        );
        Assert.AreEqual(
            beforeHandPan.PanY - 30,
            afterHandPan.PanY,
            2.0,
            "Pan tool drag should pan Y even over shapes."
        );
        var shapeStyleAfterHand = await shapeLocator.GetAttributeAsync("style");
        Assert.AreEqual(
            shapeStyleBefore,
            shapeStyleAfterHand,
            "Pan tool drag should not move the shape."
        );
    }

    private async Task<(double Zoom, double PanX, double PanY)> GetCanvasTransformAsync()
    {
        var values = await Page.EvaluateAsync<double[]>(
            @"() => {
                const layer = document.querySelector('.canvas-content-layer');
                if (!layer) throw new Error('Missing canvas-content-layer');
                const transform = getComputedStyle(layer).transform;
                const match = transform.match(/matrix\(([^)]+)\)/);
                if (!match) return [1, 0, 0];
                const parts = match[1].split(',').map(v => parseFloat(v.trim()));
                return [parts[0], parts[4], parts[5]];
            }"
        );
        return (values[0], values[1], values[2]);
    }

    private async Task AssertNoHorizontalOverflowAsync(string context)
    {
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, $"Horizontal overflow detected on {context}.");
    }

    private async Task AssertVisibleIconButtonsCircularAsync(
        ILocator buttons,
        int viewportWidth,
        string context
    )
    {
        var count = await buttons.CountAsync();
        for (var i = 0; i < count; i++)
        {
            var btn = buttons.Nth(i);
            if (await btn.IsVisibleAsync())
            {
                await AssertButtonCircularAndCenteredAsync(btn, viewportWidth, $"{context} #{i}");
            }
        }
    }

    private async Task AssertButtonCircularAndCenteredAsync(
        ILocator button,
        int viewportWidth,
        string label
    )
    {
        await Expect(button).ToBeVisibleAsync();
        var box = await button.BoundingBoxAsync();
        Assert.IsNotNull(box, $"Missing bounding box for {label}.");
        Assert.IsTrue(
            box.X >= -0.5f && box.X + box.Width <= viewportWidth + 0.5f,
            $"{label} clipped horizontally ({box.X}..{box.X + box.Width}) for viewport {viewportWidth}."
        );
        Assert.IsTrue(
            Math.Abs(box.Width - box.Height) <= 1.5f,
            $"{label} must be circular (got {box.Width}x{box.Height})."
        );

        var iconOffset = await button.EvaluateAsync<double[]?>(
            @"btn => {
                const icon = btn.querySelector('mat-icon');
                if (!icon) return null;
                const b = btn.getBoundingClientRect();
                const i = icon.getBoundingClientRect();
                if (i.width <= 0 || i.height <= 0) return null;
                return [
                    Math.abs((i.left + i.width / 2) - (b.left + b.width / 2)),
                    Math.abs((i.top + i.height / 2) - (b.top + b.height / 2))
                ];
            }"
        );
        if (iconOffset is not null)
        {
            Assert.IsTrue(
                iconOffset[0] <= 2.5 && iconOffset[1] <= 2.5,
                $"{label} icon should be centered (dx={iconOffset[0]:F2}, dy={iconOffset[1]:F2})."
            );
        }
    }

    private async Task AssertDialogMobileHeaderAndBoundsAsync(
        ILocator dialogRoot,
        int viewportWidth,
        string label
    )
    {
        await Page.WaitForTimeoutAsync(200);
        var box = await dialogRoot.BoundingBoxAsync();
        Assert.IsNotNull(box, $"Missing dialog box for {label}.");
        Assert.IsTrue(
            box.X >= -0.5f && box.X + box.Width <= viewportWidth + 0.5f,
            $"{label} overflows mobile viewport ({box.X}..{box.X + box.Width})."
        );

        var badge = dialogRoot.Locator(".header-icon-badge, .dialog-icon-badge").First;
        var title = dialogRoot.Locator("h2").First;
        var badgeBox = await badge.BoundingBoxAsync();
        var titleBox = await title.BoundingBoxAsync();
        Assert.IsNotNull(badgeBox, $"Missing badge box for {label}.");
        Assert.IsNotNull(titleBox, $"Missing title box for {label}.");
        Assert.IsTrue(
            badgeBox.X + badgeBox.Width <= titleBox.X + 4,
            $"{label} badge and title must sit side by side cleanly (badge right={badgeBox.X + badgeBox.Width}, title left={titleBox.X})."
        );

        var closeBtn = dialogRoot.Locator("button.close-btn").First;
        await AssertButtonCircularAndCenteredAsync(
            closeBtn,
            viewportWidth,
            $"{label} close button"
        );
    }

    private static void AssertRgbIsRedDominant(string rgbString, string label)
    {
        var match = Regex.Match(rgbString, @"rgba?\(\s*(\d+),\s*(\d+),\s*(\d+)");
        Assert.IsTrue(match.Success, $"Could not parse RGB color '{rgbString}' for {label}.");
        var r = int.Parse(match.Groups[1].Value);
        var b = int.Parse(match.Groups[3].Value);
        Assert.IsGreaterThan(
            b,
            r,
            $"Expected {label} button to use red/error palette (R > B), got '{rgbString}'."
        );
    }
}

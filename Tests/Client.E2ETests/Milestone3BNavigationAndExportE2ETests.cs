using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Milestone3BNavigationAndExportE2ETests : E2ETestBase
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
    public async Task NavigationTools_MinimapZoomPresetsFindOnCanvasAndShortcutsDialog()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M3B Nav {Guid.NewGuid():N}"[..16]);

        // Shape 1: Alpha Service
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(120, 220);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(280, 300, new() { Steps = 5 });
        await Page.Mouse.UpAsync();

        var shape1 = Page.Locator("app-canvas-shape").Nth(0);
        await shape1.DblClickAsync();
        var editor = Page.Locator(".shape-rich-text-editor");
        await Expect(editor).ToBeVisibleAsync();
        await editor.PressSequentiallyAsync("Alpha Service");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(editor).ToHaveCountAsync(0);
        await Page.Keyboard.PressAsync("Escape");

        // Shape 2: Beta Database
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(960, 520);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(1120, 600, new() { Steps = 5 });
        await Page.Mouse.UpAsync();

        var shape2 = Page.Locator("app-canvas-shape").Nth(1);
        await shape2.DblClickAsync();
        await Expect(editor).ToBeVisibleAsync();
        await editor.PressSequentiallyAsync("Beta Database");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(editor).ToHaveCountAsync(0);
        await Page.Keyboard.PressAsync("Escape");

        // Minimap toggle + interactive click + close with M
        await Page.Locator(".canvas-controls-dock button[aria-label='Toggle minimap']")
            .ClickAsync();
        var minimapSvg = Page.Locator(".canvas-minimap svg.minimap-svg");
        await Expect(minimapSvg).ToBeVisibleAsync();
        var mmBox = await minimapSvg.BoundingBoxAsync();
        Assert.IsNotNull(mmBox);
        await Page.Mouse.ClickAsync(mmBox.X + mmBox.Width * 0.65f, mmBox.Y + mmBox.Height * 0.55f);
        await Page.Keyboard.PressAsync("m");
        await Expect(Page.Locator(".canvas-minimap")).ToHaveCountAsync(0);

        // Zoom preset dropdown (50%)
        var zoomBtn = Page.Locator(".canvas-controls-dock button[aria-label='Zoom options']");
        var zoomPctLabel = zoomBtn.Locator(".mdc-button__label > span").First;
        await zoomBtn.ClickAsync();
        await Page.Locator("button[aria-label='Zoom to 50%']").ClickAsync();
        await Expect(Page.Locator(".cdk-overlay-backdrop")).ToHaveCountAsync(0);
        await Expect(zoomPctLabel).ToHaveTextAsync("50%");

        // Shift+1 zoom to fit all
        await Page.Keyboard.PressAsync("Shift+Digit1");
        await Expect(zoomPctLabel).Not.ToHaveTextAsync("50%");
        var afterFitAll = (await zoomPctLabel.InnerTextAsync()).Trim();

        // Select shape2 + Shift+2 zoom to fit selection
        await shape2.Locator(".shape-container").ClickAsync();
        await Page.Keyboard.PressAsync("Shift+Digit2");
        await Expect(zoomPctLabel).Not.ToHaveTextAsync(afterFitAll);

        // Find Text on Canvas (Ctrl+F)
        await Page.Keyboard.PressAsync("Control+f");
        var findBar = Page.Locator(".canvas-find-bar");
        await Expect(findBar).ToBeVisibleAsync();
        await findBar.Locator("input[aria-label='Find text on canvas']").FillAsync("Beta");
        await Expect(findBar.Locator(".find-counter")).ToHaveTextAsync("1 / 1");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(findBar).ToHaveCountAsync(0);

        // ? Keyboard Shortcuts dialog
        await Page.Keyboard.PressAsync("?");
        var shortcutsDialog = Page.Locator(".shortcuts-dialog-container");
        await Expect(shortcutsDialog).ToBeVisibleAsync();
        await Expect(shortcutsDialog).ToContainTextAsync("Navigation & View");
        await Expect(shortcutsDialog).ToContainTextAsync("Presentation Mode");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(shortcutsDialog).ToHaveCountAsync(0);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task PresentationMode_ArrowKeyFrameSteppingAndEscapeExit()
    {
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M3B Slides {Guid.NewGuid():N}"[..16]);

        await Page.Locator(".board-header button[aria-label='Frames and Pages']").ClickAsync();
        await Expect(Page.Locator(".frames-navigator-sidebar")).ToBeVisibleAsync();

        await AddFrameViaNavigatorAsync("Presentation (4:3)");
        await AddFrameViaNavigatorAsync("Presentation (4:3)");

        await Page.Locator(".frames-navigator-sidebar .frame-item-row").First.ClickAsync();
        await Page.Locator(".frames-navigator-sidebar button[aria-label='Present frames']")
            .ClickAsync();

        var hud = Page.Locator(".presentation-hud");
        await Expect(hud).ToBeVisibleAsync();
        await Expect(hud.Locator(".presentation-counter")).ToHaveTextAsync("1 / 2");
        await Expect(Page.Locator(".board-header")).ToHaveCountAsync(0);

        await Page.Keyboard.PressAsync("ArrowRight");
        await Expect(hud.Locator(".presentation-counter")).ToHaveTextAsync("2 / 2");

        await Page.Keyboard.PressAsync("ArrowLeft");
        await Expect(hud.Locator(".presentation-counter")).ToHaveTextAsync("1 / 2");

        await Page.Keyboard.PressAsync("Escape");
        await Expect(hud).ToHaveCountAsync(0);
        await Expect(Page.Locator(".board-header")).ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task ExportDialog_ScaleSelectionOnlyFrameDeckPdfClipboardAndJsonRoundTrip()
    {
        await Context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]);
        await RegisterAndLoginAsync();
        await CreateBoardAsync($"M3B Export {Guid.NewGuid():N}"[..16]);

        // Shape 1 with inline bold ("Hello Bold")
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(180, 220);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(340, 300, new() { Steps = 5 });
        await Page.Mouse.UpAsync();

        var shape1 = Page.Locator("app-canvas-shape").Nth(0);
        await shape1.DblClickAsync();
        var editor = Page.Locator(".shape-rich-text-editor");
        await Expect(editor).ToBeVisibleAsync();
        await editor.PressSequentiallyAsync("Hello Bold");
        for (var i = 0; i < 4; i++)
        {
            await Page.Keyboard.PressAsync("Shift+ArrowLeft");
        }
        await Page.Keyboard.PressAsync("Control+b");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(editor).ToHaveCountAsync(0);
        await Page.Keyboard.PressAsync("Escape");

        // Shape 2 ("Peer")
        await Page.Locator(".canvas-tools-dock button[aria-label='Add Rectangle']").ClickAsync();
        await Page.Mouse.MoveAsync(520, 220);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(660, 300, new() { Steps = 5 });
        await Page.Mouse.UpAsync();

        var shape2 = Page.Locator("app-canvas-shape").Nth(1);
        await shape2.DblClickAsync();
        await Expect(editor).ToBeVisibleAsync();
        await editor.PressSequentiallyAsync("Peer");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(editor).ToHaveCountAsync(0);
        await Page.Keyboard.PressAsync("Escape");

        var box1 = await shape1.Locator(".shape-container").BoundingBoxAsync();
        var box2 = await shape2.Locator(".shape-container").BoundingBoxAsync();
        Assert.IsNotNull(box1);
        Assert.IsNotNull(box2);

        // Connect shape1 -> shape2 with Blue color & "RPC" label
        await Page.Locator(".canvas-tools-dock button[aria-label='Connection Tool']").ClickAsync();
        await Page.Mouse.MoveAsync(box1.X + box1.Width + 8f, box1.Y + box1.Height / 2f);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(box2.X - 8f, box2.Y + box2.Height / 2f, new() { Steps = 6 });
        await Page.Mouse.UpAsync();

        var connDock = Page.Locator(".connection-tools-dock");
        await Expect(connDock).ToBeVisibleAsync();
        await connDock.Locator("button[aria-label='Change connector line color']").ClickAsync();
        await Page.Locator("button[aria-label='Set color Blue']").ClickAsync();
        await Page.Locator(".cdk-overlay-backdrop").ClickAsync();
        await Expect(Page.Locator(".cdk-overlay-backdrop")).ToHaveCountAsync(0);

        await connDock.Locator("button[aria-label='Edit label']").ClickAsync();
        var connInput = Page.Locator(".connection-text-editor input");
        await Expect(connInput).ToBeVisibleAsync();
        await connInput.FillAsync("RPC");
        await connInput.PressAsync("Enter");
        await Expect(connInput).ToHaveCountAsync(0);
        await Page.Locator(".canvas-tools-dock button[aria-label='Selection Tool']").ClickAsync();
        await Page.Keyboard.PressAsync("Escape");

        // Add 2 frames via Frames Navigator for multi-page PDF deck
        await Page.Locator(".board-header button[aria-label='Frames and Pages']").ClickAsync();
        await Expect(Page.Locator(".frames-navigator-sidebar")).ToBeVisibleAsync();
        await AddFrameViaNavigatorAsync("Custom Frame");
        await AddFrameViaNavigatorAsync("Custom Frame");
        await Page.Locator(".frames-navigator-sidebar button[aria-label='Close frames navigator']")
            .ClickAsync();
        await Page.Keyboard.PressAsync("Shift+Digit1");

        // Select shape1 & open Export Dialog
        await shape1.Locator(".shape-container").ClickAsync();
        await Expect(Page.Locator(".selection-tools-dock")).ToBeVisibleAsync();
        await Page.Locator(".board-header button[aria-label='Export board']").ClickAsync();

        var exportDialog = Page.Locator(".export-dialog-container");
        await Expect(exportDialog).ToBeVisibleAsync();

        // Scale toggle (1x / 2x / 4x)
        var scale4x = exportDialog.Locator("button[aria-label='Export scale 4x']");
        await scale4x.ClickAsync();
        await Expect(scale4x).ToHaveAttributeAsync("aria-checked", "true");
        await exportDialog.Locator("button[aria-label='Export scale 2x']").ClickAsync();

        // Copy SVG (Full board) -> verifies inline bold tspan + themed blue connector pill
        await exportDialog.Locator("button[aria-label='Copy SVG to clipboard']").ClickAsync();
        await Expect(Page.Locator(".mat-mdc-snack-bar-container"))
            .ToContainTextAsync("SVG copied to clipboard");
        var fullSvgClip = await Page.EvaluateAsync<string>("() => navigator.clipboard.readText()");
        StringAssert.Contains(fullSvgClip, "<tspan font-weight=\"bold\">Bold</tspan>");
        StringAssert.Contains(fullSvgClip, "fill=\"#eff6ff\" stroke=\"#2563eb\"");

        // Switch scope to Selection Only -> Copy SVG excludes "Peer"
        await exportDialog.Locator("mat-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Selection Only" }).ClickAsync();
        await Expect(Page.Locator(".cdk-overlay-backdrop")).ToHaveCountAsync(1);
        await exportDialog.Locator("button[aria-label='Copy SVG to clipboard']").ClickAsync();
        await Page.WaitForFunctionAsync(
            "async () => { const t = await navigator.clipboard.readText(); return t.includes('Bold') && !t.includes('Peer'); }"
        );

        // Switch scope to All Frames Multi-Page PDF Deck -> auto-selects PDF & downloads deck
        await exportDialog.Locator("mat-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Multi-Page PDF Deck" }).ClickAsync();
        await Expect(Page.Locator(".cdk-overlay-backdrop")).ToHaveCountAsync(1);
        await Expect(
                exportDialog
                    .Locator("mat-radio-button", new() { HasText = "PDF Document" })
                    .Locator("input[type='radio']")
            )
            .ToBeCheckedAsync();

        var pdfDownload = await Page.RunAndWaitForDownloadAsync(async () =>
        {
            await exportDialog
                .Locator("mat-dialog-actions button", new() { HasText = "Export PDF" })
                .ClickAsync();
        });
        StringAssert.EndsWith(pdfDownload.SuggestedFilename, "-deck.pdf");
        var pdfPath = await pdfDownload.PathAsync();
        Assert.IsNotNull(pdfPath);
        Assert.IsGreaterThan(0L, new FileInfo(pdfPath).Length);
        await Expect(exportDialog).ToHaveCountAsync(0);

        // Re-open Export Dialog -> Export JSON Snapshot
        await Page.Locator(".board-header button[aria-label='Export board']").ClickAsync();
        await Expect(exportDialog).ToBeVisibleAsync();
        await exportDialog
            .Locator("mat-radio-button", new() { HasText = "JSON Snapshot" })
            .ClickAsync();
        var jsonDownload = await Page.RunAndWaitForDownloadAsync(async () =>
        {
            await exportDialog
                .Locator("mat-dialog-actions button", new() { HasText = "Export JSON" })
                .ClickAsync();
        });
        var tempJsonPath = Path.Combine(Path.GetTempPath(), $"m3b-snap-{Guid.NewGuid():N}.json");
        try
        {
            await jsonDownload.SaveAsAsync(tempJsonPath);
            var jsonContent = await File.ReadAllTextAsync(tempJsonPath);
            StringAssert.Contains(jsonContent, "schemaVersion");
            StringAssert.Contains(jsonContent, "RPC");

            // Navigate to dashboard -> create new empty board -> Import JSON Snapshot
            await Page.Locator(".board-header button[aria-label='Back to Dashboard']").ClickAsync();
            await Expect(Page).ToHaveURLAsync(new Regex(".*/dashboard$"));
            await CreateBoardAsync($"M3B Import {Guid.NewGuid():N}"[..16]);

            await Page.Locator("input[aria-label='Import JSON snapshot file']")
                .SetInputFilesAsync(tempJsonPath);
            await Expect(Page.Locator("app-canvas-shape")).ToHaveCountAsync(4);
            await Expect(Page.Locator(".connection-label-text", new() { HasText = "RPC" }))
                .ToBeVisibleAsync();
        }
        finally
        {
            if (File.Exists(tempJsonPath))
            {
                File.Delete(tempJsonPath);
            }
        }
    }
}

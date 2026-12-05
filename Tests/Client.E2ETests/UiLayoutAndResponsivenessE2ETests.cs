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

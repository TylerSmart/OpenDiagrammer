using App.Core.Boards;
using App.Core.Exceptions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class DiagramCatalogTests
{
    [TestMethod]
    public void ResolveShapeType_ResolvesCanonicalAndAliasNames()
    {
        Assert.AreEqual("ellipse", DiagramCatalog.ResolveShapeType("circle").Type);
        Assert.AreEqual("flowchart-database", DiagramCatalog.ResolveShapeType("db").Type);
        Assert.AreEqual("flowchart-decision", DiagramCatalog.ResolveShapeType("condition").Type);
        Assert.AreEqual("uml-class", DiagramCatalog.ResolveShapeType("CLASS").Type);
        Assert.AreEqual("sticky-note", DiagramCatalog.ResolveShapeType("note").Type);
        Assert.AreEqual("frame", DiagramCatalog.ResolveShapeType("page").Type);
    }

    [TestMethod]
    public void ResolveShapeType_WithInvalidType_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() =>
            DiagramCatalog.ResolveShapeType("nonexistent-shape")
        );
    }

    [TestMethod]
    public void ResolveColorPreset_ReturnsCssVariablesAndLightDarkHex()
    {
        var blue = DiagramCatalog.ResolveColorPreset("blue");
        Assert.AreEqual("var(--canvas-color-blue-fill)", blue.FillCssVar);
        Assert.AreEqual("var(--canvas-color-blue-stroke)", blue.StrokeCssVar);
        Assert.AreEqual(
            "#eff6ff",
            DiagramCatalog.ResolveCssColorHex(blue.FillCssVar, false, "#000")
        );
        Assert.AreEqual(
            "#172554",
            DiagramCatalog.ResolveCssColorHex(blue.FillCssVar, true, "#000")
        );

        var neutral = DiagramCatalog.ResolveColorPreset("neutral");
        Assert.AreEqual("default", neutral.Id);
    }

    [TestMethod]
    public void FormatShapeTextAndDimensions_FormatsAndAutoSizesUmlClassAndInterface()
    {
        var classItem = DiagramCatalog.ResolveShapeType("uml-class");
        var (classText, classW, classH) = DiagramCatalog.FormatShapeTextAndDimensions(
            classItem,
            rawText: null,
            umlClass: new UmlClassSectionInput(
                "OrderAggregate",
                [
                    "+ id: Guid",
                    "+ totalAmount: decimal",
                    "+ currency: string",
                    "+ status: OrderStatus",
                ],
                [
                    "+ addItem(item: OrderItem): void",
                    "+ submit(): Task",
                    "+ cancel(reason: string): void",
                ]
            ),
            umlInterface: null,
            requestedWidth: null,
            requestedHeight: null,
            requestedFontSize: null
        );

        StringAssert.Contains(classText, "OrderAggregate\n---\n");
        StringAssert.Contains(classText, "+ addItem(item: OrderItem): void");
        Assert.IsGreaterThanOrEqualTo(160, classW);
        Assert.IsGreaterThan(92, classH);

        var ifaceItem = DiagramCatalog.ResolveShapeType("uml-interface");
        var (ifaceText, _, ifaceH) = DiagramCatalog.FormatShapeTextAndDimensions(
            ifaceItem,
            rawText: null,
            umlClass: null,
            umlInterface: new UmlInterfaceSectionInput(
                "IPaymentGateway",
                ["+ chargeAsync(amount: decimal): Task<bool>", "+ refundAsync(txId: string): Task"]
            ),
            requestedWidth: null,
            requestedHeight: null,
            requestedFontSize: null
        );

        Assert.StartsWith("«interface»\nIPaymentGateway\n---\n", ifaceText);
        Assert.IsGreaterThanOrEqualTo(80, ifaceH);
    }

    [TestMethod]
    public void ResolveSmartAnchors_ChoosesFacingSidesAndSafeSelfLoops()
    {
        var left = new CanvasShapeDto("a", "rectangle", 100, 100, 120, 80, "#fff", "#000", 2);
        var right = new CanvasShapeDto("b", "rectangle", 400, 100, 120, 80, "#fff", "#000", 2);
        var below = new CanvasShapeDto("c", "rectangle", 100, 350, 120, 80, "#fff", "#000", 2);

        Assert.AreEqual(
            ("right", "left"),
            DiagramCatalog.ResolveSmartAnchors(left, right, null, null)
        );
        Assert.AreEqual(
            ("left", "right"),
            DiagramCatalog.ResolveSmartAnchors(right, left, null, null)
        );
        Assert.AreEqual(
            ("bottom", "top"),
            DiagramCatalog.ResolveSmartAnchors(left, below, null, null)
        );
        Assert.AreEqual(
            ("top", "bottom"),
            DiagramCatalog.ResolveSmartAnchors(below, left, null, null)
        );

        var (selfSrc, selfDst) = DiagramCatalog.ResolveSmartAnchors(left, left, "top", "top");
        Assert.AreNotEqual(selfSrc, selfDst);
    }
}

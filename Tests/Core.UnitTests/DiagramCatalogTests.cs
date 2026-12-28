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

    [TestMethod]
    public void ResolveMarker_NormalizesUmlAndErdMarkersAndAliases()
    {
        Assert.AreEqual("open-arrow", DiagramCatalog.ResolveMarker("open", "arrow"));
        Assert.AreEqual("hollow-triangle", DiagramCatalog.ResolveMarker("inheritance", "arrow"));
        Assert.AreEqual("hollow-diamond", DiagramCatalog.ResolveMarker("aggregation", "none"));
        Assert.AreEqual("filled-diamond", DiagramCatalog.ResolveMarker("composition", "none"));
        Assert.AreEqual("crow-one", DiagramCatalog.ResolveMarker("one", "arrow"));
        Assert.AreEqual("crow-many", DiagramCatalog.ResolveMarker("many", "arrow"));
        Assert.AreEqual("crow-zero-one", DiagramCatalog.ResolveMarker("0..1", "arrow"));
        Assert.AreEqual("crow-zero-many", DiagramCatalog.ResolveMarker("0..*", "arrow"));
    }

    [TestMethod]
    public void ParseErTableAndSanitizeImageUrl_ValidatesAndFormatsCleanly()
    {
        var erItem = DiagramCatalog.ResolveShapeType("erd");
        Assert.AreEqual("er-table", erItem.Type);

        var (text, width, height) = DiagramCatalog.FormatShapeTextAndDimensions(
            erItem,
            rawText: null,
            umlClass: null,
            umlInterface: null,
            requestedWidth: null,
            requestedHeight: null,
            requestedFontSize: null,
            erTable: new ErTableSectionInput(
                "Users",
                ["PK id: uuid", "FK org_id: uuid", "email: varchar(255)", "created_at: timestamptz"]
            )
        );
        StringAssert.Contains(text, "Users\n---\n");
        Assert.IsGreaterThanOrEqualTo(190, width);
        Assert.IsGreaterThanOrEqualTo(140, height);

        var safeSvgBytes = global::System.Text.Encoding.UTF8.GetBytes(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"80\" height=\"80\"><rect width=\"80\" height=\"80\"/></svg>"
        );
        var validDataUrl = $"data:image/svg+xml;base64,{Convert.ToBase64String(safeSvgBytes)}";
        Assert.AreEqual(validDataUrl, DiagramCatalog.SanitizeAndValidateImageUrl(validDataUrl));

        var xssSvgBytes = global::System.Text.Encoding.UTF8.GetBytes(
            "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"
        );
        var unsafeSvgUrl = $"data:image/svg+xml;base64,{Convert.ToBase64String(xssSvgBytes)}";
        Assert.Throws<DomainValidationException>(() =>
            DiagramCatalog.SanitizeAndValidateImageUrl(unsafeSvgUrl)
        );
        Assert.Throws<DomainValidationException>(() =>
            DiagramCatalog.SanitizeAndValidateImageUrl("https://evil.example/a.png")
        );
    }

    [TestMethod]
    public void SanitizeC4LinkFields_ValidatesUrlsAndGuidsAndRejectsUnsafeSchemes()
    {
        var guid = Guid.NewGuid();
        Assert.AreEqual(
            guid.ToString("D"),
            DiagramCatalog.SanitizeAndValidateLinkBoardId($"  {guid:N}  ")
        );
        Assert.IsNull(DiagramCatalog.SanitizeAndValidateLinkBoardId("   "));
        Assert.Throws<DomainValidationException>(() =>
            DiagramCatalog.SanitizeAndValidateLinkBoardId("not-a-guid")
        );
        Assert.Throws<DomainValidationException>(() =>
            DiagramCatalog.SanitizeAndValidateLinkBoardId(Guid.Empty.ToString())
        );

        Assert.AreEqual("frame-1", DiagramCatalog.SanitizeLinkFrameId("  frame-1  "));
        Assert.IsNull(DiagramCatalog.SanitizeLinkFrameId(""));
        Assert.Throws<DomainValidationException>(() =>
            DiagramCatalog.SanitizeLinkFrameId(new string('x', 121))
        );

        Assert.AreEqual(
            "https://example.com/docs/c4",
            DiagramCatalog.SanitizeAndValidateExternalUrl("  https://example.com/docs/c4 ")
        );
        Assert.AreEqual(
            "http://localhost:8080/health",
            DiagramCatalog.SanitizeAndValidateExternalUrl("http://localhost:8080/health")
        );
        Assert.IsNull(DiagramCatalog.SanitizeAndValidateExternalUrl("   "));
        Assert.Throws<DomainValidationException>(() =>
            DiagramCatalog.SanitizeAndValidateExternalUrl("javascript:alert(1)")
        );
        Assert.Throws<DomainValidationException>(() =>
            DiagramCatalog.SanitizeAndValidateExternalUrl(
                "data:text/html,<script>alert(1)</script>"
            )
        );
        Assert.Throws<DomainValidationException>(() =>
            DiagramCatalog.SanitizeAndValidateExternalUrl("/relative/path")
        );
    }
}

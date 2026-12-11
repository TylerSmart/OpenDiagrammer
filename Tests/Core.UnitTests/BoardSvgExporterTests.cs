using App.Core.Boards;
using App.Core.Exceptions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class BoardSvgExporterTests
{
    [TestMethod]
    public void ExportSvg_RendersShapesConnectorsDarkThemeAndEscapesXml()
    {
        var diagram = new CanvasDiagramDataDto(
            Shapes:
            [
                new CanvasShapeDto(
                    "frame-1",
                    "frame",
                    60,
                    60,
                    600,
                    320,
                    "transparent",
                    DiagramCatalog.DefaultFrameStroke,
                    2,
                    "System <Core>",
                    ZIndex: 0
                ),
                new CanvasShapeDto(
                    "api",
                    "rounded-rectangle",
                    100,
                    140,
                    150,
                    80,
                    "var(--canvas-color-blue-fill)",
                    "var(--canvas-color-blue-stroke)",
                    2,
                    "Gateway & Auth",
                    ZIndex: 1
                ),
                new CanvasShapeDto(
                    "db",
                    "flowchart-database",
                    360,
                    135,
                    120,
                    90,
                    "var(--canvas-color-amber-fill)",
                    "var(--canvas-color-amber-stroke)",
                    2,
                    "Primary DB",
                    ZIndex: 2
                ),
                new CanvasShapeDto(
                    "cls",
                    "uml-class",
                    100,
                    250,
                    180,
                    110,
                    "var(--canvas-color-purple-fill)",
                    "var(--canvas-color-purple-stroke)",
                    2,
                    "User\n---\n+ id: Guid\n---\n+ save(): void",
                    ZIndex: 3
                ),
            ],
            Connections:
            [
                new CanvasConnectionDto(
                    "c1",
                    "api",
                    "right",
                    "db",
                    "left",
                    Routing: "orthogonal",
                    StrokeColor: "var(--canvas-color-blue-stroke)",
                    Text: "SQL <Read>"
                ),
            ]
        );

        var (width, height, lightSvg) = BoardSvgExporter.ExportSvg(diagram, isDark: false);
        Assert.IsGreaterThan(0, width);
        Assert.IsGreaterThan(0, height);
        StringAssert.StartsWith(lightSvg, "<svg xmlns=\"http://www.w3.org/2000/svg\"");
        StringAssert.Contains(lightSvg, "#eff6ff");
        StringAssert.Contains(lightSvg, "Gateway &amp; Auth");
        StringAssert.Contains(lightSvg, "SQL &lt;Read&gt;");
        StringAssert.Contains(lightSvg, "System &lt;Core&gt;");
        Assert.IsFalse(lightSvg.Contains("<Core>", StringComparison.Ordinal));

        var (_, _, darkSvg) = BoardSvgExporter.ExportSvg(
            diagram,
            frameId: "frame-1",
            isDark: true,
            transparentBackground: true
        );
        StringAssert.Contains(darkSvg, "#172554");
        Assert.AreEqual(1, darkSvg.Split("<g id=\"shape-api\"").Length - 1);
    }

    [TestMethod]
    public void ExportSvg_WithUnknownFrameId_ThrowsNotFoundException()
    {
        var diagram = new CanvasDiagramDataDto([], []);
        Assert.Throws<NotFoundException>(() =>
            BoardSvgExporter.ExportSvg(diagram, frameId: "missing-frame")
        );
    }

    [TestMethod]
    public void ExportSvg_UsesExplicitMarkersAvoidsRgbaAndRendersAnnotationsWhenEnabled()
    {
        var diagram = new CanvasDiagramDataDto(
            Shapes:
            [
                new CanvasShapeDto(
                    "frame-main",
                    "frame",
                    50,
                    50,
                    500,
                    300,
                    string.Empty,
                    string.Empty,
                    2,
                    "Main Frame",
                    ZIndex: 0
                ),
                new CanvasShapeDto(
                    "svc",
                    "sticky-pad",
                    100,
                    120,
                    140,
                    120,
                    "var(--canvas-color-yellow-fill)",
                    "var(--canvas-color-yellow-stroke)",
                    2,
                    "Ideas",
                    ZIndex: 1
                ),
                new CanvasShapeDto(
                    "db",
                    "flowchart-database",
                    320,
                    135,
                    100,
                    90,
                    "var(--canvas-color-teal-fill)",
                    "var(--canvas-color-teal-stroke)",
                    2,
                    "Store",
                    ZIndex: 2
                ),
            ],
            Connections:
            [
                new CanvasConnectionDto(
                    "conn-1",
                    "svc",
                    "right",
                    "db",
                    "left",
                    Routing: "orthogonal",
                    StrokeColor: "var(--canvas-color-teal-stroke)",
                    StartMarker: "arrow",
                    EndMarker: "arrow"
                ),
            ]
        );

        var (_, _, svg) = BoardSvgExporter.ExportSvg(
            diagram,
            isDark: false,
            includeAnnotations: true
        );

        Assert.IsFalse(svg.Contains("context-stroke", StringComparison.Ordinal));
        Assert.IsFalse(svg.Contains("rgba(", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(svg, "id=\"arrow-end-0\"");
        StringAssert.Contains(svg, "id=\"arrow-start-0\"");
        StringAssert.Contains(svg, "<g class=\"annotations-grid\">");
        StringAssert.Contains(svg, "<g class=\"annotations-layer\">");
        StringAssert.Contains(svg, ">svc</text>");
        StringAssert.Contains(svg, ">[conn-1]</text>");

        var framesIdx = svg.IndexOf("<g class=\"frames-layer\">", StringComparison.Ordinal);
        var connsIdx = svg.IndexOf("<g class=\"connections-layer\">", StringComparison.Ordinal);
        var shapesIdx = svg.IndexOf("<g class=\"shapes-layer\">", StringComparison.Ordinal);
        Assert.IsLessThan(connsIdx, framesIdx);
        Assert.IsLessThan(shapesIdx, connsIdx);
    }
}

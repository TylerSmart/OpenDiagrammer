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

    [TestMethod]
    public void ExportSvg_RendersErTableImageTransparentFillDashCustomTextColorAndUmlErdMarkers()
    {
        var er = new CanvasShapeDto(
            Id: "er-users",
            Type: "er-table",
            X: 80,
            Y: 100,
            Width: 220,
            Height: 140,
            FillColor: "transparent",
            StrokeColor: "#2563eb",
            StrokeWidth: 2,
            Text: "Users\n---\nPK id: uuid\nemail: varchar(120)",
            ZIndex: 1,
            StrokePattern: "dashed",
            TextColor: "#7c3aed"
        );
        var img = new CanvasShapeDto(
            Id: "img-logo",
            Type: "image",
            X: 380,
            Y: 100,
            Width: 160,
            Height: 100,
            FillColor: "transparent",
            StrokeColor: "#333333",
            StrokeWidth: 1,
            ZIndex: 2,
            ImageUrl: "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="
        );
        var conn = new CanvasConnectionDto(
            Id: "c-rel",
            SourceShapeId: "er-users",
            SourceAnchor: "right",
            TargetShapeId: "img-logo",
            TargetAnchor: "left",
            Routing: "orthogonal",
            StrokeColor: "#2563eb",
            StartMarker: "hollow-diamond",
            EndMarker: "crow-many"
        );

        var (_, _, svg) = BoardSvgExporter.ExportSvg(
            new CanvasDiagramDataDto([er, img], [conn]),
            isDark: false
        );

        StringAssert.Contains(svg, "fill=\"none\"");
        StringAssert.Contains(svg, "stroke-dasharray=\"6,4\"");
        StringAssert.Contains(svg, "fill=\"#7c3aed\"");
        StringAssert.Contains(svg, ">Users</text>");
        StringAssert.Contains(svg, ">PK</text>");
        StringAssert.Contains(svg, "<image x=\"381\"");
        StringAssert.Contains(svg, "id=\"hollow-diamond-start-0\"");
        StringAssert.Contains(svg, "id=\"crow-many-end-0\"");
        StringAssert.Contains(svg, "marker-start=\"url(#hollow-diamond-start-0)\"");
        StringAssert.Contains(svg, "marker-end=\"url(#crow-many-end-0)\"");
    }

    [TestMethod]
    public void ExportSvg_RendersInlineRichTextTspans_ThemedConnectorPills_AndFrameHeaderBounds()
    {
        var frame = new CanvasShapeDto(
            Id: "frame-top",
            Type: "frame",
            X: 100,
            Y: 200,
            Width: 500,
            Height: 300,
            FillColor: "transparent",
            StrokeColor: DiagramCatalog.DefaultFrameStroke,
            StrokeWidth: 1.5,
            Text: "Architecture Slide",
            ZIndex: 1
        );
        var formattedBox = new CanvasShapeDto(
            Id: "box-1",
            Type: "rectangle",
            X: 140,
            Y: 250,
            Width: 260,
            Height: 90,
            FillColor: "#ffffff",
            StrokeColor: "#111827",
            StrokeWidth: 2,
            Text: "Hello <b>Bold</b> &amp; <i><b>Mix</b></i> <u>Under</u>",
            ZIndex: 2
        );
        var targetBox = new CanvasShapeDto(
            Id: "box-2",
            Type: "rectangle",
            X: 460,
            Y: 250,
            Width: 120,
            Height: 90,
            FillColor: "#ffffff",
            StrokeColor: "#111827",
            StrokeWidth: 2,
            Text: "Target",
            ZIndex: 3
        );
        var blueConn = new CanvasConnectionDto(
            Id: "conn-blue",
            SourceShapeId: "box-1",
            SourceAnchor: "right",
            TargetShapeId: "box-2",
            TargetAnchor: "left",
            Routing: "straight",
            StrokeColor: "var(--canvas-color-blue-stroke)",
            Text: "HTTPS"
        );
        var inverseConn = new CanvasConnectionDto(
            Id: "conn-inv",
            SourceShapeId: "box-1",
            SourceAnchor: "bottom",
            TargetShapeId: "box-2",
            TargetAnchor: "bottom",
            Routing: "orthogonal",
            StrokeColor: "var(--canvas-color-inverse-stroke)",
            Text: "RPC"
        );

        var (_, _, svg) = BoardSvgExporter.ExportSvg(
            new CanvasDiagramDataDto([frame, formattedBox, targetBox], [blueConn, inverseConn]),
            isDark: false
        );

        StringAssert.Contains(svg, "Noto Color Emoji");
        // Inline <b>, <i><b>, <u> rendered as styled tspans with escaped ampersand
        StringAssert.Contains(svg, "<tspan font-weight=\"bold\">Bold</tspan>");
        StringAssert.Contains(svg, "<tspan font-weight=\"bold\" font-style=\"italic\">Mix</tspan>");
        StringAssert.Contains(svg, "<tspan text-decoration=\"underline\">Under</tspan>");
        StringAssert.Contains(svg, "&amp;");
        // Themed connector pills (blue fill #eff6ff, inverse fill #1e1e24 with #ffffff text)
        StringAssert.Contains(svg, "fill=\"#eff6ff\" stroke=\"#2563eb\"");
        StringAssert.Contains(svg, "fill=\"#1e1e24\" stroke=\"#111827\"");
        StringAssert.Contains(svg, "fill=\"#ffffff\">RPC</text>");
        // Frame header extends 24px above frame.Y=200 -> 176 - 40 padding = 136 viewBox minY
        StringAssert.Contains(svg, "viewBox=\"60 136 ");
    }
}

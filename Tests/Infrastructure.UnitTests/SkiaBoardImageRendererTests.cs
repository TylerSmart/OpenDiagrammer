using App.Core.Boards;
using App.Core.Exceptions;
using App.Infrastructure.Boards;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace App.Infrastructure.UnitTests;

[TestClass]
public sealed class SkiaBoardImageRendererTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly IBoardImageRenderer _renderer = new SkiaBoardImageRenderer();

    [TestMethod]
    public void RenderSvgToPng_LightDarkAndAnnotatedDiagrams_ProduceDistinctRenderedPixels()
    {
        var diagram = new CanvasDiagramDataDto(
            Shapes:
            [
                new CanvasShapeDto(
                    "frame-1",
                    "frame",
                    -80,
                    -60,
                    700,
                    380,
                    "transparent",
                    DiagramCatalog.DefaultFrameStroke,
                    2,
                    "Architecture",
                    ZIndex: 0
                ),
                new CanvasShapeDto(
                    "api",
                    "rounded-rectangle",
                    -20,
                    20,
                    160,
                    80,
                    "var(--canvas-color-blue-fill)",
                    "var(--canvas-color-blue-stroke)",
                    2,
                    "API Gateway",
                    ZIndex: 1
                ),
                new CanvasShapeDto(
                    "db",
                    "flowchart-database",
                    280,
                    15,
                    130,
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
                    -20,
                    160,
                    200,
                    110,
                    "var(--canvas-color-purple-fill)",
                    "var(--canvas-color-purple-stroke)",
                    2,
                    "OrderService\n---\n+ id: Guid\n---\n+ submit(): void",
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
                    EndMarker: "arrow",
                    Text: "SQL"
                ),
            ]
        );

        var (wLight, hLight, lightSvg) = BoardSvgExporter.ExportSvg(
            diagram,
            isDark: false,
            includeAnnotations: true
        );
        var lightPng = _renderer.RenderSvgToPng(
            lightSvg,
            wLight,
            hLight,
            scale: 1.5,
            maxDimension: 1200
        );

        Assert.AreEqual("image/png", lightPng.MimeType);
        Assert.IsLessThanOrEqualTo(1200, Math.Max(lightPng.PixelWidth, lightPng.PixelHeight));
        CollectionAssert.AreEqual(PngSignature, lightPng.ImageBytes[..8]);

        using var lightBmp = SKBitmap.Decode(lightPng.ImageBytes);
        Assert.IsNotNull(lightBmp);
        Assert.AreEqual(lightPng.PixelWidth, lightBmp.Width);
        Assert.AreEqual(lightPng.PixelHeight, lightBmp.Height);
        Assert.IsGreaterThan(3, CountDistinctSampleColors(lightBmp));

        var (wDark, hDark, darkSvg) = BoardSvgExporter.ExportSvg(diagram, isDark: true);
        var darkPng = _renderer.RenderSvgToPng(
            darkSvg,
            wDark,
            hDark,
            scale: 2.0,
            maxDimension: 600
        );

        Assert.IsLessThanOrEqualTo(600, Math.Max(darkPng.PixelWidth, darkPng.PixelHeight));
        using var darkBmp = SKBitmap.Decode(darkPng.ImageBytes);
        Assert.IsNotNull(darkBmp);
        Assert.IsGreaterThan(3, CountDistinctSampleColors(darkBmp));
    }

    [TestMethod]
    public void RenderSvgToPng_EmptySvg_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() => _renderer.RenderSvgToPng("   ", 800, 600));
    }

    [TestMethod]
    public void RenderSvgToPng_InlineRichTextTspansAndThemedConnectorPills_RendersValidPng()
    {
        var diagram = new CanvasDiagramDataDto(
            Shapes:
            [
                new CanvasShapeDto(
                    "s1",
                    "rectangle",
                    40,
                    40,
                    220,
                    90,
                    "#ffffff",
                    "#2563eb",
                    2,
                    "<b>Core</b> <i>Service</i> <u>v2</u>",
                    ZIndex: 1
                ),
                new CanvasShapeDto(
                    "s2",
                    "rectangle",
                    340,
                    40,
                    140,
                    90,
                    "#ffffff",
                    "#111827",
                    2,
                    "Worker",
                    ZIndex: 2
                ),
            ],
            Connections:
            [
                new CanvasConnectionDto(
                    "c1",
                    "s1",
                    "right",
                    "s2",
                    "left",
                    Routing: "straight",
                    StrokeColor: "var(--canvas-color-blue-stroke)",
                    Text: "Async"
                ),
            ]
        );

        var (w, h, svg) = BoardSvgExporter.ExportSvg(diagram, isDark: false);
        var png = _renderer.RenderSvgToPng(svg, w, h, scale: 1.5, maxDimension: 1200);

        CollectionAssert.AreEqual(PngSignature, png.ImageBytes[..8]);
        using var bmp = SKBitmap.Decode(png.ImageBytes);
        Assert.IsNotNull(bmp);
        Assert.IsGreaterThan(3, CountDistinctSampleColors(bmp));
    }

    private static int CountDistinctSampleColors(SKBitmap bitmap)
    {
        var colors = new HashSet<uint>();
        var stepX = Math.Max(1, bitmap.Width / 40);
        var stepY = Math.Max(1, bitmap.Height / 40);

        for (var y = 0; y < bitmap.Height; y += stepY)
        {
            for (var x = 0; x < bitmap.Width; x += stepX)
            {
                colors.Add((uint)bitmap.GetPixel(x, y));
            }
        }

        return colors.Count;
    }
}

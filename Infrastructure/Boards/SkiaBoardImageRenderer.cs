using App.Core.Boards;
using App.Core.Exceptions;
using SkiaSharp;
using Svg.Skia;

namespace App.Infrastructure.Boards;

public sealed class SkiaBoardImageRenderer : IBoardImageRenderer
{
    public RenderedBoardImageDto RenderSvgToPng(
        string svg,
        int logicalWidth,
        int logicalHeight,
        double scale = 1.5,
        int maxDimension = 1600
    )
    {
        if (string.IsNullOrWhiteSpace(svg))
        {
            throw new DomainValidationException(
                "SVG payload cannot be empty.",
                "Invalid SVG payload"
            );
        }

        var effectiveScale = Math.Clamp(double.IsFinite(scale) ? scale : 1.5, 0.25, 3.0);
        var effectiveMaxDim = Math.Clamp(maxDimension, 256, 2400);

        using var skSvg = new SKSvg();
        var picture = skSvg.FromSvg(svg);
        if (picture is null)
        {
            throw new DomainValidationException(
                "Unable to parse SVG markup for rasterization.",
                "Invalid SVG payload"
            );
        }

        var cullRect = picture.CullRect;
        var srcWidth = cullRect.Width > 0 ? cullRect.Width : Math.Max(1, logicalWidth);
        var srcHeight = cullRect.Height > 0 ? cullRect.Height : Math.Max(1, logicalHeight);

        var scaledW = srcWidth * effectiveScale;
        var scaledH = srcHeight * effectiveScale;
        var largest = Math.Max(scaledW, scaledH);
        if (largest > effectiveMaxDim)
        {
            var ratio = effectiveMaxDim / largest;
            scaledW *= ratio;
            scaledH *= ratio;
        }

        var pixelWidth = Math.Max(1, (int)Math.Round(scaledW));
        var pixelHeight = Math.Max(1, (int)Math.Round(scaledH));

        var imageInfo = new SKImageInfo(
            pixelWidth,
            pixelHeight,
            SKColorType.Rgba8888,
            SKAlphaType.Premul
        );
        using var surface =
            SKSurface.Create(imageInfo)
            ?? throw new InvalidOperationException("Unable to create Skia rendering surface.");

        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Save();
        canvas.Scale((float)(pixelWidth / srcWidth), (float)(pixelHeight / srcHeight));
        if (Math.Abs(cullRect.Left) > 0.001f || Math.Abs(cullRect.Top) > 0.001f)
        {
            canvas.Translate(-cullRect.Left, -cullRect.Top);
        }
        canvas.DrawPicture(picture);
        canvas.Restore();
        canvas.Flush();

        using var snapshot = surface.Snapshot();
        using var pngData = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        if (pngData is null)
        {
            throw new InvalidOperationException("Failed to encode rendered diagram as PNG.");
        }

        return new RenderedBoardImageDto(
            PixelWidth: pixelWidth,
            PixelHeight: pixelHeight,
            MimeType: "image/png",
            ImageBytes: pngData.ToArray()
        );
    }
}

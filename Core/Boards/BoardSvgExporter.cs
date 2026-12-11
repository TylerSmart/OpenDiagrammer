using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using App.Core.Exceptions;

namespace App.Core.Boards;

public static class BoardSvgExporter
{
    private sealed record RenderedSvgConnection(
        CanvasConnectionDto Source,
        string PathData,
        CanvasPointDto Midpoint,
        IReadOnlyList<CanvasPointDto> Points,
        string? DashArray
    );

    public static (int Width, int Height, string Svg) ExportSvg(
        CanvasDiagramDataDto diagram,
        string? frameId = null,
        bool isDark = false,
        bool transparentBackground = false
    )
    {
        var shapes = diagram.Shapes ?? [];
        var connections = diagram.Connections ?? [];

        CanvasShapeDto? targetFrame = null;
        if (!string.IsNullOrWhiteSpace(frameId))
        {
            targetFrame = shapes.FirstOrDefault(s => s.Id == frameId && s.Type == "frame");
            if (targetFrame is null)
            {
                throw new NotFoundException($"Frame '{frameId}' was not found.");
            }
        }

        var shapeMap = shapes.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var renderedConnections = BuildRenderedConnections(connections, shapeMap);

        var (minX, minY, width, height) = ComputeExportBounds(
            shapes,
            renderedConnections,
            targetFrame
        );

        var shapesToRender = shapes
            .OrderBy(s => s.Type == "frame" ? Math.Max(1, s.ZIndex) : 10 + s.ZIndex)
            .ThenBy(s => s.Id, StringComparer.Ordinal)
            .ToList();

        if (targetFrame is not null)
        {
            shapesToRender = shapesToRender
                .Where(s =>
                    s.Id != targetFrame.Id
                    && s.X + s.Width >= targetFrame.X
                    && s.X <= targetFrame.X + targetFrame.Width
                    && s.Y + s.Height >= targetFrame.Y
                    && s.Y <= targetFrame.Y + targetFrame.Height
                )
                .ToList();

            var includedShapeIds = shapesToRender
                .Select(s => s.Id)
                .ToHashSet(StringComparer.Ordinal);
            renderedConnections = renderedConnections
                .Where(c =>
                    includedShapeIds.Contains(c.Source.SourceShapeId)
                    || (
                        c.Source.TargetShapeId is not null
                        && includedShapeIds.Contains(c.Source.TargetShapeId)
                    )
                )
                .ToList();
        }

        var sb = new StringBuilder();
        sb.AppendLine(
            FormattableString.Invariant(
                $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"{minX} {minY} {width} {height}\" width=\"{width}\" height=\"{height}\">"
            )
        );
        sb.AppendLine("  <defs>");
        sb.AppendLine(
            "    <marker id=\"arrow-marker\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"6\" markerHeight=\"6\" orient=\"auto-start-reverse\">"
        );
        sb.AppendLine("      <path d=\"M 0 1 L 10 5 L 0 9 z\" fill=\"context-stroke\" />");
        sb.AppendLine("    </marker>");
        sb.AppendLine("    <style>");
        sb.AppendLine(
            "      text { font-family: -apple-system, BlinkMacSystemFont, \"Segoe UI\", Roboto, Helvetica, Arial, sans-serif; }"
        );
        sb.AppendLine("    </style>");
        sb.AppendLine("  </defs>");

        var themeBg = isDark ? "#1e1e24" : "#ffffff";
        if (!transparentBackground)
        {
            sb.AppendLine(
                FormattableString.Invariant(
                    $"  <rect x=\"{minX}\" y=\"{minY}\" width=\"{width}\" height=\"{height}\" fill=\"{themeBg}\" />"
                )
            );
        }
        else if (
            targetFrame is not null
            && !string.IsNullOrWhiteSpace(targetFrame.FillColor)
            && !targetFrame.FillColor.Contains("transparent", StringComparison.OrdinalIgnoreCase)
        )
        {
            var frameFill = DiagramCatalog.ResolveCssColorHex(
                targetFrame.FillColor,
                isDark,
                "transparent"
            );
            sb.AppendLine(
                FormattableString.Invariant(
                    $"  <rect x=\"{minX}\" y=\"{minY}\" width=\"{width}\" height=\"{height}\" fill=\"{EscapeXml(frameFill)}\" />"
                )
            );
        }

        if (renderedConnections.Count > 0)
        {
            sb.AppendLine("  <!-- Connections -->");
            sb.AppendLine("  <g class=\"connections-layer\">");
            foreach (var conn in renderedConnections)
            {
                var strokeColor = DiagramCatalog.ResolveCssColorHex(
                    conn.Source.StrokeColor,
                    isDark,
                    isDark ? "#d1d5db" : "#374151"
                );
                var strokeWidth = conn.Source.StrokeWidth > 0 ? conn.Source.StrokeWidth : 2;
                var dashAttr = conn.DashArray is not null
                    ? $" stroke-dasharray=\"{conn.DashArray}\""
                    : string.Empty;
                var startAttr = string.Equals(
                    conn.Source.StartMarker,
                    "arrow",
                    StringComparison.OrdinalIgnoreCase
                )
                    ? " marker-start=\"url(#arrow-marker)\""
                    : string.Empty;
                var endAttr = string.Equals(
                    conn.Source.EndMarker,
                    "arrow",
                    StringComparison.OrdinalIgnoreCase
                )
                    ? " marker-end=\"url(#arrow-marker)\""
                    : string.Empty;

                sb.AppendLine(
                    FormattableString.Invariant(
                        $"    <path d=\"{conn.PathData}\" fill=\"none\" stroke=\"{EscapeXml(strokeColor)}\" stroke-width=\"{strokeWidth}\"{dashAttr}{startAttr}{endAttr} />"
                    )
                );

                if (!string.IsNullOrWhiteSpace(conn.Source.Text))
                {
                    var labelBg = isDark ? "#1e1e24" : "#ffffff";
                    var rectW = conn.Source.Text.Length * 6.8 + 16;
                    var rectH = 24.0;
                    var rectX = conn.Midpoint.X - (conn.Source.Text.Length * 3.4 + 8);
                    var rectY = conn.Midpoint.Y - 12;

                    sb.AppendLine("    <g class=\"connection-label\">");
                    sb.AppendLine(
                        FormattableString.Invariant(
                            $"      <rect x=\"{rectX:0.##}\" y=\"{rectY:0.##}\" width=\"{rectW:0.##}\" height=\"{rectH:0.##}\" rx=\"4\" fill=\"{labelBg}\" stroke=\"{EscapeXml(strokeColor)}\" stroke-width=\"1\" />"
                        )
                    );
                    sb.AppendLine(
                        FormattableString.Invariant(
                            $"      <text x=\"{conn.Midpoint.X:0.##}\" y=\"{conn.Midpoint.Y + 4:0.##}\" text-anchor=\"middle\" font-size=\"12\" fill=\"{EscapeXml(strokeColor)}\">{EscapeXml(conn.Source.Text)}</text>"
                        )
                    );
                    sb.AppendLine("    </g>");
                }
            }
            sb.AppendLine("  </g>");
        }

        sb.AppendLine("  <!-- Shapes -->");
        sb.AppendLine("  <g class=\"shapes-layer\">");
        foreach (var shape in shapesToRender)
        {
            RenderShapeSvg(sb, shape, isDark);
        }
        sb.AppendLine("  </g>");
        sb.Append("</svg>");

        return (width, height, sb.ToString());
    }

    private static void RenderShapeSvg(StringBuilder sb, CanvasShapeDto shape, bool isDark)
    {
        var fill = DiagramCatalog.ResolveCssColorHex(
            shape.FillColor,
            isDark,
            isDark ? "#1e1e24" : "#ffffff"
        );
        var stroke = DiagramCatalog.ResolveCssColorHex(
            shape.StrokeColor,
            isDark,
            isDark ? "#d1d5db" : "#374151"
        );
        var strokeWidth = shape.StrokeWidth;
        var textColor = shape.FillColor.Contains("inverse", StringComparison.OrdinalIgnoreCase)
            ? (isDark ? "#111827" : "#ffffff")
            : (isDark ? "#f3f4f6" : "#1f2937");

        sb.AppendLine($"    <g id=\"shape-{EscapeXml(shape.Id)}\" class=\"shape-item\">");

        switch (shape.Type)
        {
            case "rectangle":
            case "flowchart-process":
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - 2)}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                break;

            case "rounded-rectangle":
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" rx=\"12\" ry=\"12\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - 2)}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                break;

            case "ellipse":
            case "uml-usecase":
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <ellipse cx=\"{shape.X + shape.Width / 2}\" cy=\"{shape.Y + shape.Height / 2}\" rx=\"{Math.Max(1, (shape.Width - 2) / 2)}\" ry=\"{Math.Max(1, (shape.Height - 2) / 2)}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                break;

            case "diamond":
            case "flowchart-decision":
            {
                var w = shape.Width;
                var h = shape.Height;
                var pts = FormattableString.Invariant(
                    $"{shape.X + w / 2},{shape.Y} {shape.X + w},{shape.Y + h / 2} {shape.X + w / 2},{shape.Y + h} {shape.X},{shape.Y + h / 2}"
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <polygon points=\"{pts}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                break;
            }

            case "triangle":
            {
                var w = shape.Width;
                var h = shape.Height;
                var pts = FormattableString.Invariant(
                    $"{shape.X + w / 2},{shape.Y + 1} {shape.X + w - 1},{shape.Y + h - 1} {shape.X + 1},{shape.Y + h - 1}"
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <polygon points=\"{pts}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                break;
            }

            case "text-block":
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X}\" y=\"{shape.Y}\" width=\"{shape.Width}\" height=\"{shape.Height}\" fill=\"transparent\" stroke=\"none\" />"
                    )
                );
                break;

            case "flowchart-terminal":
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" rx=\"{shape.Height / 2}\" ry=\"{shape.Height / 2}\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - 2)}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                break;

            case "flowchart-io":
            {
                var w = shape.Width;
                var h = shape.Height;
                var slant = Math.Min(24, Math.Round(w * 0.2));
                var pts = FormattableString.Invariant(
                    $"{shape.X + slant},{shape.Y + 1} {shape.X + w - 1},{shape.Y + 1} {shape.X + w - slant},{shape.Y + h - 1} {shape.X + 1},{shape.Y + h - 1}"
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <polygon points=\"{pts}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                break;
            }

            case "flowchart-document":
            {
                var w = shape.Width;
                var h = shape.Height;
                var d = FormattableString.Invariant(
                    $"M {shape.X + 1} {shape.Y + 1} L {shape.X + w - 1} {shape.Y + 1} L {shape.X + w - 1} {shape.Y + h - 14} Q {shape.X + w * 0.75} {shape.Y + h - 24} {shape.X + w * 0.5} {shape.Y + h - 14} Q {shape.X + w * 0.25} {shape.Y + h - 4} {shape.X + 1} {shape.Y + h - 14} Z"
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <path d=\"{d}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                break;
            }

            case "flowchart-database":
            {
                var w = shape.Width;
                var h = shape.Height;
                var ry = Math.Min(14, Math.Round(h * 0.2));
                var bodyD = FormattableString.Invariant(
                    $"M {shape.X + 1} {shape.Y + ry} A {(w - 2) / 2} {ry} 0 0 0 {shape.X + w - 1} {shape.Y + ry} L {shape.X + w - 1} {shape.Y + h - ry} A {(w - 2) / 2} {ry} 0 0 1 {shape.X + 1} {shape.Y + h - ry} Z"
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <path d=\"{bodyD}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <ellipse cx=\"{shape.X + w / 2}\" cy=\"{shape.Y + ry}\" rx=\"{Math.Max(1, (w - 2) / 2)}\" ry=\"{ry}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                break;
            }

            case "uml-class":
            {
                var (className, attributes, methods) = DiagramCatalog.ParseUmlClassText(shape.Text);
                var fontSize = shape.FontSize ?? 13;
                var headerFontSize = Math.Max(14, fontSize);
                var lineH = Math.Max(18, Math.Round(fontSize * 1.35));
                var availW = Math.Max(20, shape.Width - 20);
                var classLines = WrapTextLines(className, availW, headerFontSize, true);
                var attrLines = WrapTextLines(attributes, availW, fontSize, false);
                var methodLines = WrapTextLines(methods, availW, fontSize, false);

                var headerH = Math.Max(32, classLines.Count * lineH + 12);
                var attrH = Math.Max(26, attrLines.Count * lineH + 12);
                var methodH = Math.Max(26, methodLines.Count * lineH + 12);
                var rectH = Math.Max(shape.Height, headerH + attrH + methodH);

                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, rectH - 2)}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + 1}\" y1=\"{shape.Y + headerH}\" x2=\"{shape.X + shape.Width - 1}\" y2=\"{shape.Y + headerH}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + 1}\" y1=\"{shape.Y + headerH + attrH}\" x2=\"{shape.X + shape.Width - 1}\" y2=\"{shape.Y + headerH + attrH}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );

                AppendTextLines(
                    sb,
                    classLines,
                    shape.X + 10,
                    shape.Y + 6,
                    shape.Width - 20,
                    headerH - 12,
                    headerFontSize,
                    textColor,
                    "center",
                    "middle",
                    isBold: true
                );
                AppendTextLines(
                    sb,
                    attrLines,
                    shape.X + 10,
                    shape.Y + headerH + 6,
                    shape.Width - 20,
                    attrH - 12,
                    fontSize,
                    textColor,
                    "left",
                    "top"
                );
                AppendTextLines(
                    sb,
                    methodLines,
                    shape.X + 10,
                    shape.Y + headerH + attrH + 6,
                    shape.Width - 20,
                    Math.Max(methodH, rectH - (headerH + attrH)) - 12,
                    fontSize,
                    textColor,
                    "left",
                    "top"
                );
                break;
            }

            case "uml-interface":
            {
                var (ifaceName, methods) = DiagramCatalog.ParseUmlInterfaceText(shape.Text);
                var fontSize = shape.FontSize ?? 13;
                var headerFontSize = Math.Max(14, fontSize);
                var lineH = Math.Max(18, Math.Round(fontSize * 1.35));
                var availW = Math.Max(20, shape.Width - 20);
                var ifaceLines = WrapTextLines(ifaceName, availW, headerFontSize, true);
                var methodLines = WrapTextLines(methods, availW, fontSize, false);

                var headerH = Math.Max(34, ifaceLines.Count * lineH + 12);
                var methodH = Math.Max(26, methodLines.Count * lineH + 12);
                var rectH = Math.Max(shape.Height, headerH + methodH);

                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, rectH - 2)}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + 1}\" y1=\"{shape.Y + headerH}\" x2=\"{shape.X + shape.Width - 1}\" y2=\"{shape.Y + headerH}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );

                AppendTextLines(
                    sb,
                    ifaceLines,
                    shape.X + 10,
                    shape.Y + 6,
                    shape.Width - 20,
                    headerH - 12,
                    headerFontSize,
                    textColor,
                    "center",
                    "middle",
                    isBold: true,
                    isItalic: true
                );
                AppendTextLines(
                    sb,
                    methodLines,
                    shape.X + 10,
                    shape.Y + headerH + 6,
                    shape.Width - 20,
                    Math.Max(methodH, rectH - headerH) - 12,
                    fontSize,
                    textColor,
                    "left",
                    "top"
                );
                break;
            }

            case "uml-actor":
            {
                var headCy = shape.Y + shape.Height * 0.2;
                var headR = shape.Height * 0.15;
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <circle cx=\"{shape.X + shape.Width / 2}\" cy=\"{headCy}\" r=\"{headR}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + shape.Width / 2}\" y1=\"{shape.Y + shape.Height * 0.35}\" x2=\"{shape.X + shape.Width / 2}\" y2=\"{shape.Y + shape.Height * 0.7}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + shape.Width * 0.15}\" y1=\"{shape.Y + shape.Height * 0.45}\" x2=\"{shape.X + shape.Width * 0.85}\" y2=\"{shape.Y + shape.Height * 0.45}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + shape.Width / 2}\" y1=\"{shape.Y + shape.Height * 0.7}\" x2=\"{shape.X + shape.Width * 0.2}\" y2=\"{shape.Y + shape.Height - 2}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + shape.Width / 2}\" y1=\"{shape.Y + shape.Height * 0.7}\" x2=\"{shape.X + shape.Width * 0.8}\" y2=\"{shape.Y + shape.Height - 2}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                break;
            }

            case "uml-package":
            {
                var tabW = Math.Min(60, Math.Round(shape.Width * 0.45));
                var tabH = Math.Min(20, Math.Round(shape.Height * 0.2));
                var tabD = FormattableString.Invariant(
                    $"M {shape.X + 1} {shape.Y + tabH} L {shape.X + 1} {shape.Y + 1} L {shape.X + tabW} {shape.Y + 1} L {shape.X + tabW} {shape.Y + tabH}"
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <path d=\"{tabD}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + tabH}\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - tabH - 1)}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                break;
            }

            case "sticky-note":
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" rx=\"4\" ry=\"4\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - 2)}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                if (!string.IsNullOrWhiteSpace(shape.AuthorName) && shape.ShowAuthor != false)
                {
                    sb.AppendLine(
                        FormattableString.Invariant(
                            $"      <text x=\"{shape.X + 10}\" y=\"{shape.Y + shape.Height - 10}\" font-size=\"11\" fill=\"{EscapeXml(textColor)}\" opacity=\"0.75\">{EscapeXml(shape.AuthorName)}</text>"
                        )
                    );
                }
                break;

            case "sticky-pad":
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 6}\" y=\"{shape.Y + 6}\" rx=\"4\" ry=\"4\" width=\"{Math.Max(1, shape.Width - 8)}\" height=\"{Math.Max(1, shape.Height - 8)}\" fill=\"rgba(0, 0, 0, 0.12)\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 3}\" y=\"{shape.Y + 3}\" rx=\"4\" ry=\"4\" width=\"{Math.Max(1, shape.Width - 6)}\" height=\"{Math.Max(1, shape.Height - 6)}\" fill=\"{EscapeXml(fill)}\" opacity=\"0.75\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" rx=\"4\" ry=\"4\" width=\"{Math.Max(1, shape.Width - 4)}\" height=\"{Math.Max(1, shape.Height - 4)}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" rx=\"4\" ry=\"4\" width=\"{Math.Max(1, shape.Width - 4)}\" height=\"16\" fill=\"rgba(0, 0, 0, 0.08)\" />"
                    )
                );
                break;

            case "frame":
            {
                var frameFill = string.IsNullOrWhiteSpace(shape.FillColor)
                    ? "rgba(128, 128, 128, 0.03)"
                    : fill;
                var frameStroke = string.IsNullOrWhiteSpace(shape.StrokeColor)
                    ? "rgba(140, 140, 160, 0.5)"
                    : stroke;
                var frameStrokeW = strokeWidth > 0 ? strokeWidth : 1.5;
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" rx=\"4\" ry=\"4\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - 2)}\" fill=\"{EscapeXml(frameFill)}\" stroke=\"{EscapeXml(frameStroke)}\" stroke-width=\"{frameStrokeW}\" stroke-dasharray=\"6,4\" />"
                    )
                );
                var frameTitle = string.IsNullOrWhiteSpace(shape.Text) ? "Frame" : shape.Text;
                var tabWidth = Math.Min(shape.Width, frameTitle.Length * 8 + 32);
                sb.AppendLine("      <g class=\"frame-header\">");
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"        <rect x=\"{shape.X}\" y=\"{shape.Y - 22}\" width=\"{tabWidth}\" height=\"22\" rx=\"4\" fill=\"rgba(100, 100, 120, 0.15)\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"        <text x=\"{shape.X + 8}\" y=\"{shape.Y - 6}\" font-size=\"11\" font-weight=\"600\" fill=\"{EscapeXml(textColor)}\"># {EscapeXml(frameTitle)}</text>"
                    )
                );
                sb.AppendLine("      </g>");
                break;
            }

            default:
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - 2)}\" fill=\"{EscapeXml(fill)}\" stroke=\"{EscapeXml(stroke)}\" stroke-width=\"{strokeWidth}\" />"
                    )
                );
                break;
        }

        if (
            shape.Type is not "uml-class" and not "uml-interface" and not "frame"
            && !string.IsNullOrWhiteSpace(shape.Text)
        )
        {
            var padding = shape.Type == "sticky-note" ? 12.0 : 8.0;
            var usableWidth = Math.Max(20, shape.Width - padding * 2);
            var fontSize = ComputeFittingFontSize(
                shape.Text,
                shape.Width,
                shape.Height,
                shape.FontSize ?? 14
            );
            var lines = WrapTextLines(shape.Text, usableWidth, fontSize, shape.IsBold == true);
            if (lines.Count > 0)
            {
                AppendTextLines(
                    sb,
                    lines,
                    shape.X + padding,
                    shape.Y + padding,
                    shape.Width - padding * 2,
                    shape.Height - padding * 2,
                    fontSize,
                    textColor,
                    shape.TextAlign ?? "center",
                    shape.VerticalAlign ?? "middle",
                    shape.IsBold == true,
                    shape.IsItalic == true,
                    shape.IsUnderline == true
                );
            }
        }

        sb.AppendLine("    </g>");
    }

    private static void AppendTextLines(
        StringBuilder sb,
        IReadOnlyList<string> lines,
        double x,
        double y,
        double width,
        double height,
        double fontSize,
        string color,
        string textAlign = "center",
        string verticalAlign = "middle",
        bool isBold = false,
        bool isItalic = false,
        bool isUnderline = false
    )
    {
        if (lines.Count == 0)
        {
            return;
        }

        var lineHeight = Math.Max(16, Math.Round(fontSize * 1.35));
        var totalTextHeight = lines.Count * lineHeight;

        var startY = verticalAlign switch
        {
            "top" => y + fontSize,
            "bottom" => y + height - totalTextHeight + fontSize,
            _ => y + (height - totalTextHeight) / 2.0 + fontSize * 0.85,
        };

        double anchorX;
        string textAnchor;
        switch (textAlign)
        {
            case "left":
                anchorX = x;
                textAnchor = "start";
                break;
            case "right":
                anchorX = x + width;
                textAnchor = "end";
                break;
            default:
                anchorX = x + width / 2.0;
                textAnchor = "middle";
                break;
        }

        var weightAttr = isBold ? " font-weight=\"bold\"" : string.Empty;
        var styleAttr = isItalic ? " font-style=\"italic\"" : string.Empty;
        var decorAttr = isUnderline ? " text-decoration=\"underline\"" : string.Empty;

        sb.Append(
            FormattableString.Invariant(
                $"      <text x=\"{anchorX:0.##}\" y=\"{startY:0.##}\" text-anchor=\"{textAnchor}\" font-size=\"{fontSize:0.##}\" fill=\"{EscapeXml(color)}\"{weightAttr}{styleAttr}{decorAttr}>"
            )
        );
        for (var i = 0; i < lines.Count; i++)
        {
            var dy = i == 0 ? 0 : lineHeight;
            var content = string.IsNullOrEmpty(lines[i]) ? "&#160;" : EscapeXml(lines[i]);
            sb.Append(
                FormattableString.Invariant(
                    $"<tspan x=\"{anchorX:0.##}\" dy=\"{dy:0.##}\">{content}</tspan>"
                )
            );
        }
        sb.AppendLine("</text>");
    }

    private static List<RenderedSvgConnection> BuildRenderedConnections(
        IReadOnlyList<CanvasConnectionDto> connections,
        IReadOnlyDictionary<string, CanvasShapeDto> shapeMap
    )
    {
        var result = new List<RenderedSvgConnection>(connections.Count);
        foreach (var conn in connections)
        {
            if (!shapeMap.TryGetValue(conn.SourceShapeId, out var sourceShape))
            {
                continue;
            }

            var start = GetShapeAnchorPoint(sourceShape, conn.SourceAnchor);
            CanvasPointDto end;
            if (
                !string.IsNullOrWhiteSpace(conn.TargetShapeId)
                && shapeMap.TryGetValue(conn.TargetShapeId, out var targetShape)
                && !string.IsNullOrWhiteSpace(conn.TargetAnchor)
            )
            {
                end = GetShapeAnchorPoint(targetShape, conn.TargetAnchor);
            }
            else if (conn.TargetPoint is not null)
            {
                end = conn.TargetPoint;
            }
            else
            {
                continue;
            }

            var isSelfLoop =
                conn.TargetShapeId == conn.SourceShapeId
                && !string.IsNullOrWhiteSpace(conn.TargetAnchor)
                && conn.SourceAnchor != conn.TargetAnchor;

            var (path, midpoint, points) = ComputeConnectionPath(
                start,
                end,
                conn.Routing,
                conn.SourceAnchor,
                conn.TargetAnchor,
                conn.Waypoints,
                isSelfLoop ? sourceShape : null
            );

            var dashArray = conn.Pattern switch
            {
                "dashed" => "6,4",
                "dotted" => "2,3",
                _ => null,
            };

            result.Add(new RenderedSvgConnection(conn, path, midpoint, points, dashArray));
        }
        return result;
    }

    private static CanvasPointDto GetShapeAnchorPoint(CanvasShapeDto shape, string anchor) =>
        anchor switch
        {
            "top" => new CanvasPointDto(shape.X + shape.Width / 2.0, shape.Y),
            "right" => new CanvasPointDto(shape.X + shape.Width, shape.Y + shape.Height / 2.0),
            "bottom" => new CanvasPointDto(shape.X + shape.Width / 2.0, shape.Y + shape.Height),
            "left" => new CanvasPointDto(shape.X, shape.Y + shape.Height / 2.0),
            _ => new CanvasPointDto(shape.X + shape.Width, shape.Y + shape.Height / 2.0),
        };

    private static (
        string Path,
        CanvasPointDto Midpoint,
        List<CanvasPointDto> Points
    ) ComputeConnectionPath(
        CanvasPointDto start,
        CanvasPointDto end,
        string routing,
        string? sourceAnchor,
        string? targetAnchor,
        IReadOnlyList<CanvasPointDto>? waypoints,
        CanvasShapeDto? selfLoopShape
    )
    {
        if (
            selfLoopShape is not null
            && !string.IsNullOrWhiteSpace(sourceAnchor)
            && !string.IsNullOrWhiteSpace(targetAnchor)
            && sourceAnchor != targetAnchor
            && (waypoints is null || waypoints.Count == 0)
        )
        {
            const double stub = 28;
            var xLeft = selfLoopShape.X - stub;
            var xRight = selfLoopShape.X + selfLoopShape.Width + stub;
            var yTop = selfLoopShape.Y - stub;
            var yBottom = selfLoopShape.Y + selfLoopShape.Height + stub;

            List<CanvasPointDto> loopPts = (sourceAnchor, targetAnchor) switch
            {
                ("bottom", "left") =>
                [
                    start,
                    new(start.X, yBottom),
                    new(xLeft, yBottom),
                    new(xLeft, end.Y),
                    end,
                ],
                ("bottom", "right") =>
                [
                    start,
                    new(start.X, yBottom),
                    new(xRight, yBottom),
                    new(xRight, end.Y),
                    end,
                ],
                ("bottom", "top") =>
                [
                    start,
                    new(start.X, yBottom),
                    new(xRight, yBottom),
                    new(xRight, yTop),
                    new(end.X, yTop),
                    end,
                ],
                ("top", "left") =>
                [
                    start,
                    new(start.X, yTop),
                    new(xLeft, yTop),
                    new(xLeft, end.Y),
                    end,
                ],
                ("top", "right") =>
                [
                    start,
                    new(start.X, yTop),
                    new(xRight, yTop),
                    new(xRight, end.Y),
                    end,
                ],
                ("top", "bottom") =>
                [
                    start,
                    new(start.X, yTop),
                    new(xRight, yTop),
                    new(xRight, yBottom),
                    new(end.X, yBottom),
                    end,
                ],
                ("left", "top") =>
                [
                    start,
                    new(xLeft, start.Y),
                    new(xLeft, yTop),
                    new(end.X, yTop),
                    end,
                ],
                ("left", "bottom") =>
                [
                    start,
                    new(xLeft, start.Y),
                    new(xLeft, yBottom),
                    new(end.X, yBottom),
                    end,
                ],
                ("left", "right") =>
                [
                    start,
                    new(xLeft, start.Y),
                    new(xLeft, yBottom),
                    new(xRight, yBottom),
                    new(xRight, end.Y),
                    end,
                ],
                ("right", "top") =>
                [
                    start,
                    new(xRight, start.Y),
                    new(xRight, yTop),
                    new(end.X, yTop),
                    end,
                ],
                ("right", "bottom") =>
                [
                    start,
                    new(xRight, start.Y),
                    new(xRight, yBottom),
                    new(end.X, yBottom),
                    end,
                ],
                ("right", "left") =>
                [
                    start,
                    new(xRight, start.Y),
                    new(xRight, yBottom),
                    new(xLeft, yBottom),
                    new(xLeft, end.Y),
                    end,
                ],
                _ => [start, end],
            };

            return BuildPolylinePath(loopPts);
        }

        var pts = new List<CanvasPointDto> { start };
        if (waypoints is { Count: > 0 })
        {
            pts.AddRange(waypoints);
        }
        pts.Add(end);

        if (routing == "straight")
        {
            return BuildPolylinePath(pts);
        }

        if (routing == "curved")
        {
            var startNormal = GetAnchorNormal(sourceAnchor);
            var endNormal = GetAnchorNormal(targetAnchor);

            if (pts.Count == 2)
            {
                var dist = double.Hypot(end.X - start.X, end.Y - start.Y);
                var stubLen = Math.Max(28, dist * 0.35);

                var cx1 = startNormal.HasValue
                    ? start.X + startNormal.Value.dx * stubLen
                    : start.X + (end.X - start.X) * 0.35;
                var cy1 = startNormal.HasValue ? start.Y + startNormal.Value.dy * stubLen : start.Y;

                var cx2 = endNormal.HasValue
                    ? end.X + endNormal.Value.dx * stubLen
                    : end.X - (end.X - start.X) * 0.35;
                var cy2 = endNormal.HasValue ? end.Y + endNormal.Value.dy * stubLen : end.Y;

                var path = FormattableString.Invariant(
                    $"M {start.X} {start.Y} C {cx1:0.##} {cy1:0.##}, {cx2:0.##} {cy2:0.##}, {end.X} {end.Y}"
                );
                var mid = new CanvasPointDto(
                    Math.Round(0.125 * start.X + 0.375 * cx1 + 0.375 * cx2 + 0.125 * end.X),
                    Math.Round(0.125 * start.Y + 0.375 * cy1 + 0.375 * cy2 + 0.125 * end.Y)
                );
                return (path, mid, pts);
            }

            var splinePath = new StringBuilder(
                FormattableString.Invariant($"M {pts[0].X} {pts[0].Y}")
            );
            for (var i = 0; i < pts.Count - 1; i++)
            {
                var p1 = pts[i];
                var p2 = pts[i + 1];
                var segDist = double.Hypot(p2.X - p1.X, p2.Y - p1.Y);
                var tangentScale = Math.Max(28, segDist * 0.4);

                double cp1x,
                    cp1y;
                if (i == 0 && startNormal.HasValue)
                {
                    cp1x = p1.X + startNormal.Value.dx * tangentScale;
                    cp1y = p1.Y + startNormal.Value.dy * tangentScale;
                }
                else
                {
                    var p0 = i > 0 ? pts[i - 1] : p1;
                    cp1x = p1.X + (p2.X - p0.X) / 6.0;
                    cp1y = p1.Y + (p2.Y - p0.Y) / 6.0;
                }

                double cp2x,
                    cp2y;
                if (i == pts.Count - 2 && endNormal.HasValue)
                {
                    cp2x = p2.X + endNormal.Value.dx * tangentScale;
                    cp2y = p2.Y + endNormal.Value.dy * tangentScale;
                }
                else
                {
                    var p3 = i + 2 < pts.Count ? pts[i + 2] : p2;
                    cp2x = p2.X - (p3.X - p1.X) / 6.0;
                    cp2y = p2.Y - (p3.Y - p1.Y) / 6.0;
                }

                splinePath.Append(
                    FormattableString.Invariant(
                        $" C {cp1x:0.##} {cp1y:0.##}, {cp2x:0.##} {cp2y:0.##}, {p2.X} {p2.Y}"
                    )
                );
            }

            return (splinePath.ToString(), pts[pts.Count / 2], pts);
        }

        // Orthogonal routing
        const double stubDist = 20;
        var pStartStub = GetAnchorOffset(start, sourceAnchor, stubDist);
        var pEndStub = GetAnchorOffset(end, targetAnchor, stubDist);
        List<CanvasPointDto> orthoPts;

        if (waypoints is { Count: > 0 })
        {
            var allPts = new List<CanvasPointDto> { start, pStartStub };
            allPts.AddRange(waypoints);
            allPts.Add(pEndStub);
            allPts.Add(end);

            orthoPts = [start];
            for (var i = 1; i < allPts.Count; i++)
            {
                var pPrev = allPts[i - 1];
                var pCurr = allPts[i];
                if (Math.Abs(pPrev.X - pCurr.X) > 1 && Math.Abs(pPrev.Y - pCurr.Y) > 1)
                {
                    var midX = (pPrev.X + pCurr.X) / 2.0;
                    orthoPts.Add(new(midX, pPrev.Y));
                    orthoPts.Add(new(midX, pCurr.Y));
                }
                orthoPts.Add(pCurr);
            }
        }
        else if (
            !string.IsNullOrEmpty(sourceAnchor)
            && !string.IsNullOrEmpty(targetAnchor)
            && sourceAnchor == targetAnchor
        )
        {
            orthoPts = sourceAnchor switch
            {
                "bottom" =>
                [
                    start,
                    new(start.X, Math.Max(start.Y, end.Y) + stubDist),
                    new(end.X, Math.Max(start.Y, end.Y) + stubDist),
                    end,
                ],
                "top" =>
                [
                    start,
                    new(start.X, Math.Min(start.Y, end.Y) - stubDist),
                    new(end.X, Math.Min(start.Y, end.Y) - stubDist),
                    end,
                ],
                "left" =>
                [
                    start,
                    new(Math.Min(start.X, end.X) - stubDist, start.Y),
                    new(Math.Min(start.X, end.X) - stubDist, end.Y),
                    end,
                ],
                _ =>
                [
                    start,
                    new(Math.Max(start.X, end.X) + stubDist, start.Y),
                    new(Math.Max(start.X, end.X) + stubDist, end.Y),
                    end,
                ],
            };
        }
        else if (sourceAnchor is "top" or "bottom")
        {
            if (targetAnchor is "top" or "bottom")
            {
                var isOpposite =
                    (
                        sourceAnchor == "bottom"
                        && targetAnchor == "top"
                        && end.Y >= start.Y + 2 * stubDist
                    )
                    || (
                        sourceAnchor == "top"
                        && targetAnchor == "bottom"
                        && start.Y >= end.Y + 2 * stubDist
                    );
                if (isOpposite)
                {
                    var midY = (start.Y + end.Y) / 2.0;
                    orthoPts = [start, new(start.X, midY), new(end.X, midY), end];
                }
                else
                {
                    var commonX =
                        start.X <= end.X
                            ? Math.Min(start.X, end.X) - 2 * stubDist
                            : Math.Max(start.X, end.X) + 2 * stubDist;
                    orthoPts =
                    [
                        start,
                        pStartStub,
                        new(commonX, pStartStub.Y),
                        new(commonX, pEndStub.Y),
                        pEndStub,
                        end,
                    ];
                }
            }
            else
            {
                var isTargetInDir =
                    sourceAnchor == "bottom" ? end.Y >= pStartStub.Y : end.Y <= pStartStub.Y;
                var isSourceEntering = targetAnchor switch
                {
                    "left" => start.X <= pEndStub.X,
                    "right" => start.X >= pEndStub.X,
                    _ => true,
                };
                if (isTargetInDir && isSourceEntering)
                {
                    orthoPts = [start, new(start.X, end.Y), end];
                }
                else
                {
                    var midY = isTargetInDir ? (pStartStub.Y + end.Y) / 2.0 : pStartStub.Y;
                    orthoPts = [start, new(start.X, midY), new(pEndStub.X, midY), pEndStub, end];
                }
            }
        }
        else if (sourceAnchor is "left" or "right")
        {
            if (targetAnchor is "left" or "right")
            {
                var isOpposite =
                    (
                        sourceAnchor == "right"
                        && targetAnchor == "left"
                        && end.X >= start.X + 2 * stubDist
                    )
                    || (
                        sourceAnchor == "left"
                        && targetAnchor == "right"
                        && start.X >= end.X + 2 * stubDist
                    );
                if (isOpposite)
                {
                    var midX = (start.X + end.X) / 2.0;
                    orthoPts = [start, new(midX, start.Y), new(midX, end.Y), end];
                }
                else
                {
                    var commonY =
                        start.Y <= end.Y
                            ? Math.Min(start.Y, end.Y) - 2 * stubDist
                            : Math.Max(start.Y, end.Y) + 2 * stubDist;
                    orthoPts =
                    [
                        start,
                        pStartStub,
                        new(pStartStub.X, commonY),
                        new(pEndStub.X, commonY),
                        pEndStub,
                        end,
                    ];
                }
            }
            else
            {
                var isTargetInDir =
                    sourceAnchor == "right" ? end.X >= pStartStub.X : end.X <= pStartStub.X;
                var isSourceEntering = targetAnchor switch
                {
                    "top" => start.Y <= pEndStub.Y,
                    "bottom" => start.Y >= pEndStub.Y,
                    _ => true,
                };
                if (isTargetInDir && isSourceEntering)
                {
                    orthoPts = [start, new(end.X, start.Y), end];
                }
                else
                {
                    var midX = isTargetInDir ? (pStartStub.X + end.X) / 2.0 : pStartStub.X;
                    orthoPts = [start, new(midX, start.Y), new(midX, pEndStub.Y), pEndStub, end];
                }
            }
        }
        else
        {
            var midX = (start.X + end.X) / 2.0;
            orthoPts = [start, new(midX, start.Y), new(midX, end.Y), end];
        }

        // Collapse nearly collinear intermediate points
        var simplified = new List<CanvasPointDto>();
        foreach (var pt in orthoPts)
        {
            if (simplified.Count >= 2)
            {
                var p1 = simplified[^2];
                var p2 = simplified[^1];
                if (
                    (Math.Abs(p1.X - p2.X) <= 4 && Math.Abs(p2.X - pt.X) <= 4)
                    || (Math.Abs(p1.Y - p2.Y) <= 4 && Math.Abs(p2.Y - pt.Y) <= 4)
                )
                {
                    simplified[^1] = pt;
                    continue;
                }
            }
            simplified.Add(pt);
        }

        return BuildPolylinePath(simplified.Count >= 2 ? simplified : orthoPts);
    }

    private static (
        string Path,
        CanvasPointDto Midpoint,
        List<CanvasPointDto> Points
    ) BuildPolylinePath(List<CanvasPointDto> pts)
    {
        var path = new StringBuilder(FormattableString.Invariant($"M {pts[0].X} {pts[0].Y}"));
        double totalLength = 0;
        var segLengths = new double[Math.Max(0, pts.Count - 1)];

        for (var i = 1; i < pts.Count; i++)
        {
            path.Append(FormattableString.Invariant($" L {pts[i].X} {pts[i].Y}"));
            var len = double.Hypot(pts[i].X - pts[i - 1].X, pts[i].Y - pts[i - 1].Y);
            segLengths[i - 1] = len;
            totalLength += len;
        }

        var mid = pts[0];
        if (totalLength > 0)
        {
            var half = totalLength / 2.0;
            double acc = 0;
            for (var i = 0; i < segLengths.Length; i++)
            {
                if (acc + segLengths[i] >= half && segLengths[i] > 0)
                {
                    var ratio = (half - acc) / segLengths[i];
                    mid = new CanvasPointDto(
                        Math.Round(pts[i].X + (pts[i + 1].X - pts[i].X) * ratio),
                        Math.Round(pts[i].Y + (pts[i + 1].Y - pts[i].Y) * ratio)
                    );
                    break;
                }
                acc += segLengths[i];
            }
        }

        return (path.ToString(), mid, pts);
    }

    private static (double dx, double dy)? GetAnchorNormal(string? anchor) =>
        anchor switch
        {
            "top" => (0, -1),
            "bottom" => (0, 1),
            "left" => (-1, 0),
            "right" => (1, 0),
            _ => null,
        };

    private static CanvasPointDto GetAnchorOffset(CanvasPointDto pt, string? anchor, double stub) =>
        anchor switch
        {
            "top" => new(pt.X, pt.Y - stub),
            "bottom" => new(pt.X, pt.Y + stub),
            "left" => new(pt.X - stub, pt.Y),
            "right" => new(pt.X + stub, pt.Y),
            _ => pt,
        };

    private static (int MinX, int MinY, int Width, int Height) ComputeExportBounds(
        IReadOnlyList<CanvasShapeDto> shapes,
        IReadOnlyList<RenderedSvgConnection> connections,
        CanvasShapeDto? targetFrame
    )
    {
        if (targetFrame is not null)
        {
            return (
                (int)Math.Round(targetFrame.X),
                (int)Math.Round(targetFrame.Y),
                Math.Max(1, (int)Math.Round(targetFrame.Width)),
                Math.Max(1, (int)Math.Round(targetFrame.Height))
            );
        }

        if (shapes.Count == 0 && connections.Count == 0)
        {
            return (0, 0, 800, 600);
        }

        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;

        foreach (var s in shapes)
        {
            var sHeight = s.Height;
            if (s.Type == "uml-class")
            {
                var (cn, attrs, methods) = DiagramCatalog.ParseUmlClassText(s.Text);
                sHeight = Math.Max(
                    sHeight,
                    DiagramCatalog.ComputeUmlClassRequiredHeight(
                        cn,
                        attrs,
                        methods,
                        s.FontSize ?? 13,
                        s.Width
                    )
                );
            }
            else if (s.Type == "uml-interface")
            {
                var (iface, methods) = DiagramCatalog.ParseUmlInterfaceText(s.Text);
                sHeight = Math.Max(
                    sHeight,
                    DiagramCatalog.ComputeUmlInterfaceRequiredHeight(
                        iface,
                        methods,
                        s.FontSize ?? 13,
                        s.Width
                    )
                );
            }

            minX = Math.Min(minX, s.X);
            minY = Math.Min(minY, s.Type == "frame" ? s.Y - 24 : s.Y);
            maxX = Math.Max(maxX, s.X + s.Width);
            maxY = Math.Max(maxY, s.Y + sHeight);
        }

        foreach (var conn in connections)
        {
            foreach (var pt in conn.Points)
            {
                minX = Math.Min(minX, pt.X);
                minY = Math.Min(minY, pt.Y);
                maxX = Math.Max(maxX, pt.X);
                maxY = Math.Max(maxY, pt.Y);
            }
        }

        if (!double.IsFinite(minX) || !double.IsFinite(minY))
        {
            return (0, 0, 800, 600);
        }

        const int padding = 40;
        var pMinX = (int)Math.Round(minX) - padding;
        var pMinY = (int)Math.Round(minY) - padding;
        var pMaxX = (int)Math.Round(maxX) + padding;
        var pMaxY = (int)Math.Round(maxY) + padding;

        return (pMinX, pMinY, Math.Max(1, pMaxX - pMinX), Math.Max(1, pMaxY - pMinY));
    }

    private static double ComputeFittingFontSize(
        string? text,
        double width,
        double height,
        double baseSize = 14,
        double minSize = 10
    )
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return baseSize;
        }

        var plain = DiagramCatalog.NormalizeHtmlToText(text).Trim();
        if (string.IsNullOrEmpty(plain))
        {
            return baseSize;
        }

        var lines = plain.Split('\n').Length;
        var chars = plain.Length;
        var usableW = Math.Max(20, width - 24);
        var usableH = Math.Max(20, height - 20);

        var size = baseSize;
        while (size > minSize)
        {
            var charsPerLine = Math.Max(1, (int)Math.Floor(usableW / (size * 0.55)));
            var estLines = Math.Max(lines, (int)Math.Ceiling(chars / (double)charsPerLine));
            var neededH = estLines * (size * 1.35);
            if (neededH <= usableH)
            {
                break;
            }
            size -= 1;
        }

        return Math.Max(minSize, size);
    }

    private static List<string> WrapTextLines(
        string? raw,
        double maxWidth,
        double fontSize,
        bool bold
    )
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var normalized = DiagramCatalog.NormalizeHtmlToText(raw);
        if (string.IsNullOrEmpty(normalized))
        {
            return [];
        }

        var rawLines = normalized.Split('\n').Select(l => l.TrimEnd()).ToList();
        if (maxWidth <= 0)
        {
            return rawLines;
        }

        var factor = bold ? 0.62 : 0.56;
        double EstimateWidth(string s) => s.Length * fontSize * factor;

        var result = new List<string>();
        foreach (var paragraph in rawLines)
        {
            if (string.IsNullOrEmpty(paragraph))
            {
                result.Add(string.Empty);
                continue;
            }

            if (EstimateWidth(paragraph) <= maxWidth)
            {
                result.Add(paragraph);
                continue;
            }

            var words = paragraph.Split(' ');
            var current = string.Empty;
            foreach (var word in words)
            {
                if (string.IsNullOrEmpty(word))
                {
                    if (!string.IsNullOrEmpty(current))
                    {
                        current += ' ';
                    }
                    continue;
                }

                var test = string.IsNullOrEmpty(current) ? word : $"{current} {word}";
                if (EstimateWidth(test) <= maxWidth)
                {
                    current = test;
                }
                else
                {
                    if (!string.IsNullOrEmpty(current))
                    {
                        result.Add(current);
                        current = string.Empty;
                    }

                    if (EstimateWidth(word) > maxWidth)
                    {
                        var remaining = word;
                        while (remaining.Length > 0)
                        {
                            var chunkLen = 1;
                            while (
                                chunkLen < remaining.Length
                                && EstimateWidth(remaining[..(chunkLen + 1)]) <= maxWidth
                            )
                            {
                                chunkLen++;
                            }

                            if (chunkLen >= remaining.Length)
                            {
                                current = remaining;
                                break;
                            }

                            result.Add(remaining[..chunkLen]);
                            remaining = remaining[chunkLen..];
                        }
                    }
                    else
                    {
                        current = word;
                    }
                }
            }

            if (!string.IsNullOrEmpty(current))
            {
                result.Add(current);
            }
        }

        return result;
    }

    public static string EscapeXml(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&apos;", StringComparison.Ordinal);
    }
}

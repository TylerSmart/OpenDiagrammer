using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using App.Core.Exceptions;

namespace App.Core.Boards;

public static partial class BoardSvgExporter
{
    private const string FontFamilyStack =
        "DejaVu Sans, Liberation Sans, Segoe UI, Helvetica, Arial, sans-serif";

    private sealed record SvgColorValue(string ColorHex, double? Opacity);

    private sealed record RenderedSvgConnection(
        CanvasConnectionDto Source,
        ConnectionRouteDto Route,
        string PathData,
        string StrokeHex,
        double? StrokeOpacity,
        int MarkerIndex,
        string? DashArray
    );

    public static (int Width, int Height, string Svg) ExportSvg(
        CanvasDiagramDataDto diagram,
        string? frameId = null,
        bool isDark = false,
        bool transparentBackground = false,
        bool includeAnnotations = false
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
        var markerColors = new List<string>();
        var markerColorIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var renderedConnections = BuildRenderedConnections(
            connections,
            shapeMap,
            isDark,
            markerColors,
            markerColorIndex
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

        var (minX, minY, width, height) = ComputeExportBounds(
            shapesToRender,
            renderedConnections,
            targetFrame
        );

        var framesToRender = shapesToRender.Where(s => s.Type == "frame").ToList();
        var nonFramesToRender = shapesToRender.Where(s => s.Type != "frame").ToList();

        var sb = new StringBuilder();
        sb.AppendLine(
            FormattableString.Invariant(
                $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"{minX} {minY} {width} {height}\" width=\"{width}\" height=\"{height}\" font-family=\"{FontFamilyStack}\">"
            )
        );
        sb.AppendLine("  <defs>");
        for (var i = 0; i < markerColors.Count; i++)
        {
            var markerColor = EscapeXml(markerColors[i]);
            sb.AppendLine(
                FormattableString.Invariant(
                    $"    <marker id=\"arrow-end-{i}\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"6\" markerHeight=\"6\" orient=\"auto\">"
                )
            );
            sb.AppendLine($"      <path d=\"M 0 1 L 10 5 L 0 9 z\" fill=\"{markerColor}\" />");
            sb.AppendLine("    </marker>");
            sb.AppendLine(
                FormattableString.Invariant(
                    $"    <marker id=\"arrow-start-{i}\" viewBox=\"0 0 10 10\" refX=\"1\" refY=\"5\" markerWidth=\"6\" markerHeight=\"6\" orient=\"auto\">"
                )
            );
            sb.AppendLine($"      <path d=\"M 10 1 L 0 5 L 10 9 z\" fill=\"{markerColor}\" />");
            sb.AppendLine("    </marker>");
        }
        sb.AppendLine("    <style>");
        sb.AppendLine(
            "      text { font-family: \"DejaVu Sans\", \"Liberation Sans\", -apple-system, BlinkMacSystemFont, \"Segoe UI\", Roboto, Helvetica, Arial, sans-serif; }"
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
            var frameFill = ResolveSvgColor(targetFrame.FillColor, isDark, "transparent");
            sb.AppendLine(
                FormattableString.Invariant(
                    $"  <rect x=\"{minX}\" y=\"{minY}\" width=\"{width}\" height=\"{height}\" fill=\"{EscapeXml(frameFill.ColorHex)}\"{FormatOpacityAttr("fill-opacity", frameFill.Opacity)} />"
                )
            );
        }

        if (includeAnnotations)
        {
            RenderCoordinateGrid(sb, minX, minY, width, height, isDark);
        }

        if (framesToRender.Count > 0)
        {
            sb.AppendLine("  <!-- Frames -->");
            sb.AppendLine("  <g class=\"frames-layer\">");
            foreach (var frame in framesToRender)
            {
                RenderShapeSvg(sb, frame, isDark);
            }
            sb.AppendLine("  </g>");
        }

        if (renderedConnections.Count > 0)
        {
            sb.AppendLine("  <!-- Connections -->");
            sb.AppendLine("  <g class=\"connections-layer\">");
            foreach (var conn in renderedConnections)
            {
                var strokeWidth = conn.Source.StrokeWidth > 0 ? conn.Source.StrokeWidth : 2;
                var strokeOpacityAttr = FormatOpacityAttr("stroke-opacity", conn.StrokeOpacity);
                var dashAttr = conn.DashArray is not null
                    ? $" stroke-dasharray=\"{conn.DashArray}\""
                    : string.Empty;
                var startAttr = string.Equals(
                    conn.Source.StartMarker,
                    "arrow",
                    StringComparison.OrdinalIgnoreCase
                )
                    ? $" marker-start=\"url(#arrow-start-{conn.MarkerIndex})\""
                    : string.Empty;
                var endAttr = string.Equals(
                    conn.Source.EndMarker,
                    "arrow",
                    StringComparison.OrdinalIgnoreCase
                )
                    ? $" marker-end=\"url(#arrow-end-{conn.MarkerIndex})\""
                    : string.Empty;

                sb.AppendLine(
                    FormattableString.Invariant(
                        $"    <path d=\"{conn.PathData}\" fill=\"none\" stroke=\"{EscapeXml(conn.StrokeHex)}\" stroke-width=\"{strokeWidth}\"{strokeOpacityAttr}{dashAttr}{startAttr}{endAttr} />"
                    )
                );

                if (!string.IsNullOrWhiteSpace(conn.Source.Text))
                {
                    var labelBg = isDark ? "#1e1e24" : "#ffffff";
                    var rectW = conn.Source.Text.Length * 6.8 + 16;
                    var rectH = 24.0;
                    var rectX = conn.Route.Midpoint.X - (conn.Source.Text.Length * 3.4 + 8);
                    var rectY = conn.Route.Midpoint.Y - 12;

                    sb.AppendLine("    <g class=\"connection-label\">");
                    sb.AppendLine(
                        FormattableString.Invariant(
                            $"      <rect x=\"{rectX:0.##}\" y=\"{rectY:0.##}\" width=\"{rectW:0.##}\" height=\"{rectH:0.##}\" rx=\"4\" fill=\"{labelBg}\" stroke=\"{EscapeXml(conn.StrokeHex)}\" stroke-width=\"1\" />"
                        )
                    );
                    sb.AppendLine(
                        FormattableString.Invariant(
                            $"      <text x=\"{conn.Route.Midpoint.X:0.##}\" y=\"{conn.Route.Midpoint.Y + 4:0.##}\" text-anchor=\"middle\" font-size=\"12\" fill=\"{EscapeXml(conn.StrokeHex)}\">{EscapeXml(conn.Source.Text)}</text>"
                        )
                    );
                    sb.AppendLine("    </g>");
                }
            }
            sb.AppendLine("  </g>");
        }

        sb.AppendLine("  <!-- Shapes -->");
        sb.AppendLine("  <g class=\"shapes-layer\">");
        foreach (var shape in nonFramesToRender)
        {
            RenderShapeSvg(sb, shape, isDark);
        }
        sb.AppendLine("  </g>");

        if (includeAnnotations)
        {
            RenderAnnotationsOverlay(sb, shapesToRender, renderedConnections, minX, minY, isDark);
        }

        sb.Append("</svg>");

        return (width, height, sb.ToString());
    }

    private static List<RenderedSvgConnection> BuildRenderedConnections(
        IReadOnlyList<CanvasConnectionDto> connections,
        IReadOnlyDictionary<string, CanvasShapeDto> shapeMap,
        bool isDark,
        List<string> markerColors,
        Dictionary<string, int> markerColorIndex
    )
    {
        var result = new List<RenderedSvgConnection>(connections.Count);
        foreach (var conn in connections)
        {
            if (DiagramGeometryAnalyzer.ComputeConnectionRoute(conn, shapeMap) is not { } computed)
            {
                continue;
            }

            var stroke = ResolveSvgColor(conn.StrokeColor, isDark, isDark ? "#d1d5db" : "#374151");

            if (!markerColorIndex.TryGetValue(stroke.ColorHex, out var markerIdx))
            {
                markerIdx = markerColors.Count;
                markerColors.Add(stroke.ColorHex);
                markerColorIndex[stroke.ColorHex] = markerIdx;
            }

            var dashArray = conn.Pattern switch
            {
                "dashed" => "6,4",
                "dotted" => "2,3",
                _ => null,
            };

            result.Add(
                new RenderedSvgConnection(
                    conn,
                    computed.Route,
                    computed.Path,
                    stroke.ColorHex,
                    stroke.Opacity,
                    markerIdx,
                    dashArray
                )
            );
        }

        return result;
    }

    private static void RenderShapeSvg(StringBuilder sb, CanvasShapeDto shape, bool isDark)
    {
        var fill = ResolveSvgColor(shape.FillColor, isDark, isDark ? "#1e1e24" : "#ffffff");
        var stroke = ResolveSvgColor(shape.StrokeColor, isDark, isDark ? "#d1d5db" : "#374151");
        var strokeWidth = shape.StrokeWidth;
        var textColor = shape.FillColor.Contains("inverse", StringComparison.OrdinalIgnoreCase)
            ? (isDark ? "#111827" : "#ffffff")
            : (isDark ? "#f3f4f6" : "#1f2937");

        var fillOpacityAttr = FormatOpacityAttr("fill-opacity", fill.Opacity);
        var strokeOpacityAttr = FormatOpacityAttr("stroke-opacity", stroke.Opacity);
        var shapeStyleAttrs =
            $"fill=\"{EscapeXml(fill.ColorHex)}\"{fillOpacityAttr} stroke=\"{EscapeXml(stroke.ColorHex)}\"{strokeOpacityAttr} stroke-width=\"{strokeWidth}\"";

        sb.AppendLine($"    <g id=\"shape-{EscapeXml(shape.Id)}\" class=\"shape-item\">");

        switch (shape.Type)
        {
            case "rectangle":
            case "flowchart-process":
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - 2)}\" {shapeStyleAttrs} />"
                    )
                );
                break;

            case "rounded-rectangle":
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" rx=\"12\" ry=\"12\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - 2)}\" {shapeStyleAttrs} />"
                    )
                );
                break;

            case "ellipse":
            case "uml-usecase":
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <ellipse cx=\"{shape.X + shape.Width / 2}\" cy=\"{shape.Y + shape.Height / 2}\" rx=\"{Math.Max(1, (shape.Width - 2) / 2)}\" ry=\"{Math.Max(1, (shape.Height - 2) / 2)}\" {shapeStyleAttrs} />"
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
                        $"      <polygon points=\"{pts}\" {shapeStyleAttrs} />"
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
                        $"      <polygon points=\"{pts}\" {shapeStyleAttrs} />"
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
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" rx=\"{shape.Height / 2}\" ry=\"{shape.Height / 2}\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - 2)}\" {shapeStyleAttrs} />"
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
                        $"      <polygon points=\"{pts}\" {shapeStyleAttrs} />"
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
                    FormattableString.Invariant($"      <path d=\"{d}\" {shapeStyleAttrs} />")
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
                    FormattableString.Invariant($"      <path d=\"{bodyD}\" {shapeStyleAttrs} />")
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <ellipse cx=\"{shape.X + w / 2}\" cy=\"{shape.Y + ry}\" rx=\"{Math.Max(1, (w - 2) / 2)}\" ry=\"{ry}\" {shapeStyleAttrs} />"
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
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, rectH - 2)}\" {shapeStyleAttrs} />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + 1}\" y1=\"{shape.Y + headerH}\" x2=\"{shape.X + shape.Width - 1}\" y2=\"{shape.Y + headerH}\" stroke=\"{EscapeXml(stroke.ColorHex)}\"{strokeOpacityAttr} stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + 1}\" y1=\"{shape.Y + headerH + attrH}\" x2=\"{shape.X + shape.Width - 1}\" y2=\"{shape.Y + headerH + attrH}\" stroke=\"{EscapeXml(stroke.ColorHex)}\"{strokeOpacityAttr} stroke-width=\"{strokeWidth}\" />"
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
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, rectH - 2)}\" {shapeStyleAttrs} />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + 1}\" y1=\"{shape.Y + headerH}\" x2=\"{shape.X + shape.Width - 1}\" y2=\"{shape.Y + headerH}\" stroke=\"{EscapeXml(stroke.ColorHex)}\"{strokeOpacityAttr} stroke-width=\"{strokeWidth}\" />"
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
                        $"      <circle cx=\"{shape.X + shape.Width / 2}\" cy=\"{headCy}\" r=\"{headR}\" {shapeStyleAttrs} />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + shape.Width / 2}\" y1=\"{shape.Y + shape.Height * 0.35}\" x2=\"{shape.X + shape.Width / 2}\" y2=\"{shape.Y + shape.Height * 0.7}\" stroke=\"{EscapeXml(stroke.ColorHex)}\"{strokeOpacityAttr} stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + shape.Width * 0.15}\" y1=\"{shape.Y + shape.Height * 0.45}\" x2=\"{shape.X + shape.Width * 0.85}\" y2=\"{shape.Y + shape.Height * 0.45}\" stroke=\"{EscapeXml(stroke.ColorHex)}\"{strokeOpacityAttr} stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + shape.Width / 2}\" y1=\"{shape.Y + shape.Height * 0.7}\" x2=\"{shape.X + shape.Width * 0.2}\" y2=\"{shape.Y + shape.Height - 2}\" stroke=\"{EscapeXml(stroke.ColorHex)}\"{strokeOpacityAttr} stroke-width=\"{strokeWidth}\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <line x1=\"{shape.X + shape.Width / 2}\" y1=\"{shape.Y + shape.Height * 0.7}\" x2=\"{shape.X + shape.Width * 0.8}\" y2=\"{shape.Y + shape.Height - 2}\" stroke=\"{EscapeXml(stroke.ColorHex)}\"{strokeOpacityAttr} stroke-width=\"{strokeWidth}\" />"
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
                    FormattableString.Invariant($"      <path d=\"{tabD}\" {shapeStyleAttrs} />")
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + tabH}\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - tabH - 1)}\" {shapeStyleAttrs} />"
                    )
                );
                break;
            }

            case "sticky-note":
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" rx=\"4\" ry=\"4\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - 2)}\" {shapeStyleAttrs} />"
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
                        $"      <rect x=\"{shape.X + 6}\" y=\"{shape.Y + 6}\" rx=\"4\" ry=\"4\" width=\"{Math.Max(1, shape.Width - 8)}\" height=\"{Math.Max(1, shape.Height - 8)}\" fill=\"#000000\" fill-opacity=\"0.12\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 3}\" y=\"{shape.Y + 3}\" rx=\"4\" ry=\"4\" width=\"{Math.Max(1, shape.Width - 6)}\" height=\"{Math.Max(1, shape.Height - 6)}\" fill=\"{EscapeXml(fill.ColorHex)}\" opacity=\"0.75\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" rx=\"4\" ry=\"4\" width=\"{Math.Max(1, shape.Width - 4)}\" height=\"{Math.Max(1, shape.Height - 4)}\" {shapeStyleAttrs} />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" rx=\"4\" ry=\"4\" width=\"{Math.Max(1, shape.Width - 4)}\" height=\"16\" fill=\"#000000\" fill-opacity=\"0.08\" />"
                    )
                );
                break;

            case "frame":
            {
                var frameFill = string.IsNullOrWhiteSpace(shape.FillColor)
                    ? new SvgColorValue("#808080", 0.03)
                    : fill;
                var frameStroke = string.IsNullOrWhiteSpace(shape.StrokeColor)
                    ? new SvgColorValue("#8c8ca0", 0.5)
                    : stroke;
                var frameStrokeW = strokeWidth > 0 ? strokeWidth : 1.5;
                var frameFillOpacityAttr = FormatOpacityAttr("fill-opacity", frameFill.Opacity);
                var frameStrokeOpacityAttr = FormatOpacityAttr(
                    "stroke-opacity",
                    frameStroke.Opacity
                );

                sb.AppendLine(
                    FormattableString.Invariant(
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" rx=\"4\" ry=\"4\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - 2)}\" fill=\"{EscapeXml(frameFill.ColorHex)}\"{frameFillOpacityAttr} stroke=\"{EscapeXml(frameStroke.ColorHex)}\"{frameStrokeOpacityAttr} stroke-width=\"{frameStrokeW}\" stroke-dasharray=\"6,4\" />"
                    )
                );
                var frameTitle = string.IsNullOrWhiteSpace(shape.Text) ? "Frame" : shape.Text;
                var tabWidth = Math.Min(shape.Width, frameTitle.Length * 8 + 32);
                sb.AppendLine("      <g class=\"frame-header\">");
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"        <rect x=\"{shape.X}\" y=\"{shape.Y - 22}\" width=\"{tabWidth}\" height=\"22\" rx=\"4\" fill=\"#646478\" fill-opacity=\"0.15\" />"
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
                        $"      <rect x=\"{shape.X + 1}\" y=\"{shape.Y + 1}\" width=\"{Math.Max(1, shape.Width - 2)}\" height=\"{Math.Max(1, shape.Height - 2)}\" {shapeStyleAttrs} />"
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

    private static void RenderCoordinateGrid(
        StringBuilder sb,
        int minX,
        int minY,
        int width,
        int height,
        bool isDark
    )
    {
        const int step = 200;
        var maxX = minX + width;
        var maxY = minY + height;
        var labelColor = isDark ? "#94a3b8" : "#64748b";

        sb.AppendLine("  <!-- Annotation Grid -->");
        sb.AppendLine("  <g class=\"annotations-grid\">");

        var firstX = ((int)Math.Ceiling(minX / (double)step)) * step;
        for (var x = firstX; x < maxX; x += step)
        {
            sb.AppendLine(
                FormattableString.Invariant(
                    $"    <line x1=\"{x}\" y1=\"{minY}\" x2=\"{x}\" y2=\"{maxY}\" stroke=\"#94a3b8\" stroke-opacity=\"0.28\" stroke-dasharray=\"4,4\" stroke-width=\"1\" />"
                )
            );
            sb.AppendLine(
                FormattableString.Invariant(
                    $"    <text x=\"{x + 4}\" y=\"{minY + 13}\" font-size=\"10\" fill=\"{labelColor}\" fill-opacity=\"0.85\">{x}</text>"
                )
            );
        }

        var firstY = ((int)Math.Ceiling(minY / (double)step)) * step;
        for (var y = firstY; y < maxY; y += step)
        {
            sb.AppendLine(
                FormattableString.Invariant(
                    $"    <line x1=\"{minX}\" y1=\"{y}\" x2=\"{maxX}\" y2=\"{y}\" stroke=\"#94a3b8\" stroke-opacity=\"0.28\" stroke-dasharray=\"4,4\" stroke-width=\"1\" />"
                )
            );
            sb.AppendLine(
                FormattableString.Invariant(
                    $"    <text x=\"{minX + 4}\" y=\"{Math.Max(minY + 12, y - 4)}\" font-size=\"10\" fill=\"{labelColor}\" fill-opacity=\"0.85\">{y}</text>"
                )
            );
        }

        sb.AppendLine("  </g>");
    }

    private static void RenderAnnotationsOverlay(
        StringBuilder sb,
        IReadOnlyList<CanvasShapeDto> shapes,
        IReadOnlyList<RenderedSvgConnection> connections,
        int minX,
        int minY,
        bool isDark
    )
    {
        var pillBg = isDark ? "#e2e8f0" : "#0f172a";
        var pillText = isDark ? "#0f172a" : "#ffffff";
        var connBg = isDark ? "#1e293b" : "#f1f5f9";
        var connStroke = isDark ? "#64748b" : "#475569";
        var connText = isDark ? "#e2e8f0" : "#334155";

        sb.AppendLine("  <!-- Annotations -->");
        sb.AppendLine("  <g class=\"annotations-layer\">");

        foreach (var shape in shapes)
        {
            if (shape.Type == "frame")
            {
                var tag = $"[{shape.Id}]";
                var tabW = tag.Length * 6.2 + 10;
                var bx = Math.Max(minX + 2, shape.X + shape.Width - tabW - 4);
                var by = Math.Max(minY + 2, shape.Y + 4);
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"    <rect x=\"{bx:0.##}\" y=\"{by:0.##}\" width=\"{tabW:0.##}\" height=\"16\" rx=\"3\" fill=\"{pillBg}\" fill-opacity=\"0.78\" />"
                    )
                );
                sb.AppendLine(
                    FormattableString.Invariant(
                        $"    <text x=\"{bx + 5:0.##}\" y=\"{by + 11.5:0.##}\" font-size=\"10\" font-weight=\"600\" fill=\"{pillText}\">{EscapeXml(tag)}</text>"
                    )
                );
                continue;
            }

            var idW = shape.Id.Length * 6.2 + 10;
            var idX = Math.Max(minX + 2, shape.X);
            var idY = shape.Y - 17 >= minY + 2 ? shape.Y - 17 : shape.Y + 2;
            sb.AppendLine(
                FormattableString.Invariant(
                    $"    <rect x=\"{idX:0.##}\" y=\"{idY:0.##}\" width=\"{idW:0.##}\" height=\"16\" rx=\"3\" fill=\"{pillBg}\" fill-opacity=\"0.85\" />"
                )
            );
            sb.AppendLine(
                FormattableString.Invariant(
                    $"    <text x=\"{idX + 5:0.##}\" y=\"{idY + 11.5:0.##}\" font-size=\"10\" font-weight=\"600\" fill=\"{pillText}\">{EscapeXml(shape.Id)}</text>"
                )
            );
        }

        foreach (var conn in connections)
        {
            var tag = $"[{conn.Source.Id}]";
            var tagW = tag.Length * 5.8 + 8;
            var tagX = Math.Max(minX + 2, conn.Route.Midpoint.X - tagW / 2.0);
            var tagY = string.IsNullOrWhiteSpace(conn.Source.Text)
                ? conn.Route.Midpoint.Y - 8
                : conn.Route.Midpoint.Y + 14;
            tagY = Math.Max(minY + 2, tagY);

            sb.AppendLine(
                FormattableString.Invariant(
                    $"    <rect x=\"{tagX:0.##}\" y=\"{tagY:0.##}\" width=\"{tagW:0.##}\" height=\"15\" rx=\"3\" fill=\"{connBg}\" fill-opacity=\"0.9\" stroke=\"{connStroke}\" stroke-width=\"0.75\" />"
                )
            );
            sb.AppendLine(
                FormattableString.Invariant(
                    $"    <text x=\"{tagX + tagW / 2.0:0.##}\" y=\"{tagY + 10.5:0.##}\" text-anchor=\"middle\" font-size=\"9\" fill=\"{connText}\">{EscapeXml(tag)}</text>"
                )
            );
        }

        sb.AppendLine("  </g>");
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
            var sHeight = DiagramGeometryAnalyzer.GetEffectiveShapeHeight(s);
            minX = Math.Min(minX, s.X);
            minY = Math.Min(minY, s.Type == "frame" ? s.Y - 24 : s.Y);
            maxX = Math.Max(maxX, s.X + s.Width);
            maxY = Math.Max(maxY, s.Y + sHeight);
        }

        foreach (var conn in connections)
        {
            minX = Math.Min(minX, conn.Route.Bounds.Left);
            minY = Math.Min(minY, conn.Route.Bounds.Top);
            maxX = Math.Max(maxX, conn.Route.Bounds.Right);
            maxY = Math.Max(maxY, conn.Route.Bounds.Bottom);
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

    private static SvgColorValue ResolveSvgColor(string? color, bool isDark, string fallback)
    {
        var resolved = DiagramCatalog.ResolveCssColorHex(color, isDark, fallback);
        var match = RgbaColorRegex().Match(resolved);
        if (!match.Success)
        {
            return new SvgColorValue(resolved, null);
        }

        var r = Math.Clamp(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), 0, 255);
        var g = Math.Clamp(int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), 0, 255);
        var b = Math.Clamp(int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture), 0, 255);
        var hex = string.Create(CultureInfo.InvariantCulture, $"#{r:x2}{g:x2}{b:x2}");

        double? opacity = null;
        if (
            match.Groups[4].Success
            && double.TryParse(
                match.Groups[4].Value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var alpha
            )
        )
        {
            opacity = Math.Clamp(alpha, 0.0, 1.0);
        }

        return new SvgColorValue(hex, opacity);
    }

    private static string FormatOpacityAttr(string attributeName, double? opacity) =>
        opacity.HasValue && opacity.Value < 1.0
            ? FormattableString.Invariant($" {attributeName}=\"{opacity.Value:0.###}\"")
            : string.Empty;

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

    [GeneratedRegex(
        @"^rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*(?:,\s*([0-9]*\.?[0-9]+)\s*)?\)$",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex RgbaColorRegex();
}

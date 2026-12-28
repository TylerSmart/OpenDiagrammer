using System.Text.RegularExpressions;
using App.Core.Exceptions;

namespace App.Core.Boards;

public static partial class DiagramCatalog
{
    public const string DefaultShapeFill = "var(--canvas-color-default-fill)";
    public const string DefaultShapeStroke = "var(--canvas-color-default-stroke)";
    public const string DefaultFrameStroke = "var(--canvas-frame-stroke, rgba(140, 140, 160, 0.5))";
    public const double DefaultStrokeWidth = 2;
    public const double MinShapeWidth = 30;
    public const double MinShapeHeight = 30;

    public static readonly IReadOnlyList<string> AnchorPositions =
    [
        "top",
        "right",
        "bottom",
        "left",
    ];

    public static readonly IReadOnlyList<string> ConnectionRoutings =
    [
        "orthogonal",
        "straight",
        "curved",
    ];

    public static readonly IReadOnlyList<string> ConnectionPatterns = ["solid", "dashed", "dotted"];

    public static readonly IReadOnlyList<string> ConnectionMarkers =
    [
        "none",
        "arrow",
        "open-arrow",
        "hollow-triangle",
        "hollow-diamond",
        "filled-diamond",
        "crow-one",
        "crow-many",
        "crow-zero-one",
        "crow-zero-many",
    ];

    public static readonly IReadOnlyList<string> LayoutModes =
    [
        nameof(DiagramLayoutMode.TopToBottom),
        nameof(DiagramLayoutMode.LeftToRight),
        nameof(DiagramLayoutMode.Grid),
        nameof(DiagramLayoutMode.Manual),
    ];

    public static readonly IReadOnlyList<ShapeCatalogItemDto> Shapes =
    [
        new("rectangle", "basic", "Rectangle", 120, 80, null, ["rect", "box", "square"]),
        new(
            "rounded-rectangle",
            "basic",
            "Rounded Rectangle",
            120,
            80,
            null,
            ["rounded", "rounded-rect", "card", "service"]
        ),
        new("ellipse", "basic", "Circle / Ellipse", 100, 100, null, ["circle", "oval"]),
        new("diamond", "basic", "Diamond", 110, 110, null, ["rhombus"]),
        new("triangle", "basic", "Triangle", 100, 90, null, []),
        new(
            "text-block",
            "basic",
            "Text Block",
            120,
            40,
            "Text Note",
            ["text", "label", "note-text"]
        ),
        new("image", "basic", "Image", 240, 160, null, ["img", "picture", "svg"]),
        new(
            "flowchart-process",
            "flowchart",
            "Process",
            130,
            70,
            "Process",
            ["process", "step", "action"]
        ),
        new(
            "flowchart-decision",
            "flowchart",
            "Decision",
            120,
            90,
            "Decision",
            ["decision", "condition", "branch", "gateway"]
        ),
        new(
            "flowchart-terminal",
            "flowchart",
            "Start / End",
            130,
            60,
            "Start",
            ["terminal", "start", "end", "pill", "stadium"]
        ),
        new(
            "flowchart-io",
            "flowchart",
            "Input / Output",
            130,
            70,
            "Input / Output",
            ["io", "input", "output", "parallelogram"]
        ),
        new(
            "flowchart-document",
            "flowchart",
            "Document",
            120,
            80,
            "Document",
            ["document", "doc", "file", "report"]
        ),
        new(
            "flowchart-database",
            "flowchart",
            "Database",
            100,
            90,
            "Database",
            ["database", "db", "storage", "datastore", "cylinder"]
        ),
        new(
            "uml-class",
            "uml",
            "UML Class",
            160,
            92,
            "ClassName\n---\n+ attribute: type\n---\n+ method(): void",
            ["class"]
        ),
        new(
            "uml-interface",
            "uml",
            "UML Interface",
            150,
            80,
            "«interface»\nInterfaceName\n---\n+ operation()",
            ["interface"]
        ),
        new("uml-actor", "uml", "UML Actor", 60, 90, "Actor", ["actor", "user", "person"]),
        new("uml-usecase", "uml", "UML Use Case", 130, 70, "Use Case", ["usecase", "use-case"]),
        new(
            "uml-package",
            "uml",
            "UML Package",
            150,
            100,
            "Package",
            ["package", "module", "folder", "namespace"]
        ),
        new(
            "er-table",
            "uml",
            "ER Table",
            200,
            124,
            "EntityName\n---\nPK id: uuid\nFK parent_id: uuid\nname: varchar(255)",
            ["er", "erd", "table", "entity", "db-table"]
        ),
        new("sticky-note", "basic", "Sticky Note", 120, 120, "Note", ["sticky", "note"]),
        new("sticky-pad", "basic", "Sticky Note Pad", 130, 130, "Sticky Pad", ["pad"]),
        new("frame", "basic", "Frame / Page", 800, 600, "Frame 1", ["page", "section", "group"]),
    ];

    public static readonly IReadOnlyList<ColorPresetItemDto> Colors =
    [
        new(
            "default",
            "Neutral",
            "var(--canvas-color-default-fill)",
            "var(--canvas-color-default-stroke)",
            "#ffffff",
            "#374151",
            "#1e1e24",
            "#d1d5db"
        ),
        new(
            "inverse",
            "Inverse",
            "var(--canvas-color-inverse-fill)",
            "var(--canvas-color-inverse-stroke)",
            "#1e1e24",
            "#111827",
            "#ffffff",
            "#ffffff"
        ),
        new(
            "blue",
            "Blue",
            "var(--canvas-color-blue-fill)",
            "var(--canvas-color-blue-stroke)",
            "#eff6ff",
            "#2563eb",
            "#172554",
            "#60a5fa"
        ),
        new(
            "teal",
            "Teal",
            "var(--canvas-color-teal-fill)",
            "var(--canvas-color-teal-stroke)",
            "#f0fdfa",
            "#0d9488",
            "#042f2e",
            "#2dd4bf"
        ),
        new(
            "green",
            "Green",
            "var(--canvas-color-green-fill)",
            "var(--canvas-color-green-stroke)",
            "#f0fdf4",
            "#16a34a",
            "#052e16",
            "#4ade80"
        ),
        new(
            "lime",
            "Lime",
            "var(--canvas-color-lime-fill)",
            "var(--canvas-color-lime-stroke)",
            "#f7fee7",
            "#65a30d",
            "#1a2e05",
            "#a3e635"
        ),
        new(
            "yellow",
            "Yellow",
            "var(--canvas-color-yellow-fill)",
            "var(--canvas-color-yellow-stroke)",
            "#fefce8",
            "#ca8a04",
            "#422006",
            "#facc15"
        ),
        new(
            "amber",
            "Amber",
            "var(--canvas-color-amber-fill)",
            "var(--canvas-color-amber-stroke)",
            "#fffbeb",
            "#d97706",
            "#451a03",
            "#fbbf24"
        ),
        new(
            "orange",
            "Orange",
            "var(--canvas-color-orange-fill)",
            "var(--canvas-color-orange-stroke)",
            "#fff7ed",
            "#ea580c",
            "#431407",
            "#fb923c"
        ),
        new(
            "red",
            "Red",
            "var(--canvas-color-red-fill)",
            "var(--canvas-color-red-stroke)",
            "#fef2f2",
            "#dc2626",
            "#450a0a",
            "#f87171"
        ),
        new(
            "pink",
            "Pink",
            "var(--canvas-color-pink-fill)",
            "var(--canvas-color-pink-stroke)",
            "#fdf2f8",
            "#db2777",
            "#500724",
            "#f472b6"
        ),
        new(
            "purple",
            "Purple",
            "var(--canvas-color-purple-fill)",
            "var(--canvas-color-purple-stroke)",
            "#faf5ff",
            "#9333ea",
            "#2e1065",
            "#c084fc"
        ),
    ];

    public static readonly IReadOnlyList<FramePresetItemDto> FramePresets =
    [
        new("custom", "Custom Frame", 800, 600, "800 × 600"),
        new("presentation-16-9", "Presentation (16:9)", 1920, 1080, "1920 × 1080 (HD)"),
        new("presentation-4-3", "Presentation (4:3)", 1024, 768, "1024 × 768 (Standard)"),
        new("desktop", "Desktop Display", 1440, 900, "1440 × 900"),
        new("tablet", "Tablet Screen", 768, 1024, "768 × 1024 (iPad)"),
        new("mobile", "Mobile Phone", 375, 812, "375 × 812 (Phone)"),
        new("a4", "A4 Document", 842, 595, "842 × 595 (Landscape)"),
    ];

    private static readonly Dictionary<string, ShapeCatalogItemDto> ShapeLookup =
        BuildShapeLookup();
    private static readonly Dictionary<string, ColorPresetItemDto> ColorLookup = BuildColorLookup();
    private static readonly Dictionary<string, FramePresetItemDto> FrameLookup =
        FramePresets.ToDictionary(f => f.Id, StringComparer.OrdinalIgnoreCase);

    public static DiagramCatalogDto GetCatalog() =>
        new(
            Shapes,
            Colors,
            FramePresets,
            AnchorPositions,
            ConnectionRoutings,
            ConnectionPatterns,
            ConnectionMarkers,
            LayoutModes
        );

    public static ShapeCatalogItemDto ResolveShapeType(string? rawType)
    {
        if (string.IsNullOrWhiteSpace(rawType))
        {
            return ShapeLookup["rectangle"];
        }

        var key = rawType.Trim().ToLowerInvariant();
        if (ShapeLookup.TryGetValue(key, out var item))
        {
            return item;
        }

        var valid = string.Join(", ", Shapes.Select(s => s.Type));
        throw new DomainValidationException(
            $"Unknown shape type '{rawType}'. Valid shape types: {valid}.",
            "Invalid shape type"
        );
    }

    public static ColorPresetItemDto ResolveColorPreset(string? rawColor)
    {
        if (string.IsNullOrWhiteSpace(rawColor))
        {
            return ColorLookup["default"];
        }

        var key = rawColor.Trim().ToLowerInvariant();
        if (ColorLookup.TryGetValue(key, out var preset))
        {
            return preset;
        }

        var valid = string.Join(", ", Colors.Select(c => c.Id));
        throw new DomainValidationException(
            $"Unknown color preset '{rawColor}'. Valid presets: {valid}.",
            "Invalid color preset"
        );
    }

    public static bool TryResolveColorPreset(string? rawColor, out ColorPresetItemDto? preset)
    {
        if (string.IsNullOrWhiteSpace(rawColor))
        {
            preset = null;
            return false;
        }

        return ColorLookup.TryGetValue(rawColor.Trim().ToLowerInvariant(), out preset);
    }

    public static FramePresetItemDto ResolveFramePreset(string? rawPreset)
    {
        if (string.IsNullOrWhiteSpace(rawPreset))
        {
            return FrameLookup["custom"];
        }

        var key = rawPreset.Trim().ToLowerInvariant();
        if (FrameLookup.TryGetValue(key, out var preset))
        {
            return preset;
        }

        var valid = string.Join(", ", FramePresets.Select(f => f.Id));
        throw new DomainValidationException(
            $"Unknown frame preset '{rawPreset}'. Valid presets: {valid}.",
            "Invalid frame preset"
        );
    }

    public static string ResolveRouting(string? rawRouting)
    {
        if (string.IsNullOrWhiteSpace(rawRouting))
        {
            return "orthogonal";
        }

        var normalized = rawRouting.Trim().ToLowerInvariant();
        return normalized switch
        {
            "orthogonal" or "ortho" or "step" or "elbow" => "orthogonal",
            "straight" or "line" or "direct" => "straight",
            "curved" or "curve" or "bezier" or "spline" => "curved",
            _ => throw new DomainValidationException(
                $"Unknown connection routing '{rawRouting}'. Valid options: orthogonal, straight, curved.",
                "Invalid connection routing"
            ),
        };
    }

    public static string ResolvePattern(string? rawPattern)
    {
        if (string.IsNullOrWhiteSpace(rawPattern))
        {
            return "solid";
        }

        var normalized = rawPattern.Trim().ToLowerInvariant();
        return normalized switch
        {
            "solid" => "solid",
            "dashed" or "dash" => "dashed",
            "dotted" or "dot" => "dotted",
            _ => throw new DomainValidationException(
                $"Unknown connection pattern '{rawPattern}'. Valid options: solid, dashed, dotted.",
                "Invalid connection pattern"
            ),
        };
    }

    public static string ResolveMarker(string? rawMarker, string defaultMarker)
    {
        if (string.IsNullOrWhiteSpace(rawMarker))
        {
            return defaultMarker;
        }

        var normalized = rawMarker.Trim().ToLowerInvariant();
        return normalized switch
        {
            "none" => "none",
            "arrow" or "filled-arrow" => "arrow",
            "open-arrow" or "open" or "open_arrow" or "vee" => "open-arrow",
            "hollow-triangle" or "hollow_triangle" or "inheritance" or "extends" or "realization" =>
                "hollow-triangle",
            "hollow-diamond" or "hollow_diamond" or "aggregation" => "hollow-diamond",
            "filled-diamond" or "filled_diamond" or "composition" => "filled-diamond",
            "crow-one" or "crow_one" or "one" => "crow-one",
            "crow-many" or "crow_many" or "many" => "crow-many",
            "crow-zero-one" or "crow_zero_one" or "zero-one" or "0..1" => "crow-zero-one",
            "crow-zero-many" or "crow_zero_many" or "zero-many" or "0..n" or "0..*" =>
                "crow-zero-many",
            _ => throw new DomainValidationException(
                $"Unknown connection marker '{rawMarker}'. Valid options: {string.Join(", ", ConnectionMarkers)}.",
                "Invalid connection marker"
            ),
        };
    }

    public static string ResolveTextAlign(string? rawAlign, string defaultAlign = "center")
    {
        if (string.IsNullOrWhiteSpace(rawAlign))
        {
            return defaultAlign;
        }

        var normalized = rawAlign.Trim().ToLowerInvariant();
        return normalized switch
        {
            "left" or "center" or "right" => normalized,
            _ => throw new DomainValidationException(
                $"Unknown text alignment '{rawAlign}'. Valid options: left, center, right.",
                "Invalid text alignment"
            ),
        };
    }

    public static string ResolveVerticalAlign(string? rawAlign, string defaultAlign = "middle")
    {
        if (string.IsNullOrWhiteSpace(rawAlign))
        {
            return defaultAlign;
        }

        var normalized = rawAlign.Trim().ToLowerInvariant();
        return normalized switch
        {
            "top" or "middle" or "bottom" => normalized,
            _ => throw new DomainValidationException(
                $"Unknown vertical alignment '{rawAlign}'. Valid options: top, middle, bottom.",
                "Invalid vertical alignment"
            ),
        };
    }

    public static string ValidateExplicitAnchor(string anchor)
    {
        var normalized = anchor.Trim().ToLowerInvariant();
        return normalized switch
        {
            "top" or "right" or "bottom" or "left" => normalized,
            _ => throw new DomainValidationException(
                $"Unknown anchor position '{anchor}'. Valid options: auto, top, right, bottom, left.",
                "Invalid anchor position"
            ),
        };
    }

    public static (string SourceAnchor, string TargetAnchor) ResolveSmartAnchors(
        CanvasShapeDto source,
        CanvasShapeDto target,
        string? requestedSourceAnchor,
        string? requestedTargetAnchor
    )
    {
        var explicitSource =
            !string.IsNullOrWhiteSpace(requestedSourceAnchor)
            && !string.Equals(
                requestedSourceAnchor.Trim(),
                "auto",
                StringComparison.OrdinalIgnoreCase
            )
                ? ValidateExplicitAnchor(requestedSourceAnchor)
                : null;

        var explicitTarget =
            !string.IsNullOrWhiteSpace(requestedTargetAnchor)
            && !string.Equals(
                requestedTargetAnchor.Trim(),
                "auto",
                StringComparison.OrdinalIgnoreCase
            )
                ? ValidateExplicitAnchor(requestedTargetAnchor)
                : null;

        if (explicitSource is not null && explicitTarget is not null)
        {
            if (
                string.Equals(source.Id, target.Id, StringComparison.Ordinal)
                && string.Equals(explicitSource, explicitTarget, StringComparison.Ordinal)
            )
            {
                return (explicitSource, explicitSource == "right" ? "bottom" : "right");
            }
            return (explicitSource, explicitTarget);
        }

        string autoSource;
        string autoTarget;
        if (string.Equals(source.Id, target.Id, StringComparison.Ordinal))
        {
            autoSource = "right";
            autoTarget = "bottom";
        }
        else
        {
            var srcCx = source.X + source.Width / 2.0;
            var srcCy = source.Y + source.Height / 2.0;
            var dstCx = target.X + target.Width / 2.0;
            var dstCy = target.Y + target.Height / 2.0;
            var dx = dstCx - srcCx;
            var dy = dstCy - srcCy;

            var horizGap = Math.Abs(dx) - (source.Width + target.Width) / 2.0;
            var vertGap = Math.Abs(dy) - (source.Height + target.Height) / 2.0;

            if (horizGap >= vertGap || (Math.Abs(dx) >= Math.Abs(dy) && vertGap < 12))
            {
                if (dx >= 0)
                {
                    autoSource = "right";
                    autoTarget = "left";
                }
                else
                {
                    autoSource = "left";
                    autoTarget = "right";
                }
            }
            else
            {
                if (dy >= 0)
                {
                    autoSource = "bottom";
                    autoTarget = "top";
                }
                else
                {
                    autoSource = "top";
                    autoTarget = "bottom";
                }
            }
        }

        var finalSource = explicitSource ?? autoSource;
        var finalTarget = explicitTarget ?? autoTarget;

        // Self-loops cannot use the exact same anchor for source and target
        if (
            string.Equals(source.Id, target.Id, StringComparison.Ordinal)
            && string.Equals(finalSource, finalTarget, StringComparison.Ordinal)
        )
        {
            finalTarget = finalSource == "right" ? "bottom" : "right";
        }

        return (finalSource, finalTarget);
    }

    public static (string? Text, double Width, double Height) FormatShapeTextAndDimensions(
        ShapeCatalogItemDto catalogItem,
        string? rawText,
        UmlClassSectionInput? umlClass,
        UmlInterfaceSectionInput? umlInterface,
        double? requestedWidth,
        double? requestedHeight,
        double? requestedFontSize,
        ErTableSectionInput? erTable = null
    )
    {
        var fontSize =
            requestedFontSize
            ?? (catalogItem.Type.StartsWith("uml-", StringComparison.Ordinal) ? 13 : 14);
        string? text = rawText;

        if (umlClass is not null)
        {
            var attrs = umlClass.Attributes is { Count: > 0 }
                ? string.Join('\n', umlClass.Attributes)
                : string.Empty;
            var methods = umlClass.Methods is { Count: > 0 }
                ? string.Join('\n', umlClass.Methods)
                : string.Empty;
            text = $"{umlClass.ClassName}\n---\n{attrs}\n---\n{methods}";
        }
        else if (umlInterface is not null)
        {
            var header = umlInterface.InterfaceName.Contains(
                "interface",
                StringComparison.OrdinalIgnoreCase
            )
                ? umlInterface.InterfaceName
                : $"«interface»\n{umlInterface.InterfaceName}";
            var methods = umlInterface.Methods is { Count: > 0 }
                ? string.Join('\n', umlInterface.Methods)
                : string.Empty;
            text = $"{header}\n---\n{methods}";
        }
        else if (erTable is not null)
        {
            var columns = erTable.Columns is { Count: > 0 }
                ? string.Join('\n', erTable.Columns)
                : string.Empty;
            text = $"{erTable.TableName}\n---\n{columns}";
        }
        else if (text is null)
        {
            text = catalogItem.DefaultText;
        }

        if (catalogItem.Type == "er-table")
        {
            var (tableName, rows) = ParseErTableText(text);
            var maxRowLen = rows.Select(r =>
                    (r.Keys.Length > 0 ? r.Keys.Length + 2 : 0)
                    + r.Name.Length
                    + (r.DataType.Length > 0 ? r.DataType.Length + 2 : 0)
                )
                .Prepend(NormalizeHtmlToText(tableName).Length)
                .Max();
            var autoWidth = Math.Clamp(Math.Round(maxRowLen * fontSize * 0.62 + 44), 190, 420);
            var width = Math.Max(MinShapeWidth, Math.Round(requestedWidth ?? autoWidth));
            var minRequiredHeight = ComputeErTableRequiredHeight(tableName, rows, fontSize, width);
            var height = Math.Max(
                MinShapeHeight,
                Math.Round(
                    requestedHeight is > 0
                        ? Math.Max(requestedHeight.Value, minRequiredHeight)
                        : minRequiredHeight
                )
            );
            return (text, width, height);
        }

        if (catalogItem.Type == "uml-class")
        {
            var (className, attributes, methods) = ParseUmlClassText(text);
            var maxLineChars = new[] { className, attributes, methods }
                .SelectMany(s => NormalizeHtmlToText(s).Split('\n'))
                .Select(l => l.Length)
                .DefaultIfEmpty(12)
                .Max();

            var autoWidth = Math.Clamp(Math.Round(maxLineChars * fontSize * 0.62 + 32), 160, 420);
            var width = Math.Max(MinShapeWidth, Math.Round(requestedWidth ?? autoWidth));
            var minRequiredHeight = ComputeUmlClassRequiredHeight(
                className,
                attributes,
                methods,
                fontSize,
                width
            );
            var height = Math.Max(
                MinShapeHeight,
                Math.Round(
                    requestedHeight is > 0
                        ? Math.Max(requestedHeight.Value, minRequiredHeight)
                        : minRequiredHeight
                )
            );
            return (text, width, height);
        }

        if (catalogItem.Type == "uml-interface")
        {
            var (ifaceName, methods) = ParseUmlInterfaceText(text);
            var maxLineChars = new[] { ifaceName, methods }
                .SelectMany(s => NormalizeHtmlToText(s).Split('\n'))
                .Select(l => l.Length)
                .DefaultIfEmpty(12)
                .Max();

            var autoWidth = Math.Clamp(Math.Round(maxLineChars * fontSize * 0.62 + 32), 160, 420);
            var width = Math.Max(MinShapeWidth, Math.Round(requestedWidth ?? autoWidth));
            var minRequiredHeight = ComputeUmlInterfaceRequiredHeight(
                ifaceName,
                methods,
                fontSize,
                width
            );
            var height = Math.Max(
                MinShapeHeight,
                Math.Round(
                    requestedHeight is > 0
                        ? Math.Max(requestedHeight.Value, minRequiredHeight)
                        : minRequiredHeight
                )
            );
            return (text, width, height);
        }

        var defaultWidth = catalogItem.DefaultWidth;
        var defaultHeight = catalogItem.DefaultHeight;

        if (catalogItem.Type is not "frame" and not "uml-actor" && !string.IsNullOrWhiteSpace(text))
        {
            var plain = NormalizeHtmlToText(text);
            var lines = plain.Split('\n');
            var longest = lines.Select(l => l.Length).DefaultIfEmpty(0).Max();

            if (requestedWidth is null)
            {
                var minByLongest = Math.Clamp(
                    Math.Round(longest * fontSize * 0.58 + 36),
                    defaultWidth,
                    320
                );
                if (catalogItem.Type is "diamond" or "flowchart-decision")
                {
                    minByLongest = Math.Max(minByLongest, 140);
                }
                defaultWidth = minByLongest;
            }

            if (requestedHeight is null)
            {
                var effectiveWidth = requestedWidth ?? defaultWidth;
                var visualLines = CountVisualLines(plain, effectiveWidth, fontSize);
                var lineHeight = Math.Max(18, Math.Round(fontSize * 1.4));
                var neededHeight =
                    visualLines * lineHeight + (catalogItem.Type == "sticky-note" ? 44 : 28);
                if (catalogItem.Type is "diamond" or "flowchart-decision")
                {
                    neededHeight = Math.Max(neededHeight + 24, 100);
                }
                defaultHeight = Math.Max(defaultHeight, neededHeight);
            }
        }

        var finalWidth = Math.Max(MinShapeWidth, Math.Round(requestedWidth ?? defaultWidth));
        var finalHeight = Math.Max(MinShapeHeight, Math.Round(requestedHeight ?? defaultHeight));

        return (text, finalWidth, finalHeight);
    }

    public static (string ClassName, string Attributes, string Methods) ParseUmlClassText(
        string? text
    )
    {
        if (string.IsNullOrEmpty(text))
        {
            return ("ClassName", "+ attribute: type", "+ method(): void");
        }

        var parts = UmlDividerRegex().Split(text);
        return (
            parts.Length > 0 ? parts[0] : string.Empty,
            parts.Length > 1 ? parts[1] : string.Empty,
            parts.Length > 2 ? string.Join("\n---\n", parts.Skip(2)) : string.Empty
        );
    }

    public static (string InterfaceName, string Methods) ParseUmlInterfaceText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return ("«interface»\nInterfaceName", "+ operation()");
        }

        var parts = UmlDividerRegex().Split(text);
        return (
            parts.Length > 0 ? parts[0] : string.Empty,
            parts.Length > 1 ? string.Join("\n---\n", parts.Skip(1)) : string.Empty
        );
    }

    public static double ComputeUmlClassRequiredHeight(
        string className,
        string attributes,
        string methods,
        double fontSize = 13,
        double? width = null
    )
    {
        var lineH = Math.Max(18, Math.Round(fontSize * 1.4));
        var classLines = CountVisualLines(NormalizeHtmlToText(className), width, fontSize);
        var attrLines = CountVisualLines(NormalizeHtmlToText(attributes), width, fontSize);
        var methodLines = CountVisualLines(NormalizeHtmlToText(methods), width, fontSize);

        var headerH = Math.Max(32, classLines * lineH + 14);
        var attrH = Math.Max(26, attrLines * lineH + 12);
        var methodH = Math.Max(26, methodLines * lineH + 12);
        return headerH + attrH + methodH;
    }

    public sealed record ErTableRowDto(string Keys, string Name, string DataType);

    public static (string TableName, List<ErTableRowDto> Rows) ParseErTableText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return (
                "EntityName",
                [
                    new("PK", "id", "uuid"),
                    new("FK", "parent_id", "uuid"),
                    new(string.Empty, "name", "varchar(255)"),
                ]
            );
        }

        var parts = UmlDividerRegex().Split(text);
        string headerRaw;
        string bodyRaw;
        if (parts.Length > 1)
        {
            headerRaw = parts[0];
            bodyRaw = string.Join('\n', parts.Skip(1));
        }
        else
        {
            var lines = NormalizeHtmlToText(text)
                .Split(
                    '\n',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                );
            if (lines.Length == 0)
            {
                return ("EntityName", []);
            }
            headerRaw = lines[0];
            bodyRaw = lines.Length > 1 ? string.Join('\n', lines.Skip(1)) : string.Empty;
        }

        var tableName = NormalizeHtmlToText(headerRaw).Trim();
        if (string.IsNullOrEmpty(tableName))
        {
            tableName = "EntityName";
        }

        var rows = new List<ErTableRowDto>();
        foreach (
            var line in NormalizeHtmlToText(bodyRaw)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        )
        {
            var remaining = line;
            var keys = string.Empty;
            var keyMatch = ErColumnKeyPrefixRegex().Match(remaining);
            if (keyMatch.Success)
            {
                var rawKeys = keyMatch
                    .Groups[1]
                    .Value.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
                keys = string.Join(",", rawKeys.Select(k => k.ToUpperInvariant()));
                remaining = keyMatch.Groups[2].Value.Trim();
            }

            var colonIdx = remaining.IndexOf(':');
            if (colonIdx >= 0)
            {
                var colName = remaining[..colonIdx].Trim();
                var colType = remaining[(colonIdx + 1)..].Trim();
                rows.Add(new(keys, colName, colType));
            }
            else
            {
                rows.Add(new(keys, remaining, string.Empty));
            }
        }

        return (tableName, rows);
    }

    public static double ComputeErTableRequiredHeight(
        string tableName,
        IReadOnlyList<ErTableRowDto> rows,
        double fontSize = 13,
        double? width = null
    )
    {
        var lineH = Math.Max(18, Math.Round(fontSize * 1.4));
        var headerLines = CountVisualLines(NormalizeHtmlToText(tableName), width, fontSize);
        var headerH = Math.Max(34, headerLines * lineH + 14);
        const double rowH = 24.0;
        var bodyH = Math.Max(1, rows.Count) * rowH + 10;
        return Math.Max(84, headerH + bodyH);
    }

    public static string? SanitizeAndValidateImageUrl(string? imageUrl)
    {
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            return null;
        }

        var trimmed = imageUrl.Trim();
        if (trimmed.Length > 2_500_000)
        {
            throw new DomainValidationException(
                "Embedded image data URL exceeds the maximum length of 2.5 MB.",
                "Invalid image URL"
            );
        }

        var match = SafeImageDataUrlRegex().Match(trimmed);
        if (!match.Success)
        {
            throw new DomainValidationException(
                "ImageUrl must be a base64-encoded data URL (png, jpeg, webp, gif, or svg+xml).",
                "Invalid image URL"
            );
        }

        var mime = match.Groups[1].Value;
        var b64 = match.Groups[2].Value;
        byte[] decodedBytes;
        try
        {
            decodedBytes = Convert.FromBase64String(b64);
        }
        catch (FormatException)
        {
            throw new DomainValidationException(
                "ImageUrl contains invalid base64 data.",
                "Invalid image URL"
            );
        }

        if (string.Equals(mime, "svg+xml", StringComparison.OrdinalIgnoreCase))
        {
            var svgText = global::System.Text.Encoding.UTF8.GetString(decodedBytes);
            if (UnsafeSvgPatternRegex().IsMatch(svgText))
            {
                throw new DomainValidationException(
                    "SVG image contains disallowed scripting or active content.",
                    "Unsafe SVG content"
                );
            }
        }

        return trimmed;
    }

    public static string? SanitizeAndValidateExternalUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var trimmed = url.Trim();
        if (trimmed.Length > 2048)
        {
            throw new DomainValidationException(
                "ExternalUrl must be 2048 characters or fewer.",
                "Invalid external URL"
            );
        }

        if (
            !Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed)
            || (
                !string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(
                    parsed.Scheme,
                    Uri.UriSchemeHttps,
                    StringComparison.OrdinalIgnoreCase
                )
            )
        )
        {
            throw new DomainValidationException(
                "ExternalUrl must be an absolute http:// or https:// URL.",
                "Invalid external URL"
            );
        }

        return trimmed;
    }

    public static string? SanitizeAndValidateLinkBoardId(string? linkBoardId)
    {
        if (string.IsNullOrWhiteSpace(linkBoardId))
        {
            return null;
        }

        var trimmed = linkBoardId.Trim();
        if (!Guid.TryParse(trimmed, out var parsed) || parsed == Guid.Empty)
        {
            throw new DomainValidationException(
                $"Invalid linkBoardId '{linkBoardId}'. Expected a non-empty GUID.",
                "Invalid linkBoardId"
            );
        }

        return parsed.ToString("D");
    }

    public static string? SanitizeLinkFrameId(string? linkFrameId)
    {
        if (string.IsNullOrWhiteSpace(linkFrameId))
        {
            return null;
        }

        var trimmed = linkFrameId.Trim();
        if (trimmed.Length > 120)
        {
            throw new DomainValidationException(
                "LinkFrameId must be 120 characters or fewer.",
                "Invalid linkFrameId"
            );
        }

        return trimmed;
    }

    public static double ComputeUmlInterfaceRequiredHeight(
        string interfaceName,
        string methods,
        double fontSize = 13,
        double? width = null
    )
    {
        var lineH = Math.Max(18, Math.Round(fontSize * 1.4));
        var ifaceLines = CountVisualLines(NormalizeHtmlToText(interfaceName), width, fontSize);
        var methodLines = CountVisualLines(NormalizeHtmlToText(methods), width, fontSize);

        var headerH = Math.Max(34, ifaceLines * lineH + 14);
        var methodH = Math.Max(26, methodLines * lineH + 12);
        return headerH + methodH;
    }

    public static string NormalizeHtmlToText(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        var result = html.Replace("\r\n", "\n", StringComparison.Ordinal);
        result = EmptyBlockTagRegex().Replace(result, "\n");
        result = BrTagRegex().Replace(result, "\n");
        result = OpenBlockTagRegex().Replace(result, "\n");
        result = CloseBlockTagRegex().Replace(result, string.Empty);
        result = AnyHtmlTagRegex().Replace(result, string.Empty);
        result = result
            .Replace("&nbsp;", " ", StringComparison.OrdinalIgnoreCase)
            .Replace("&amp;", "&", StringComparison.OrdinalIgnoreCase)
            .Replace("&lt;", "<", StringComparison.OrdinalIgnoreCase)
            .Replace("&gt;", ">", StringComparison.OrdinalIgnoreCase)
            .Replace("&quot;", "\"", StringComparison.OrdinalIgnoreCase)
            .Replace("&#39;", "'", StringComparison.OrdinalIgnoreCase);

        if (result.StartsWith('\n'))
        {
            result = result[1..];
        }

        return result;
    }

    public static string ResolveCssColorHex(string? color, bool isDark, string fallback)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return fallback;
        }

        var trimmed = color.Trim();
        if (
            string.Equals(trimmed, "transparent", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "none", StringComparison.OrdinalIgnoreCase)
        )
        {
            return "none";
        }

        if (!trimmed.Contains("var(", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var match = CssVarRegex().Match(trimmed);
        if (!match.Success)
        {
            return trimmed;
        }

        var varName = match.Groups[1].Value.Trim();
        var inlineFallback = match.Groups[2].Success ? match.Groups[2].Value.Trim() : null;

        switch (varName)
        {
            case "--canvas-color-inverse-text":
                return isDark ? "#111827" : "#ffffff";
            case "--mat-sys-primary":
                return isDark ? "#90caf9" : "#1976d2";
            case "--mat-sys-surface":
                return isDark ? "#1e1e24" : "#ffffff";
            case "--mat-sys-on-surface":
                return isDark ? "#f3f4f6" : "#1f2937";
            case "--canvas-frame-stroke":
                return "rgba(140, 140, 160, 0.5)";
        }

        foreach (var preset in Colors)
        {
            if (string.Equals(preset.FillCssVar, $"var({varName})", StringComparison.Ordinal))
            {
                return isDark ? preset.DarkFillHex : preset.LightFillHex;
            }
            if (string.Equals(preset.StrokeCssVar, $"var({varName})", StringComparison.Ordinal))
            {
                return isDark ? preset.DarkStrokeHex : preset.LightStrokeHex;
            }
        }

        if (!string.IsNullOrWhiteSpace(inlineFallback))
        {
            return ResolveCssColorHex(inlineFallback, isDark, fallback);
        }

        return fallback;
    }

    private static int CountVisualLines(string? normalizedText, double? width, double fontSize)
    {
        if (string.IsNullOrEmpty(normalizedText))
        {
            return 1;
        }

        var lines = normalizedText.Split('\n');
        if (width is null or <= 0)
        {
            return Math.Max(1, lines.Length);
        }

        var availWidth = Math.Max(40, width.Value - 24);
        var avgCharWidth = fontSize * 0.58;
        var charsPerLine = Math.Max(1, (int)Math.Floor(availWidth / avgCharWidth));

        var total = 0;
        foreach (var line in lines)
        {
            total +=
                line.Length == 0
                    ? 1
                    : Math.Max(1, (int)Math.Ceiling(line.Length / (double)charsPerLine));
        }

        return Math.Max(1, total);
    }

    private static Dictionary<string, ShapeCatalogItemDto> BuildShapeLookup()
    {
        var map = new Dictionary<string, ShapeCatalogItemDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Shapes)
        {
            map[item.Type] = item;
            foreach (var alias in item.Aliases)
            {
                map[alias] = item;
            }
        }
        return map;
    }

    private static Dictionary<string, ColorPresetItemDto> BuildColorLookup()
    {
        var map = new Dictionary<string, ColorPresetItemDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var color in Colors)
        {
            map[color.Id] = color;
        }

        map["neutral"] = map["default"];
        map["gray"] = map["default"];
        map["grey"] = map["default"];
        map["white"] = map["default"];
        map["black"] = map["inverse"];
        map["dark"] = map["inverse"];
        map["cyan"] = map["teal"];
        map["gold"] = map["amber"];
        return map;
    }

    [GeneratedRegex(@"(?:\r?\n)?[ \t]*(?:---|<hr\s*/?>)[ \t]*(?:\r?\n)?", RegexOptions.IgnoreCase)]
    private static partial Regex UmlDividerRegex();

    [GeneratedRegex(@"<(?:div|p)[^>]*>\s*(?:<br\s*/?>)?\s*</(?:div|p)>", RegexOptions.IgnoreCase)]
    private static partial Regex EmptyBlockTagRegex();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BrTagRegex();

    [GeneratedRegex(@"<(?:div|p|h[1-6])[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex OpenBlockTagRegex();

    [GeneratedRegex(@"</(?:div|p|h[1-6])>", RegexOptions.IgnoreCase)]
    private static partial Regex CloseBlockTagRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex AnyHtmlTagRegex();

    [GeneratedRegex(@"var\((--[^,)]+)(?:,\s*([^)]+))?\)")]
    private static partial Regex CssVarRegex();

    [GeneratedRegex(@"^((?:(?:PK|FK|UK|NN)(?:\s*,\s*|\s+))+)(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ErColumnKeyPrefixRegex();

    [GeneratedRegex(
        @"^data:image/(png|jpeg|jpg|webp|gif|svg\+xml);base64,([A-Za-z0-9+/=]+)$",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex SafeImageDataUrlRegex();

    [GeneratedRegex(
        @"<(?:script|foreignObject|iframe|object|embed|link|meta|base|audio|video|form)\b|javascript\s*:|expression\s*\(|data:text/html|\bon[a-z]+\s*=",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex UnsafeSvgPatternRegex();
}

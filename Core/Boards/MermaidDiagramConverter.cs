using System.Text;
using System.Text.RegularExpressions;
using App.Core.Exceptions;

namespace App.Core.Boards;

public static partial class MermaidDiagramConverter
{
    public const int MaxMermaidLength = 200_000;

    private static readonly HashSet<string> ReservedMermaidIds = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "end",
        "subgraph",
        "class",
        "classdef",
        "style",
        "graph",
        "flowchart",
        "click",
        "call",
        "href",
        "direction",
        "linkstyle",
        "default",
        "note",
        "accTitle",
        "accDescr",
    };

    public static ParsedDiagramSpec Parse(string mermaidCode)
    {
        if (string.IsNullOrWhiteSpace(mermaidCode))
        {
            throw new DomainValidationException(
                "Mermaid code must not be empty.",
                "Empty Mermaid input"
            );
        }

        if (mermaidCode.Length > MaxMermaidLength)
        {
            throw new DomainValidationException(
                $"Mermaid code exceeds maximum length of {MaxMermaidLength:N0} characters.",
                "Mermaid input too large"
            );
        }

        var stripped = StripCodeFencesAndNormalizeLines(mermaidCode);
        var lines = stripped
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l =>
                !string.IsNullOrWhiteSpace(l) && !l.StartsWith("%%", StringComparison.Ordinal)
            )
            .ToList();

        if (lines.Count == 0)
        {
            throw new DomainValidationException(
                "Mermaid code contains no diagram statements.",
                "Empty Mermaid input"
            );
        }

        var header = lines[0];
        var bodyLines = lines.Skip(1).ToList();

        var flowchartMatch = FlowchartHeaderRegex().Match(header);
        if (flowchartMatch.Success)
        {
            var dir = flowchartMatch.Groups[2].Value.ToUpperInvariant();
            var layout = dir is "LR" or "RL"
                ? DiagramLayoutMode.LeftToRight
                : DiagramLayoutMode.TopToBottom;
            return ParseFlowchart(bodyLines, layout);
        }

        if (ClassDiagramHeaderRegex().IsMatch(header))
        {
            return ParseClassDiagram(bodyLines);
        }

        if (ErDiagramHeaderRegex().IsMatch(header))
        {
            return ParseErDiagram(bodyLines);
        }

        throw new DomainValidationException(
            $"Unsupported Mermaid diagram header '{header}'. Supported types: flowchart/graph (TD, TB, LR, RL, BT), classDiagram, erDiagram.",
            "Unsupported Mermaid diagram type"
        );
    }

    public static ExportMermaidResultDto Export(
        Guid boardId,
        string boardName,
        CanvasDiagramDataDto diagram,
        string? diagramType = null
    )
    {
        ArgumentNullException.ThrowIfNull(diagram);

        var requested = string.IsNullOrWhiteSpace(diagramType) ? "auto" : diagramType.Trim();

        string resolvedType;
        var direction = "TD";

        switch (requested.ToLowerInvariant())
        {
            case "auto":
                resolvedType = AutoDetectDiagramType(diagram, out direction);
                break;
            case "flowchart":
                resolvedType = "flowchart";
                direction = InferFlowchartDirection(diagram);
                break;
            case "flowchart-lr":
                resolvedType = "flowchart";
                direction = "LR";
                break;
            case "flowchart-td":
                resolvedType = "flowchart";
                direction = "TD";
                break;
            case "classdiagram":
                resolvedType = "classDiagram";
                break;
            case "erdiagram":
                resolvedType = "erDiagram";
                break;
            default:
                throw new DomainValidationException(
                    $"Unknown Mermaid diagram type '{diagramType}'. Valid options: auto, flowchart, flowchart-lr, flowchart-td, classDiagram, erDiagram.",
                    "Invalid Mermaid diagram type"
                );
        }

        var code = resolvedType switch
        {
            "erDiagram" => ExportErDiagram(diagram),
            "classDiagram" => ExportClassDiagram(diagram),
            _ => ExportFlowchart(diagram, direction),
        };

        var reportedType =
            resolvedType == "flowchart"
                ? $"flowchart-{direction.ToLowerInvariant()}"
                : resolvedType;

        return new ExportMermaidResultDto(boardId, boardName, reportedType, code);
    }

    private static string AutoDetectDiagramType(CanvasDiagramDataDto diagram, out string direction)
    {
        direction = InferFlowchartDirection(diagram);
        var nonFrames = diagram.Shapes.Where(s => s.Type != "frame").ToList();
        if (nonFrames.Count > 0 && nonFrames.Any(s => s.Type == "er-table"))
        {
            return "erDiagram";
        }
        if (nonFrames.Count > 0 && nonFrames.Any(s => s.Type is "uml-class" or "uml-interface"))
        {
            return "classDiagram";
        }
        return "flowchart";
    }

    private static string InferFlowchartDirection(CanvasDiagramDataDto diagram)
    {
        var nonFrames = diagram.Shapes.Where(s => s.Type != "frame").ToList();
        if (nonFrames.Count < 2)
        {
            return "TD";
        }
        var (minX, minY, maxX, maxY) = DiagramLayoutEngine.ComputeBounds(nonFrames);
        var w = maxX - minX;
        var h = maxY - minY;
        return w > h * 1.15 ? "LR" : "TD";
    }

    private static ParsedDiagramSpec ParseFlowchart(
        IReadOnlyList<string> lines,
        DiagramLayoutMode layout
    )
    {
        var frames = new Dictionary<string, (string Title, HashSet<string> Children)>(
            StringComparer.Ordinal
        );
        var frameStack = new Stack<string>();
        var nodes = new Dictionary<string, MutableFlowNode>(StringComparer.Ordinal);
        var connections = new List<DiagramConnectionInput>();
        var classDefs = new Dictionary<string, (string? Fill, string? Stroke)>(
            StringComparer.OrdinalIgnoreCase
        );
        var nodeClasses = new Dictionary<string, string>(StringComparer.Ordinal);
        var inlineStyles = new Dictionary<string, (string? Fill, string? Stroke)>(
            StringComparer.Ordinal
        );

        void EnsureNode(string id, string? label, string? shapeType, string? inlineClass)
        {
            if (!nodes.TryGetValue(id, out var existing))
            {
                existing = new MutableFlowNode(id);
                nodes[id] = existing;
            }
            if (!string.IsNullOrWhiteSpace(label))
            {
                existing.Text = label;
            }
            if (!string.IsNullOrWhiteSpace(shapeType))
            {
                existing.Type = shapeType;
            }
            if (!string.IsNullOrWhiteSpace(inlineClass))
            {
                nodeClasses[id] = inlineClass;
            }
            if (frameStack.Count > 0)
            {
                var currentFrameId = frameStack.Peek();
                if (frames.TryGetValue(currentFrameId, out var frameInfo))
                {
                    frameInfo.Children.Add(id);
                }
            }
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd(';').Trim();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (line.StartsWith("direction ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("subgraph ", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line["subgraph ".Length..].Trim();
                var sgMatch = SubgraphHeaderRegex().Match(rest);
                string sgId;
                string sgTitle;
                if (sgMatch.Success)
                {
                    sgId = SanitizeSymbolicId(sgMatch.Groups[1].Value, "frame");
                    sgTitle = UnquoteAndDecodeMermaidText(sgMatch.Groups[2].Value);
                }
                else
                {
                    sgTitle = UnquoteAndDecodeMermaidText(rest);
                    sgId = SanitizeSymbolicId($"sg_{sgTitle}", "frame");
                }
                if (!frames.ContainsKey(sgId))
                {
                    frames[sgId] = (sgTitle, new HashSet<string>(StringComparer.Ordinal));
                }
                frameStack.Push(sgId);
                continue;
            }

            if (string.Equals(line, "end", StringComparison.OrdinalIgnoreCase))
            {
                if (frameStack.Count > 0)
                {
                    frameStack.Pop();
                }
                continue;
            }

            var classDefMatch = ClassDefRegex().Match(line);
            if (classDefMatch.Success)
            {
                var clsName = classDefMatch.Groups[1].Value.Trim();
                classDefs[clsName] = ParseMermaidStyleProps(classDefMatch.Groups[2].Value);
                continue;
            }

            var classAssignMatch = ClassAssignRegex().Match(line);
            if (classAssignMatch.Success)
            {
                var clsName = classAssignMatch.Groups[2].Value.Trim();
                foreach (
                    var target in classAssignMatch
                        .Groups[1]
                        .Value.Split(
                            ',',
                            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                        )
                )
                {
                    nodeClasses[SanitizeSymbolicId(target, "node")] = clsName;
                }
                continue;
            }

            var styleMatch = StyleRegex().Match(line);
            if (styleMatch.Success)
            {
                var targetId = SanitizeSymbolicId(styleMatch.Groups[1].Value.Trim(), "node");
                inlineStyles[targetId] = ParseMermaidStyleProps(styleMatch.Groups[2].Value);
                continue;
            }

            if (
                line.StartsWith("click ", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("linkStyle ", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("accTitle:", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("accDescr:", StringComparison.OrdinalIgnoreCase)
            )
            {
                continue;
            }

            // Parse chained edges or standalone node statements
            if (TryParseFlowchartChain(line, out var segments))
            {
                string? prevId = null;
                EdgeToken? pendingEdge = null;

                foreach (var segment in segments)
                {
                    var nodeIdsInSegment = new List<string>();
                    foreach (var part in SplitTopLevelAmpersands(segment.NodeExpression))
                    {
                        var parsedNode = ParseFlowchartNode(part.Trim());
                        if (parsedNode is null)
                        {
                            continue;
                        }
                        EnsureNode(
                            parsedNode.Value.Id,
                            parsedNode.Value.Label,
                            parsedNode.Value.ShapeType,
                            parsedNode.Value.InlineClass
                        );
                        nodeIdsInSegment.Add(parsedNode.Value.Id);
                    }

                    if (prevId is not null && pendingEdge is not null)
                    {
                        foreach (var targetId in nodeIdsInSegment)
                        {
                            connections.Add(
                                new DiagramConnectionInput(
                                    Id: $"mconn_{connections.Count + 1}",
                                    SourceShapeId: prevId,
                                    TargetShapeId: targetId,
                                    Text: pendingEdge.Value.Label,
                                    Routing: "orthogonal",
                                    Pattern: pendingEdge.Value.Pattern,
                                    StartMarker: pendingEdge.Value.StartMarker,
                                    EndMarker: pendingEdge.Value.EndMarker,
                                    StrokeWidth: pendingEdge.Value.StrokeWidth
                                )
                            );
                        }
                    }

                    if (nodeIdsInSegment.Count > 0)
                    {
                        prevId = nodeIdsInSegment[0];
                    }
                    pendingEdge = segment.OutgoingEdge;
                }
            }
            else
            {
                var parsed = ParseFlowchartNode(line);
                if (parsed is not null)
                {
                    EnsureNode(
                        parsed.Value.Id,
                        parsed.Value.Label,
                        parsed.Value.ShapeType,
                        parsed.Value.InlineClass
                    );
                }
            }
        }

        if (nodes.Count == 0 && frames.Count == 0)
        {
            throw new DomainValidationException(
                "Mermaid flowchart contains no valid nodes or edges.",
                "Invalid Mermaid flowchart"
            );
        }

        var frameInputs = frames
            .Select(kvp => new DiagramFrameInput(
                Id: kvp.Key,
                Title: kvp.Value.Title,
                ContainShapeIds: kvp.Value.Children.Count > 0 ? [.. kvp.Value.Children] : null
            ))
            .ToList();

        var shapeInputs = new List<DiagramShapeInput>();
        foreach (var node in nodes.Values)
        {
            string? fill = null;
            string? stroke = null;
            if (
                nodeClasses.TryGetValue(node.Id, out var clsName)
                && classDefs.TryGetValue(clsName, out var clsStyle)
            )
            {
                fill = clsStyle.Fill;
                stroke = clsStyle.Stroke;
            }
            if (inlineStyles.TryGetValue(node.Id, out var directStyle))
            {
                fill = directStyle.Fill ?? fill;
                stroke = directStyle.Stroke ?? stroke;
            }

            var defaultColor = node.Type switch
            {
                "flowchart-database" => "teal",
                "flowchart-decision" => "amber",
                "flowchart-terminal" => "green",
                _ => "blue",
            };

            shapeInputs.Add(
                new DiagramShapeInput(
                    Id: node.Id,
                    Type: node.Type,
                    Text: node.Text ?? node.Id,
                    Color: fill is null && stroke is null ? defaultColor : null,
                    FillColor: fill,
                    StrokeColor: stroke
                )
            );
        }

        return new ParsedDiagramSpec("flowchart", layout, frameInputs, shapeInputs, connections);
    }

    private static ParsedDiagramSpec ParseClassDiagram(IReadOnlyList<string> lines)
    {
        var classes = new Dictionary<string, MutableClassNode>(StringComparer.Ordinal);
        var connections = new List<DiagramConnectionInput>();
        MutableClassNode? activeClass = null;

        MutableClassNode EnsureClass(string rawName)
        {
            var name = rawName.Trim().Trim('`', '"');
            var id = SanitizeSymbolicId(name, "cls");
            if (!classes.TryGetValue(id, out var existing))
            {
                existing = new MutableClassNode(id, name);
                classes[id] = existing;
            }
            return existing;
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (activeClass is not null)
            {
                if (line == "}")
                {
                    activeClass = null;
                    continue;
                }

                if (
                    line.StartsWith("<<", StringComparison.Ordinal)
                    && line.EndsWith(">>", StringComparison.Ordinal)
                )
                {
                    var stereo = line[2..^2].Trim();
                    if (stereo.Equals("interface", StringComparison.OrdinalIgnoreCase))
                    {
                        activeClass.IsInterface = true;
                    }
                    continue;
                }

                if (line.Contains('(') && line.Contains(')'))
                {
                    activeClass.Methods.Add(line);
                }
                else
                {
                    activeClass.Attributes.Add(line);
                }
                continue;
            }

            if (line.StartsWith("note ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var stereoHeaderMatch = ClassStereoLineRegex().Match(line);
            if (stereoHeaderMatch.Success)
            {
                var stereo = stereoHeaderMatch.Groups[1].Value.Trim();
                var cls = EnsureClass(stereoHeaderMatch.Groups[2].Value);
                if (stereo.Equals("interface", StringComparison.OrdinalIgnoreCase))
                {
                    cls.IsInterface = true;
                }
                continue;
            }

            var classStartMatch = ClassBlockStartRegex().Match(line);
            if (classStartMatch.Success)
            {
                var cls = EnsureClass(classStartMatch.Groups[1].Value);
                if (classStartMatch.Groups[2].Value.Equals("{", StringComparison.Ordinal))
                {
                    activeClass = cls;
                }
                continue;
            }

            var classMemberMatch = ClassInlineMemberRegex().Match(line);
            if (classMemberMatch.Success && !ClassRelationRegex().IsMatch(line))
            {
                var cls = EnsureClass(classMemberMatch.Groups[1].Value);
                var member = classMemberMatch.Groups[2].Value.Trim();
                if (member.Contains('(') && member.Contains(')'))
                {
                    cls.Methods.Add(member);
                }
                else
                {
                    cls.Attributes.Add(member);
                }
                continue;
            }

            var relMatch = ClassRelationRegex().Match(line);
            if (relMatch.Success)
            {
                var leftName = relMatch.Groups[1].Value;
                var op = relMatch.Groups[2].Value;
                var rightName = relMatch.Groups[3].Value;
                var label = relMatch.Groups[4].Success
                    ? UnquoteAndDecodeMermaidText(relMatch.Groups[4].Value.Trim())
                    : null;

                var left = EnsureClass(leftName);
                var right = EnsureClass(rightName);

                var (srcId, dstId, pattern, startMarker, endMarker) = MapClassRelation(
                    left.Id,
                    right.Id,
                    op
                );
                connections.Add(
                    new DiagramConnectionInput(
                        Id: $"mconn_{connections.Count + 1}",
                        SourceShapeId: srcId,
                        TargetShapeId: dstId,
                        Text: string.IsNullOrWhiteSpace(label) ? null : label,
                        Routing: "orthogonal",
                        Pattern: pattern,
                        StartMarker: startMarker,
                        EndMarker: endMarker
                    )
                );
            }
        }

        if (classes.Count == 0)
        {
            throw new DomainValidationException(
                "Mermaid classDiagram contains no valid classes or relations.",
                "Invalid Mermaid classDiagram"
            );
        }

        var shapes = classes
            .Values.Select(c =>
                c.IsInterface
                    ? new DiagramShapeInput(
                        Id: c.Id,
                        Type: "uml-interface",
                        Color: "purple",
                        UmlInterface: new UmlInterfaceSectionInput(
                            c.Name,
                            c.Methods.Count > 0 ? c.Methods : null
                        )
                    )
                    : new DiagramShapeInput(
                        Id: c.Id,
                        Type: "uml-class",
                        Color: "blue",
                        UmlClass: new UmlClassSectionInput(
                            c.Name,
                            c.Attributes.Count > 0 ? c.Attributes : null,
                            c.Methods.Count > 0 ? c.Methods : null
                        )
                    )
            )
            .ToList();

        return new ParsedDiagramSpec(
            "classDiagram",
            DiagramLayoutMode.TopToBottom,
            [],
            shapes,
            connections
        );
    }

    private static ParsedDiagramSpec ParseErDiagram(IReadOnlyList<string> lines)
    {
        var tables = new Dictionary<string, MutableErTable>(StringComparer.Ordinal);
        var connections = new List<DiagramConnectionInput>();
        MutableErTable? activeTable = null;
        string[] palette = ["blue", "teal", "purple", "amber", "green"];

        MutableErTable EnsureTable(string rawName)
        {
            var name = rawName.Trim().Trim('"', '`');
            var id = SanitizeSymbolicId(name, "tbl");
            if (!tables.TryGetValue(id, out var existing))
            {
                existing = new MutableErTable(id, name);
                tables[id] = existing;
            }
            return existing;
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (activeTable is not null)
            {
                if (line == "}")
                {
                    activeTable = null;
                    continue;
                }

                // Format: type name [PK|FK|UK] ["comment"]
                var colMatch = ErColumnRegex().Match(line);
                if (colMatch.Success)
                {
                    var dataType = colMatch.Groups[1].Value.Trim();
                    var colName = colMatch.Groups[2].Value.Trim();
                    var keyToken = colMatch.Groups[3].Success
                        ? colMatch.Groups[3].Value.Trim().ToUpperInvariant()
                        : string.Empty;
                    var formatted = string.IsNullOrEmpty(keyToken)
                        ? $"{colName}: {dataType}"
                        : $"{keyToken} {colName}: {dataType}";
                    activeTable.Columns.Add(formatted);
                }
                continue;
            }

            var blockStart = ErTableBlockStartRegex().Match(line);
            if (blockStart.Success)
            {
                var table = EnsureTable(blockStart.Groups[1].Value);
                if (blockStart.Groups[2].Value == "{")
                {
                    activeTable = table;
                }
                continue;
            }

            var relMatch = ErRelationRegex().Match(line);
            if (relMatch.Success)
            {
                var left = EnsureTable(relMatch.Groups[1].Value);
                var leftCard = relMatch.Groups[2].Value;
                var lineStyle = relMatch.Groups[3].Value;
                var rightCard = relMatch.Groups[4].Value;
                var right = EnsureTable(relMatch.Groups[5].Value);
                var label = relMatch.Groups[6].Success
                    ? UnquoteAndDecodeMermaidText(relMatch.Groups[6].Value.Trim())
                    : null;

                connections.Add(
                    new DiagramConnectionInput(
                        Id: $"mconn_{connections.Count + 1}",
                        SourceShapeId: left.Id,
                        TargetShapeId: right.Id,
                        Text: string.IsNullOrWhiteSpace(label) ? null : label,
                        Routing: "orthogonal",
                        Pattern: lineStyle == ".." ? "dashed" : "solid",
                        StartMarker: MapErLeftCardinality(leftCard),
                        EndMarker: MapErRightCardinality(rightCard)
                    )
                );
            }
        }

        if (tables.Count == 0)
        {
            throw new DomainValidationException(
                "Mermaid erDiagram contains no valid entities or relationships.",
                "Invalid Mermaid erDiagram"
            );
        }

        var idx = 0;
        var shapes = tables
            .Values.Select(t => new DiagramShapeInput(
                Id: t.Id,
                Type: "er-table",
                Color: palette[idx++ % palette.Length],
                ErTable: new ErTableSectionInput(t.Name, t.Columns.Count > 0 ? t.Columns : null)
            ))
            .ToList();

        return new ParsedDiagramSpec(
            "erDiagram",
            DiagramLayoutMode.LeftToRight,
            [],
            shapes,
            connections
        );
    }

    private static string ExportFlowchart(CanvasDiagramDataDto diagram, string direction)
    {
        var sb = new StringBuilder();
        sb.Append("flowchart ").AppendLine(direction);

        var idMap = BuildMermaidIdMap(diagram.Shapes);
        var frames = diagram.Shapes.Where(s => s.Type == "frame").ToList();
        var nonFrames = diagram.Shapes.Where(s => s.Type != "frame").ToList();

        var frameChildren = new Dictionary<string, List<CanvasShapeDto>>(StringComparer.Ordinal);
        var assignedToFrame = new HashSet<string>(StringComparer.Ordinal);
        foreach (var frame in frames)
        {
            var children = nonFrames
                .Where(s =>
                {
                    if (assignedToFrame.Contains(s.Id))
                    {
                        return false;
                    }
                    var cx = s.X + s.Width / 2.0;
                    var cy = s.Y + s.Height / 2.0;
                    return cx >= frame.X
                        && cx <= frame.X + frame.Width
                        && cy >= frame.Y
                        && cy <= frame.Y + frame.Height;
                })
                .ToList();
            if (children.Count > 0)
            {
                frameChildren[frame.Id] = children;
                foreach (var c in children)
                {
                    assignedToFrame.Add(c.Id);
                }
            }
        }

        foreach (var frame in frames)
        {
            if (!frameChildren.TryGetValue(frame.Id, out var children))
            {
                continue;
            }
            var fid = idMap[frame.Id];
            var title = EscapeMermaidLabel(
                DiagramCatalog.NormalizeHtmlToText(frame.Text ?? frame.Id)
            );
            sb.Append("    subgraph ").Append(fid).Append(" [\"").Append(title).AppendLine("\"]");
            foreach (var child in children)
            {
                sb.Append("        ").AppendLine(FormatFlowchartNode(idMap[child.Id], child));
            }
            sb.AppendLine("    end");
        }

        foreach (var shape in nonFrames.Where(s => !assignedToFrame.Contains(s.Id)))
        {
            sb.Append("    ").AppendLine(FormatFlowchartNode(idMap[shape.Id], shape));
        }

        foreach (var conn in diagram.Connections)
        {
            if (
                string.IsNullOrWhiteSpace(conn.TargetShapeId)
                || !idMap.TryGetValue(conn.SourceShapeId, out var src)
                || !idMap.TryGetValue(conn.TargetShapeId, out var dst)
            )
            {
                continue;
            }

            var arrow = conn.Pattern switch
            {
                "dashed" or "dotted" => "-.->",
                _ when conn.StrokeWidth >= 3.5 => "==>",
                _ when conn.EndMarker == "none" => "---",
                _ => "-->",
            };

            var label = DiagramCatalog.NormalizeHtmlToText(conn.Text).Trim();
            if (!string.IsNullOrEmpty(label))
            {
                var safeLabel = EscapeMermaidLabel(label).Replace('|', '/');
                sb.Append("    ")
                    .Append(src)
                    .Append(' ')
                    .Append(arrow)
                    .Append('|')
                    .Append(safeLabel)
                    .Append("| ")
                    .AppendLine(dst);
            }
            else
            {
                sb.Append("    ").Append(src).Append(' ').Append(arrow).Append(' ').AppendLine(dst);
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static string ExportClassDiagram(CanvasDiagramDataDto diagram)
    {
        var sb = new StringBuilder();
        sb.AppendLine("classDiagram");

        var nonFrames = diagram.Shapes.Where(s => s.Type != "frame").ToList();
        var idMap = BuildMermaidIdMap(nonFrames);

        foreach (var shape in nonFrames)
        {
            var id = idMap[shape.Id];
            if (shape.Type == "uml-interface")
            {
                var (ifaceName, methods) = DiagramCatalog.ParseUmlInterfaceText(shape.Text);
                sb.Append("    class ").Append(id).AppendLine(" {");
                sb.AppendLine("        <<interface>>");
                foreach (
                    var m in DiagramCatalog
                        .NormalizeHtmlToText(methods)
                        .Split(
                            '\n',
                            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                        )
                )
                {
                    sb.Append("        ").AppendLine(m);
                }
                sb.AppendLine("    }");
            }
            else if (shape.Type == "uml-class")
            {
                var (_, attrs, methods) = DiagramCatalog.ParseUmlClassText(shape.Text);
                sb.Append("    class ").Append(id).AppendLine(" {");
                foreach (
                    var a in DiagramCatalog
                        .NormalizeHtmlToText(attrs)
                        .Split(
                            '\n',
                            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                        )
                )
                {
                    sb.Append("        ").AppendLine(a);
                }
                foreach (
                    var m in DiagramCatalog
                        .NormalizeHtmlToText(methods)
                        .Split(
                            '\n',
                            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                        )
                )
                {
                    sb.Append("        ").AppendLine(m);
                }
                sb.AppendLine("    }");
            }
            else
            {
                var name = DiagramCatalog.NormalizeHtmlToText(shape.Text ?? shape.Id).Trim();
                sb.Append("    class ").Append(id).AppendLine();
                if (
                    !string.IsNullOrEmpty(name)
                    && !string.Equals(name, id, StringComparison.Ordinal)
                )
                {
                    sb.Append("    %% label: ").AppendLine(name.Replace('\n', ' '));
                }
            }
        }

        foreach (var conn in diagram.Connections)
        {
            if (
                string.IsNullOrWhiteSpace(conn.TargetShapeId)
                || !idMap.TryGetValue(conn.SourceShapeId, out var src)
                || !idMap.TryGetValue(conn.TargetShapeId, out var dst)
            )
            {
                continue;
            }

            var op = FormatClassRelationOperator(conn);
            var label = DiagramCatalog.NormalizeHtmlToText(conn.Text).Trim();
            sb.Append("    ").Append(src).Append(' ').Append(op).Append(' ').Append(dst);
            if (!string.IsNullOrEmpty(label))
            {
                sb.Append(" : ").Append(label.Replace('\n', ' '));
            }
            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }

    private static string ExportErDiagram(CanvasDiagramDataDto diagram)
    {
        var sb = new StringBuilder();
        sb.AppendLine("erDiagram");

        var nonFrames = diagram.Shapes.Where(s => s.Type != "frame").ToList();
        var idMap = BuildMermaidIdMap(nonFrames);

        foreach (var shape in nonFrames)
        {
            var id = idMap[shape.Id];
            if (shape.Type == "er-table")
            {
                var (_, rows) = DiagramCatalog.ParseErTableText(shape.Text);
                sb.Append("    ").Append(id).AppendLine(" {");
                foreach (var row in rows)
                {
                    var safeType = string.IsNullOrWhiteSpace(row.DataType)
                        ? "string"
                        : Regex.Replace(row.DataType.Trim(), @"[^A-Za-z0-9_]", "_");
                    var safeName = Regex.Replace(row.Name.Trim(), @"[^A-Za-z0-9_]", "_");
                    if (string.IsNullOrEmpty(safeName))
                    {
                        continue;
                    }
                    sb.Append("        ").Append(safeType).Append(' ').Append(safeName);
                    if (!string.IsNullOrEmpty(row.Keys))
                    {
                        var primaryKey = row.Keys.Split(',')[0].Trim();
                        if (primaryKey is "PK" or "FK" or "UK")
                        {
                            sb.Append(' ').Append(primaryKey);
                        }
                    }
                    sb.AppendLine();
                }
                sb.AppendLine("    }");
            }
            else
            {
                sb.Append("    ").Append(id).AppendLine(" {");
                sb.AppendLine("    }");
            }
        }

        foreach (var conn in diagram.Connections)
        {
            if (
                string.IsNullOrWhiteSpace(conn.TargetShapeId)
                || !idMap.TryGetValue(conn.SourceShapeId, out var src)
                || !idMap.TryGetValue(conn.TargetShapeId, out var dst)
            )
            {
                continue;
            }

            var leftSym = FormatErLeftSymbol(conn.StartMarker);
            var lineSym = conn.Pattern is "dashed" or "dotted" ? ".." : "--";
            var rightSym = FormatErRightSymbol(conn.EndMarker);
            var label = EscapeMermaidLabel(DiagramCatalog.NormalizeHtmlToText(conn.Text).Trim());
            if (string.IsNullOrEmpty(label))
            {
                label = "relates";
            }

            sb.Append("    ")
                .Append(src)
                .Append(' ')
                .Append(leftSym)
                .Append(lineSym)
                .Append(rightSym)
                .Append(' ')
                .Append(dst)
                .Append(" : \"")
                .Append(label)
                .AppendLine("\"");
        }

        return sb.ToString().TrimEnd();
    }

    private static string FormatFlowchartNode(string mermaidId, CanvasShapeDto shape)
    {
        var label = EscapeMermaidLabel(
            DiagramCatalog.NormalizeHtmlToText(shape.Text ?? shape.Id).Trim()
        );
        if (string.IsNullOrEmpty(label))
        {
            label = mermaidId;
        }

        return shape.Type switch
        {
            "flowchart-decision" or "diamond" => $"{mermaidId}{{\"{label}\"}}",
            "flowchart-database" => $"{mermaidId}[(\"{label}\")]",
            "flowchart-terminal" => $"{mermaidId}([\"{label}\"])",
            "ellipse" => $"{mermaidId}((\"{label}\"))",
            "rounded-rectangle" => $"{mermaidId}(\"{label}\")",
            "flowchart-io" => $"{mermaidId}[/\"{label}\"/]",
            _ => $"{mermaidId}[\"{label}\"]",
        };
    }

    private static Dictionary<string, string> BuildMermaidIdMap(
        IReadOnlyList<CanvasShapeDto> shapes
    )
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var shape in shapes)
        {
            var baseName = shape.Type switch
            {
                "er-table" => DiagramCatalog.ParseErTableText(shape.Text).TableName,
                "uml-class" => DiagramCatalog.ParseUmlClassText(shape.Text).ClassName,
                "uml-interface" => DiagramCatalog
                    .ParseUmlInterfaceText(shape.Text)
                    .InterfaceName.Replace(
                        "«interface»",
                        string.Empty,
                        StringComparison.OrdinalIgnoreCase
                    )
                    .Trim(),
                _ => shape.Id,
            };

            var sanitized = SanitizeSymbolicId(baseName, "n");
            if (ReservedMermaidIds.Contains(sanitized) || char.IsDigit(sanitized[0]))
            {
                sanitized = $"n_{sanitized}";
            }

            var candidate = sanitized;
            var counter = 2;
            while (!used.Add(candidate))
            {
                candidate = $"{sanitized}_{counter++}";
            }
            map[shape.Id] = candidate;
        }

        return map;
    }

    private static (
        string SourceId,
        string TargetId,
        string Pattern,
        string StartMarker,
        string EndMarker
    ) MapClassRelation(string leftId, string rightId, string op) =>
        op switch
        {
            "<|--" => (rightId, leftId, "solid", "none", "hollow-triangle"),
            "--|>" => (leftId, rightId, "solid", "none", "hollow-triangle"),
            "<|.." => (rightId, leftId, "dashed", "none", "hollow-triangle"),
            "..|>" => (leftId, rightId, "dashed", "none", "hollow-triangle"),
            "*--" => (leftId, rightId, "solid", "filled-diamond", "none"),
            "--*" => (rightId, leftId, "solid", "filled-diamond", "none"),
            "o--" => (leftId, rightId, "solid", "hollow-diamond", "none"),
            "--o" => (rightId, leftId, "solid", "hollow-diamond", "none"),
            "..>" => (leftId, rightId, "dashed", "none", "open-arrow"),
            "<.." => (rightId, leftId, "dashed", "none", "open-arrow"),
            "-->" => (leftId, rightId, "solid", "none", "arrow"),
            "<--" => (rightId, leftId, "solid", "none", "arrow"),
            ".." => (leftId, rightId, "dashed", "none", "none"),
            _ => (leftId, rightId, "solid", "none", "none"),
        };

    private static string FormatClassRelationOperator(CanvasConnectionDto conn)
    {
        var isDashed = conn.Pattern is "dashed" or "dotted";
        if (conn.EndMarker == "hollow-triangle")
        {
            return isDashed ? "..|>" : "--|>";
        }
        if (conn.StartMarker == "filled-diamond")
        {
            return "*--";
        }
        if (conn.StartMarker == "hollow-diamond")
        {
            return "o--";
        }
        if (conn.EndMarker == "open-arrow")
        {
            return isDashed ? "..>" : "-->";
        }
        if (conn.EndMarker == "none")
        {
            return isDashed ? ".." : "--";
        }
        return isDashed ? "..>" : "-->";
    }

    private static string MapErLeftCardinality(string card) =>
        card switch
        {
            "||" => "crow-one",
            "|o" or "o|" => "crow-zero-one",
            "}|" or "|{" => "crow-many",
            "}o" or "o{" => "crow-zero-many",
            _ => "crow-one",
        };

    private static string MapErRightCardinality(string card) =>
        card switch
        {
            "||" => "crow-one",
            "o|" or "|o" => "crow-zero-one",
            "|{" or "}|" => "crow-many",
            "o{" or "}o" => "crow-zero-many",
            _ => "crow-many",
        };

    private static string FormatErLeftSymbol(string? marker) =>
        marker switch
        {
            "crow-many" => "}|",
            "crow-zero-many" => "}o",
            "crow-zero-one" => "|o",
            _ => "||",
        };

    private static string FormatErRightSymbol(string? marker) =>
        marker switch
        {
            "crow-one" => "||",
            "crow-zero-one" => "o|",
            "crow-zero-many" => "o{",
            "crow-many" => "|{",
            _ => "o{",
        };

    private static string StripCodeFencesAndNormalizeLines(string input)
    {
        var normalized = input.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        var fenceMatch = CodeFenceRegex().Match(normalized);
        if (fenceMatch.Success)
        {
            normalized = fenceMatch.Groups[1].Value.Trim();
        }
        return normalized;
    }

    private static bool TryParseFlowchartChain(
        string line,
        out List<(string NodeExpression, EdgeToken? OutgoingEdge)> segments
    )
    {
        segments = [];
        var matches = FlowchartEdgeRegex().Matches(line);
        if (matches.Count == 0)
        {
            return false;
        }

        var cursor = 0;
        foreach (Match match in matches)
        {
            // Ignore edge tokens inside quoted strings or bracketed node labels
            if (IsInsideDelimiters(line, match.Index))
            {
                continue;
            }

            var nodeExpr = line[cursor..match.Index].Trim();
            if (string.IsNullOrEmpty(nodeExpr))
            {
                continue;
            }

            var edge = ParseFlowchartEdgeToken(match);
            segments.Add((nodeExpr, edge));
            cursor = match.Index + match.Length;
        }

        if (segments.Count == 0)
        {
            return false;
        }

        var tail = line[cursor..].Trim();
        if (!string.IsNullOrEmpty(tail))
        {
            segments.Add((tail, null));
        }
        return true;
    }

    private static bool IsInsideDelimiters(string line, int position)
    {
        var inQuote = false;
        var bracketDepth = 0;
        var parenDepth = 0;
        var braceDepth = 0;

        for (var i = 0; i < position; i++)
        {
            var ch = line[i];
            if (ch == '"' && (i == 0 || line[i - 1] != '\\'))
            {
                inQuote = !inQuote;
                continue;
            }
            if (inQuote)
            {
                continue;
            }
            switch (ch)
            {
                case '[':
                    bracketDepth++;
                    break;
                case ']':
                    if (bracketDepth > 0)
                        bracketDepth--;
                    break;
                case '(':
                    parenDepth++;
                    break;
                case ')':
                    if (parenDepth > 0)
                        parenDepth--;
                    break;
                case '{':
                    braceDepth++;
                    break;
                case '}':
                    if (braceDepth > 0)
                        braceDepth--;
                    break;
            }
        }

        return inQuote || bracketDepth > 0 || parenDepth > 0 || braceDepth > 0;
    }

    private static EdgeToken ParseFlowchartEdgeToken(Match match)
    {
        var op = match.Groups["op"].Value;
        var label =
            match.Groups["lbl1"].Success ? match.Groups["lbl1"].Value
            : match.Groups["lbl2"].Success ? match.Groups["lbl2"].Value
            : match.Groups["lbl3"].Success ? match.Groups["lbl3"].Value
            : match.Groups["lbl4"].Success ? match.Groups["lbl4"].Value
            : null;

        var isDashed = op.Contains('.', StringComparison.Ordinal);
        var isThick = op.Contains('=', StringComparison.Ordinal);
        var hasStartArrow = op.StartsWith('<');
        var hasEndArrow = op.EndsWith('>');

        var cleanLabel = string.IsNullOrWhiteSpace(label)
            ? null
            : UnquoteAndDecodeMermaidText(label.Trim());

        return new EdgeToken(
            cleanLabel,
            isDashed ? "dashed" : "solid",
            hasStartArrow ? "arrow" : "none",
            hasEndArrow ? "arrow" : "none",
            isThick ? 3.5 : 2
        );
    }

    private static IEnumerable<string> SplitTopLevelAmpersands(string expr)
    {
        var sb = new StringBuilder();
        var inQuote = false;
        var depth = 0;

        for (var i = 0; i < expr.Length; i++)
        {
            var ch = expr[i];
            if (ch == '"' && (i == 0 || expr[i - 1] != '\\'))
            {
                inQuote = !inQuote;
            }
            else if (!inQuote)
            {
                if (ch is '[' or '(' or '{')
                {
                    depth++;
                }
                else if (ch is ']' or ')' or '}' && depth > 0)
                {
                    depth--;
                }
                else if (ch == '&' && depth == 0)
                {
                    yield return sb.ToString();
                    sb.Clear();
                    continue;
                }
            }
            sb.Append(ch);
        }

        if (sb.Length > 0)
        {
            yield return sb.ToString();
        }
    }

    private static (
        string Id,
        string? Label,
        string? ShapeType,
        string? InlineClass
    )? ParseFlowchartNode(string raw)
    {
        var trimmed = raw.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return null;
        }

        string? inlineClass = null;
        var clsIdx = trimmed.LastIndexOf(":::", StringComparison.Ordinal);
        if (clsIdx > 0 && !IsInsideDelimiters(trimmed, clsIdx))
        {
            inlineClass = trimmed[(clsIdx + 3)..].Trim();
            trimmed = trimmed[..clsIdx].Trim();
        }

        var match = FlowchartNodeRegex().Match(trimmed);
        if (!match.Success)
        {
            var bareId = SanitizeSymbolicId(trimmed, "node");
            return (bareId, null, null, inlineClass);
        }

        var id = SanitizeSymbolicId(match.Groups[1].Value, "node");
        var shapeSpec = match.Groups[2].Value;
        if (string.IsNullOrEmpty(shapeSpec))
        {
            return (id, null, null, inlineClass);
        }

        string? label;
        string? shapeType;

        if (
            shapeSpec.StartsWith("[(", StringComparison.Ordinal)
            && shapeSpec.EndsWith(")]", StringComparison.Ordinal)
        )
        {
            label = shapeSpec[2..^2];
            shapeType = "flowchart-database";
        }
        else if (
            shapeSpec.StartsWith("([", StringComparison.Ordinal)
            && shapeSpec.EndsWith("])", StringComparison.Ordinal)
        )
        {
            label = shapeSpec[2..^2];
            shapeType = "flowchart-terminal";
        }
        else if (
            shapeSpec.StartsWith("((", StringComparison.Ordinal)
            && shapeSpec.EndsWith("))", StringComparison.Ordinal)
        )
        {
            label = shapeSpec[2..^2];
            shapeType = "ellipse";
        }
        else if (
            shapeSpec.StartsWith("{{", StringComparison.Ordinal)
            && shapeSpec.EndsWith("}}", StringComparison.Ordinal)
        )
        {
            label = shapeSpec[2..^2];
            shapeType = "flowchart-decision";
        }
        else if (
            shapeSpec.StartsWith("[[", StringComparison.Ordinal)
            && shapeSpec.EndsWith("]]", StringComparison.Ordinal)
        )
        {
            label = shapeSpec[2..^2];
            shapeType = "uml-package";
        }
        else if (
            (
                shapeSpec.StartsWith("[/", StringComparison.Ordinal)
                && shapeSpec.EndsWith("/]", StringComparison.Ordinal)
            )
            || (
                shapeSpec.StartsWith("[\\", StringComparison.Ordinal)
                && shapeSpec.EndsWith("\\]", StringComparison.Ordinal)
            )
        )
        {
            label = shapeSpec[2..^2];
            shapeType = "flowchart-io";
        }
        else if (shapeSpec.StartsWith('{') && shapeSpec.EndsWith('}'))
        {
            label = shapeSpec[1..^1];
            shapeType = "flowchart-decision";
        }
        else if (shapeSpec.StartsWith('(') && shapeSpec.EndsWith(')'))
        {
            label = shapeSpec[1..^1];
            shapeType = "rounded-rectangle";
        }
        else if (shapeSpec.StartsWith('[') && shapeSpec.EndsWith(']'))
        {
            label = shapeSpec[1..^1];
            shapeType = "flowchart-process";
        }
        else
        {
            label = shapeSpec;
            shapeType = "flowchart-process";
        }

        return (id, UnquoteAndDecodeMermaidText(label), shapeType, inlineClass);
    }

    private static (string? Fill, string? Stroke) ParseMermaidStyleProps(string props)
    {
        string? fill = null;
        string? stroke = null;
        foreach (
            var part in props.Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
        )
        {
            var colon = part.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }
            var key = part[..colon].Trim().ToLowerInvariant();
            var value = part[(colon + 1)..].Trim();
            if (key == "fill" && IsSafeCssColor(value))
            {
                fill = value;
            }
            else if (key == "stroke" && IsSafeCssColor(value))
            {
                stroke = value;
            }
        }
        return (fill, stroke);
    }

    private static bool IsSafeCssColor(string value) => SafeCssColorRegex().IsMatch(value);

    private static string UnquoteAndDecodeMermaidText(string raw)
    {
        var t = raw.Trim();
        if (t.Length >= 2 && ((t[0] == '"' && t[^1] == '"') || (t[0] == '\'' && t[^1] == '\'')))
        {
            t = t[1..^1];
        }
        t = BrBreakRegex().Replace(t, "\n");
        t = t.Replace("#quot;", "\"", StringComparison.OrdinalIgnoreCase)
            .Replace("&quot;", "\"", StringComparison.OrdinalIgnoreCase)
            .Replace("&amp;", "&", StringComparison.OrdinalIgnoreCase)
            .Replace("&lt;", "<", StringComparison.OrdinalIgnoreCase)
            .Replace("&gt;", ">", StringComparison.OrdinalIgnoreCase);
        return t.Trim();
    }

    private static string EscapeMermaidLabel(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\"", "'", StringComparison.Ordinal)
            .Replace("\n", "<br/>", StringComparison.Ordinal)
            .Trim();

    internal static string SanitizeSymbolicId(string raw, string fallbackPrefix)
    {
        var cleaned = NonIdCharRegex().Replace(raw.Trim(), "_").Trim('_');
        return string.IsNullOrEmpty(cleaned) ? $"{fallbackPrefix}_1" : cleaned;
    }

    private readonly record struct EdgeToken(
        string? Label,
        string Pattern,
        string StartMarker,
        string EndMarker,
        double StrokeWidth
    );

    private sealed class MutableFlowNode(string id)
    {
        public string Id { get; } = id;
        public string Type { get; set; } = "flowchart-process";
        public string? Text { get; set; }
    }

    private sealed class MutableClassNode(string id, string name)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public bool IsInterface { get; set; }
        public List<string> Attributes { get; } = [];
        public List<string> Methods { get; } = [];
    }

    private sealed class MutableErTable(string id, string name)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public List<string> Columns { get; } = [];
    }

    [GeneratedRegex(@"^```(?:mermaid)?\s*\n([\s\S]*?)\n?```$", RegexOptions.IgnoreCase)]
    private static partial Regex CodeFenceRegex();

    [GeneratedRegex(@"^(flowchart|graph)\s+(TD|TB|LR|RL|BT)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FlowchartHeaderRegex();

    [GeneratedRegex(@"^classDiagram\b", RegexOptions.IgnoreCase)]
    private static partial Regex ClassDiagramHeaderRegex();

    [GeneratedRegex(@"^erDiagram\b", RegexOptions.IgnoreCase)]
    private static partial Regex ErDiagramHeaderRegex();

    [GeneratedRegex(@"^([A-Za-z0-9_.-]+)\s*\[(.+)\]$")]
    private static partial Regex SubgraphHeaderRegex();

    [GeneratedRegex(@"^classDef\s+([A-Za-z0-9_-]+)\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ClassDefRegex();

    [GeneratedRegex(@"^class\s+([A-Za-z0-9_,\s.-]+?)\s+([A-Za-z0-9_-]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ClassAssignRegex();

    [GeneratedRegex(@"^style\s+([A-Za-z0-9_.-]+)\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex StyleRegex();

    [GeneratedRegex(
        @"(?<op><-->|-->|<--|-\.->|==>|\.\.\.>|---|-\.-|===)\s*\|(?<lbl1>[^|]+)\||--\s+(?<lbl2>[^-\n]+?)\s+(?<op>-->|---)|-\.\s+(?<lbl3>[^.\n]+?)\s+(?<op>\.->)|==\s+(?<lbl4>[^=\n]+?)\s+(?<op>==>)|(?<op><-->|-->|<--|-\.->|==>|\.\.\.>|---|-\.-|===)"
    )]
    private static partial Regex FlowchartEdgeRegex();

    [GeneratedRegex(
        @"^([A-Za-z0-9_.-]+)\s*(\[\(.*?\)\]|\(\[.*?\]\)|\(\(.*?\)\)|\{\{.*?\}\}|\[\[.*?\]\]|\[/.*?/\]|\[\\.*?\\\]|\{.*?\}|\(.*?\)|\[.*?\])?$"
    )]
    private static partial Regex FlowchartNodeRegex();

    [GeneratedRegex(@"^class\s+([A-Za-z0-9_`.]+)\s*(\{)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ClassBlockStartRegex();

    [GeneratedRegex(@"^<<([^>]+)>>\s+([A-Za-z0-9_`.]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ClassStereoLineRegex();

    [GeneratedRegex(@"^([A-Za-z0-9_`.]+)\s*:\s*(.+)$")]
    private static partial Regex ClassInlineMemberRegex();

    [GeneratedRegex(
        @"^([A-Za-z0-9_`.]+)\s*(?:""[^""]*""\s*)?(<\|--|--\|>|<\|\.\.|\.\.\|>|\*--|--\*|o--|--o|\.\.>|<\.\.|-->|<--|\.\.|--)\s*(?:""[^""]*""\s*)?([A-Za-z0-9_`.]+)(?:\s*:\s*(.+))?$"
    )]
    private static partial Regex ClassRelationRegex();

    [GeneratedRegex(@"^([A-Za-z0-9_""`-]+)\s*(\{)?$")]
    private static partial Regex ErTableBlockStartRegex();

    [GeneratedRegex(
        @"^([^\s]+)\s+([^\s]+)(?:\s+(PK|FK|UK))?(?:\s+""[^""]*"")?$",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex ErColumnRegex();

    [GeneratedRegex(
        @"^([A-Za-z0-9_""`-]+)\s*(\|\||\|o|o\||\}\||\|\{|\}o|o\{)(--|\.\.)(\|\||o\||\|o|\|\{|\}\||o\{|\}o)\s*([A-Za-z0-9_""`-]+)(?:\s*:\s*(.+))?$"
    )]
    private static partial Regex ErRelationRegex();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BrBreakRegex();

    [GeneratedRegex(@"[^A-Za-z0-9_]+")]
    private static partial Regex NonIdCharRegex();

    [GeneratedRegex(@"^(#[0-9a-fA-F]{3,8}|[a-zA-Z]+|rgba?\([\d\s.,%]+\))$")]
    private static partial Regex SafeCssColorRegex();
}

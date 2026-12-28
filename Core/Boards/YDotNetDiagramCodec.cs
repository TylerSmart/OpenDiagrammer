using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using App.Core.Exceptions;
using YDotNet.Document;
using YDotNet.Document.Cells;
using YDotNet.Document.Options;
using YDotNet.Document.Transactions;

namespace App.Core.Boards;

public sealed record CrdtDiagramTransformResult(
    byte[] FullCrdtState,
    byte[] DeltaCrdtUpdate,
    string CanvasDataJson,
    CanvasDiagramDataDto Diagram
);

public interface IYDotNetDiagramCodec
{
    CanvasDiagramDataDto ReadDiagram(byte[]? crdtState, string? fallbackCanvasDataJson = null);

    CrdtDiagramTransformResult ApplyDiagramTransform(
        byte[]? existingCrdtState,
        string? fallbackCanvasDataJson,
        Func<
            IReadOnlyList<CanvasShapeDto>,
            IReadOnlyList<CanvasConnectionDto>,
            (IReadOnlyList<CanvasShapeDto> Shapes, IReadOnlyList<CanvasConnectionDto> Connections)
        > transform
    );

    string SerializeDiagramJson(CanvasDiagramDataDto diagram);
}

public sealed class YDotNetDiagramCodec : IYDotNetDiagramCodec
{
    private const int MaxCrdtStateBytes = 5 * 1024 * 1024;

    private static readonly JsonSerializerOptions CanvasJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public CanvasDiagramDataDto ReadDiagram(
        byte[]? crdtState,
        string? fallbackCanvasDataJson = null
    )
    {
        var fallbackDiagram = TryDeserializeCanvasJson(fallbackCanvasDataJson);

        if (crdtState is { Length: > 0 })
        {
            try
            {
                using var doc = CreateDocWithUniqueClientId();
                var shapesMap = doc.Map("shapes");
                var connectionsMap = doc.Map("connections");

                using (var tx = doc.WriteTransaction())
                {
                    if (tx is not null)
                    {
                        var status = tx.ApplyV1(crdtState);
                        if (status == TransactionUpdateResult.Ok)
                        {
                            var shapes = ReadShapes(shapesMap, tx);
                            var connections = ReadConnections(connectionsMap, tx);
                            if (
                                shapes.Count > 0
                                || connections.Count > 0
                                || fallbackDiagram is null
                            )
                            {
                                return new CanvasDiagramDataDto(
                                    shapes,
                                    connections,
                                    fallbackDiagram?.Zoom,
                                    fallbackDiagram?.PanX,
                                    fallbackDiagram?.PanY
                                );
                            }
                        }
                    }
                }
            }
            catch
            {
                // Fall back to JSON snapshot if CRDT binary cannot be decoded
            }
        }

        return fallbackDiagram ?? new CanvasDiagramDataDto([], []);
    }

    public CrdtDiagramTransformResult ApplyDiagramTransform(
        byte[]? existingCrdtState,
        string? fallbackCanvasDataJson,
        Func<
            IReadOnlyList<CanvasShapeDto>,
            IReadOnlyList<CanvasConnectionDto>,
            (IReadOnlyList<CanvasShapeDto> Shapes, IReadOnlyList<CanvasConnectionDto> Connections)
        > transform
    )
    {
        ArgumentNullException.ThrowIfNull(transform);

        var fallbackDiagram = TryDeserializeCanvasJson(fallbackCanvasDataJson);
        using var doc = CreateDocWithUniqueClientId();
        var shapesMap = doc.Map("shapes");
        var connectionsMap = doc.Map("connections");

        var hydratedFromJsonBaseline = false;
        var currentShapes = new List<CanvasShapeDto>();
        var currentConnections = new List<CanvasConnectionDto>();

        using (var tx1 = doc.WriteTransaction())
        {
            if (tx1 is null)
            {
                throw new DomainValidationException("Unable to open CRDT write transaction.");
            }

            if (existingCrdtState is { Length: > 0 })
            {
                var applyResult = tx1.ApplyV1(existingCrdtState);
                if (applyResult != TransactionUpdateResult.Ok)
                {
                    throw new DomainValidationException("Existing CRDT state is invalid.");
                }

                currentShapes = ReadShapes(shapesMap, tx1);
                currentConnections = ReadConnections(connectionsMap, tx1);
            }

            if (
                currentShapes.Count == 0
                && currentConnections.Count == 0
                && fallbackDiagram is not null
                && (fallbackDiagram.Shapes.Count > 0 || fallbackDiagram.Connections.Count > 0)
            )
            {
                hydratedFromJsonBaseline = true;
                foreach (var shape in fallbackDiagram.Shapes)
                {
                    InsertShape(shapesMap, tx1, shape);
                }
                foreach (var conn in fallbackDiagram.Connections)
                {
                    InsertConnection(connectionsMap, tx1, conn);
                }

                currentShapes = [.. fallbackDiagram.Shapes];
                currentConnections = [.. fallbackDiagram.Connections];
            }
        }

        var (targetShapes, targetConnections) = transform(currentShapes, currentConnections);
        var normalizedShapes = targetShapes
            .OrderBy(s => s.ZIndex)
            .ThenBy(s => s.Id, StringComparer.Ordinal)
            .ToList();
        var normalizedConnections = targetConnections
            .OrderBy(c => c.Id, StringComparer.Ordinal)
            .ToList();

        var currentShapeMap = currentShapes.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var currentConnectionMap = currentConnections.ToDictionary(
            c => c.Id,
            StringComparer.Ordinal
        );

        var targetShapeIds = normalizedShapes.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var targetConnectionIds = normalizedConnections
            .Select(c => c.Id)
            .ToHashSet(StringComparer.Ordinal);

        var deltas = new List<byte[]>();
        using var subscription = doc.ObserveUpdatesV1(ev =>
        {
            if (ev.Update is { Length: > 0 })
            {
                deltas.Add(ev.Update);
            }
        });

        using (var tx2 = doc.WriteTransaction())
        {
            if (tx2 is null)
            {
                throw new DomainValidationException("Unable to open CRDT mutation transaction.");
            }

            foreach (var existingId in currentShapeMap.Keys)
            {
                if (!targetShapeIds.Contains(existingId))
                {
                    shapesMap.Remove(tx2, existingId);
                }
            }

            foreach (var shape in normalizedShapes)
            {
                if (
                    !currentShapeMap.TryGetValue(shape.Id, out var previous)
                    || !AreShapesEqual(previous, shape)
                )
                {
                    InsertShape(shapesMap, tx2, shape);
                }
            }

            foreach (var existingId in currentConnectionMap.Keys)
            {
                if (!targetConnectionIds.Contains(existingId))
                {
                    connectionsMap.Remove(tx2, existingId);
                }
            }

            foreach (var conn in normalizedConnections)
            {
                if (
                    !currentConnectionMap.TryGetValue(conn.Id, out var previous)
                    || !AreConnectionsEqual(previous, conn)
                )
                {
                    InsertConnection(connectionsMap, tx2, conn);
                }
            }
        }

        byte[] fullState;
        using (var readTx = doc.ReadTransaction())
        {
            fullState = readTx?.StateDiffV1([0]) ?? [];
        }

        if (fullState.Length > MaxCrdtStateBytes)
        {
            throw new DomainValidationException("CRDT state exceeds maximum size of 5 MB.");
        }

        byte[] deltaUpdate;
        if (hydratedFromJsonBaseline)
        {
            deltaUpdate = fullState;
        }
        else if (deltas.Count == 1)
        {
            deltaUpdate = deltas[0];
        }
        else if (deltas.Count > 1)
        {
            var merger = new YDotNetCrdtMergeService();
            deltaUpdate = deltas[0];
            for (var i = 1; i < deltas.Count; i++)
            {
                deltaUpdate = merger.MergeUpdate(deltaUpdate, deltas[i]);
            }
        }
        else
        {
            deltaUpdate = [];
        }

        var resultDiagram = new CanvasDiagramDataDto(
            normalizedShapes,
            normalizedConnections,
            fallbackDiagram?.Zoom,
            fallbackDiagram?.PanX,
            fallbackDiagram?.PanY
        );

        var json = SerializeDiagramJson(resultDiagram);
        if (json.Length > MaxCrdtStateBytes)
        {
            throw new DomainValidationException("Canvas data exceeds maximum size of 5 MB.");
        }

        return new CrdtDiagramTransformResult(fullState, deltaUpdate, json, resultDiagram);
    }

    public string SerializeDiagramJson(CanvasDiagramDataDto diagram) =>
        JsonSerializer.Serialize(diagram, CanvasJsonOptions);

    private static CanvasDiagramDataDto? TryDeserializeCanvasJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<CanvasDiagramDataDto>(json, CanvasJsonOptions);
            if (parsed is null)
            {
                return null;
            }

            return new CanvasDiagramDataDto(
                parsed.Shapes ?? [],
                parsed.Connections ?? [],
                parsed.Zoom,
                parsed.PanX,
                parsed.PanY
            );
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<CanvasShapeDto> ReadShapes(
        YDotNet.Document.Types.Maps.Map shapesMap,
        Transaction tx
    )
    {
        var list = new List<CanvasShapeDto>();
        using var iter = shapesMap.Iterate(tx);
        foreach (var entry in iter)
        {
            var fields = ExtractFields(entry.Value, tx);
            if (fields is null)
            {
                continue;
            }

            var id = GetString(fields, "id") ?? entry.Key;
            var type = GetString(fields, "type") ?? "rectangle";
            var shape = new CanvasShapeDto(
                Id: id,
                Type: type,
                X: GetDouble(fields, "x") ?? 0,
                Y: GetDouble(fields, "y") ?? 0,
                Width: Math.Max(DiagramCatalog.MinShapeWidth, GetDouble(fields, "width") ?? 120),
                Height: Math.Max(DiagramCatalog.MinShapeHeight, GetDouble(fields, "height") ?? 80),
                FillColor: GetString(fields, "fillColor") ?? DiagramCatalog.DefaultShapeFill,
                StrokeColor: GetString(fields, "strokeColor") ?? DiagramCatalog.DefaultShapeStroke,
                StrokeWidth: GetDouble(fields, "strokeWidth") ?? DiagramCatalog.DefaultStrokeWidth,
                Text: GetString(fields, "text"),
                TextAlign: GetString(fields, "textAlign"),
                VerticalAlign: GetString(fields, "verticalAlign"),
                FontSize: GetDouble(fields, "fontSize"),
                IsBold: GetBool(fields, "isBold"),
                IsItalic: GetBool(fields, "isItalic"),
                IsUnderline: GetBool(fields, "isUnderline"),
                AuthorName: GetString(fields, "authorName"),
                ShowAuthor: GetBool(fields, "showAuthor"),
                ZIndex: (int)Math.Round(GetDouble(fields, "zIndex") ?? 1),
                Locked: GetBool(fields, "locked"),
                GroupId: GetString(fields, "groupId"),
                StrokePattern: GetString(fields, "strokePattern"),
                TextColor: GetString(fields, "textColor"),
                ImageUrl: GetString(fields, "imageUrl"),
                LinkBoardId: GetString(fields, "linkBoardId"),
                LinkFrameId: GetString(fields, "linkFrameId"),
                ExternalUrl: GetString(fields, "externalUrl"),
                Votes: GetVotesMap(fields, "votes", tx)
            );
            list.Add(shape);
        }

        return list.OrderBy(s => s.ZIndex).ThenBy(s => s.Id, StringComparer.Ordinal).ToList();
    }

    private static List<CanvasConnectionDto> ReadConnections(
        YDotNet.Document.Types.Maps.Map connectionsMap,
        Transaction tx
    )
    {
        var list = new List<CanvasConnectionDto>();
        using var iter = connectionsMap.Iterate(tx);
        foreach (var entry in iter)
        {
            var fields = ExtractFields(entry.Value, tx);
            if (fields is null)
            {
                continue;
            }

            var id = GetString(fields, "id") ?? entry.Key;
            var sourceShapeId = GetString(fields, "sourceShapeId");
            if (string.IsNullOrWhiteSpace(sourceShapeId))
            {
                continue;
            }

            var conn = new CanvasConnectionDto(
                Id: id,
                SourceShapeId: sourceShapeId,
                SourceAnchor: GetString(fields, "sourceAnchor") ?? "right",
                TargetShapeId: GetString(fields, "targetShapeId"),
                TargetAnchor: GetString(fields, "targetAnchor"),
                TargetPoint: GetPoint(fields, "targetPoint", tx),
                Routing: GetString(fields, "routing") ?? "orthogonal",
                StrokeColor: GetString(fields, "strokeColor") ?? DiagramCatalog.DefaultShapeStroke,
                StrokeWidth: GetDouble(fields, "strokeWidth") ?? 2,
                Pattern: GetString(fields, "pattern") ?? "solid",
                EndMarker: GetString(fields, "endMarker") ?? "arrow",
                StartMarker: GetString(fields, "startMarker"),
                Text: GetString(fields, "text"),
                Waypoints: GetPointsList(fields, "waypoints", tx)
            );
            list.Add(conn);
        }

        return list.OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
    }

    private static Dictionary<string, Output>? ExtractFields(Output output, Transaction tx)
    {
        if (output.Tag == OutputTag.JsonObject)
        {
            return output.JsonObject.ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal);
        }

        if (output.Tag == OutputTag.Map)
        {
            var dict = new Dictionary<string, Output>(StringComparer.Ordinal);
            using var iter = output.Map.Iterate(tx);
            foreach (var item in iter)
            {
                dict[item.Key] = item.Value;
            }
            return dict;
        }

        return null;
    }

    private static string? GetString(IReadOnlyDictionary<string, Output> fields, string key)
    {
        if (!fields.TryGetValue(key, out var output))
        {
            return null;
        }

        return output.Tag == OutputTag.String ? output.String : null;
    }

    private static double? GetDouble(IReadOnlyDictionary<string, Output> fields, string key)
    {
        if (!fields.TryGetValue(key, out var output))
        {
            return null;
        }

        return output.Tag switch
        {
            OutputTag.Double => output.Double,
            OutputTag.Long => output.Long,
            _ => null,
        };
    }

    private static bool? GetBool(IReadOnlyDictionary<string, Output> fields, string key)
    {
        if (!fields.TryGetValue(key, out var output))
        {
            return null;
        }

        return output.Tag == OutputTag.Boolean ? output.Boolean : null;
    }

    private static IReadOnlyDictionary<string, int>? GetVotesMap(
        IReadOnlyDictionary<string, Output> fields,
        string key,
        Transaction tx
    )
    {
        if (!fields.TryGetValue(key, out var output))
        {
            return null;
        }

        var mapFields = ExtractFields(output, tx);
        if (mapFields is null || mapFields.Count == 0)
        {
            return null;
        }

        var votes = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (voter, rawVal) in mapFields)
        {
            if (string.IsNullOrWhiteSpace(voter))
            {
                continue;
            }
            var count = rawVal.Tag switch
            {
                OutputTag.Double => (int)Math.Round(rawVal.Double),
                OutputTag.Long => (int)rawVal.Long,
                _ => 0,
            };
            if (count >= 1)
            {
                votes[voter] = count;
            }
        }

        return votes.Count > 0 ? votes : null;
    }

    private static CanvasPointDto? GetPoint(
        IReadOnlyDictionary<string, Output> fields,
        string key,
        Transaction tx
    )
    {
        if (!fields.TryGetValue(key, out var output))
        {
            return null;
        }

        var ptFields = ExtractFields(output, tx);
        if (ptFields is null)
        {
            return null;
        }

        var x = GetDouble(ptFields, "x");
        var y = GetDouble(ptFields, "y");
        return x.HasValue && y.HasValue ? new CanvasPointDto(x.Value, y.Value) : null;
    }

    private static IReadOnlyList<CanvasPointDto>? GetPointsList(
        IReadOnlyDictionary<string, Output> fields,
        string key,
        Transaction tx
    )
    {
        if (!fields.TryGetValue(key, out var output))
        {
            return null;
        }

        IEnumerable<Output>? items = output.Tag switch
        {
            OutputTag.JsonArray => output.JsonArray,
            OutputTag.Array => output.Array.Iterate(tx),
            _ => null,
        };

        if (items is null)
        {
            return null;
        }

        var points = new List<CanvasPointDto>();
        foreach (var item in items)
        {
            var ptFields = ExtractFields(item, tx);
            if (ptFields is null)
            {
                continue;
            }

            var x = GetDouble(ptFields, "x");
            var y = GetDouble(ptFields, "y");
            if (x.HasValue && y.HasValue)
            {
                points.Add(new CanvasPointDto(x.Value, y.Value));
            }
        }

        return points;
    }

    private static void InsertShape(
        YDotNet.Document.Types.Maps.Map shapesMap,
        Transaction tx,
        CanvasShapeDto shape
    )
    {
        var allocated = new List<Input>();
        try
        {
            Input Track(Input input)
            {
                allocated.Add(input);
                return input;
            }

            var existingOutput = shapesMap.Get(tx, shape.Id);
            if (existingOutput is { Tag: OutputTag.Map })
            {
                var subMap = existingOutput.Map;
                var current = ExtractFields(existingOutput, tx) ?? [];

                void SetStringIfChanged(string key, string value)
                {
                    if (!string.Equals(GetString(current, key), value, StringComparison.Ordinal))
                    {
                        subMap.Insert(tx, key, Track(Input.String(value)));
                    }
                }

                void SetOptionalString(string key, string? value)
                {
                    if (value is null)
                    {
                        if (current.ContainsKey(key))
                        {
                            subMap.Remove(tx, key);
                        }
                    }
                    else if (
                        !string.Equals(GetString(current, key), value, StringComparison.Ordinal)
                    )
                    {
                        subMap.Insert(tx, key, Track(Input.String(value)));
                    }
                }

                void SetDoubleIfChanged(string key, double value)
                {
                    var cur = GetDouble(current, key);
                    if (!cur.HasValue || !cur.Value.Equals(value))
                    {
                        subMap.Insert(tx, key, Track(Input.Double(value)));
                    }
                }

                void SetOptionalDouble(string key, double? value)
                {
                    if (value is null)
                    {
                        if (current.ContainsKey(key))
                        {
                            subMap.Remove(tx, key);
                        }
                    }
                    else
                    {
                        var cur = GetDouble(current, key);
                        if (!cur.HasValue || !cur.Value.Equals(value.Value))
                        {
                            subMap.Insert(tx, key, Track(Input.Double(value.Value)));
                        }
                    }
                }

                void SetOptionalBool(string key, bool? value)
                {
                    if (value is null)
                    {
                        if (current.ContainsKey(key))
                        {
                            subMap.Remove(tx, key);
                        }
                    }
                    else
                    {
                        var cur = GetBool(current, key);
                        if (!cur.HasValue || cur.Value != value.Value)
                        {
                            subMap.Insert(tx, key, Track(Input.Boolean(value.Value)));
                        }
                    }
                }

                SetStringIfChanged("id", shape.Id);
                SetStringIfChanged("type", shape.Type);
                SetDoubleIfChanged("x", shape.X);
                SetDoubleIfChanged("y", shape.Y);
                SetDoubleIfChanged("width", shape.Width);
                SetDoubleIfChanged("height", shape.Height);
                SetStringIfChanged("fillColor", shape.FillColor);
                SetStringIfChanged("strokeColor", shape.StrokeColor);
                SetDoubleIfChanged("strokeWidth", shape.StrokeWidth);
                SetDoubleIfChanged("zIndex", shape.ZIndex);

                SetOptionalString("text", shape.Text);
                SetOptionalString("textAlign", shape.TextAlign);
                SetOptionalString("verticalAlign", shape.VerticalAlign);
                SetOptionalDouble("fontSize", shape.FontSize);
                SetOptionalBool("isBold", shape.IsBold);
                SetOptionalBool("isItalic", shape.IsItalic);
                SetOptionalBool("isUnderline", shape.IsUnderline);
                SetOptionalString("authorName", shape.AuthorName);
                SetOptionalBool("showAuthor", shape.ShowAuthor);
                SetOptionalBool("locked", shape.Locked);
                SetOptionalString("groupId", shape.GroupId);
                SetOptionalString("strokePattern", shape.StrokePattern);
                SetOptionalString("textColor", shape.TextColor);
                SetOptionalString("imageUrl", shape.ImageUrl);
                SetOptionalString("linkBoardId", shape.LinkBoardId);
                SetOptionalString("linkFrameId", shape.LinkFrameId);
                SetOptionalString("externalUrl", shape.ExternalUrl);

                var currentVotes = GetVotesMap(current, "votes", tx);
                if (shape.Votes is not { Count: > 0 })
                {
                    if (current.ContainsKey("votes"))
                    {
                        subMap.Remove(tx, "votes");
                    }
                }
                else if (!AreVotesEqual(currentVotes, shape.Votes))
                {
                    var voteInputs = new Dictionary<string, Input>(StringComparer.Ordinal);
                    foreach (var (voter, count) in shape.Votes)
                    {
                        if (!string.IsNullOrWhiteSpace(voter) && count >= 1)
                        {
                            voteInputs[voter] = Track(Input.Double(count));
                        }
                    }
                    if (voteInputs.Count > 0)
                    {
                        subMap.Insert(tx, "votes", Track(Input.Object(voteInputs)));
                    }
                    else if (current.ContainsKey("votes"))
                    {
                        subMap.Remove(tx, "votes");
                    }
                }
                return;
            }

            var fields = new Dictionary<string, Input>(StringComparer.Ordinal)
            {
                ["id"] = Track(Input.String(shape.Id)),
                ["type"] = Track(Input.String(shape.Type)),
                ["x"] = Track(Input.Double(shape.X)),
                ["y"] = Track(Input.Double(shape.Y)),
                ["width"] = Track(Input.Double(shape.Width)),
                ["height"] = Track(Input.Double(shape.Height)),
                ["fillColor"] = Track(Input.String(shape.FillColor)),
                ["strokeColor"] = Track(Input.String(shape.StrokeColor)),
                ["strokeWidth"] = Track(Input.Double(shape.StrokeWidth)),
                ["zIndex"] = Track(Input.Double(shape.ZIndex)),
            };

            if (shape.Text is not null)
            {
                fields["text"] = Track(Input.String(shape.Text));
            }
            if (shape.TextAlign is not null)
            {
                fields["textAlign"] = Track(Input.String(shape.TextAlign));
            }
            if (shape.VerticalAlign is not null)
            {
                fields["verticalAlign"] = Track(Input.String(shape.VerticalAlign));
            }
            if (shape.FontSize is not null)
            {
                fields["fontSize"] = Track(Input.Double(shape.FontSize.Value));
            }
            if (shape.IsBold is not null)
            {
                fields["isBold"] = Track(Input.Boolean(shape.IsBold.Value));
            }
            if (shape.IsItalic is not null)
            {
                fields["isItalic"] = Track(Input.Boolean(shape.IsItalic.Value));
            }
            if (shape.IsUnderline is not null)
            {
                fields["isUnderline"] = Track(Input.Boolean(shape.IsUnderline.Value));
            }
            if (shape.AuthorName is not null)
            {
                fields["authorName"] = Track(Input.String(shape.AuthorName));
            }
            if (shape.ShowAuthor is not null)
            {
                fields["showAuthor"] = Track(Input.Boolean(shape.ShowAuthor.Value));
            }
            if (shape.Locked is not null)
            {
                fields["locked"] = Track(Input.Boolean(shape.Locked.Value));
            }
            if (shape.GroupId is not null)
            {
                fields["groupId"] = Track(Input.String(shape.GroupId));
            }
            if (shape.StrokePattern is not null)
            {
                fields["strokePattern"] = Track(Input.String(shape.StrokePattern));
            }
            if (shape.TextColor is not null)
            {
                fields["textColor"] = Track(Input.String(shape.TextColor));
            }
            if (shape.ImageUrl is not null)
            {
                fields["imageUrl"] = Track(Input.String(shape.ImageUrl));
            }
            if (shape.LinkBoardId is not null)
            {
                fields["linkBoardId"] = Track(Input.String(shape.LinkBoardId));
            }
            if (shape.LinkFrameId is not null)
            {
                fields["linkFrameId"] = Track(Input.String(shape.LinkFrameId));
            }
            if (shape.ExternalUrl is not null)
            {
                fields["externalUrl"] = Track(Input.String(shape.ExternalUrl));
            }
            if (shape.Votes is { Count: > 0 })
            {
                var voteInputs = new Dictionary<string, Input>(StringComparer.Ordinal);
                foreach (var (voter, count) in shape.Votes)
                {
                    if (!string.IsNullOrWhiteSpace(voter) && count >= 1)
                    {
                        voteInputs[voter] = Track(Input.Double(count));
                    }
                }
                if (voteInputs.Count > 0)
                {
                    fields["votes"] = Track(Input.Object(voteInputs));
                }
            }

            var root = Track(Input.Map(fields));
            shapesMap.Insert(tx, shape.Id, root);
        }
        finally
        {
            for (var i = allocated.Count - 1; i >= 0; i--)
            {
                allocated[i].Dispose();
            }
        }
    }

    private static void InsertConnection(
        YDotNet.Document.Types.Maps.Map connectionsMap,
        Transaction tx,
        CanvasConnectionDto conn
    )
    {
        var allocated = new List<Input>();
        try
        {
            Input Track(Input input)
            {
                allocated.Add(input);
                return input;
            }

            Input BuildPointInput(CanvasPointDto pt)
            {
                var ptDict = new Dictionary<string, Input>(StringComparer.Ordinal)
                {
                    ["x"] = Track(Input.Double(pt.X)),
                    ["y"] = Track(Input.Double(pt.Y)),
                };
                return Track(Input.Object(ptDict));
            }

            Input BuildWaypointsInput(IReadOnlyList<CanvasPointDto> waypoints)
            {
                var wpInputs = new Input[waypoints.Count];
                for (var i = 0; i < waypoints.Count; i++)
                {
                    wpInputs[i] = BuildPointInput(waypoints[i]);
                }
                return Track(Input.Collection(wpInputs));
            }

            var existingOutput = connectionsMap.Get(tx, conn.Id);
            if (existingOutput is { Tag: OutputTag.Map })
            {
                var subMap = existingOutput.Map;
                var current = ExtractFields(existingOutput, tx) ?? [];

                void SetStringIfChanged(string key, string value)
                {
                    if (!string.Equals(GetString(current, key), value, StringComparison.Ordinal))
                    {
                        subMap.Insert(tx, key, Track(Input.String(value)));
                    }
                }

                void SetOptionalString(string key, string? value)
                {
                    if (value is null)
                    {
                        if (current.ContainsKey(key))
                        {
                            subMap.Remove(tx, key);
                        }
                    }
                    else if (
                        !string.Equals(GetString(current, key), value, StringComparison.Ordinal)
                    )
                    {
                        subMap.Insert(tx, key, Track(Input.String(value)));
                    }
                }

                void SetDoubleIfChanged(string key, double value)
                {
                    var cur = GetDouble(current, key);
                    if (!cur.HasValue || !cur.Value.Equals(value))
                    {
                        subMap.Insert(tx, key, Track(Input.Double(value)));
                    }
                }

                SetStringIfChanged("id", conn.Id);
                SetStringIfChanged("sourceShapeId", conn.SourceShapeId);
                SetStringIfChanged("sourceAnchor", conn.SourceAnchor);
                SetOptionalString("targetShapeId", conn.TargetShapeId);
                SetOptionalString("targetAnchor", conn.TargetAnchor);

                var currentTargetPoint = GetPoint(current, "targetPoint", tx);
                if (conn.TargetPoint is null)
                {
                    if (current.ContainsKey("targetPoint"))
                    {
                        subMap.Remove(tx, "targetPoint");
                    }
                }
                else if (currentTargetPoint != conn.TargetPoint)
                {
                    subMap.Insert(tx, "targetPoint", BuildPointInput(conn.TargetPoint));
                }

                SetStringIfChanged("routing", conn.Routing);
                SetStringIfChanged("strokeColor", conn.StrokeColor);
                SetDoubleIfChanged("strokeWidth", conn.StrokeWidth);
                SetStringIfChanged("pattern", conn.Pattern);
                SetStringIfChanged("endMarker", conn.EndMarker);
                SetOptionalString("startMarker", conn.StartMarker);
                SetOptionalString("text", conn.Text);

                var currentWaypoints = GetPointsList(current, "waypoints", tx);
                if (conn.Waypoints is not { Count: > 0 })
                {
                    if (current.ContainsKey("waypoints"))
                    {
                        subMap.Remove(tx, "waypoints");
                    }
                }
                else if (!ArePointListsEqual(currentWaypoints, conn.Waypoints))
                {
                    subMap.Insert(tx, "waypoints", BuildWaypointsInput(conn.Waypoints));
                }

                return;
            }

            var fields = new Dictionary<string, Input>(StringComparer.Ordinal)
            {
                ["id"] = Track(Input.String(conn.Id)),
                ["sourceShapeId"] = Track(Input.String(conn.SourceShapeId)),
                ["sourceAnchor"] = Track(Input.String(conn.SourceAnchor)),
                ["routing"] = Track(Input.String(conn.Routing)),
                ["strokeColor"] = Track(Input.String(conn.StrokeColor)),
                ["strokeWidth"] = Track(Input.Double(conn.StrokeWidth)),
                ["pattern"] = Track(Input.String(conn.Pattern)),
                ["endMarker"] = Track(Input.String(conn.EndMarker)),
            };

            if (conn.TargetShapeId is not null)
            {
                fields["targetShapeId"] = Track(Input.String(conn.TargetShapeId));
            }
            if (conn.TargetAnchor is not null)
            {
                fields["targetAnchor"] = Track(Input.String(conn.TargetAnchor));
            }
            if (conn.TargetPoint is not null)
            {
                fields["targetPoint"] = BuildPointInput(conn.TargetPoint);
            }
            if (conn.StartMarker is not null)
            {
                fields["startMarker"] = Track(Input.String(conn.StartMarker));
            }
            if (conn.Text is not null)
            {
                fields["text"] = Track(Input.String(conn.Text));
            }
            if (conn.Waypoints is { Count: > 0 })
            {
                fields["waypoints"] = BuildWaypointsInput(conn.Waypoints);
            }

            var root = Track(Input.Map(fields));
            connectionsMap.Insert(tx, conn.Id, root);
        }
        finally
        {
            for (var i = allocated.Count - 1; i >= 0; i--)
            {
                allocated[i].Dispose();
            }
        }
    }

    private static bool ArePointListsEqual(
        IReadOnlyList<CanvasPointDto>? a,
        IReadOnlyList<CanvasPointDto>? b
    )
    {
        if (a is null && b is null)
        {
            return true;
        }
        if (a is null || b is null || a.Count != b.Count)
        {
            return false;
        }
        for (var i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }
        return true;
    }

    private static bool AreVotesEqual(
        IReadOnlyDictionary<string, int>? a,
        IReadOnlyDictionary<string, int>? b
    )
    {
        var countA = a?.Count ?? 0;
        var countB = b?.Count ?? 0;
        if (countA == 0 && countB == 0)
        {
            return true;
        }
        if (countA != countB || a is null || b is null)
        {
            return false;
        }
        foreach (var (key, val) in a)
        {
            if (!b.TryGetValue(key, out var other) || other != val)
            {
                return false;
            }
        }
        return true;
    }

    private static bool AreShapesEqual(CanvasShapeDto a, CanvasShapeDto b) =>
        a.Id == b.Id
        && a.X.Equals(b.X)
        && a.Y.Equals(b.Y)
        && a.Width.Equals(b.Width)
        && a.Height.Equals(b.Height)
        && a.ZIndex == b.ZIndex
        && a.Type == b.Type
        && (a.StrokeColor ?? string.Empty) == (b.StrokeColor ?? string.Empty)
        && (a.FillColor ?? string.Empty) == (b.FillColor ?? string.Empty)
        && a.StrokeWidth.Equals(b.StrokeWidth)
        && (a.Text ?? string.Empty) == (b.Text ?? string.Empty)
        && (a.TextAlign ?? "center") == (b.TextAlign ?? "center")
        && (a.VerticalAlign ?? "middle") == (b.VerticalAlign ?? "middle")
        && (a.FontSize ?? 14).Equals(b.FontSize ?? 14)
        && (a.IsBold ?? false) == (b.IsBold ?? false)
        && (a.IsItalic ?? false) == (b.IsItalic ?? false)
        && (a.IsUnderline ?? false) == (b.IsUnderline ?? false)
        && (a.AuthorName ?? string.Empty) == (b.AuthorName ?? string.Empty)
        && (a.ShowAuthor ?? false) == (b.ShowAuthor ?? false)
        && (a.Locked ?? false) == (b.Locked ?? false)
        && (a.GroupId ?? string.Empty) == (b.GroupId ?? string.Empty)
        && (a.StrokePattern ?? "solid") == (b.StrokePattern ?? "solid")
        && (a.TextColor ?? string.Empty) == (b.TextColor ?? string.Empty)
        && (a.ImageUrl ?? string.Empty) == (b.ImageUrl ?? string.Empty)
        && (a.LinkBoardId ?? string.Empty) == (b.LinkBoardId ?? string.Empty)
        && (a.LinkFrameId ?? string.Empty) == (b.LinkFrameId ?? string.Empty)
        && (a.ExternalUrl ?? string.Empty) == (b.ExternalUrl ?? string.Empty)
        && AreVotesEqual(a.Votes, b.Votes);

    private static bool AreConnectionsEqual(CanvasConnectionDto a, CanvasConnectionDto b)
    {
        if (
            a.Id != b.Id
            || a.SourceShapeId != b.SourceShapeId
            || a.SourceAnchor != b.SourceAnchor
            || a.TargetShapeId != b.TargetShapeId
            || a.TargetAnchor != b.TargetAnchor
            || a.Routing != b.Routing
            || a.StrokeColor != b.StrokeColor
            || !a.StrokeWidth.Equals(b.StrokeWidth)
            || a.Pattern != b.Pattern
            || a.EndMarker != b.EndMarker
            || a.StartMarker != b.StartMarker
            || a.Text != b.Text
            || a.TargetPoint != b.TargetPoint
        )
        {
            return false;
        }

        if (a.Waypoints is null && b.Waypoints is null)
        {
            return true;
        }

        if (a.Waypoints is null || b.Waypoints is null || a.Waypoints.Count != b.Waypoints.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Waypoints.Count; i++)
        {
            if (a.Waypoints[i] != b.Waypoints[i])
            {
                return false;
            }
        }

        return true;
    }

    private static Doc CreateDocWithUniqueClientId()
    {
        // YDotNet's native yrs decoder wraps varint client IDs beyond 32 bits, while Yjs uses uint32 client IDs.
        // Use a cryptographically random non-zero 31-bit client ID so ApplyV1/StateDiffV1 and delete-set
        // tombstones round-trip bit-for-bit identically between YDotNet and browser Yjs clients.
        var bytes = RandomNumberGenerator.GetBytes(4);
        var clientId = (BitConverter.ToUInt32(bytes) & 0x7FFF_FFFFu) | 1u;
        return new Doc(new DocOptions { Id = clientId });
    }
}

using App.Core.Boards;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using YDotNet.Document;
using YDotNet.Document.Cells;
using YDotNet.Document.Options;

namespace App.Core.UnitTests;

[TestClass]
[DoNotParallelize]
public sealed class YDotNetDiagramCodecTests
{
    private readonly IYDotNetDiagramCodec _codec = new YDotNetDiagramCodec();

    [TestMethod]
    public void ApplyDiagramTransform_AndReadDiagram_RoundTripsShapesAndConnections()
    {
        var shape1 = new CanvasShapeDto(
            Id: "s1",
            Type: "flowchart-process",
            X: 100,
            Y: 120,
            Width: 160,
            Height: 70,
            FillColor: "var(--canvas-color-blue-fill)",
            StrokeColor: "var(--canvas-color-blue-stroke)",
            StrokeWidth: 2,
            Text: "Process Request",
            TextAlign: "center",
            VerticalAlign: "middle",
            FontSize: 14,
            IsBold: true,
            ZIndex: 1
        );
        var shape2 = new CanvasShapeDto(
            Id: "s2",
            Type: "sticky-note",
            X: 380,
            Y: 120,
            Width: 140,
            Height: 120,
            FillColor: "var(--canvas-color-amber-fill)",
            StrokeColor: "var(--canvas-color-amber-stroke)",
            StrokeWidth: 2,
            Text: "Check logs",
            AuthorName: "alice",
            ShowAuthor: true,
            ZIndex: 2
        );
        var conn1 = new CanvasConnectionDto(
            Id: "c1",
            SourceShapeId: "s1",
            SourceAnchor: "right",
            TargetShapeId: "s2",
            TargetAnchor: "left",
            Routing: "orthogonal",
            StrokeColor: "var(--canvas-color-blue-stroke)",
            StrokeWidth: 2,
            Pattern: "dashed",
            EndMarker: "arrow",
            Text: "triggers",
            Waypoints: [new CanvasPointDto(290, 155)]
        );

        var created = _codec.ApplyDiagramTransform(
            existingCrdtState: null,
            fallbackCanvasDataJson: null,
            (_, _) => ([shape1, shape2], [conn1])
        );

        Assert.IsNotEmpty(created.FullCrdtState);
        Assert.IsNotEmpty(created.DeltaCrdtUpdate);
        StringAssert.Contains(created.CanvasDataJson, "Process Request");

        var decoded = _codec.ReadDiagram(created.FullCrdtState);
        Assert.HasCount(2, decoded.Shapes);
        Assert.HasCount(1, decoded.Connections);
        Assert.AreEqual("Process Request", decoded.Shapes[0].Text);
        Assert.AreEqual("alice", decoded.Shapes[1].AuthorName);
        Assert.IsTrue(decoded.Shapes[1].ShowAuthor);
        Assert.AreEqual("triggers", decoded.Connections[0].Text);
        Assert.IsNotNull(decoded.Connections[0].Waypoints);
        Assert.HasCount(1, decoded.Connections[0].Waypoints!);
        Assert.AreEqual(290, decoded.Connections[0].Waypoints![0].X);
    }

    [TestMethod]
    public void ApplyDiagramTransform_DeletesGenerateTombstoneUpdatesInReplicaDoc()
    {
        var initial = _codec.ApplyDiagramTransform(
            null,
            null,
            (_, _) =>
                (
                    [
                        new CanvasShapeDto(
                            "a",
                            "rectangle",
                            10,
                            10,
                            120,
                            80,
                            "#fff",
                            "#000",
                            2,
                            "A",
                            ZIndex: 1
                        ),
                        new CanvasShapeDto(
                            "b",
                            "rectangle",
                            250,
                            10,
                            120,
                            80,
                            "#fff",
                            "#000",
                            2,
                            "B",
                            ZIndex: 2
                        ),
                    ],
                    [new CanvasConnectionDto("c1", "a", "right", "b", "left")]
                )
        );

        // Replica receives initial state
        using var replica = new Doc();
        using (var tx = replica.WriteTransaction())
        {
            tx!.ApplyV1(initial.FullCrdtState);
        }

        // Delete shape "b" and connection "c1"
        var deleted = _codec.ApplyDiagramTransform(
            initial.FullCrdtState,
            initial.CanvasDataJson,
            (shapes, _) => (shapes.Where(s => s.Id == "a").ToList(), [])
        );

        Assert.IsNotEmpty(deleted.DeltaCrdtUpdate);

        // Apply only the delta update to the replica and verify tombstones removed "b" and "c1"
        using (var tx = replica.WriteTransaction())
        {
            tx!.ApplyV1(deleted.DeltaCrdtUpdate);
            var fullMerged = tx.StateDiffV1([0])!;
            var replicaView = _codec.ReadDiagram(fullMerged);
            Assert.HasCount(1, replicaView.Shapes);
            Assert.AreEqual("a", replicaView.Shapes[0].Id);
            Assert.HasCount(0, replicaView.Connections);
        }
    }

    [TestMethod]
    public void ReadDiagram_HandlesLongNumericFieldsFromJsYjs()
    {
        using var doc = new Doc();
        var shapesMap = doc.Map("shapes");
        byte[] encoded;
        using (var tx = doc.WriteTransaction())
        {
            using var id = Input.String("js-1");
            using var type = Input.String("rectangle");
            using var x = Input.Long(150);
            using var y = Input.Long(220);
            using var w = Input.Long(120);
            using var h = Input.Long(80);
            using var fill = Input.String("#ffffff");
            using var stroke = Input.String("#333333");
            using var sw = Input.Long(2);
            using var z = Input.Long(3);
            using var obj = Input.Object(
                new Dictionary<string, Input>
                {
                    ["id"] = id,
                    ["type"] = type,
                    ["x"] = x,
                    ["y"] = y,
                    ["width"] = w,
                    ["height"] = h,
                    ["fillColor"] = fill,
                    ["strokeColor"] = stroke,
                    ["strokeWidth"] = sw,
                    ["zIndex"] = z,
                }
            );
            shapesMap.Insert(tx!, "js-1", obj);
            encoded = tx!.StateDiffV1([0])!;
        }

        var diagram = _codec.ReadDiagram(encoded);
        Assert.HasCount(1, diagram.Shapes);
        Assert.AreEqual(150, diagram.Shapes[0].X);
        Assert.AreEqual(220, diagram.Shapes[0].Y);
        Assert.AreEqual(3, diagram.Shapes[0].ZIndex);
    }

    [TestMethod]
    public void ApplyDiagramTransform_EncodesNumericFieldsAsDoubleForJsYjsCompatibility()
    {
        var shape = new CanvasShapeDto(
            Id: "shape-double",
            Type: "rectangle",
            X: 100,
            Y: 200,
            Width: 160,
            Height: 80,
            FillColor: "#ffffff",
            StrokeColor: "#333333",
            StrokeWidth: 2,
            Text: "Node",
            ZIndex: 3
        );

        var result = _codec.ApplyDiagramTransform(null, null, (_, _) => ([shape], []));

        using var doc = new Doc(new DocOptions { Id = 2002 });
        var shapesMap = doc.Map("shapes");
        using var tx = doc.WriteTransaction()!;
        tx.ApplyV1(result.FullCrdtState);

        var entry = shapesMap.Get(tx, "shape-double");
        Assert.IsNotNull(entry);
        Assert.AreEqual(OutputTag.JsonObject, entry.Tag);

        var fields = entry.JsonObject;
        Assert.IsTrue(fields.TryGetValue("zIndex", out var zIndexOutput));
        Assert.AreEqual(OutputTag.Double, zIndexOutput.Tag);
        Assert.AreEqual(3.0, zIndexOutput.Double);
    }
}

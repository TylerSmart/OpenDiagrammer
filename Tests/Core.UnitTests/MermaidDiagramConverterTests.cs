using App.Core.Boards;
using App.Core.Exceptions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class MermaidDiagramConverterTests
{
    [TestMethod]
    public void Parse_FlowchartWithSubgraphsShapesAndStyles_ProducesExpectedSpec()
    {
        const string mermaid = """
            ```mermaid
            %% sample architecture
            flowchart LR
                subgraph edge [Edge Tier]
                    gw(["API Gateway"])
                end
                auth{Valid Token?}
                api[Order Service]:::svc
                db[(Orders DB)]
                gw --> auth -->|yes| api ==> db
                classDef svc fill:#eff6ff,stroke:#2563eb
                style db fill:#f0fdfa,stroke:#0d9488
            ```
            """;

        var spec = MermaidDiagramConverter.Parse(mermaid);

        Assert.AreEqual("flowchart", spec.DiagramType);
        Assert.AreEqual(DiagramLayoutMode.LeftToRight, spec.SuggestedLayout);
        Assert.HasCount(1, spec.Frames);
        Assert.AreEqual("edge", spec.Frames[0].Id);
        Assert.AreEqual("Edge Tier", spec.Frames[0].Title);
        CollectionAssert.Contains(spec.Frames[0].ContainShapeIds!.ToList(), "gw");

        var gw = spec.Shapes.Single(s => s.Id == "gw");
        Assert.AreEqual("flowchart-terminal", gw.Type);
        Assert.AreEqual("API Gateway", gw.Text);

        var auth = spec.Shapes.Single(s => s.Id == "auth");
        Assert.AreEqual("flowchart-decision", auth.Type);

        var api = spec.Shapes.Single(s => s.Id == "api");
        Assert.AreEqual("flowchart-process", api.Type);
        Assert.AreEqual("#eff6ff", api.FillColor);
        Assert.AreEqual("#2563eb", api.StrokeColor);

        var db = spec.Shapes.Single(s => s.Id == "db");
        Assert.AreEqual("flowchart-database", db.Type);
        Assert.AreEqual("#f0fdfa", db.FillColor);

        Assert.HasCount(3, spec.Connections);
        Assert.AreEqual("yes", spec.Connections[1].Text);
        Assert.AreEqual(3.5, spec.Connections[2].StrokeWidth);
    }

    [TestMethod]
    public void Parse_ClassDiagramWithInterfaceAndRelations_MapsUmlTypesAndMarkers()
    {
        const string mermaid = """
            classDiagram
                class IRepository {
                    <<interface>>
                    +getById(id: Guid): Order
                }
                class Order {
                    +id: Guid
                    +total: decimal
                    +submit(): void
                }
                class LineItem {
                    +sku: string
                }
                Order ..|> IRepository : implements
                Order *-- LineItem : contains
            """;

        var spec = MermaidDiagramConverter.Parse(mermaid);

        Assert.AreEqual("classDiagram", spec.DiagramType);
        Assert.AreEqual(DiagramLayoutMode.TopToBottom, spec.SuggestedLayout);
        Assert.HasCount(3, spec.Shapes);

        var repo = spec.Shapes.Single(s => s.Id == "IRepository");
        Assert.AreEqual("uml-interface", repo.Type);
        Assert.IsNotNull(repo.UmlInterface);
        Assert.HasCount(1, repo.UmlInterface.Methods!);

        var order = spec.Shapes.Single(s => s.Id == "Order");
        Assert.AreEqual("uml-class", order.Type);
        Assert.HasCount(2, order.UmlClass!.Attributes!);
        Assert.HasCount(1, order.UmlClass.Methods!);

        var impl = spec.Connections.Single(c => c.Text == "implements");
        Assert.AreEqual("dashed", impl.Pattern);
        Assert.AreEqual("hollow-triangle", impl.EndMarker);

        var comp = spec.Connections.Single(c => c.Text == "contains");
        Assert.AreEqual("filled-diamond", comp.StartMarker);
        Assert.AreEqual("none", comp.EndMarker);
    }

    [TestMethod]
    public void Parse_ErDiagramWithCardinality_MapsErTablesAndCrowsFootMarkers()
    {
        const string mermaid = """
            erDiagram
                CUSTOMER {
                    uuid id PK
                    string email UK
                }
                ORDER {
                    uuid id PK
                    uuid customer_id FK
                }
                CUSTOMER ||--o{ ORDER : "places"
            """;

        var spec = MermaidDiagramConverter.Parse(mermaid);

        Assert.AreEqual("erDiagram", spec.DiagramType);
        Assert.AreEqual(DiagramLayoutMode.LeftToRight, spec.SuggestedLayout);
        Assert.HasCount(2, spec.Shapes);

        var customer = spec.Shapes.Single(s => s.Id == "CUSTOMER");
        Assert.AreEqual("er-table", customer.Type);
        CollectionAssert.Contains(customer.ErTable!.Columns!.ToList(), "PK id: uuid");
        CollectionAssert.Contains(customer.ErTable.Columns!.ToList(), "UK email: string");

        Assert.HasCount(1, spec.Connections);
        Assert.AreEqual("crow-one", spec.Connections[0].StartMarker);
        Assert.AreEqual("crow-zero-many", spec.Connections[0].EndMarker);
        Assert.AreEqual("places", spec.Connections[0].Text);
    }

    [TestMethod]
    public void Parse_UnsupportedOrEmptyInput_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() => MermaidDiagramConverter.Parse("   "));
        Assert.Throws<DomainValidationException>(() =>
            MermaidDiagramConverter.Parse("pie title Pets\n \"Dogs\" : 386")
        );
    }

    [TestMethod]
    public void Export_AutoDetectsFlowchartClassDiagramAndErDiagram()
    {
        var boardId = Guid.NewGuid();

        var flowDiagram = new CanvasDiagramDataDto(
            [
                new CanvasShapeDto(
                    "frame1",
                    "frame",
                    0,
                    0,
                    500,
                    300,
                    "#fff",
                    "#000",
                    2,
                    "Core",
                    ZIndex: 0
                ),
                new CanvasShapeDto(
                    "a",
                    "flowchart-terminal",
                    40,
                    80,
                    120,
                    60,
                    "#fff",
                    "#000",
                    2,
                    "Start",
                    ZIndex: 1
                ),
                new CanvasShapeDto(
                    "b",
                    "flowchart-database",
                    260,
                    80,
                    100,
                    80,
                    "#fff",
                    "#000",
                    2,
                    "DB",
                    ZIndex: 2
                ),
            ],
            [new CanvasConnectionDto("c1", "a", "right", "b", "left", Text: "writes")]
        );
        var flowExport = MermaidDiagramConverter.Export(boardId, "Flow", flowDiagram);
        Assert.AreEqual("flowchart-lr", flowExport.DiagramType);
        StringAssert.Contains(flowExport.MermaidCode, "subgraph frame1 [\"Core\"]");
        StringAssert.Contains(flowExport.MermaidCode, "a -->|writes| b");

        var erDiagram = new CanvasDiagramDataDto(
            [
                new CanvasShapeDto(
                    "t1",
                    "er-table",
                    0,
                    0,
                    200,
                    120,
                    "#fff",
                    "#000",
                    2,
                    "users\n---\nPK id: uuid",
                    ZIndex: 1
                ),
                new CanvasShapeDto(
                    "t2",
                    "er-table",
                    300,
                    0,
                    200,
                    120,
                    "#fff",
                    "#000",
                    2,
                    "orders\n---\nPK id: uuid\nFK user_id: uuid",
                    ZIndex: 2
                ),
            ],
            [
                new CanvasConnectionDto(
                    "c1",
                    "t1",
                    "right",
                    "t2",
                    "left",
                    StartMarker: "crow-one",
                    EndMarker: "crow-many",
                    Text: "user_id"
                ),
            ]
        );
        var erExport = MermaidDiagramConverter.Export(boardId, "ER", erDiagram);
        Assert.AreEqual("erDiagram", erExport.DiagramType);
        StringAssert.Contains(erExport.MermaidCode, "users ||--|{ orders : \"user_id\"");

        var classDiagram = new CanvasDiagramDataDto(
            [
                new CanvasShapeDto(
                    "u1",
                    "uml-class",
                    0,
                    0,
                    180,
                    100,
                    "#fff",
                    "#000",
                    2,
                    "Order\n---\n+ id: Guid\n---\n+ save(): void",
                    ZIndex: 1
                ),
                new CanvasShapeDto(
                    "u2",
                    "uml-interface",
                    300,
                    0,
                    180,
                    90,
                    "#fff",
                    "#000",
                    2,
                    "«interface»\nIOrder\n---\n+ save(): void",
                    ZIndex: 2
                ),
            ],
            [
                new CanvasConnectionDto(
                    "c1",
                    "u1",
                    "right",
                    "u2",
                    "left",
                    Pattern: "dashed",
                    EndMarker: "hollow-triangle"
                ),
            ]
        );
        var classExport = MermaidDiagramConverter.Export(boardId, "Classes", classDiagram);
        Assert.AreEqual("classDiagram", classExport.DiagramType);
        StringAssert.Contains(classExport.MermaidCode, "<<interface>>");
        StringAssert.Contains(classExport.MermaidCode, "Order ..|> IOrder");
    }

    [TestMethod]
    public void Export_WithInvalidType_ThrowsDomainValidationException()
    {
        var diagram = new CanvasDiagramDataDto([], []);
        Assert.Throws<DomainValidationException>(() =>
            MermaidDiagramConverter.Export(Guid.NewGuid(), "Empty", diagram, "sequenceDiagram")
        );
    }
}

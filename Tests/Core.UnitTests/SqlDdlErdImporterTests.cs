using App.Core.Boards;
using App.Core.Exceptions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class SqlDdlErdImporterTests
{
    [TestMethod]
    public void Parse_CreateAndAlterTableStatements_ProducesErTablesAndCrowsFootRelationships()
    {
        const string sql = """
            -- Core commerce schema
            CREATE TABLE IF NOT EXISTS "public"."users" (
                "id" uuid PRIMARY KEY,
                "email" varchar(255) UNIQUE NOT NULL
            );

            /* Orders table with inline FK */
            CREATE TABLE `orders` (
                `id` bigint NOT NULL,
                `user_id` uuid NOT NULL REFERENCES "public"."users"("id"),
                `total` decimal(10, 2) NOT NULL,
                PRIMARY KEY (`id`)
            );

            CREATE TABLE [order_notes] (
                [id] int PRIMARY KEY,
                [order_id] bigint NULL
            );

            ALTER TABLE [order_notes]
                ADD CONSTRAINT fk_notes_order FOREIGN KEY ([order_id]) REFERENCES [orders]([id]);
            """;

        var spec = SqlDdlErdImporter.Parse(sql);

        Assert.AreEqual("erDiagram", spec.DiagramType);
        Assert.AreEqual(DiagramLayoutMode.LeftToRight, spec.SuggestedLayout);
        Assert.HasCount(3, spec.Shapes);

        var users = spec.Shapes.Single(s => s.ErTable!.TableName == "users");
        Assert.AreEqual("er-table", users.Type);
        CollectionAssert.Contains(users.ErTable!.Columns!.ToList(), "PK id: uuid");
        CollectionAssert.Contains(users.ErTable.Columns!.ToList(), "UK email: varchar(255)");

        var orders = spec.Shapes.Single(s => s.ErTable!.TableName == "orders");
        CollectionAssert.Contains(orders.ErTable!.Columns!.ToList(), "PK id: bigint");
        CollectionAssert.Contains(orders.ErTable.Columns!.ToList(), "FK user_id: uuid");
        CollectionAssert.Contains(orders.ErTable.Columns!.ToList(), "total: decimal(10, 2)");

        var notes = spec.Shapes.Single(s => s.ErTable!.TableName == "order_notes");
        CollectionAssert.Contains(notes.ErTable!.Columns!.ToList(), "FK order_id: bigint");

        Assert.HasCount(2, spec.Connections);
        var userToOrder = spec.Connections.Single(c => c.Text == "user_id");
        Assert.AreEqual(users.Id, userToOrder.SourceShapeId);
        Assert.AreEqual(orders.Id, userToOrder.TargetShapeId);
        Assert.AreEqual("crow-one", userToOrder.StartMarker);
        Assert.AreEqual("crow-many", userToOrder.EndMarker);

        var orderToNotes = spec.Connections.Single(c => c.Text == "order_id");
        Assert.AreEqual(orders.Id, orderToNotes.SourceShapeId);
        Assert.AreEqual(notes.Id, orderToNotes.TargetShapeId);
        Assert.AreEqual("crow-one", orderToNotes.StartMarker);
        Assert.AreEqual("crow-zero-many", orderToNotes.EndMarker);
    }

    [TestMethod]
    public void Parse_NoCreateTable_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() =>
            SqlDdlErdImporter.Parse("SELECT * FROM users;")
        );
        Assert.Throws<DomainValidationException>(() => SqlDdlErdImporter.Parse(""));
    }
}

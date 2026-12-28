using App.Core.Boards;
using App.Core.Exceptions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class ArchitectureSpecImporterTests
{
    [TestMethod]
    public void Parse_DockerComposeYaml_ClassifiesTiersAndExtractsDependencies()
    {
        const string compose = """
            services:
              nginx:
                image: nginx:alpine
                ports:
                  - "80:80"
                depends_on:
                  - api
              api:
                build: ./src/api
                depends_on:
                  postgres:
                    condition: service_healthy
                  redis:
                    condition: service_started
              postgres:
                image: postgres:16
              redis:
                image: redis:7-alpine
            """;

        var spec = ArchitectureSpecImporter.Parse(compose);

        Assert.AreEqual("architecture-compose", spec.DiagramType);
        Assert.AreEqual(DiagramLayoutMode.LeftToRight, spec.SuggestedLayout);
        Assert.HasCount(3, spec.Frames);
        Assert.HasCount(4, spec.Shapes);

        var db = spec.Shapes.Single(s => s.Id == "svc_postgres");
        Assert.AreEqual("flowchart-database", db.Type);
        Assert.AreEqual("teal", db.Color);

        var edge = spec.Shapes.Single(s => s.Id == "svc_nginx");
        Assert.AreEqual("amber", edge.Color);

        Assert.HasCount(3, spec.Connections);
        Assert.IsTrue(
            spec.Connections.Any(c =>
                c.SourceShapeId == "svc_api" && c.TargetShapeId == "svc_postgres"
            )
        );
    }

    [TestMethod]
    public void Parse_OpenApiJson_ExtractsEndpointsSchemasAndRefs()
    {
        const string openApi = """
            {
              "openapi": "3.0.3",
              "info": { "title": "Orders API", "version": "1.0.0" },
              "paths": {
                "/orders": {
                  "get": {
                    "tags": ["Orders"],
                    "responses": {
                      "200": {
                        "content": {
                          "application/json": {
                            "schema": { "$ref": "#/components/schemas/Order" }
                          }
                        }
                      }
                    }
                  },
                  "post": { "tags": ["Orders"] }
                }
              },
              "components": {
                "schemas": {
                  "Order": {
                    "type": "object",
                    "properties": {
                      "id": { "type": "string" },
                      "customer": { "$ref": "#/components/schemas/Customer" }
                    }
                  },
                  "Customer": {
                    "type": "object",
                    "properties": {
                      "name": { "type": "string" }
                    }
                  }
                }
              }
            }
            """;

        var spec = ArchitectureSpecImporter.Parse(openApi);

        Assert.AreEqual("architecture-openapi", spec.DiagramType);
        Assert.HasCount(2, spec.Frames);
        Assert.HasCount(3, spec.Shapes);

        var orderSchema = spec.Shapes.Single(s => s.ErTable?.TableName == "Order");
        Assert.AreEqual("er-table", orderSchema.Type);
        Assert.AreEqual("purple", orderSchema.Color);
        CollectionAssert.Contains(orderSchema.ErTable!.Columns!.ToList(), "customer: Customer");

        Assert.HasCount(2, spec.Connections);
        Assert.IsTrue(
            spec.Connections.Any(c =>
                c.SourceShapeId == "api_Orders" && c.TargetShapeId == orderSchema.Id
            )
        );
        Assert.IsTrue(
            spec.Connections.Any(c =>
                c.SourceShapeId == orderSchema.Id
                && c.TargetShapeId == "schema_Customer"
                && c.EndMarker == "open-arrow"
            )
        );
    }

    [TestMethod]
    public void Parse_OpenApiYaml_ParsesEndpointsAndSchemas()
    {
        const string yaml = """
            openapi: 3.0.1
            info:
              title: Pet API
            paths:
              /pets:
                get:
                  responses:
                    '200':
                      schema:
                        $ref: '#/components/schemas/Pet'
            components:
              schemas:
                Pet:
                  type: object
                  properties:
                    id:
                      type: string
                    name:
                      type: string
            """;

        var spec = ArchitectureSpecImporter.Parse(yaml, "openapi");

        Assert.AreEqual("architecture-openapi", spec.DiagramType);
        Assert.HasCount(2, spec.Shapes);
        Assert.HasCount(1, spec.Connections);
    }

    [TestMethod]
    public void Parse_UnrecognizedOrInvalidFormat_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() =>
            ArchitectureSpecImporter.Parse("hello: world")
        );
        Assert.Throws<DomainValidationException>(() =>
            ArchitectureSpecImporter.Parse("services:\n  a:\n    image: x", "unknown")
        );
    }
}

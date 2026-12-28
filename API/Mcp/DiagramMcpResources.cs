using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using App.Core.Boards;
using App.Core.Exceptions;
using App.Core.Interfaces;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.Mcp;

[McpServerResourceType]
public sealed class DiagramMcpResources(
    IBoardDiagramService boardDiagramService,
    IUserContext userContext
)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    [McpServerResource(
        UriTemplate = "opendiagrammer://catalog/shapes-and-styles",
        Name = "diagram_catalog",
        Title = "OpenDiagrammer Shapes, Colors & Styles Catalog",
        MimeType = "application/json"
    )]
    [Description(
        "Complete JSON catalog of supported shape types, aliases, color presets, frame presets, anchor positions, connector routings, patterns, and layout modes."
    )]
    public TextResourceContents GetShapesAndStylesCatalog()
    {
        var json = JsonSerializer.Serialize(DiagramCatalog.GetCatalog(), JsonOptions);
        return new TextResourceContents
        {
            Uri = "opendiagrammer://catalog/shapes-and-styles",
            MimeType = "application/json",
            Text = json,
        };
    }

    [McpServerResource(
        UriTemplate = "opendiagrammer://boards/{boardId}/svg",
        Name = "board_svg",
        Title = "OpenDiagrammer Board SVG Export",
        MimeType = "image/svg+xml"
    )]
    [Description(
        "Live SVG export of an OpenDiagrammer board accessible to the authenticated user."
    )]
    public async Task<TextResourceContents> GetBoardSvgAsync(
        [Description("Board unique ID (Guid).")] string boardId,
        CancellationToken cancellationToken = default
    )
    {
        if (!Guid.TryParse(boardId, out var parsedBoardId))
        {
            throw new DomainValidationException(
                $"Invalid board ID '{boardId}'. Expected a GUID.",
                "Invalid board ID"
            );
        }

        var currentUserId = Guid.Parse(userContext.UserId);
        var export = await boardDiagramService.ExportBoardSvgAsync(
            currentUserId,
            parsedBoardId,
            frameId: null,
            isDark: false,
            transparentBackground: false,
            cancellationToken: cancellationToken
        );

        return new TextResourceContents
        {
            Uri = $"opendiagrammer://boards/{parsedBoardId}/svg",
            MimeType = "image/svg+xml",
            Text = export.Svg,
        };
    }

    [McpServerResource(
        UriTemplate = "opendiagrammer://boards/{boardId}/image",
        Name = "board_image",
        Title = "OpenDiagrammer Board PNG Image Preview",
        MimeType = "image/png"
    )]
    [Description("Live PNG visual preview of an OpenDiagrammer board accessible to the user.")]
    public async Task<BlobResourceContents> GetBoardImageAsync(
        [Description("Board unique ID (Guid).")] string boardId,
        CancellationToken cancellationToken = default
    )
    {
        if (!Guid.TryParse(boardId, out var parsedBoardId))
        {
            throw new DomainValidationException(
                $"Invalid board ID '{boardId}'. Expected a GUID.",
                "Invalid board ID"
            );
        }

        var currentUserId = Guid.Parse(userContext.UserId);
        var rendered = await boardDiagramService.RenderBoardImageAsync(
            currentUserId,
            parsedBoardId,
            cancellationToken: cancellationToken
        );

        return BlobResourceContents.FromBytes(
            rendered.ImageBytes,
            $"opendiagrammer://boards/{parsedBoardId}/image",
            rendered.MimeType
        );
    }

    [McpServerResource(
        UriTemplate = "opendiagrammer://boards/{boardId}/mermaid",
        Name = "board_mermaid",
        Title = "OpenDiagrammer Board Mermaid Export",
        MimeType = "text/plain"
    )]
    [Description(
        "Live Mermaid source export (auto-detected flowchart, classDiagram, or erDiagram) of an OpenDiagrammer board accessible to the authenticated user."
    )]
    public async Task<TextResourceContents> GetBoardMermaidAsync(
        [Description("Board unique ID (Guid).")] string boardId,
        CancellationToken cancellationToken = default
    )
    {
        if (!Guid.TryParse(boardId, out var parsedBoardId))
        {
            throw new DomainValidationException(
                $"Invalid board ID '{boardId}'. Expected a GUID.",
                "Invalid board ID"
            );
        }

        var currentUserId = Guid.Parse(userContext.UserId);
        var export = await boardDiagramService.ExportMermaidAsync(
            currentUserId,
            parsedBoardId,
            diagramType: "auto",
            cancellationToken: cancellationToken
        );

        return new TextResourceContents
        {
            Uri = $"opendiagrammer://boards/{parsedBoardId}/mermaid",
            MimeType = "text/plain",
            Text = export.MermaidCode,
        };
    }
}

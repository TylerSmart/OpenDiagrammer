namespace App.Core.Boards;

public interface IBoardDiagramService
{
    Task<McpBoardDetailDto?> GetMcpBoardDetailAsync(
        Guid userId,
        Guid boardId,
        bool includeDiagram = true,
        string? frameId = null,
        string? searchText = null,
        CancellationToken cancellationToken = default
    );

    Task<DiagramMutationResultDto> CreateDiagramAsync(
        Guid userId,
        CreateDiagramRequest request,
        CancellationToken cancellationToken = default
    );

    Task<DiagramMutationResultDto> ApplyDiagramChangesAsync(
        Guid userId,
        Guid boardId,
        ApplyDiagramChangesRequest request,
        CancellationToken cancellationToken = default
    );

    Task<DiagramMutationResultDto> AutoLayoutDiagramAsync(
        Guid userId,
        Guid boardId,
        AutoLayoutDiagramRequest request,
        CancellationToken cancellationToken = default
    );

    Task<McpBoardDetailDto> ConfigureThinkModeAsync(
        Guid userId,
        Guid boardId,
        ConfigureThinkModeRequest request,
        CancellationToken cancellationToken = default
    );

    Task<McpBoardDetailDto?> RestoreRevisionWithRealtimeSyncAsync(
        Guid userId,
        Guid boardId,
        Guid revisionId,
        CancellationToken cancellationToken = default
    );

    Task<ExportBoardSvgResultDto> ExportBoardSvgAsync(
        Guid userId,
        Guid boardId,
        string? frameId = null,
        bool isDark = false,
        bool transparentBackground = false,
        CancellationToken cancellationToken = default
    );

    Task<RenderBoardImageResultDto> RenderBoardImageAsync(
        Guid userId,
        Guid boardId,
        string? frameId = null,
        bool isDark = false,
        bool transparentBackground = false,
        double scale = 1.5,
        int maxDimension = 1600,
        bool includeAnnotations = false,
        CancellationToken cancellationToken = default
    );
}

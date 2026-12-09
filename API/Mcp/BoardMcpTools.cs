using System.ComponentModel;
using System.Security.Claims;
using App.Core.Boards;
using App.Core.Exceptions;
using App.Core.Interfaces;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.Mcp;

[McpServerToolType]
public sealed class BoardMcpTools(IBoardService boardService, IUserContext userContext)
{
    private Guid CurrentUserId => Guid.Parse(userContext.UserId);

    [McpServerTool(Name = "list_boards", ReadOnly = true)]
    [Description("List diagram boards accessible to the authenticated user.")]
    public Task<CallToolResult> ListBoardsAsync(
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardService.GetBoardsAsync(
                    CurrentUserId,
                    cancellationToken: cancellationToken
                )
        );
    }

    [McpServerTool(Name = "get_board", ReadOnly = true)]
    [Description("Get detailed metadata and canvas data for a board by ID.")]
    public Task<CallToolResult> GetBoardAsync(
        [Description("Board unique ID (Guid)")] Guid boardId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardService.GetBoardByIdAsync(CurrentUserId, boardId, cancellationToken)
                ?? throw new NotFoundException($"Board '{boardId}' was not found.")
        );
    }

    [McpServerTool(Name = "create_board")]
    [Description("Create a new diagram board owned by the authenticated user.")]
    public Task<CallToolResult> CreateBoardAsync(
        [Description("Board name (max 200 chars)")] string name,
        [Description("Optional board description (max 2000 chars)")] string? description = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    throw new DomainValidationException(
                        "Board name cannot be empty.",
                        "Invalid board name"
                    );
                }

                return await boardService.CreateBoardAsync(
                    CurrentUserId,
                    new CreateBoardRequest(
                        Name: name.Trim(),
                        Description: description,
                        BackgroundType: null,
                        BackgroundColor: null,
                        BackgroundOpacity: null
                    ),
                    cancellationToken
                );
            }
        );
    }

    [McpServerTool(Name = "list_board_revisions", ReadOnly = true)]
    [Description("List saved revision history entries for a board.")]
    public Task<CallToolResult> ListBoardRevisionsAsync(
        [Description("Board unique ID (Guid)")] Guid boardId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardService.GetBoardRevisionsAsync(CurrentUserId, boardId, cancellationToken)
        );
    }
}

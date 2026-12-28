using System.Collections.Concurrent;
using System.Security.Claims;
using App.Core.Boards;
using App.Core.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace App.API.Hubs;

public interface IBoardClient
{
    Task UserJoined(UserPresenceDto user);
    Task UserLeft(Guid userId);
    Task ReceiveCrdtUpdate(byte[] update);
    Task ReceiveCursor(CanvasCursorDto cursor);
    Task ReceiveViewport(CanvasViewportDto viewport);
    Task ReceivePresenceUpdate(UserPresenceDto user);
    Task ReceiveBoardModeUpdate(BoardMode mode, string? thinkModeConfigJson);
    Task ReceiveCommentCreated(BoardCommentDto comment);
    Task ReceiveCommentUpdated(BoardCommentDto comment);
    Task ReceiveCommentDeleted(Guid boardId, Guid commentId);
}

[Authorize]
public sealed class BoardHub(IBoardService boardService, IBoardCrdtRoomManager roomManager)
    : Hub<IBoardClient>
{
    // boardId -> (connectionId -> presence)
    private static readonly ConcurrentDictionary<
        Guid,
        ConcurrentDictionary<string, (Guid UserId, UserPresenceDto Presence)>
    > ActivePresences = new();

    // connectionId -> set of boardIds joined
    private static readonly ConcurrentDictionary<
        string,
        ConcurrentDictionary<Guid, byte>
    > ConnectionBoards = new();

    private static readonly string[] PresenceColors =
    [
        "#E53935",
        "#8E24AA",
        "#3949AB",
        "#00897B",
        "#7CB342",
        "#FB8C00",
        "#6D4C41",
        "#039BE5",
        "#D81B60",
        "#5E35B1",
        "#00ACC1",
        "#43A047",
    ];

    private Guid CurrentUserId
    {
        get
        {
            var raw =
                Context.User?.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? Context.User?.FindFirstValue("sub");
            return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
        }
    }

    private string CurrentUsername
    {
        get
        {
            return Context.User?.FindFirstValue(ClaimTypes.Name)
                ?? Context.User?.FindFirstValue("name")
                ?? Context.User?.FindFirstValue(ClaimTypes.Email)
                ?? "Anonymous";
        }
    }

    public async Task<BoardSyncInitDto> JoinBoard(Guid boardId)
    {
        var userId = CurrentUserId;
        var board = await boardService.GetBoardByIdAsync(
            userId,
            boardId,
            Context.ConnectionAborted
        );
        if (board is null)
        {
            throw new HubException("Board not found.");
        }

        var groupName = GetGroupName(boardId);
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);

        var connBoards = ConnectionBoards.GetOrAdd(
            Context.ConnectionId,
            _ => new ConcurrentDictionary<Guid, byte>()
        );
        if (connBoards.TryAdd(boardId, 0))
        {
            await roomManager.RegisterConnectionAsync(boardId, Context.ConnectionAborted);
        }

        var color = GetDeterministicColor(userId);
        var presence = new UserPresenceDto(
            UserId: userId,
            Username: CurrentUsername,
            Color: color,
            Role: board.UserRole
        );

        var roomPresences = ActivePresences.GetOrAdd(boardId, _ => new());
        roomPresences[Context.ConnectionId] = (userId, presence);

        // Notify others in the board
        await Clients.OthersInGroup(groupName).UserJoined(presence);

        // Return initial state to caller
        var distinctPresences = roomPresences
            .Values.GroupBy(v => v.UserId)
            .Select(g => g.First().Presence)
            .ToList();

        return new BoardSyncInitDto(
            BoardId: boardId,
            UserRole: board.UserRole,
            CrdtState: board.CrdtState,
            Presences: distinctPresences
        );
    }

    public async Task LeaveBoard(Guid boardId)
    {
        var groupName = GetGroupName(boardId);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName);

        if (
            ConnectionBoards.TryGetValue(Context.ConnectionId, out var connBoards)
            && connBoards.TryRemove(boardId, out _)
        )
        {
            await roomManager.UnregisterConnectionAsync(boardId);
        }

        if (ActivePresences.TryGetValue(boardId, out var roomPresences))
        {
            if (roomPresences.TryRemove(Context.ConnectionId, out var removed))
            {
                // Only send UserLeft if user has no remaining connections in this room
                var stillPresent = roomPresences.Values.Any(v => v.UserId == removed.UserId);
                if (!stillPresent)
                {
                    await Clients.OthersInGroup(groupName).UserLeft(removed.UserId);
                }
            }

            if (roomPresences.IsEmpty)
            {
                ActivePresences.TryRemove(
                    new KeyValuePair<
                        Guid,
                        ConcurrentDictionary<string, (Guid UserId, UserPresenceDto Presence)>
                    >(boardId, roomPresences)
                );
            }
        }
    }

    public async Task SendCrdtUpdate(Guid boardId, byte[] update)
    {
        if (update is null || update.Length == 0)
        {
            return;
        }

        if (update.Length > 192 * 1024)
        {
            throw new HubException("CRDT update exceeds maximum payload size.");
        }

        var userId = CurrentUserId;
        var groupName = GetGroupName(boardId);

        // Authorize, merge, and queue persistence under the per-board CRDT room actor BEFORE broadcasting
        try
        {
            await roomManager.ApplyClientUpdateAsync(
                userId,
                boardId,
                update,
                flushImmediately: false,
                Context.ConnectionAborted
            );
        }
        catch (NotFoundException)
        {
            throw new HubException("Board not found.");
        }
        catch (ForbiddenException)
        {
            throw new HubException("You do not have permission to edit this board.");
        }
        catch (DomainValidationException ex)
        {
            throw new HubException(ex.Message);
        }

        await Clients.OthersInGroup(groupName).ReceiveCrdtUpdate(update);
    }

    public async Task SendCursor(Guid boardId, double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
        {
            return;
        }

        if (
            !ActivePresences.TryGetValue(boardId, out var roomPresences)
            || !roomPresences.ContainsKey(Context.ConnectionId)
        )
        {
            return;
        }

        var userId = CurrentUserId;
        var color = GetDeterministicColor(userId);
        var cursor = new CanvasCursorDto(
            UserId: userId,
            Username: CurrentUsername,
            Color: color,
            X: x,
            Y: y
        );

        var groupName = GetGroupName(boardId);
        await Clients.OthersInGroup(groupName).ReceiveCursor(cursor);
    }

    public async Task SendViewport(Guid boardId, double panX, double panY, double zoom)
    {
        if (!double.IsFinite(panX) || !double.IsFinite(panY) || !double.IsFinite(zoom) || zoom <= 0)
        {
            return;
        }

        if (
            !ActivePresences.TryGetValue(boardId, out var roomPresences)
            || !roomPresences.TryGetValue(Context.ConnectionId, out var entry)
        )
        {
            return;
        }

        var clampedZoom = Math.Clamp(zoom, 0.05, 8.0);
        var viewport = new CanvasViewportDto(
            UserId: entry.UserId,
            Username: entry.Presence.Username,
            Color: entry.Presence.Color,
            PanX: panX,
            PanY: panY,
            Zoom: clampedZoom
        );

        var groupName = GetGroupName(boardId);
        await Clients.OthersInGroup(groupName).ReceiveViewport(viewport);
    }

    public async Task UpdatePresence(Guid boardId, bool isTyping, string? activeSelectionId = null)
    {
        if (activeSelectionId is { Length: > 128 })
        {
            throw new HubException("Invalid selection ID.");
        }

        var userId = CurrentUserId;
        var color = GetDeterministicColor(userId);

        if (
            ActivePresences.TryGetValue(boardId, out var roomPresences)
            && roomPresences.TryGetValue(Context.ConnectionId, out var entry)
        )
        {
            var updatedPresence = entry.Presence with
            {
                IsTyping = isTyping,
                ActiveSelectionId = activeSelectionId,
            };
            roomPresences[Context.ConnectionId] = (userId, updatedPresence);

            var groupName = GetGroupName(boardId);
            await Clients.OthersInGroup(groupName).ReceivePresenceUpdate(updatedPresence);
        }
    }

    public async Task SendBoardModeUpdate(Guid boardId, BoardMode mode, string? thinkModeConfigJson)
    {
        var userId = CurrentUserId;
        var board = await boardService.GetBoardByIdAsync(
            userId,
            boardId,
            Context.ConnectionAborted
        );
        if (board is null)
        {
            throw new HubException("Board not found.");
        }

        if (!board.UserRole.CanChangeBoardMode())
        {
            throw new HubException(
                "Only board owners and administrators can change the board mode."
            );
        }

        var updateRequest = new UpdateBoardRequest(
            Name: board.Name,
            Description: board.Description,
            BackgroundType: board.BackgroundType,
            BackgroundColor: board.BackgroundColor,
            BackgroundOpacity: board.BackgroundOpacity,
            Mode: mode,
            ThinkModeConfigJson: thinkModeConfigJson,
            CanvasDataJson: null
        );

        await boardService.UpdateBoardAsync(
            userId,
            boardId,
            updateRequest,
            Context.ConnectionAborted
        );

        var groupName = GetGroupName(boardId);
        await Clients.Group(groupName).ReceiveBoardModeUpdate(mode, thinkModeConfigJson);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (ConnectionBoards.TryRemove(Context.ConnectionId, out var boards))
        {
            foreach (var boardId in boards.Keys)
            {
                if (ActivePresences.TryGetValue(boardId, out var roomPresences))
                {
                    if (roomPresences.TryRemove(Context.ConnectionId, out var removed))
                    {
                        var stillPresent = roomPresences.Values.Any(v =>
                            v.UserId == removed.UserId
                        );
                        if (!stillPresent)
                        {
                            var groupName = GetGroupName(boardId);
                            await Clients.OthersInGroup(groupName).UserLeft(removed.UserId);
                        }
                    }

                    if (roomPresences.IsEmpty)
                    {
                        ActivePresences.TryRemove(
                            new KeyValuePair<
                                Guid,
                                ConcurrentDictionary<
                                    string,
                                    (Guid UserId, UserPresenceDto Presence)
                                >
                            >(boardId, roomPresences)
                        );
                    }
                }

                await roomManager.UnregisterConnectionAsync(boardId);
            }
        }

        await base.OnDisconnectedAsync(exception);
    }

    public static async Task EvictUserFromBoardAsync(
        IHubContext<BoardHub, IBoardClient> hubContext,
        Guid boardId,
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        if (!ActivePresences.TryGetValue(boardId, out var roomPresences))
        {
            return;
        }

        var groupName = GetGroupName(boardId);
        var evictedAny = false;
        foreach (var (connectionId, entry) in roomPresences)
        {
            if (entry.UserId == userId && roomPresences.TryRemove(connectionId, out _))
            {
                evictedAny = true;
                await hubContext.Groups.RemoveFromGroupAsync(
                    connectionId,
                    groupName,
                    cancellationToken
                );
            }
        }

        if (evictedAny && !roomPresences.Values.Any(v => v.UserId == userId))
        {
            await hubContext.Clients.Group(groupName).UserLeft(userId);
        }

        if (roomPresences.IsEmpty)
        {
            ActivePresences.TryRemove(
                new KeyValuePair<
                    Guid,
                    ConcurrentDictionary<string, (Guid UserId, UserPresenceDto Presence)>
                >(boardId, roomPresences)
            );
        }
    }

    public static async Task UpdateUserRoleInBoardAsync(
        IHubContext<BoardHub, IBoardClient> hubContext,
        Guid boardId,
        Guid userId,
        BoardRole newRole
    )
    {
        if (!ActivePresences.TryGetValue(boardId, out var roomPresences))
        {
            return;
        }

        UserPresenceDto? updatedPresence = null;
        foreach (var (connectionId, entry) in roomPresences)
        {
            if (entry.UserId == userId)
            {
                updatedPresence = entry.Presence with { Role = newRole };
                roomPresences[connectionId] = (userId, updatedPresence);
            }
        }

        if (updatedPresence is not null)
        {
            await hubContext
                .Clients.Group(GetGroupName(boardId))
                .ReceivePresenceUpdate(updatedPresence);
        }
    }

    private static string GetGroupName(Guid boardId) => $"board_{boardId}";

    private static string GetDeterministicColor(Guid userId)
    {
        var hash = Math.Abs(userId.GetHashCode());
        return PresenceColors[hash % PresenceColors.Length];
    }
}

public sealed record BoardSyncInitDto(
    Guid BoardId,
    BoardRole UserRole,
    byte[]? CrdtState,
    IReadOnlyList<UserPresenceDto> Presences
);

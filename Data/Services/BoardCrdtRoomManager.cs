using System.Collections.Concurrent;
using System.Text.Json;
using App.Core.Boards;
using App.Core.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace App.Data.Services;

public sealed class BoardCrdtRoomManager(
    IServiceScopeFactory scopeFactory,
    ICrdtMergeService crdtMergeService,
    IYDotNetDiagramCodec codec,
    ILogger<BoardCrdtRoomManager> logger
) : IBoardCrdtRoomManager, IDisposable
{
    private const int MaxCrdtStateBytes = 5 * 1024 * 1024;
    private const int CompactionThresholdBytes = 2 * 1024 * 1024;
    private static readonly TimeSpan DebounceFlushDelay = TimeSpan.FromMilliseconds(1200);

    private sealed class BoardRoomEntry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public byte[]? CrdtState { get; set; }
        public string? CanvasDataJson { get; set; }
        public bool LoadedFromDb { get; set; }
        public bool IsDirty { get; set; }
        public int ActiveConnections { get; set; }
        public Timer? FlushTimer { get; set; }
        public DateTimeOffset LastAccessUtc { get; set; } = DateTimeOffset.UtcNow;
    }

    private readonly ConcurrentDictionary<Guid, BoardRoomEntry> _rooms = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private volatile bool _disposed;

    public async Task<(byte[]? CrdtState, string? CanvasDataJson)> GetLatestStateAsync(
        Guid boardId,
        byte[]? dbCrdtState,
        string? dbCanvasDataJson,
        CancellationToken cancellationToken = default
    )
    {
        if (_disposed || !_rooms.TryGetValue(boardId, out var room))
        {
            return (dbCrdtState, dbCanvasDataJson);
        }

        await room.Gate.WaitAsync(cancellationToken);
        try
        {
            if (!room.LoadedFromDb)
            {
                return (dbCrdtState, dbCanvasDataJson);
            }

            if (room.IsDirty)
            {
                var diagram = codec.ReadDiagram(
                    room.CrdtState,
                    room.CanvasDataJson ?? dbCanvasDataJson
                );
                room.CanvasDataJson = codec.SerializeDiagramJson(diagram);
            }

            return (room.CrdtState, room.CanvasDataJson ?? dbCanvasDataJson);
        }
        finally
        {
            room.Gate.Release();
        }
    }

    public async Task<byte[]> ApplyClientUpdateAsync(
        Guid userId,
        Guid boardId,
        byte[] update,
        bool flushImmediately = false,
        CancellationToken cancellationToken = default
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (update is null || update.Length == 0)
        {
            throw new DomainValidationException("CRDT update payload cannot be empty.");
        }

        if (update.Length > MaxCrdtStateBytes)
        {
            throw new DomainValidationException("CRDT update exceeds maximum size of 5 MB.");
        }

        var room = await AcquireCurrentRoomAsync(boardId, cancellationToken);
        try
        {
            using var scope = scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var authInfo = await dbContext
                .Boards.AsNoTracking()
                .Where(b => b.Id == boardId)
                .Select(b => new
                {
                    b.OwnerId,
                    b.Mode,
                    b.ThinkModeConfigJson,
                    MemberRole = b
                        .Members.Where(m => m.UserId == userId)
                        .Select(m => (BoardRole?)m.Role)
                        .FirstOrDefault(),
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (authInfo is null)
            {
                throw new NotFoundException($"Board '{boardId}' was not found.");
            }

            if (authInfo.OwnerId != userId && authInfo.MemberRole is null)
            {
                throw new ForbiddenException("You do not have permission to edit this board.");
            }

            var userRole =
                authInfo.OwnerId == userId ? BoardRole.Owner : authInfo.MemberRole!.Value;
            if (
                !userRole.CanEditBoard()
                && !(
                    userRole == BoardRole.Viewer
                    && authInfo.Mode == BoardMode.ThinkMode
                    && IsViewerParticipationEnabled(authInfo.ThinkModeConfigJson)
                )
            )
            {
                throw new ForbiddenException("You do not have permission to edit this board.");
            }

            if (!room.LoadedFromDb)
            {
                var snapshot = await dbContext
                    .Boards.AsNoTracking()
                    .Where(b => b.Id == boardId)
                    .Select(b => new { b.CrdtState, b.CanvasDataJson })
                    .FirstAsync(cancellationToken);
                room.CrdtState = snapshot.CrdtState;
                room.CanvasDataJson = snapshot.CanvasDataJson;
                room.LoadedFromDb = true;
            }

            var merged = crdtMergeService.MergeUpdate(room.CrdtState, update);
            if (merged.Length > MaxCrdtStateBytes)
            {
                throw new DomainValidationException("CRDT state exceeds maximum size of 5 MB.");
            }

            room.CrdtState = merged;
            room.IsDirty = true;
            room.LastAccessUtc = DateTimeOffset.UtcNow;

            if (flushImmediately)
            {
                CancelTimer(room);
                await PersistRoomStateLockedAsync(dbContext, boardId, room, cancellationToken);
            }
            else
            {
                ScheduleFlushLocked(boardId, room);
            }

            return merged;
        }
        finally
        {
            room.Gate.Release();
        }
    }

    public async Task<TResult> ExecuteSerializedAsync<TResult>(
        Guid boardId,
        Func<byte[]?, string?, CancellationToken, Task<SerializedBoardMutation<TResult>>> action,
        CancellationToken cancellationToken = default
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(action);

        var room = await AcquireCurrentRoomAsync(boardId, cancellationToken);
        try
        {
            CancelTimer(room);

            if (!room.LoadedFromDb)
            {
                using var scope = scopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var snapshot = await dbContext
                    .Boards.AsNoTracking()
                    .Where(b => b.Id == boardId)
                    .Select(b => new { b.CrdtState, b.CanvasDataJson })
                    .FirstOrDefaultAsync(cancellationToken);
                if (snapshot is not null)
                {
                    room.CrdtState = snapshot.CrdtState;
                    room.CanvasDataJson = snapshot.CanvasDataJson;
                    room.LoadedFromDb = true;
                }
            }

            var mutation = await action(room.CrdtState, room.CanvasDataJson, cancellationToken);

            if (mutation.Persist)
            {
                room.CrdtState = mutation.NewCrdtState;
                room.CanvasDataJson = mutation.NewCanvasDataJson;
                room.LoadedFromDb = true;
                room.IsDirty = false;
                room.LastAccessUtc = DateTimeOffset.UtcNow;
            }

            return mutation.Result;
        }
        finally
        {
            room.Gate.Release();
        }
    }

    public async Task<BoardDetailDto?> UpdateCanvasDataAsync(
        Guid userId,
        Guid boardId,
        string? canvasDataJson,
        CancellationToken cancellationToken = default
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var room = await AcquireCurrentRoomAsync(boardId, cancellationToken);
        try
        {
            CancelTimer(room);

            using var scope = scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var board = await dbContext
                .Boards.Include(b => b.Owner)
                .Include(b => b.Members)
                    .ThenInclude(m => m.User)
                .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

            if (board is null)
            {
                return null;
            }

            var member = board.Members.FirstOrDefault(m => m.UserId == userId);
            if (board.OwnerId != userId && member is null)
            {
                throw new ForbiddenException("You are not a member of this board.");
            }

            var userRole = board.OwnerId == userId ? BoardRole.Owner : member!.Role;
            if (
                !userRole.CanEditBoard()
                && !(
                    userRole == BoardRole.Viewer
                    && board.Mode == BoardMode.ThinkMode
                    && IsViewerParticipationEnabled(board.ThinkModeConfigJson)
                )
            )
            {
                throw new ForbiddenException("You do not have permission to edit this board.");
            }

            if (canvasDataJson is { Length: > MaxCrdtStateBytes })
            {
                throw new DomainValidationException("Canvas data exceeds maximum size of 5 MB.");
            }

            if (room.LoadedFromDb && room.IsDirty)
            {
                board.CrdtState = room.CrdtState;
            }

            if (board.CrdtState is { Length: > 0 } && LooksLikeDiagramJson(canvasDataJson))
            {
                var authoritativeDiagram = codec.ReadDiagram(board.CrdtState, canvasDataJson);
                board.CanvasDataJson = codec.SerializeDiagramJson(authoritativeDiagram);
            }
            else
            {
                board.CanvasDataJson = canvasDataJson;
            }

            await dbContext.SaveChangesAsync(cancellationToken);

            room.CrdtState = board.CrdtState;
            room.CanvasDataJson = board.CanvasDataJson;
            room.LoadedFromDb = true;
            room.IsDirty = false;
            room.LastAccessUtc = DateTimeOffset.UtcNow;

            var memberDtos = board
                .Members.Select(m => new BoardMemberDto(
                    Id: m.Id,
                    BoardId: m.BoardId,
                    UserId: m.UserId,
                    Username: m.User.Username,
                    Email: m.User.Email,
                    Role: m.Role,
                    CreatedAt: m.CreatedAt
                ))
                .ToList();

            return new BoardDetailDto(
                Id: board.Id,
                Name: board.Name,
                Description: board.Description,
                OwnerId: board.OwnerId,
                OwnerUsername: board.Owner.Username,
                UserRole: userRole,
                BackgroundType: board.BackgroundType,
                BackgroundColor: board.BackgroundColor,
                BackgroundOpacity: board.BackgroundOpacity,
                Mode: board.Mode,
                ThinkModeConfigJson: board.ThinkModeConfigJson,
                CanvasDataJson: board.CanvasDataJson,
                CreatedAt: board.CreatedAt,
                ModifiedAt: board.ModifiedAt,
                Members: memberDtos,
                CrdtState: board.CrdtState
            );
        }
        finally
        {
            room.Gate.Release();
        }
    }

    public async Task RegisterConnectionAsync(
        Guid boardId,
        CancellationToken cancellationToken = default
    )
    {
        if (_disposed)
        {
            return;
        }

        var room = await AcquireCurrentRoomAsync(boardId, cancellationToken);
        try
        {
            room.ActiveConnections++;
            room.LastAccessUtc = DateTimeOffset.UtcNow;
        }
        finally
        {
            room.Gate.Release();
        }
    }

    public async Task UnregisterConnectionAsync(
        Guid boardId,
        CancellationToken cancellationToken = default
    )
    {
        if (_disposed || !_rooms.TryGetValue(boardId, out var room))
        {
            return;
        }

        await room.Gate.WaitAsync(cancellationToken);
        try
        {
            room.ActiveConnections = Math.Max(0, room.ActiveConnections - 1);
            if (room.ActiveConnections == 0)
            {
                CancelTimer(room);

                if (room.CrdtState is { Length: > CompactionThresholdBytes })
                {
                    var diagram = codec.ReadDiagram(room.CrdtState, room.CanvasDataJson);
                    var compacted = codec.ApplyDiagramTransform(
                        null,
                        room.CanvasDataJson,
                        (_, _) => (diagram.Shapes, diagram.Connections)
                    );
                    room.CrdtState = compacted.FullCrdtState;
                    room.CanvasDataJson = compacted.CanvasDataJson;
                    room.IsDirty = true;
                }

                if (room.IsDirty)
                {
                    using var scope = scopeFactory.CreateScope();
                    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    await PersistRoomStateLockedAsync(dbContext, boardId, room, cancellationToken);
                }

                _rooms.TryRemove(new KeyValuePair<Guid, BoardRoomEntry>(boardId, room));
            }
        }
        finally
        {
            room.Gate.Release();
        }
    }

    public async Task FlushBoardAsync(Guid boardId, CancellationToken cancellationToken = default)
    {
        if (_disposed || !_rooms.TryGetValue(boardId, out var room))
        {
            return;
        }

        await room.Gate.WaitAsync(cancellationToken);
        try
        {
            CancelTimer(room);
            if (!room.IsDirty)
            {
                return;
            }

            using var scope = scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await PersistRoomStateLockedAsync(dbContext, boardId, room, cancellationToken);
        }
        finally
        {
            room.Gate.Release();
        }
    }

    public async Task FlushAllAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        foreach (var boardId in _rooms.Keys.ToList())
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await FlushBoardAsync(boardId, cancellationToken);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Failed to flush dirty CRDT state for board {BoardId}.",
                    boardId
                );
            }
        }
    }

    public void InvalidateBoard(Guid boardId)
    {
        if (_rooms.TryRemove(boardId, out var room))
        {
            CancelTimer(room);
        }
    }

    private BoardRoomEntry GetOrCreateRoom(Guid boardId) =>
        _rooms.GetOrAdd(boardId, _ => new BoardRoomEntry());

    private async Task<BoardRoomEntry> AcquireCurrentRoomAsync(
        Guid boardId,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            var room = GetOrCreateRoom(boardId);
            await room.Gate.WaitAsync(cancellationToken);
            if (_rooms.TryGetValue(boardId, out var current) && ReferenceEquals(current, room))
            {
                return room;
            }

            room.Gate.Release();
        }
    }

    private void ScheduleFlushLocked(Guid boardId, BoardRoomEntry room)
    {
        if (_disposed || _shutdownCts.IsCancellationRequested)
        {
            return;
        }

        if (room.FlushTimer is null)
        {
            room.FlushTimer = new Timer(
                static state =>
                {
                    var (manager, id) = ((BoardCrdtRoomManager, Guid))state!;
                    _ = manager.FlushBoardFromTimerAsync(id);
                },
                (this, boardId),
                DebounceFlushDelay,
                Timeout.InfiniteTimeSpan
            );
        }
        else
        {
            try
            {
                room.FlushTimer.Change(DebounceFlushDelay, Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException)
            {
                // Ignored during teardown
            }
        }
    }

    private static void CancelTimer(BoardRoomEntry room)
    {
        var timer = room.FlushTimer;
        room.FlushTimer = null;
        if (timer is not null)
        {
            try
            {
                timer.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // Ignored
            }
        }
    }

    private async Task FlushBoardFromTimerAsync(Guid boardId)
    {
        if (_disposed || _shutdownCts.IsCancellationRequested)
        {
            return;
        }

        try
        {
            await FlushBoardAsync(boardId, _shutdownCts.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // Ignore benign cancellation/teardown
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Background CRDT flush failed for board {BoardId}.", boardId);
        }
    }

    private async Task PersistRoomStateLockedAsync(
        AppDbContext dbContext,
        Guid boardId,
        BoardRoomEntry room,
        CancellationToken cancellationToken
    )
    {
        var board = await dbContext.Boards.FirstOrDefaultAsync(
            b => b.Id == boardId,
            cancellationToken
        );
        if (board is null)
        {
            room.IsDirty = false;
            return;
        }

        var diagram = codec.ReadDiagram(
            room.CrdtState,
            room.CanvasDataJson ?? board.CanvasDataJson
        );
        room.CanvasDataJson = codec.SerializeDiagramJson(diagram);

        board.CrdtState = room.CrdtState;
        board.CanvasDataJson = room.CanvasDataJson;
        board.ModifiedAt = DateTimeOffset.UtcNow;

        await dbContext.SaveChangesAsync(cancellationToken);
        room.IsDirty = false;
    }

    private static bool LooksLikeDiagramJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && (
                    doc.RootElement.TryGetProperty("shapes", out _)
                    || doc.RootElement.TryGetProperty("connections", out _)
                );
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsViewerParticipationEnabled(string? thinkModeConfigJson)
    {
        if (string.IsNullOrWhiteSpace(thinkModeConfigJson))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(thinkModeConfigJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            return (
                    doc.RootElement.TryGetProperty("viewerParticipation", out var prop)
                    || doc.RootElement.TryGetProperty("ViewerParticipation", out prop)
                )
                && prop.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _shutdownCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Ignored
        }

        foreach (var entry in _rooms.Values)
        {
            CancelTimer(entry);
        }

        _rooms.Clear();
        _shutdownCts.Dispose();
    }
}

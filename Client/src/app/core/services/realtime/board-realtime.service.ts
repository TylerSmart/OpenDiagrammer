import { Service, inject, signal } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { Subject, firstValueFrom } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  BoardCommentDto,
  BoardMode,
  BoardSyncInitDto,
  CanvasCursorDto,
  CanvasViewportDto,
  UserPresenceDto,
} from '../../models/board.models';
import { AuthService } from '../auth/auth.service';
import { BoardService } from '../board/board.service';
import { CrdtService, uint8ArrayToBase64, base64ToUint8Array } from '../crdt/crdt.service';

export type RealtimeConnectionState = 'disconnected' | 'connecting' | 'connected' | 'reconnecting';

const MAX_HUB_CRDT_BYTES = 180_000;

@Service()
export class BoardRealtimeService {
  private readonly authService = inject(AuthService);
  private readonly crdtService = inject(CrdtService);
  private readonly boardService = inject(BoardService, { optional: true });

  private hubConnection: signalR.HubConnection | null = null;
  private currentBoardId: string | null = null;
  private hasPendingOfflineSync = false;

  public readonly connectionState = signal<RealtimeConnectionState>('disconnected');
  public readonly presences = signal<UserPresenceDto[]>([]);
  public readonly otherUsersCursors = signal<Record<string, CanvasCursorDto>>({});
  public readonly otherUsersViewports = signal<Record<string, CanvasViewportDto>>({});
  public readonly boardModeUpdate = signal<{
    mode: BoardMode;
    thinkModeConfigJson: string | null;
  } | null>(null);
  private readonly commentCreatedSubject = new Subject<BoardCommentDto>();
  private readonly commentUpdatedSubject = new Subject<BoardCommentDto>();
  private readonly commentDeletedSubject = new Subject<{ boardId: string; commentId: string }>();
  public readonly commentCreated$ = this.commentCreatedSubject.asObservable();
  public readonly commentUpdated$ = this.commentUpdatedSubject.asObservable();
  public readonly commentDeleted$ = this.commentDeletedSubject.asObservable();

  public async startConnection(boardId: string): Promise<BoardSyncInitDto | null> {
    if (this.currentBoardId === boardId && this.connectionState() === 'connected') {
      return null;
    }

    const preservePendingSync = this.currentBoardId === boardId && this.hasPendingOfflineSync;
    await this.stopConnection();
    this.hasPendingOfflineSync = preservePendingSync;

    this.currentBoardId = boardId;
    this.connectionState.set('connecting');

    let hubUrl = apiUrl('/hubs/board');
    if (!hubUrl.startsWith('http://') && !hubUrl.startsWith('https://')) {
      const rawOrigin =
        typeof window !== 'undefined' &&
        window.location?.origin &&
        window.location.origin !== 'null'
          ? window.location.origin
          : 'http://localhost';
      hubUrl = `${rawOrigin}${hubUrl.startsWith('/') ? '' : '/'}${hubUrl}`;
    }

    try {
      this.hubConnection = new signalR.HubConnectionBuilder()
        .withUrl(hubUrl, {
          accessTokenFactory: () => this.authService.token() ?? '',
        })
        .withAutomaticReconnect()
        .build();

      this.setupListeners();

      await this.hubConnection.start();
      this.connectionState.set('connected');

      const initData = await this.hubConnection.invoke<BoardSyncInitDto>('JoinBoard', boardId);
      this.presences.set(initData.presences);
      return initData;
    } catch {
      this.connectionState.set('disconnected');
      return null;
    }
  }

  public markPendingOfflineSync(): void {
    this.hasPendingOfflineSync = true;
  }

  public async reconnectIfNeeded(
    boardId: string,
    forceSync = false,
  ): Promise<BoardSyncInitDto | null> {
    if (
      !this.hubConnection ||
      this.connectionState() === 'disconnected' ||
      this.currentBoardId !== boardId
    ) {
      const initData = await this.startConnection(boardId);
      if (initData) {
        if (initData.crdtState) {
          this.crdtService.applyRemoteUpdate(base64ToUint8Array(initData.crdtState));
        }
        await this.syncLocalStateToServer(boardId, forceSync);
      }
      return initData;
    }

    if (this.connectionState() === 'connected' && (forceSync || this.hasPendingOfflineSync)) {
      await this.syncLocalStateToServer(boardId, forceSync);
    }

    return null;
  }

  public async syncLocalStateToServer(boardId: string, force = false): Promise<boolean> {
    if (!force && !this.hasPendingOfflineSync) {
      return true;
    }

    const encoded = this.crdtService.encodeStateAsUpdate();
    if (encoded.byteLength === 0) {
      this.hasPendingOfflineSync = false;
      return true;
    }

    const base64 = uint8ArrayToBase64(encoded);
    if (
      encoded.byteLength <= MAX_HUB_CRDT_BYTES &&
      this.hubConnection &&
      this.connectionState() === 'connected' &&
      this.currentBoardId === boardId
    ) {
      try {
        await this.hubConnection.invoke('SendCrdtUpdate', boardId, base64);
        this.hasPendingOfflineSync = false;
        return true;
      } catch {
        // Fall through to REST merge endpoint
      }
    }

    if (this.boardService) {
      try {
        await firstValueFrom(this.boardService.updateCrdtState(boardId, base64));
        this.hasPendingOfflineSync = false;
        return true;
      } catch {
        this.hasPendingOfflineSync = true;
        return false;
      }
    }

    return false;
  }

  private setupListeners(): void {
    if (!this.hubConnection) {
      return;
    }

    this.hubConnection.onreconnecting(() => {
      this.connectionState.set('reconnecting');
    });

    this.hubConnection.onreconnected(async () => {
      this.connectionState.set('connected');
      if (this.currentBoardId) {
        try {
          const initData = await this.hubConnection!.invoke<BoardSyncInitDto>(
            'JoinBoard',
            this.currentBoardId,
          );
          this.presences.set(initData.presences);
          if (initData.crdtState) {
            this.crdtService.applyRemoteUpdate(base64ToUint8Array(initData.crdtState));
          }
          await this.syncLocalStateToServer(this.currentBoardId);
        } catch {
          // Reconnection rejoin handled
        }
      }
    });

    this.hubConnection.onclose(() => {
      this.connectionState.set('disconnected');
    });

    this.hubConnection.on('UserJoined', (user: UserPresenceDto) => {
      this.presences.update((list) => {
        const index = list.findIndex((u) => u.userId === user.userId);
        if (index >= 0) {
          const copy = [...list];
          copy[index] = user;
          return copy;
        }
        return [...list, user];
      });
    });

    this.hubConnection.on('UserLeft', (userId: string) => {
      this.presences.update((list) => list.filter((u) => u.userId !== userId));
      this.otherUsersCursors.update((cursors) => {
        const copy = { ...cursors };
        delete copy[userId];
        return copy;
      });
      this.otherUsersViewports.update((viewports) => {
        const copy = { ...viewports };
        delete copy[userId];
        return copy;
      });
    });

    this.hubConnection.on('ReceiveCrdtUpdate', (updatePayload: string | number[]) => {
      let bytes: Uint8Array;
      if (typeof updatePayload === 'string') {
        bytes = base64ToUint8Array(updatePayload);
      } else if (Array.isArray(updatePayload)) {
        bytes = new Uint8Array(updatePayload);
      } else {
        return;
      }
      this.crdtService.applyRemoteUpdate(bytes);
    });

    this.hubConnection.on('ReceiveCursor', (cursor: CanvasCursorDto) => {
      this.otherUsersCursors.update((prev) => ({
        ...prev,
        [cursor.userId]: cursor,
      }));
    });

    this.hubConnection.on('ReceiveViewport', (viewport: CanvasViewportDto) => {
      this.otherUsersViewports.update((prev) => ({
        ...prev,
        [viewport.userId]: viewport,
      }));
    });

    this.hubConnection.on('ReceivePresenceUpdate', (user: UserPresenceDto) => {
      this.presences.update((list) => {
        const index = list.findIndex((u) => u.userId === user.userId);
        if (index >= 0) {
          const copy = [...list];
          copy[index] = user;
          return copy;
        }
        return [...list, user];
      });
    });

    this.hubConnection.on(
      'ReceiveBoardModeUpdate',
      (mode: BoardMode, thinkModeConfigJson: string | null) => {
        this.boardModeUpdate.set({ mode, thinkModeConfigJson });
      },
    );

    this.hubConnection.on('ReceiveCommentCreated', (comment: BoardCommentDto) => {
      this.commentCreatedSubject.next(comment);
    });

    this.hubConnection.on('ReceiveCommentUpdated', (comment: BoardCommentDto) => {
      this.commentUpdatedSubject.next(comment);
    });

    this.hubConnection.on('ReceiveCommentDeleted', (boardId: string, commentId: string) => {
      this.commentDeletedSubject.next({ boardId, commentId });
    });
  }

  public async sendCrdtUpdate(update: Uint8Array): Promise<void> {
    if (!this.hubConnection || this.connectionState() !== 'connected' || !this.currentBoardId) {
      this.hasPendingOfflineSync = true;
      return;
    }

    try {
      // In SignalR .NET, byte[] is represented as a Base64 string in JSON protocol
      const base64 = uint8ArrayToBase64(update);
      if (update.byteLength > MAX_HUB_CRDT_BYTES && this.boardService) {
        await firstValueFrom(this.boardService.updateCrdtState(this.currentBoardId, base64));
        return;
      }
      await this.hubConnection.send('SendCrdtUpdate', this.currentBoardId, base64);
    } catch {
      this.hasPendingOfflineSync = true;
    }
  }

  public async sendCursor(x: number, y: number): Promise<void> {
    if (!this.hubConnection || this.connectionState() !== 'connected' || !this.currentBoardId) {
      return;
    }

    try {
      await this.hubConnection.send('SendCursor', this.currentBoardId, x, y);
    } catch {
      // Ignore cursor throttle failures
    }
  }

  public async sendViewport(panX: number, panY: number, zoom: number): Promise<void> {
    if (!this.hubConnection || this.connectionState() !== 'connected' || !this.currentBoardId) {
      return;
    }

    try {
      await this.hubConnection.send('SendViewport', this.currentBoardId, panX, panY, zoom);
    } catch {
      // Ignore viewport throttle failures
    }
  }

  public async updatePresence(isTyping: boolean, activeSelectionId?: string | null): Promise<void> {
    if (!this.hubConnection || this.connectionState() !== 'connected' || !this.currentBoardId) {
      return;
    }

    try {
      await this.hubConnection.invoke(
        'UpdatePresence',
        this.currentBoardId,
        isTyping,
        activeSelectionId ?? null,
      );
    } catch {
      // Silently ignore
    }
  }

  public async sendBoardModeUpdate(
    mode: BoardMode,
    thinkModeConfigJson: string | null,
  ): Promise<void> {
    if (!this.hubConnection || this.connectionState() !== 'connected' || !this.currentBoardId) {
      return;
    }

    try {
      await this.hubConnection.invoke(
        'SendBoardModeUpdate',
        this.currentBoardId,
        mode,
        thinkModeConfigJson,
      );
    } catch {
      // Silently ignore
    }
  }

  public async stopConnection(): Promise<void> {
    if (this.hubConnection) {
      if (this.currentBoardId && this.connectionState() === 'connected') {
        try {
          await this.hubConnection.invoke('LeaveBoard', this.currentBoardId);
        } catch {
          // Ignore leave failure during disconnect
        }
      }
      try {
        await this.hubConnection.stop();
      } catch {
        // Ignore stop error
      }
      this.hubConnection = null;
    }
    this.currentBoardId = null;
    this.hasPendingOfflineSync = false;
    this.connectionState.set('disconnected');
    this.presences.set([]);
    this.otherUsersCursors.set({});
    this.otherUsersViewports.set({});
  }
}

import {
  Component,
  DestroyRef,
  OnInit,
  computed,
  effect,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router } from '@angular/router';
import { Subject, of } from 'rxjs';
import { catchError, debounceTime, switchMap, tap } from 'rxjs/operators';
import { APP_NAME } from '../../../app.branding';
import {
  BoardBackgroundType,
  BoardDetailDto,
  BoardMode,
  BoardRole,
  ThinkModeConfig,
  UpdateBoardRequest,
  UpdateCanvasDataRequest,
  canChangeBoardMode,
  canManageBoardSettings,
  getRoleName,
} from '../../../core/models/board.models';
import { AccountService } from '../../../core/services/account/account.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { BoardService } from '../../../core/services/board/board.service';
import { CrdtService, base64ToUint8Array } from '../../../core/services/crdt/crdt.service';
import { FullscreenService } from '../../../core/services/fullscreen/fullscreen.service';
import { NetworkStatusService } from '../../../core/services/network/network-status.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';
import { BoardRealtimeService } from '../../../core/services/realtime/board-realtime.service';
import { ThemeMode, ThemeService } from '../../../core/services/theme/theme.service';
import { GlobalSearchDialogComponent } from '../../shell/global-search-dialog/global-search-dialog.component';
import {
  BoardMembersDialogComponent,
  BoardMembersDialogData,
} from '../board-members-dialog/board-members-dialog.component';
import {
  BoardSettingsDialogComponent,
  BoardSettingsDialogData,
  BoardSettingsDialogResult,
} from '../board-settings-dialog/board-settings-dialog.component';
import { CanvasComponent } from '../canvas/canvas.component';
import { CanvasDiagramData, CanvasPoint } from '../canvas/canvas.models';
import { CanvasShape, FramePreset } from '../canvas/shape.models';
import { ExportDialogComponent, ExportDialogData } from '../export-dialog/export-dialog.component';
import { FramesNavigatorComponent } from '../frames-navigator/frames-navigator.component';
import {
  RevisionHistoryDialogComponent,
  RevisionHistoryDialogData,
  RevisionHistoryDialogResult,
} from '../revision-history-dialog/revision-history-dialog.component';
import {
  ThinkModeDialogComponent,
  ThinkModeDialogData,
  ThinkModeDialogResult,
} from '../think-mode-dialog/think-mode-dialog.component';

const THEME_ICONS: Record<ThemeMode, string> = {
  light: 'light_mode',
  dark: 'dark_mode',
  system: 'brightness_auto',
};

const THEME_LABELS: Record<ThemeMode, string> = {
  light: 'Light',
  dark: 'Dark',
  system: 'System',
};

@Component({
  imports: [
    MatButtonModule,
    MatDividerModule,
    MatIconModule,
    MatMenuModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    CanvasComponent,
    FramesNavigatorComponent,
  ],
  selector: 'app-board-view',
  styleUrl: './board-view.component.scss',
  templateUrl: './board-view.component.html',
  host: {
    '(window:beforeunload)': 'flushPendingSave()',
    '(window:pagehide)': 'flushPendingSave()',
    '(window:keydown)': 'onGlobalKeydown($event)',
  },
})
export class BoardViewComponent implements OnInit {
  protected readonly appName = APP_NAME;
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly boardService = inject(BoardService);
  protected readonly accountService = inject(AccountService);
  protected readonly authService = inject(AuthService);
  protected readonly pwaService = inject(PwaService);
  protected readonly themeService = inject(ThemeService);
  protected readonly fullscreenService = inject(FullscreenService);
  protected readonly crdtService = inject(CrdtService);
  protected readonly realtimeService = inject(BoardRealtimeService);
  protected readonly networkStatusService = inject(NetworkStatusService);
  protected readonly canvasComponent = viewChild(CanvasComponent);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);
  private readonly saveTrigger$ = new Subject<CanvasDiagramData>();
  private pendingDiagramData: CanvasDiagramData | null = null;
  private hasSyncedInitialCrdt = false;

  protected readonly board = signal<BoardDetailDto | null>(null);
  protected readonly isLoading = signal<boolean>(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly isBoardEmpty = signal<boolean>(true);
  protected readonly saveStatus = signal<'saved' | 'saving' | 'error'>('saved');

  protected readonly showLiveCursors = signal<boolean>(true);
  protected readonly isFramesNavigatorOpen = signal<boolean>(false);
  protected readonly activeFrameId = signal<string | null>(null);
  protected readonly framesList = computed<CanvasShape[]>(
    () => this.canvasComponent()?.frames() ?? [],
  );
  protected readonly activePresences = computed(() => this.realtimeService.presences());
  protected readonly liveCursorsList = computed(() =>
    Object.values(this.realtimeService.otherUsersCursors()),
  );
  protected readonly networkStatus = computed(() => this.networkStatusService.status());

  protected readonly BoardBackgroundType = BoardBackgroundType;
  protected readonly BoardMode = BoardMode;
  protected readonly BoardRole = BoardRole;
  protected readonly getRoleName = getRoleName;
  protected readonly canManageSettings = canManageBoardSettings;
  protected readonly canChangeMode = canChangeBoardMode;

  protected readonly facilitatorRevealNotes = signal<boolean>(false);
  protected readonly isTimerPaused = signal<boolean>(false);
  protected readonly timerSecondsRemaining = signal<number | null>(null);
  private timerInterval: ReturnType<typeof setInterval> | null = null;

  protected readonly thinkModeConfig = computed<ThinkModeConfig | null>(() => {
    const raw = this.board()?.thinkModeConfigJson;
    if (!raw) {
      return null;
    }
    try {
      return JSON.parse(raw) as ThinkModeConfig;
    } catch {
      return null;
    }
  });

  protected readonly timerFormatted = computed<string>(() => {
    const sec = this.timerSecondsRemaining();
    if (sec === null) {
      return '--:--';
    }
    const mins = Math.floor(sec / 60);
    const remainingSecs = sec % 60;
    return `${mins.toString().padStart(2, '0')}:${remainingSecs.toString().padStart(2, '0')}`;
  });

  protected readonly themeIcon = computed(() => THEME_ICONS[this.themeService.mode()]);
  protected readonly themeLabel = computed(() => THEME_LABELS[this.themeService.mode()]);

  onGlobalKeydown(event: KeyboardEvent): void {
    if ((event.ctrlKey || event.metaKey) && !event.altKey && event.key.toLowerCase() === 'k') {
      event.preventDefault();
      this.openGlobalSearch();
    }
  }

  openGlobalSearch(): void {
    const existing = this.dialog.openDialogs?.find(
      (d) => d.componentInstance instanceof GlobalSearchDialogComponent,
    );
    if (existing) {
      existing.close();
      return;
    }

    this.dialog.open(GlobalSearchDialogComponent, {
      width: '620px',
      maxWidth: '95vw',
      position: { top: 'min(8vh, 64px)' },
      panelClass: 'search-dialog-panel',
      autoFocus: false,
    });
  }

  constructor() {
    this.crdtService.localUpdate$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((update) => {
      void this.realtimeService.sendCrdtUpdate(update);
    });

    this.crdtService.remoteDiagramData$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((data) => {
        const canvas = this.canvasComponent();
        if (canvas) {
          canvas.applyExternalDiagramData(data);
        }
        this.isBoardEmpty.set(data.shapes.length === 0);
        this.board.update((b) => (b ? { ...b, canvasDataJson: JSON.stringify(data) } : null));
      });

    this.saveTrigger$
      .pipe(
        debounceTime(500),
        switchMap((diagramData) => {
          const current = this.board();
          if (!current || current.userRole === BoardRole.Viewer) {
            return of(null);
          }
          const request: UpdateCanvasDataRequest = {
            canvasDataJson: JSON.stringify(diagramData),
          };
          return this.boardService.updateCanvasData(current.id, request).pipe(
            tap(() => {
              this.saveStatus.set('saved');
              this.pendingDiagramData = null;
              this.board.update((b) =>
                b ? { ...b, canvasDataJson: request.canvasDataJson } : null,
              );
            }),
            catchError(() => {
              this.saveStatus.set('error');
              this.snackBar.open('Failed to save diagram changes.', 'Dismiss', {
                duration: 4000,
              });
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    effect(() => {
      const modeUpdate = this.realtimeService.boardModeUpdate();
      if (modeUpdate) {
        this.board.update((b) =>
          b
            ? {
                ...b,
                mode: modeUpdate.mode,
                thinkModeConfigJson: modeUpdate.thinkModeConfigJson,
              }
            : null,
        );
        untracked(() => this.tickThinkModeTimer());
      }
    });

    effect(() => {
      const canvas = this.canvasComponent();
      const crdtData = this.crdtService.diagramData();
      if (this.hasSyncedInitialCrdt) {
        return;
      }
      if (canvas && crdtData.shapes.length > 0 && canvas.shapes().length === 0) {
        this.hasSyncedInitialCrdt = true;
        untracked(() => {
          canvas.applyExternalDiagramData(crdtData);
        });
      }
    });

    this.timerInterval = setInterval(() => {
      this.tickThinkModeTimer();
    }, 1000);

    this.destroyRef.onDestroy(() => {
      if (this.timerInterval) {
        clearInterval(this.timerInterval);
      }
      this.flushPendingSave();
      void this.realtimeService.stopConnection();
      this.crdtService.destroy();
    });
  }

  ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('id');
    if (id) {
      this.loadBoard(id);
    } else {
      this.errorMessage.set('No board ID provided.');
    }
  }

  toggleLiveCursors(): void {
    this.showLiveCursors.update((v) => !v);
  }

  handleCursorMove(point: CanvasPoint): void {
    void this.realtimeService.sendCursor(point.x, point.y);
  }

  private async initCollaboration(
    boardId: string,
    initialData?: CanvasDiagramData | null,
    crdtState?: string | null,
  ): Promise<void> {
    await this.crdtService.initBoard(boardId, initialData, crdtState);
    const syncInit = await this.realtimeService.startConnection(boardId);
    if (syncInit?.crdtState) {
      this.crdtService.applyRemoteUpdate(base64ToUint8Array(syncInit.crdtState));
    }
    const latest = this.crdtService.diagramData();
    if (syncInit?.crdtState || latest.shapes.length > 0 || latest.connections.length > 0) {
      this.isBoardEmpty.set(latest.shapes.length === 0);
      const canvas = this.canvasComponent();
      if (canvas) {
        canvas.applyExternalDiagramData(latest);
      }
    }
    this.hasSyncedInitialCrdt = true;
  }

  loadBoard(id: string): void {
    this.isLoading.set(true);
    this.errorMessage.set(null);
    this.hasSyncedInitialCrdt = false;

    this.boardService.getBoardById(id).subscribe({
      next: (b) => {
        try {
          localStorage.setItem(`board_cache_${id}`, JSON.stringify(b));
        } catch {
          // Ignore localStorage errors
        }
        this.board.set(b);
        this.tickThinkModeTimer();
        let parsed: CanvasDiagramData | null = null;
        if (b.canvasDataJson) {
          try {
            parsed = JSON.parse(b.canvasDataJson);
            this.isBoardEmpty.set(!parsed?.shapes || parsed.shapes.length === 0);
            if (parsed?.shapes && parsed.shapes.length > 0) {
              this.hasSyncedInitialCrdt = true;
            }
          } catch {
            this.isBoardEmpty.set(true);
          }
        } else {
          this.isBoardEmpty.set(true);
        }
        void this.initCollaboration(id, parsed, b.crdtState);
        this.isLoading.set(false);
      },
      error: (err) => {
        // Offline fallback: Check local storage cache if network fails
        const cached = localStorage.getItem(`board_cache_${id}`);
        if (cached) {
          try {
            const cachedBoard: BoardDetailDto = JSON.parse(cached);
            this.board.set(cachedBoard);
            this.tickThinkModeTimer();
            void this.initCollaboration(id, null, cachedBoard.crdtState);
            this.isLoading.set(false);
            return;
          } catch {
            // Ignore parse errors
          }
        }

        this.isLoading.set(false);
        this.errorMessage.set(
          err?.status === 403
            ? 'You do not have permission to view this board.'
            : err?.status === 404
              ? 'Board not found.'
              : 'Failed to load board details.',
        );
      },
    });
  }

  handleDiagramChange(data: CanvasDiagramData): void {
    const current = this.board();
    if (!current || current.userRole === BoardRole.Viewer) {
      return;
    }
    this.crdtService.applyLocalDiagramChange(data);
    this.pendingDiagramData = data;
    this.isBoardEmpty.set(data.shapes.length === 0);
    this.saveStatus.set('saving');
    this.saveTrigger$.next(data);
  }

  flushPendingSave(): void {
    if (!this.pendingDiagramData) {
      return;
    }
    const current = this.board();
    if (!current || current.userRole === BoardRole.Viewer) {
      return;
    }
    const token = this.authService.token();
    const payload = JSON.stringify({
      canvasDataJson: JSON.stringify(this.pendingDiagramData),
    });
    this.pendingDiagramData = null;
    void fetch(`/api/boards/${current.id}/canvas`, {
      method: 'PUT',
      headers: {
        'Content-Type': 'application/json',
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      body: payload,
      keepalive: true,
    }).catch(() => {
      // Ignored: Best effort flush on window unload or component teardown
    });
  }

  goBack(): void {
    this.router.navigate(['/dashboard']);
  }

  onLogout(): void {
    this.authService.logout();
  }

  openSettingsDialog(): void {
    const current = this.board();
    if (!current) {
      return;
    }

    const isOwner = current.userRole === BoardRole.Owner;
    const isAdmin = current.userRole === BoardRole.Admin;

    const dialogRef = this.dialog.open<
      BoardSettingsDialogComponent,
      BoardSettingsDialogData,
      BoardSettingsDialogResult
    >(BoardSettingsDialogComponent, {
      width: '520px',
      maxWidth: '95vw',
      data: {
        board: current,
        isOwner,
        isAdmin,
      },
    });

    dialogRef.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }

      if (result.action === 'deleted' || result.action === 'transferred') {
        this.router.navigate(['/dashboard']);
      } else if (result.action === 'updated') {
        this.board.set(result.board);
      }
    });
  }

  handleUndo(): void {
    this.canvasComponent()?.undo();
  }

  handleRedo(): void {
    this.canvasComponent()?.redo();
  }

  openRevisionHistoryDialog(): void {
    const current = this.board();
    if (!current) {
      return;
    }

    const dialogRef = this.dialog.open<
      RevisionHistoryDialogComponent,
      RevisionHistoryDialogData,
      RevisionHistoryDialogResult
    >(RevisionHistoryDialogComponent, {
      width: '640px',
      maxWidth: '95vw',
      maxHeight: '90dvh',
      data: {
        boardId: current.id,
        userRole: current.userRole,
      },
    });

    dialogRef.afterClosed().subscribe((result) => {
      if (result?.restoredBoard) {
        this.board.set(result.restoredBoard);
        if (result.restoredBoard.canvasDataJson) {
          try {
            const parsed = JSON.parse(result.restoredBoard.canvasDataJson);
            this.canvasComponent()?.applyExternalDiagramData(parsed);
          } catch {
            // Ignore parse errors
          }
        }
        if (result.restoredBoard.crdtState) {
          this.crdtService.applyRemoteUpdate(base64ToUint8Array(result.restoredBoard.crdtState));
        }
      }
    });
  }

  openExportDialog(): void {
    const current = this.board();
    if (!current) {
      return;
    }

    const canvas = this.canvasComponent();
    const shapes = canvas?.shapes() ?? [];
    const connections = canvas?.renderedConnections() ?? [];
    const frames = canvas?.frames() ?? [];
    const isDark = this.themeService.isDark();

    this.dialog.open<ExportDialogComponent, ExportDialogData, boolean>(ExportDialogComponent, {
      width: '560px',
      maxWidth: '95vw',
      maxHeight: '90dvh',
      autoFocus: 'dialog',
      data: {
        boardName: current.name,
        shapes,
        connections,
        frames,
        isDark,
      },
    });
  }

  openMembersDialog(): void {
    const current = this.board();
    const currentUser = this.authService.currentUser();
    if (!current) {
      return;
    }

    const dialogRef = this.dialog.open<
      BoardMembersDialogComponent,
      BoardMembersDialogData,
      boolean
    >(BoardMembersDialogComponent, {
      width: '560px',
      maxWidth: '95vw',
      data: {
        boardId: current.id,
        currentUserRole: current.userRole,
        currentUserId: currentUser?.id || '',
      },
    });

    dialogRef.afterClosed().subscribe((hasChanges) => {
      if (hasChanges) {
        this.loadBoard(current.id);
      }
    });
  }

  private tickThinkModeTimer(): void {
    const current = this.board();
    if (!current || current.mode !== BoardMode.ThinkMode) {
      this.timerSecondsRemaining.set(null);
      return;
    }
    const config = this.thinkModeConfig();
    if (!config?.timerEndsAt || this.isTimerPaused()) {
      return;
    }
    const diffMs = new Date(config.timerEndsAt).getTime() - Date.now();
    const remaining = Math.max(0, Math.ceil(diffMs / 1000));
    this.timerSecondsRemaining.set(remaining);

    if (remaining === 0 && config.isTimerRunning !== false) {
      if (canChangeBoardMode(current.userRole)) {
        this.handleTimerExpired();
      }
    }
  }

  private handleTimerExpired(): void {
    this.snackBar.open('⏰ Think Mode timer expired! Switched to normal board mode.', 'Close', {
      duration: 5000,
    });
    this.endThinkMode();
  }

  openThinkModeDialog(): void {
    const current = this.board();
    if (!current) {
      return;
    }
    const dialogRef = this.dialog.open<
      ThinkModeDialogComponent,
      ThinkModeDialogData,
      ThinkModeDialogResult
    >(ThinkModeDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      autoFocus: 'dialog',
      data: {
        boardId: current.id,
        isCurrentlyActive: current.mode === BoardMode.ThinkMode,
        currentConfig: this.thinkModeConfig(),
      },
    });

    dialogRef.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      if (result.action === 'start' || result.action === 'update') {
        const configJson = result.config ? JSON.stringify(result.config) : null;
        this.setBoardMode(BoardMode.ThinkMode, configJson);
      } else if (result.action === 'end') {
        this.endThinkMode();
      }
    });
  }

  endThinkMode(): void {
    this.setBoardMode(BoardMode.Normal, null);
    this.snackBar.open('Think Mode ended. Board returned to normal mode.', 'Close', {
      duration: 3000,
    });
  }

  setBoardMode(mode: BoardMode, configJson: string | null): void {
    const current = this.board();
    if (!current) {
      return;
    }
    this.board.update((b) => (b ? { ...b, mode, thinkModeConfigJson: configJson } : null));
    this.tickThinkModeTimer();
    void this.realtimeService.sendBoardModeUpdate(mode, configJson);

    const request: UpdateBoardRequest = {
      name: current.name,
      description: current.description,
      backgroundType: current.backgroundType,
      backgroundColor: current.backgroundColor,
      backgroundOpacity: current.backgroundOpacity,
      mode,
      thinkModeConfigJson: configJson,
    };
    this.boardService.updateBoard(current.id, request).subscribe();
  }

  toggleTimerPause(): void {
    const config = this.thinkModeConfig();
    if (!config) {
      return;
    }
    const isPaused = this.isTimerPaused();
    if (isPaused) {
      const remaining = this.timerSecondsRemaining() ?? config.timerSeconds ?? 300;
      const newEndsAt = new Date(Date.now() + remaining * 1000).toISOString();
      const updatedConfig: ThinkModeConfig = {
        ...config,
        timerEndsAt: newEndsAt,
        isTimerRunning: true,
      };
      this.isTimerPaused.set(false);
      this.setBoardMode(BoardMode.ThinkMode, JSON.stringify(updatedConfig));
    } else {
      const updatedConfig: ThinkModeConfig = {
        ...config,
        isTimerRunning: false,
      };
      this.isTimerPaused.set(true);
      this.setBoardMode(BoardMode.ThinkMode, JSON.stringify(updatedConfig));
    }
  }

  addTimeToTimer(seconds: number): void {
    const config = this.thinkModeConfig();
    if (!config) {
      return;
    }
    const currentEnd = config.timerEndsAt ? new Date(config.timerEndsAt).getTime() : Date.now();
    const baseTime = Math.max(Date.now(), currentEnd);
    const newEndsAt = new Date(baseTime + seconds * 1000).toISOString();
    const updatedConfig: ThinkModeConfig = {
      ...config,
      timerEndsAt: newEndsAt,
      timerSeconds: (config.timerSeconds ?? 0) + seconds,
      isTimerRunning: true,
    };
    this.isTimerPaused.set(false);
    this.setBoardMode(BoardMode.ThinkMode, JSON.stringify(updatedConfig));
  }

  toggleFacilitatorReveal(): void {
    this.facilitatorRevealNotes.update((v) => !v);
  }

  toggleFramesNavigator(): void {
    this.isFramesNavigatorOpen.update((open) => !open);
  }

  handleFrameSelect(frame: CanvasShape): void {
    this.activeFrameId.set(frame.id);
    this.canvasComponent()?.zoomToFrame(frame.id);
  }

  handleFrameAdd(preset: FramePreset): void {
    const newFrame = this.canvasComponent()?.createFrame(preset);
    if (newFrame) {
      this.activeFrameId.set(newFrame.id);
    }
  }

  handleFrameRename(event: { id: string; title: string }): void {
    this.canvasComponent()?.renameFrame(event.id, event.title);
  }

  handleFrameDelete(id: string): void {
    this.canvasComponent()?.deleteFrame(id);
    if (this.activeFrameId() === id) {
      this.activeFrameId.set(null);
    }
  }

  handleFrameReorder(event: { frameId: string; direction: 'up' | 'down' }): void {
    this.canvasComponent()?.reorderFrames(event.frameId, event.direction);
  }

  handlePresent(): void {
    const frames = this.framesList();
    if (frames.length > 0) {
      const targetId = this.activeFrameId() || frames[0].id;
      this.canvasComponent()?.zoomToFrame(targetId);
      if (!this.fullscreenService.isFullscreen()) {
        this.fullscreenService.toggleFullscreen();
      }
    }
  }
}

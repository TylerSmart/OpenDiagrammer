import {
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  computed,
  effect,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatBadgeModule } from '@angular/material/badge';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatChipsModule } from '@angular/material/chips';
import { MatRippleModule } from '@angular/material/core';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router } from '@angular/router';
import { Subject, of } from 'rxjs';
import { catchError, debounceTime, switchMap, tap } from 'rxjs/operators';
import { APP_NAME } from '../../../app.branding';
import {
  BoardBackgroundType,
  BoardCommentDto,
  BoardDetailDto,
  BoardMode,
  BoardRole,
  ThinkModeConfig,
  ThinkModePhase,
  UpdateBoardRequest,
  UpdateCanvasDataRequest,
  UserPresenceDto,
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
import { NotificationBellComponent } from '../../notifications/notification-bell/notification-bell.component';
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
import { parseAndValidateBoardSnapshotJson } from '../canvas/canvas-export.service';
import { CanvasDiagramData, CanvasPoint, CanvasTransform } from '../canvas/canvas.models';
import {
  CanvasShape,
  FramePreset,
  isSafeExternalUrl,
  normalizeHtmlToText,
} from '../canvas/shape.models';
import { ExportDialogComponent, ExportDialogData } from '../export-dialog/export-dialog.component';
import { FramesNavigatorComponent } from '../frames-navigator/frames-navigator.component';
import {
  ImportDiagramDialogComponent,
  ImportDiagramDialogData,
  ImportDiagramDialogResult,
  ImportDiagramTab,
} from '../import-diagram-dialog/import-diagram-dialog.component';
import { MermaidDrawerComponent } from '../mermaid-drawer/mermaid-drawer.component';
import { CommentThreadPopoverComponent } from '../comment-thread-popover/comment-thread-popover.component';
import {
  ShapeLinkDialogComponent,
  ShapeLinkDialogData,
  ShapeLinkDialogResult,
} from '../shape-link-dialog/shape-link-dialog.component';
import {
  RevisionHistoryDialogComponent,
  RevisionHistoryDialogData,
  RevisionHistoryDialogResult,
} from '../revision-history-dialog/revision-history-dialog.component';
import { KeyboardShortcutsDialogComponent } from '../shortcuts-dialog/keyboard-shortcuts-dialog.component';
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
    MatBadgeModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatChipsModule,
    MatDividerModule,
    MatIconModule,
    MatMenuModule,
    MatRippleModule,
    MatSidenavModule,
    MatToolbarModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    CanvasComponent,
    FramesNavigatorComponent,
    MermaidDrawerComponent,
    CommentThreadPopoverComponent,
    NotificationBellComponent,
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
  private readonly jsonImportInput = viewChild<ElementRef<HTMLInputElement>>('jsonImportInput');
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);
  private readonly saveTrigger$ = new Subject<{ data: CanvasDiagramData; seq: number }>();
  private saveSequence = 0;
  private pendingDiagramData: CanvasDiagramData | null = null;
  private hasSyncedInitialCrdt = false;
  private loadedBoardId: string | null = null;

  protected readonly board = signal<BoardDetailDto | null>(null);
  protected readonly initialCanvasData = signal<string | null>(null);
  protected readonly isLoading = signal<boolean>(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly isBoardEmpty = signal<boolean>(true);
  protected readonly saveStatus = signal<'saved' | 'saving' | 'offline' | 'error'>('saved');

  protected readonly showLiveCursors = signal<boolean>(true);
  protected readonly isFramesNavigatorOpen = signal<boolean>(false);
  protected readonly isMermaidDrawerOpen = signal<boolean>(false);
  protected readonly mermaidDrawerInitialCode = signal<string | null>(null);
  protected readonly mermaidDrawerInitialError = signal<string | null>(null);
  protected readonly diagramRevision = signal<number>(0);
  protected readonly pendingTargetFrameId = signal<string | null>(null);
  protected readonly activeFrameId = signal<string | null>(null);
  protected readonly comments = signal<BoardCommentDto[]>([]);
  protected readonly showResolvedComments = signal<boolean>(false);
  protected readonly activeCommentThreadId = signal<string | null>(null);
  protected readonly draftCommentPoint = signal<{
    worldX: number;
    worldY: number;
    shapeId?: string;
  } | null>(null);
  protected readonly isSubmittingComment = signal<boolean>(false);
  protected readonly pendingTargetCommentId = signal<string | null>(null);
  protected readonly openCommentCount = computed<number>(
    () => this.comments().filter((c) => !c.parentCommentId && !c.isResolved).length,
  );
  protected readonly activeCommentRoot = computed<BoardCommentDto | null>(() => {
    const id = this.activeCommentThreadId();
    if (!id) {
      return null;
    }
    return this.comments().find((c) => c.id === id && !c.parentCommentId) ?? null;
  });
  protected readonly activeCommentReplies = computed<BoardCommentDto[]>(() => {
    const id = this.activeCommentThreadId();
    if (!id) {
      return [];
    }
    return this.comments().filter((c) => c.parentCommentId === id);
  });
  protected readonly isPresenting = signal<boolean>(false);
  protected readonly presentationFrameIndex = signal<number>(0);
  protected readonly framesList = computed<CanvasShape[]>(
    () => this.canvasComponent()?.frames() ?? [],
  );
  protected readonly activePresentationFrame = computed<CanvasShape | null>(() => {
    const frames = this.framesList();
    if (frames.length === 0) {
      return null;
    }
    const idx = Math.min(Math.max(0, this.presentationFrameIndex()), frames.length - 1);
    return frames[idx];
  });
  protected readonly activePresences = computed(() => this.realtimeService.presences());
  protected readonly maxVisiblePresenceAvatars = 4;
  protected readonly otherPresences = computed<UserPresenceDto[]>(() => {
    const myId = this.authService.currentUser()?.id;
    return this.activePresences().filter((p) => p.userId !== myId);
  });
  protected readonly visiblePresences = computed<UserPresenceDto[]>(() =>
    this.activePresences().slice(0, this.maxVisiblePresenceAvatars),
  );
  protected readonly overflowPresences = computed<UserPresenceDto[]>(() =>
    this.activePresences().slice(this.maxVisiblePresenceAvatars),
  );
  protected readonly followingUserId = signal<string | null>(null);
  protected readonly followingUser = computed<UserPresenceDto | null>(() => {
    const targetId = this.followingUserId();
    if (!targetId) {
      return null;
    }
    return this.activePresences().find((u) => u.userId === targetId) ?? null;
  });
  protected readonly canDuplicateBoard = computed<boolean>(() =>
    typeof this.authService.hasRole === 'function'
      ? this.authService.hasRole('User', 'Admin')
      : true,
  );
  private lastViewportSendAt = 0;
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

  protected readonly canEditCanvas = computed<boolean>(() => {
    const current = this.board();
    if (!current) {
      return false;
    }
    if (current.userRole !== BoardRole.Viewer) {
      return true;
    }
    return (
      current.mode === BoardMode.ThinkMode && Boolean(this.thinkModeConfig()?.viewerParticipation)
    );
  });

  protected readonly facilitatorRevealNotes = computed<boolean>(() =>
    Boolean(this.thinkModeConfig()?.facilitatorReveal),
  );
  protected readonly isTimerPaused = computed<boolean>(
    () => this.thinkModeConfig()?.isTimerRunning === false,
  );
  protected readonly thinkModePhase = computed<ThinkModePhase>(
    () => this.thinkModeConfig()?.phase ?? 'ideate',
  );
  protected readonly thinkModePhases: readonly { id: ThinkModePhase; label: string }[] = [
    { id: 'ideate', label: 'Ideate' },
    { id: 'cluster', label: 'Cluster' },
    { id: 'vote', label: 'Vote' },
    { id: 'discuss', label: 'Discuss' },
  ];
  protected readonly isSynthesizing = signal<boolean>(false);
  protected readonly votesPerUser = computed<number>(
    () => this.canvasComponent()?.votesPerUser() ?? this.thinkModeConfig()?.votesPerUser ?? 5,
  );
  protected readonly remainingVotes = computed<number>(
    () => this.canvasComponent()?.remainingVotes() ?? this.votesPerUser(),
  );
  protected readonly votedLeaderboard = computed(() =>
    (this.canvasComponent()?.votedStickiesLeaderboard() ?? []).slice(0, 3),
  );
  protected readonly timerSecondsRemaining = signal<number | null>(null);
  private timerInterval: ReturnType<typeof setInterval> | null = null;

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
      return;
    }

    if (this.isPresenting()) {
      if (event.key === 'ArrowRight' || event.key === 'PageDown' || event.key === ' ') {
        event.preventDefault();
        this.stepPresentation(1);
        return;
      }
      if (event.key === 'ArrowLeft' || event.key === 'PageUp') {
        event.preventDefault();
        this.stepPresentation(-1);
        return;
      }
      if (event.key === 'Home') {
        event.preventDefault();
        this.jumpToPresentationFrame(0);
        return;
      }
      if (event.key === 'End') {
        event.preventDefault();
        this.jumpToPresentationFrame(this.framesList().length - 1);
        return;
      }
      if (event.key === 'Escape') {
        event.preventDefault();
        this.exitPresentation();
        return;
      }
      return;
    }

    if ((event.ctrlKey || event.metaKey) && !event.altKey && event.key.toLowerCase() === 'f') {
      event.preventDefault();
      this.canvasComponent()?.openFindBar();
      return;
    }

    const target = event.target as HTMLElement | null;
    const isEditable =
      target instanceof HTMLInputElement ||
      target instanceof HTMLTextAreaElement ||
      Boolean(target?.isContentEditable) ||
      Boolean(target?.closest('input, textarea, [contenteditable="true"]'));

    if (!isEditable && !event.ctrlKey && !event.metaKey && !event.altKey && event.key === '?') {
      event.preventDefault();
      this.openShortcutsDialog();
    }
  }

  openShortcutsDialog(): void {
    const existing = this.dialog.openDialogs?.find(
      (d) => d.componentInstance instanceof KeyboardShortcutsDialogComponent,
    );
    if (existing) {
      existing.close();
      return;
    }

    this.dialog.open(KeyboardShortcutsDialogComponent, {
      width: '680px',
      maxWidth: '95vw',
      maxHeight: '90dvh',
      autoFocus: false,
    });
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
        this.diagramRevision.update((v) => v + 1);
      });

    this.crdtService.historyDiagramData$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((data) => {
        const canvas = this.canvasComponent();
        if (canvas) {
          canvas.applyExternalDiagramData(data);
        }
        this.isBoardEmpty.set(data.shapes.length === 0);
        this.diagramRevision.update((v) => v + 1);
        if (this.canEditCanvas()) {
          this.pendingDiagramData = data;
          this.saveStatus.set('saving');
          this.saveTrigger$.next({ data, seq: ++this.saveSequence });
        }
      });

    this.networkStatusService.online$?.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      void this.syncAfterReconnect();
    });

    this.authService.backendRecovered$?.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      void this.syncAfterReconnect();
    });

    this.realtimeService.commentCreated$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((comment) => {
        if (comment.boardId === this.board()?.id) {
          this.upsertComment(comment);
        }
      });

    this.realtimeService.commentUpdated$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((comment) => {
        if (comment.boardId === this.board()?.id) {
          this.upsertComment(comment);
        }
      });

    this.realtimeService.commentDeleted$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(({ boardId, commentId }) => {
        if (boardId === this.board()?.id) {
          this.removeCommentLocally(commentId);
        }
      });

    effect(() => {
      const targetId = this.followingUserId();
      if (!targetId) {
        return;
      }
      const presences = this.activePresences();
      if (!presences.some((u) => u.userId === targetId)) {
        this.followingUserId.set(null);
        return;
      }
      const viewports = this.realtimeService.otherUsersViewports?.();
      const vp = viewports?.[targetId];
      if (vp) {
        untracked(() => this.canvasComponent()?.setViewportTransform(vp.panX, vp.panY, vp.zoom));
      }
    });

    this.saveTrigger$
      .pipe(
        debounceTime(500),
        switchMap(({ data: diagramData, seq }) => {
          const current = this.board();
          if (!current || !this.canEditCanvas()) {
            return of(null);
          }
          if (!this.networkStatusService.isOnline()) {
            this.saveStatus.set('offline');
            this.realtimeService.markPendingOfflineSync?.();
            return of(null);
          }
          const request: UpdateCanvasDataRequest = {
            canvasDataJson: JSON.stringify(diagramData),
          };
          return this.boardService.updateCanvasData(current.id, request).pipe(
            tap(() => {
              if (seq === this.saveSequence) {
                this.saveStatus.set('saved');
                this.pendingDiagramData = null;
              }
              this.board.update((b) =>
                b ? { ...b, canvasDataJson: request.canvasDataJson } : null,
              );
            }),
            catchError((err) => {
              if (!this.networkStatusService.isOnline() || err?.status === 0) {
                this.saveStatus.set('offline');
                this.realtimeService.markPendingOfflineSync?.();
                return of(null);
              }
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
          this.tryFocusPendingFrame();
        });
      } else if (canvas && this.pendingTargetFrameId() && canvas.frames().length > 0) {
        untracked(() => {
          this.tryFocusPendingFrame();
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
    const initialFrame = this.route.snapshot?.queryParamMap?.get('frame') ?? null;
    if (initialFrame) {
      this.pendingTargetFrameId.set(initialFrame);
    }
    const initialComment = this.route.snapshot?.queryParamMap?.get('comment') ?? null;
    if (initialComment) {
      this.pendingTargetCommentId.set(initialComment);
    }

    if (this.route.queryParamMap) {
      this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((qp) => {
        const frameId = qp.get('frame');
        if (frameId) {
          this.pendingTargetFrameId.set(frameId);
          this.tryFocusPendingFrame();
        }
        const commentId = qp.get('comment');
        if (commentId) {
          this.pendingTargetCommentId.set(commentId);
          this.tryFocusPendingComment();
        }
      });
    }

    if (this.route.paramMap) {
      this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((pm) => {
        const id = pm.get('id');
        if (!id) {
          this.errorMessage.set('No board ID provided.');
          return;
        }
        if (id === this.loadedBoardId) {
          this.tryFocusPendingFrame();
          return;
        }
        if (this.loadedBoardId !== null) {
          this.flushPendingSave();
          void this.realtimeService.stopConnection();
          this.isMermaidDrawerOpen.set(false);
          this.mermaidDrawerInitialCode.set(null);
          this.mermaidDrawerInitialError.set(null);
          this.isFramesNavigatorOpen.set(false);
          this.isPresenting.set(false);
        }
        this.loadedBoardId = id;
        this.loadBoard(id);
      });
      return;
    }

    const id = this.route.snapshot.paramMap.get('id');
    if (id) {
      this.loadedBoardId = id;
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

  private loadComments(boardId: string): void {
    if (typeof this.boardService.getComments !== 'function') {
      return;
    }
    this.boardService.getComments(boardId).subscribe({
      next: (list) => {
        this.comments.set(list);
        this.tryFocusPendingComment();
      },
      error: () => {
        // Non-blocking comments load failure
      },
    });
  }

  private upsertComment(incoming: BoardCommentDto): void {
    this.comments.update((list) => {
      const idx = list.findIndex((c) => c.id === incoming.id);
      if (idx >= 0) {
        const copy = [...list];
        copy[idx] = incoming;
        return copy;
      }
      return [...list, incoming];
    });
  }

  private removeCommentLocally(commentId: string): void {
    this.comments.update((list) =>
      list.filter((c) => c.id !== commentId && c.parentCommentId !== commentId),
    );
    if (this.activeCommentThreadId() === commentId) {
      this.activeCommentThreadId.set(null);
    }
  }

  private tryFocusPendingComment(): void {
    const targetId = this.pendingTargetCommentId();
    if (!targetId) {
      return;
    }
    const target = this.comments().find((c) => c.id === targetId);
    if (!target) {
      return;
    }
    const rootId = target.parentCommentId ?? target.id;
    const root = this.comments().find((c) => c.id === rootId) ?? target;
    if (root.isResolved) {
      this.showResolvedComments.set(true);
    }
    this.draftCommentPoint.set(null);
    this.activeCommentThreadId.set(root.id);
    this.canvasComponent()?.panToWorldCenter({ x: root.worldX, y: root.worldY });
    this.pendingTargetCommentId.set(null);
  }

  activateCommentTool(): void {
    this.canvasComponent()?.setActiveTool('comment');
  }

  toggleShowResolvedComments(): void {
    this.showResolvedComments.update((v) => !v);
  }

  handleCommentPinPlace(point: { worldX: number; worldY: number; shapeId?: string }): void {
    this.activeCommentThreadId.set(null);
    this.draftCommentPoint.set(point);
  }

  handleCommentPinSelect(comment: BoardCommentDto): void {
    this.draftCommentPoint.set(null);
    this.activeCommentThreadId.set(comment.parentCommentId ?? comment.id);
  }

  closeCommentPopover(): void {
    this.draftCommentPoint.set(null);
    this.activeCommentThreadId.set(null);
  }

  handleCommentSubmit(event: { body: string; parentCommentId?: string }): void {
    const current = this.board();
    if (!current || this.isSubmittingComment()) {
      return;
    }
    const draft = this.draftCommentPoint();
    this.isSubmittingComment.set(true);
    this.boardService
      .createComment(current.id, {
        body: event.body,
        worldX: draft?.worldX ?? 0,
        worldY: draft?.worldY ?? 0,
        parentCommentId: event.parentCommentId ?? null,
        shapeId: draft?.shapeId ?? null,
      })
      .subscribe({
        next: (created) => {
          this.isSubmittingComment.set(false);
          this.upsertComment(created);
          this.draftCommentPoint.set(null);
          this.activeCommentThreadId.set(created.parentCommentId ?? created.id);
        },
        error: (err) => {
          this.isSubmittingComment.set(false);
          this.snackBar.open(err?.error?.detail || 'Failed to post comment.', 'Close', {
            duration: 3500,
          });
        },
      });
  }

  handleCommentResolve(event: { commentId: string; isResolved: boolean }): void {
    const current = this.board();
    if (!current) {
      return;
    }
    this.boardService.resolveComment(current.id, event.commentId, event.isResolved).subscribe({
      next: (updated) => {
        this.upsertComment(updated);
        if (updated.isResolved && !this.showResolvedComments()) {
          this.activeCommentThreadId.set(null);
        }
      },
      error: (err) => {
        this.snackBar.open(err?.error?.detail || 'Failed to update comment status.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  handleCommentDelete(commentId: string): void {
    const current = this.board();
    if (!current) {
      return;
    }
    this.boardService.deleteComment(current.id, commentId).subscribe({
      next: () => {
        this.removeCommentLocally(commentId);
      },
      error: (err) => {
        this.snackBar.open(err?.error?.detail || 'Failed to delete comment.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  handlePresenceChange(event: { isTyping: boolean; activeSelectionId: string | null }): void {
    void this.realtimeService.updatePresence?.(event.isTyping, event.activeSelectionId);
  }

  handleCanvasTransformChange(transform: CanvasTransform): void {
    if (this.otherPresences().length === 0 || this.followingUserId() !== null) {
      return;
    }
    const now = Date.now();
    if (now - this.lastViewportSendAt < 100) {
      return;
    }
    this.lastViewportSendAt = now;
    void this.realtimeService.sendViewport?.(transform.panX, transform.panY, transform.zoom);
  }

  toggleFollowUser(user: UserPresenceDto): void {
    const myId = this.authService.currentUser()?.id;
    if (user.userId === myId) {
      return;
    }
    if (this.followingUserId() === user.userId) {
      this.followingUserId.set(null);
      return;
    }
    this.followingUserId.set(user.userId);
    const vp = this.realtimeService.otherUsersViewports?.()?.[user.userId];
    if (vp) {
      this.canvasComponent()?.setViewportTransform(vp.panX, vp.panY, vp.zoom);
    }
  }

  stopFollowing(): void {
    if (this.followingUserId() !== null) {
      this.followingUserId.set(null);
    }
  }

  duplicateCurrentBoard(): void {
    const current = this.board();
    if (!current || !this.canDuplicateBoard()) {
      return;
    }
    this.boardService.duplicateBoard(current.id).subscribe({
      next: (copy) => {
        this.snackBar.open(`Duplicated board as "${copy.name}".`, 'Close', { duration: 3000 });
        void this.router.navigate(['/board', copy.id]);
      },
      error: (err) => {
        this.snackBar.open(err?.error?.detail || 'Failed to duplicate board.', 'Close', {
          duration: 4000,
        });
      },
    });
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
    this.tryFocusPendingFrame();
  }

  private tryFocusPendingFrame(): void {
    const targetFrameId = this.pendingTargetFrameId();
    const canvas = this.canvasComponent();
    if (!targetFrameId || !canvas) {
      return;
    }
    const matching = canvas.frames().find((f) => f.id === targetFrameId);
    if (matching) {
      this.activeFrameId.set(targetFrameId);
      canvas.zoomToFrame(targetFrameId);
      this.pendingTargetFrameId.set(null);
    }
  }

  private async syncAfterReconnect(): Promise<void> {
    const current = this.board();
    if (!current) {
      return;
    }
    const forceCrdtSync = this.canEditCanvas() && this.pendingDiagramData !== null;
    await this.realtimeService.reconnectIfNeeded?.(current.id, forceCrdtSync);
    if (this.pendingDiagramData && this.canEditCanvas()) {
      this.saveStatus.set('saving');
      this.saveTrigger$.next({ data: this.pendingDiagramData, seq: ++this.saveSequence });
    }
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
        this.initialCanvasData.set(b.canvasDataJson);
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
        this.loadComments(id);
        this.isLoading.set(false);
      },
      error: (err) => {
        // Offline fallback: Check local storage cache if network fails
        const cached = localStorage.getItem(`board_cache_${id}`);
        if (cached) {
          try {
            const cachedBoard: BoardDetailDto = JSON.parse(cached);
            this.board.set(cachedBoard);
            this.initialCanvasData.set(cachedBoard.canvasDataJson);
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
    if (!current || !this.canEditCanvas()) {
      return;
    }
    this.crdtService.applyLocalDiagramChange(data);
    this.pendingDiagramData = data;
    this.isBoardEmpty.set(data.shapes.length === 0);
    this.diagramRevision.update((v) => v + 1);
    if (!this.networkStatusService.isOnline()) {
      this.saveStatus.set('offline');
      this.realtimeService.markPendingOfflineSync?.();
      return;
    }
    this.saveStatus.set('saving');
    this.saveTrigger$.next({ data, seq: ++this.saveSequence });
  }

  flushPendingSave(): void {
    if (!this.pendingDiagramData) {
      return;
    }
    const current = this.board();
    if (!current || !this.canEditCanvas()) {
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
    if (!this.canEditCanvas()) {
      return;
    }
    this.crdtService.undo();
  }

  handleRedo(): void {
    if (!this.canEditCanvas()) {
      return;
    }
    this.crdtService.redo();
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
      if (result?.createdBoard) {
        this.snackBar.open(`Created "${result.createdBoard.name}" from snapshot.`, 'Close', {
          duration: 3000,
        });
        void this.router.navigate(['/board', result.createdBoard.id]);
        return;
      }
      if (result?.restoredBoard) {
        this.board.set(result.restoredBoard);
        this.pendingDiagramData = null;
        this.saveStatus.set('saved');
        if (result.restoredBoard.canvasDataJson) {
          try {
            const parsed = JSON.parse(result.restoredBoard.canvasDataJson);
            this.isBoardEmpty.set(!parsed?.shapes || parsed.shapes.length === 0);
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
    const rawConnections = canvas?.connections() ?? [];
    const frames = canvas?.frames() ?? [];
    const selectedShapeIds = Array.from(canvas?.selectedShapeIds() ?? []);
    const selectedConnectionIds = Array.from(canvas?.selectedConnectionIds() ?? []);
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
        rawConnections,
        frames,
        selectedShapeIds,
        selectedConnectionIds,
        isDark,
      },
    });
  }

  openJsonImportPicker(): void {
    if (!this.canEditCanvas()) {
      return;
    }
    this.jsonImportInput()?.nativeElement.click();
  }

  openFindOnCanvas(): void {
    this.canvasComponent()?.openFindBar();
  }

  toggleMermaidDrawer(): void {
    const next = !this.isMermaidDrawerOpen();
    this.isMermaidDrawerOpen.set(next);
    if (next) {
      this.isFramesNavigatorOpen.set(false);
    } else {
      this.mermaidDrawerInitialCode.set(null);
      this.mermaidDrawerInitialError.set(null);
    }
  }

  closeMermaidDrawer(): void {
    this.isMermaidDrawerOpen.set(false);
    this.mermaidDrawerInitialCode.set(null);
    this.mermaidDrawerInitialError.set(null);
  }

  openImportDiagramDialog(initialTab: ImportDiagramTab = 'mermaid'): void {
    const current = this.board();
    if (!current || !this.canEditCanvas()) {
      return;
    }

    const dialogRef = this.dialog.open<
      ImportDiagramDialogComponent,
      ImportDiagramDialogData,
      ImportDiagramDialogResult
    >(ImportDiagramDialogComponent, {
      width: '720px',
      maxWidth: '95vw',
      data: { boardId: current.id, initialTab },
    });

    dialogRef.afterClosed().subscribe((outcome) => {
      if (!outcome) {
        return;
      }
      const label =
        outcome.source === 'sql-erd'
          ? 'SQL ERD'
          : outcome.source === 'architecture'
            ? 'architecture diagram'
            : 'Mermaid diagram';
      this.syncCanvasAfterServerImport(
        current.id,
        `Imported ${label} (${outcome.result.totalShapes} shapes, ${outcome.result.totalConnections} connections).`,
      );
    });
  }

  handleMermaidDrawerApplied(): void {
    const current = this.board();
    if (!current) {
      return;
    }
    this.mermaidDrawerInitialCode.set(null);
    this.mermaidDrawerInitialError.set(null);
    this.syncCanvasAfterServerImport(current.id, 'Applied Mermaid diagram to canvas.');
  }

  handleMermaidPasted(mermaidCode: string): void {
    const current = this.board();
    if (!current || !this.canEditCanvas()) {
      return;
    }
    this.boardService.importMermaid(current.id, { mermaidCode, replaceExisting: false }).subscribe({
      next: () => {
        this.syncCanvasAfterServerImport(
          current.id,
          'Imported Mermaid diagram from clipboard.',
          'View Code',
          () => {
            this.mermaidDrawerInitialCode.set(null);
            this.mermaidDrawerInitialError.set(null);
            this.isFramesNavigatorOpen.set(false);
            this.isMermaidDrawerOpen.set(true);
          },
        );
      },
      error: (err) => {
        this.mermaidDrawerInitialCode.set(mermaidCode);
        this.mermaidDrawerInitialError.set(
          err?.error?.detail || 'Could not parse pasted Mermaid syntax.',
        );
        this.isFramesNavigatorOpen.set(false);
        this.isMermaidDrawerOpen.set(true);
      },
    });
  }

  private syncCanvasAfterServerImport(
    boardId: string,
    message: string,
    actionLabel = 'Close',
    onAction?: () => void,
  ): void {
    this.boardService.getBoardById(boardId).subscribe({
      next: (fresh) => {
        if (fresh.crdtState) {
          this.crdtService.applyRemoteUpdate(base64ToUint8Array(fresh.crdtState));
        } else if (fresh.canvasDataJson) {
          try {
            const parsed = JSON.parse(fresh.canvasDataJson) as CanvasDiagramData;
            this.crdtService.applyLocalDiagramChange(parsed);
          } catch {
            // Ignore fallback parse error
          }
        }
        const latest = this.crdtService.diagramData();
        const canvas = this.canvasComponent();
        if (canvas) {
          canvas.applyExternalDiagramData(latest);
          setTimeout(() => canvas.zoomToFitAll(), 50);
        }
        this.board.set(fresh);
        this.isBoardEmpty.set(latest.shapes.length === 0);
        this.diagramRevision.update((v) => v + 1);
        const ref = this.snackBar.open(message, actionLabel, { duration: 4000 });
        if (onAction && ref?.onAction) {
          ref.onAction().subscribe(() => onAction());
        }
      },
      error: () => {
        this.snackBar.open('Imported diagram, but failed to refresh canvas.', 'Close', {
          duration: 4000,
        });
      },
    });
  }

  handleEditShapeLink(shape: CanvasShape): void {
    const current = this.board();
    if (!current || !this.canEditCanvas()) {
      return;
    }
    const frames = this.framesList().map((f) => ({
      id: f.id,
      title: normalizeHtmlToText(f.text || f.id).trim() || f.id,
    }));

    const dialogRef = this.dialog.open<
      ShapeLinkDialogComponent,
      ShapeLinkDialogData,
      ShapeLinkDialogResult
    >(ShapeLinkDialogComponent, {
      width: '500px',
      maxWidth: '95vw',
      data: {
        currentBoardId: current.id,
        shapeLabel: normalizeHtmlToText(shape.text || shape.type).trim(),
        frames,
        linkBoardId: shape.linkBoardId,
        linkFrameId: shape.linkFrameId,
        externalUrl: shape.externalUrl,
      },
    });

    dialogRef.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      this.canvasComponent()?.updateShapeLink(shape.id, result);
      this.snackBar.open(
        result.linkBoardId || result.linkFrameId || result.externalUrl
          ? 'Shape link updated.'
          : 'Shape link cleared.',
        'Close',
        { duration: 2500 },
      );
    });
  }

  handleShapeLinkClick(shape: CanvasShape): void {
    const current = this.board();
    if (!current) {
      return;
    }

    if (shape.linkBoardId) {
      if (shape.linkBoardId === current.id) {
        if (shape.linkFrameId) {
          const found = this.framesList().some((f) => f.id === shape.linkFrameId);
          if (found) {
            this.activeFrameId.set(shape.linkFrameId);
            this.canvasComponent()?.zoomToFrame(shape.linkFrameId);
          } else {
            this.snackBar.open('Linked frame not found on this board.', 'Close', {
              duration: 3000,
            });
          }
        } else {
          this.snackBar.open('Already viewing linked board.', 'Close', { duration: 2500 });
        }
        return;
      }

      void this.router.navigate(['/board', shape.linkBoardId], {
        queryParams: shape.linkFrameId ? { frame: shape.linkFrameId } : undefined,
      });
      return;
    }

    if (shape.linkFrameId) {
      const found = this.framesList().some((f) => f.id === shape.linkFrameId);
      if (found) {
        this.activeFrameId.set(shape.linkFrameId);
        this.canvasComponent()?.zoomToFrame(shape.linkFrameId);
      } else {
        this.snackBar.open('Linked frame not found on this board.', 'Close', { duration: 3000 });
      }
      return;
    }

    if (shape.externalUrl && isSafeExternalUrl(shape.externalUrl)) {
      window.open(shape.externalUrl, '_blank', 'noopener,noreferrer');
    }
  }

  async handleJsonImportSelected(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement | null;
    const file = input?.files?.[0];
    if (!file) {
      return;
    }

    try {
      if (!this.canEditCanvas()) {
        return;
      }
      if (file.size > 10 * 1024 * 1024) {
        throw new Error('Snapshot file exceeds 10 MB limit.');
      }
      const rawText = await file.text();
      const parsed = parseAndValidateBoardSnapshotJson(rawText);
      const summary = this.canvasComponent()?.importDiagramSnapshot(parsed);
      this.snackBar.open(
        `Imported ${summary?.shapesImported ?? parsed.shapes.length} shapes and ${summary?.connectionsImported ?? parsed.connections.length} connections.`,
        'Close',
        { duration: 3500 },
      );
    } catch (err) {
      this.snackBar.open(
        `JSON import failed: ${err instanceof Error ? err.message : 'Invalid snapshot file'}`,
        'Close',
        { duration: 5000 },
      );
    } finally {
      if (input) {
        input.value = '';
      }
    }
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
        boardName: current.name,
        frames: this.framesList().map((f) => ({
          id: f.id,
          title: normalizeHtmlToText(f.text || f.id).trim() || f.id,
        })),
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
    if (!config) {
      this.timerSecondsRemaining.set(null);
      return;
    }
    if (config.isTimerRunning === false) {
      if (typeof config.pausedRemainingSeconds === 'number') {
        this.timerSecondsRemaining.set(Math.max(0, Math.round(config.pausedRemainingSeconds)));
      }
      return;
    }
    if (!config.timerEndsAt) {
      this.timerSecondsRemaining.set(null);
      return;
    }
    const diffMs = new Date(config.timerEndsAt).getTime() - Date.now();
    const remaining = Math.max(0, Math.ceil(diffMs / 1000));
    this.timerSecondsRemaining.set(remaining);

    if (remaining === 0) {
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
    const current = this.board();
    if (current && current.mode === BoardMode.ThinkMode) {
      this.boardService
        .createRevision?.(current.id, {
          title: 'Think Mode Checkpoint',
          description: 'Automatic checkpoint saved when ending Think Mode',
        })
        ?.subscribe({
          error: () => {
            // Non-blocking checkpoint save
          },
        });
    }
    this.setBoardMode(BoardMode.Normal, null);
    this.snackBar.open('Think Mode ended. Board returned to normal mode.', 'Close', {
      duration: 3000,
    });
  }

  setThinkModePhase(phase: ThinkModePhase): void {
    const current = this.board();
    if (!current || !canChangeBoardMode(current.userRole)) {
      return;
    }
    const existing = this.thinkModeConfig() ?? {};
    const nextConfig: ThinkModeConfig = {
      ...existing,
      phase,
      facilitatorReveal: phase !== 'ideate' ? true : existing.facilitatorReveal,
    };
    this.setBoardMode(BoardMode.ThinkMode, JSON.stringify(nextConfig));
  }

  handleSynthesizeThinkMode(): void {
    const current = this.board();
    if (!current || !canChangeBoardMode(current.userRole) || this.isSynthesizing()) {
      return;
    }
    this.isSynthesizing.set(true);
    this.boardService.synthesizeThinkMode(current.id, { applyClusterColors: true }).subscribe({
      next: (result) => {
        this.isSynthesizing.set(false);
        this.syncCanvasAfterServerImport(
          current.id,
          `Clustered ${result.stickyNotesClustered} notes into ${result.clustersCreated} themes.`,
        );
      },
      error: (err) => {
        this.isSynthesizing.set(false);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to cluster sticky notes.',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  focusLeaderboardShape(shapeId: string): void {
    this.canvasComponent()?.focusShapeById(shapeId);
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
    const isPaused = config.isTimerRunning === false;
    if (isPaused) {
      const remaining =
        config.pausedRemainingSeconds ?? this.timerSecondsRemaining() ?? config.timerSeconds ?? 300;
      const newEndsAt = new Date(Date.now() + remaining * 1000).toISOString();
      const updatedConfig: ThinkModeConfig = {
        ...config,
        timerEndsAt: newEndsAt,
        isTimerRunning: true,
        pausedRemainingSeconds: null,
      };
      this.setBoardMode(BoardMode.ThinkMode, JSON.stringify(updatedConfig));
    } else {
      const remaining = config.timerEndsAt
        ? Math.max(0, Math.ceil((new Date(config.timerEndsAt).getTime() - Date.now()) / 1000))
        : (this.timerSecondsRemaining() ?? config.timerSeconds ?? 0);
      const updatedConfig: ThinkModeConfig = {
        ...config,
        isTimerRunning: false,
        pausedRemainingSeconds: remaining,
      };
      this.setBoardMode(BoardMode.ThinkMode, JSON.stringify(updatedConfig));
    }
  }

  addTimeToTimer(seconds: number): void {
    const config = this.thinkModeConfig();
    if (!config) {
      return;
    }
    let newEndsAt: string;
    if (config.isTimerRunning === false) {
      const baseRemaining =
        config.pausedRemainingSeconds ?? this.timerSecondsRemaining() ?? config.timerSeconds ?? 0;
      newEndsAt = new Date(Date.now() + (baseRemaining + seconds) * 1000).toISOString();
    } else {
      const currentEnd = config.timerEndsAt ? new Date(config.timerEndsAt).getTime() : Date.now();
      const baseTime = Math.max(Date.now(), currentEnd);
      newEndsAt = new Date(baseTime + seconds * 1000).toISOString();
    }
    const updatedConfig: ThinkModeConfig = {
      ...config,
      timerEndsAt: newEndsAt,
      timerSeconds: (config.timerSeconds ?? 0) + seconds,
      isTimerRunning: true,
      pausedRemainingSeconds: null,
    };
    this.setBoardMode(BoardMode.ThinkMode, JSON.stringify(updatedConfig));
  }

  toggleFacilitatorReveal(): void {
    const current = this.board();
    const config = this.thinkModeConfig();
    if (!current || current.mode !== BoardMode.ThinkMode || !config) {
      return;
    }
    const updatedConfig: ThinkModeConfig = {
      ...config,
      facilitatorReveal: !config.facilitatorReveal,
    };
    this.setBoardMode(BoardMode.ThinkMode, JSON.stringify(updatedConfig));
  }

  toggleFramesNavigator(): void {
    this.isFramesNavigatorOpen.update((open) => {
      const next = !open;
      if (next) {
        this.isMermaidDrawerOpen.set(false);
      }
      return next;
    });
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
    if (frames.length === 0) {
      return;
    }
    const activeId = this.activeFrameId();
    const foundIdx = activeId ? frames.findIndex((f) => f.id === activeId) : 0;
    const startIdx = foundIdx >= 0 ? foundIdx : 0;
    const targetFrame = frames[startIdx];

    this.isFramesNavigatorOpen.set(false);
    this.isPresenting.set(true);
    this.presentationFrameIndex.set(startIdx);
    this.activeFrameId.set(targetFrame.id);

    const canvas = this.canvasComponent();
    canvas?.clearSelection();
    canvas?.zoomToFrame(targetFrame.id, false);

    if (typeof requestAnimationFrame !== 'undefined') {
      requestAnimationFrame(() => {
        if (this.isPresenting()) {
          this.canvasComponent()?.zoomToFrame(targetFrame.id, false);
        }
      });
    }

    if (!this.fullscreenService.isFullscreen()) {
      this.fullscreenService.toggleFullscreen();
    }
  }

  stepPresentation(delta: -1 | 1): void {
    const frames = this.framesList();
    if (frames.length === 0) {
      this.exitPresentation();
      return;
    }
    const nextIdx = Math.max(0, Math.min(frames.length - 1, this.presentationFrameIndex() + delta));
    this.jumpToPresentationFrame(nextIdx);
  }

  jumpToPresentationFrame(index: number): void {
    const frames = this.framesList();
    if (frames.length === 0) {
      this.exitPresentation();
      return;
    }
    const clamped = Math.max(0, Math.min(frames.length - 1, index));
    const targetFrame = frames[clamped];
    this.presentationFrameIndex.set(clamped);
    this.activeFrameId.set(targetFrame.id);
    this.canvasComponent()?.clearSelection();
    this.canvasComponent()?.zoomToFrame(targetFrame.id, false);
  }

  exitPresentation(): void {
    this.isPresenting.set(false);
    if (this.fullscreenService.isFullscreen()) {
      this.fullscreenService.toggleFullscreen();
    }
  }
}

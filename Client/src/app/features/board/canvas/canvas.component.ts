import {
  Component,
  DestroyRef,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatRippleModule } from '@angular/material/core';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule, MatMenuTrigger } from '@angular/material/menu';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  BoardBackgroundType,
  BoardCommentDto,
  CanvasCursorDto,
  ThinkModeConfig,
  ThinkModePhase,
  UserPresenceDto,
} from '../../../core/models/board.models';
import { FullscreenService } from '../../../core/services/fullscreen/fullscreen.service';
import { CanvasClipboardService } from './canvas-clipboard.service';
import {
  ShapeAlignment,
  ZOrderOperation,
  computeAlignedShapes,
  computeDistributedShapes,
  computeDragSizedRect,
  computeMatchedSizeShapes,
  computeMultiShapeResize,
  getWorldViewportBounds,
  isConnectionInWorldBounds,
  isShapeInWorldBounds,
  reorderShapesZIndex,
} from './canvas-geometry.util';
import {
  computeDistributedAnchorPoints,
  computeSmartOrthogonalPoints,
  findNearestShapeAnchor,
} from './canvas-routing.util';
import {
  computeConnectionToolbarScreenPosition,
  computeSelectionToolbarScreenPosition,
} from './canvas-toolbar-position.util';
import { CANVAS_CONSTANTS, CanvasDiagramData, CanvasPoint, CanvasTransform } from './canvas.models';
import {
  AnchorPosition,
  CanvasConnection,
  CONNECTION_MARKER_OPTIONS,
  ConnectionMarker,
  ConnectionPattern,
  ConnectionRouting,
  ConnectionSegment,
  RenderedConnection,
  computeConnectionPath,
  extractConnectionSegments,
  getConnectionMarkerUrl,
  getShapeAnchorPoint,
} from './connection.models';
import { processImageFileForCanvas, svgToSafeDataUrl } from './image-sanitizer.util';
import { looksLikeMermaidCode } from './mermaid-detect.util';
import { CanvasFindBarComponent } from './find-bar/canvas-find-bar.component';
import { CanvasMinimapComponent } from './minimap/canvas-minimap.component';
import {
  ActiveTool,
  AlignmentGuide,
  BoundingBox,
  CanvasColorPreset,
  CanvasShape,
  CANVAS_COLOR_PRESETS,
  CatalogShapeItem,
  ResizeHandlePosition,
  ResizeSnappingResult,
  SHAPE_CONSTANTS,
  ShapeType,
  computeShapeMovementSnapping,
  computeShapeResizeSnapping,
  computeFittingFontSize,
  sanitizePlainText,
  sanitizeRichText,
  normalizeHtmlToText,
  SHAPE_CATALOG,
  STICKY_NOTE_COLORS,
  FramePreset,
  FRAME_PRESETS,
  UmlClassSections,
  UmlInterfaceSections,
  parseUmlClassText,
  formatUmlClassText,
  parseUmlInterfaceText,
  formatUmlInterfaceText,
  parseErTableText,
  computeUmlClassRequiredHeight,
  computeUmlInterfaceRequiredHeight,
  computeErTableRequiredHeight,
  computeTextBlockRequiredHeight,
  getShapeTotalVotes,
  hasShapeLink,
} from './shape.models';
import { CanvasShapeComponent } from './shape/canvas-shape.component';

export interface ReconnectingPreview {
  connId: string;
  endpoint: 'source' | 'target';
  startPoint: CanvasPoint;
  endPoint: CanvasPoint;
  currentPoint: CanvasPoint;
  path: string;
  startMarker?: ConnectionMarker;
  endMarker?: ConnectionMarker;
  targetShapeId?: string;
  targetAnchor?: AnchorPosition;
  sourceShapeId?: string;
  sourceAnchor?: AnchorPosition;
}

export interface CanvasContextMenuState {
  x: number;
  y: number;
  worldPos: CanvasPoint;
  target: 'shape' | 'connection' | 'canvas';
}

export interface CanvasSearchMatch {
  kind: 'shape' | 'connection';
  id: string;
  center: CanvasPoint;
}

@Component({
  imports: [
    FormsModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatDividerModule,
    MatIconModule,
    MatMenuModule,
    MatRippleModule,
    MatTooltipModule,
    CanvasShapeComponent,
    CanvasFindBarComponent,
    CanvasMinimapComponent,
  ],
  selector: 'app-canvas',
  styleUrl: './canvas.component.scss',
  templateUrl: './canvas.component.html',
  host: {
    tabindex: '0',
    '(window:keydown)': 'handleKeyDown($event)',
    '(window:keyup)': 'handleKeyUp($event)',
    '(wheel)': 'handleWheel($event)',
    '(pointerdown)': 'handlePointerDown($event)',
    '(pointermove)': 'handlePointerMove($event)',
    '(pointerup)': 'handlePointerUp($event)',
    '(pointercancel)': 'handlePointerUp($event)',
    '(dblclick)': 'handleDoubleClick($event)',
    '(contextmenu)': 'handleContextMenu($event)',
    '(paste)': 'handlePaste($event)',
    '(dragover)': 'handleDragOver($event)',
    '(dragleave)': 'handleDragLeave($event)',
    '(drop)': 'handleDrop($event)',
    '(blur)': 'handleBlur()',
  },
})
export class CanvasComponent {
  // Inputs for board settings and canvas persistence
  readonly boardId = input<string | null>(null);
  readonly backgroundType = input<BoardBackgroundType>(BoardBackgroundType.GridLines);
  readonly backgroundColor = input<string | null>(null);
  readonly backgroundOpacity = input<number | null>(1.0);
  readonly initialCanvasData = input<string | null>(null);
  readonly readOnly = input<boolean>(false);
  readonly liveCursors = input<CanvasCursorDto[]>([]);
  readonly remotePresences = input<UserPresenceDto[]>([]);
  readonly comments = input<BoardCommentDto[]>([]);
  readonly showResolvedComments = input<boolean>(false);
  readonly activeCommentId = input<string | null>(null);
  readonly showLiveCursors = input<boolean>(true);
  readonly currentUsername = input<string | null | undefined>(null);
  readonly thinkMode = input<boolean>(false);
  readonly thinkModeConfig = input<ThinkModeConfig | null>(null);
  readonly canViewerParticipate = input<boolean>(false);
  readonly facilitatorReveal = input<boolean>(false);
  readonly isFramesNavigatorOpen = input<boolean>(false);
  readonly presentationMode = input<boolean>(false);
  readonly useExternalHistory = input<boolean>(false);
  readonly externalCanUndo = input<boolean>(false);
  readonly externalCanRedo = input<boolean>(false);

  // Transform and diagram change output events
  readonly transformChange = output<CanvasTransform>();
  readonly diagramChange = output<CanvasDiagramData>();
  readonly cursorMove = output<CanvasPoint>();
  readonly presenceChange = output<{ isTyping: boolean; activeSelectionId: string | null }>();
  readonly userManualViewportInteraction = output<void>();
  readonly commentPinPlace = output<{ worldX: number; worldY: number; shapeId?: string }>();
  readonly commentPinSelect = output<BoardCommentDto>();
  readonly openFramesNavigator = output<void>();
  readonly openShortcutsRequested = output<void>();
  readonly shapeLinkClick = output<CanvasShape>();
  readonly editShapeLinkRequested = output<CanvasShape>();
  readonly mermaidPasted = output<string>();
  protected readonly hasShapeLink = hasShapeLink;
  readonly undoAction = output<void>();
  readonly redoAction = output<void>();
  readonly undoRequested = output<void>();
  readonly redoRequested = output<void>();
  readonly historyBoundary = output<void>();
  readonly historyGestureStart = output<void>();
  readonly historyGestureContinue = output<void>();
  readonly historyGestureEnd = output<void>();

  readonly remotePresenceByShapeId = computed<Map<string, UserPresenceDto[]>>(() => {
    const map = new Map<string, UserPresenceDto[]>();
    for (const p of this.remotePresences()) {
      if (!p.activeSelectionId) {
        continue;
      }
      const existing = map.get(p.activeSelectionId);
      if (existing) {
        existing.push(p);
      } else {
        map.set(p.activeSelectionId, [p]);
      }
    }
    return map;
  });

  readonly visibleCommentPins = computed<
    { comment: BoardCommentDto; replyCount: number; index: number }[]
  >(() => {
    const all = this.comments();
    const showResolved = this.showResolvedComments();
    const activeId = this.activeCommentId();
    const replyCounts = new Map<string, number>();
    for (const c of all) {
      if (c.parentCommentId) {
        replyCounts.set(c.parentCommentId, (replyCounts.get(c.parentCommentId) ?? 0) + 1);
      }
    }
    const roots = all.filter((c) => !c.parentCommentId);
    const pins: { comment: BoardCommentDto; replyCount: number; index: number }[] = [];
    let idx = 1;
    for (const root of roots) {
      if (root.isResolved && !showResolved && root.id !== activeId) {
        idx++;
        continue;
      }
      pins.push({
        comment: root,
        replyCount: replyCounts.get(root.id) ?? 0,
        index: idx++,
      });
    }
    return pins;
  });

  handleCommentPinClick(event: MouseEvent, comment: BoardCommentDto): void {
    event.stopPropagation();
    this.commentPinSelect.emit(comment);
  }

  private lastEmittedPresenceKey = '';

  readonly effectiveBackgroundOpacity = computed<number>(() => {
    const raw = this.backgroundOpacity();
    if (typeof raw !== 'number' || !Number.isFinite(raw)) {
      return 1.0;
    }
    return Math.min(1, Math.max(0, raw));
  });

  readonly thinkModePhase = computed<ThinkModePhase>(
    () => this.thinkModeConfig()?.phase ?? 'ideate',
  );
  readonly isAnonymousThinkMode = computed<boolean>(
    () => this.thinkMode() && Boolean(this.thinkModeConfig()?.anonymousStickies),
  );
  readonly isVotingPhase = computed<boolean>(
    () => this.thinkMode() && this.thinkModePhase() === 'vote' && this.canMutateCanvas(),
  );
  readonly votesPerUser = computed<number>(() => this.thinkModeConfig()?.votesPerUser ?? 5);
  readonly currentUserVotesUsed = computed<number>(() => {
    const username = this.currentUsername();
    if (!username) {
      return 0;
    }
    let total = 0;
    for (const s of this.shapes()) {
      if (s.type === 'sticky-note' && s.votes && s.votes[username] > 0) {
        total += Math.round(s.votes[username]);
      }
    }
    return total;
  });
  readonly remainingVotes = computed<number>(() =>
    Math.max(0, this.votesPerUser() - this.currentUserVotesUsed()),
  );
  readonly topVotedShapeIds = computed<Set<string>>(() => {
    const phase = this.thinkModePhase();
    if (!this.thinkMode() || (phase !== 'vote' && phase !== 'discuss')) {
      return new Set();
    }
    let maxVotes = 0;
    for (const s of this.shapes()) {
      if (s.type === 'sticky-note') {
        const count = getShapeTotalVotes(s);
        if (count > maxVotes) {
          maxVotes = count;
        }
      }
    }
    if (maxVotes === 0) {
      return new Set();
    }
    const winners = new Set<string>();
    for (const s of this.shapes()) {
      if (s.type === 'sticky-note' && getShapeTotalVotes(s) === maxVotes) {
        winners.add(s.id);
      }
    }
    return winners;
  });
  readonly votedStickiesLeaderboard = computed<{ shapeId: string; text: string; votes: number }[]>(
    () => {
      const items: { shapeId: string; text: string; votes: number }[] = [];
      for (const s of this.shapes()) {
        if (s.type !== 'sticky-note') {
          continue;
        }
        const votes = getShapeTotalVotes(s);
        if (votes > 0) {
          items.push({
            shapeId: s.id,
            text: normalizeHtmlToText(s.text || 'Sticky Note').trim() || 'Sticky Note',
            votes,
          });
        }
      }
      return items.sort((a, b) => b.votes - a.votes || a.shapeId.localeCompare(b.shapeId));
    },
  );

  readonly canMutateCanvas = computed<boolean>(
    () => !this.readOnly() || (this.thinkMode() && this.canViewerParticipate()),
  );

  readonly canEditSelection = computed<boolean>(() => {
    if (!this.readOnly()) {
      return true;
    }
    if (!this.thinkMode() || !this.canViewerParticipate()) {
      return false;
    }
    const selectedIds = this.selectedShapeIds();
    if (selectedIds.size === 0 || this.selectedConnectionIds().size > 0) {
      return false;
    }
    const username = this.currentUsername();
    if (!username) {
      return false;
    }
    const selectedShapes = this.shapes().filter((s) => selectedIds.has(s.id));
    return (
      selectedShapes.length > 0 &&
      selectedShapes.every((s) => s.type === 'sticky-note' && s.authorName === username)
    );
  });

  // Internal reactive transform state
  readonly zoom = signal<number>(CANVAS_CONSTANTS.DEFAULT_ZOOM);
  readonly panX = signal<number>(0);
  readonly panY = signal<number>(0);

  // Shapes & Diagramming State
  readonly shapes = signal<CanvasShape[]>([]);
  readonly frames = computed(() => this.shapes().filter((s) => s.type === 'frame'));
  readonly selectedShapeIds = signal<Set<string>>(new Set<string>());
  readonly activeTool = signal<ActiveTool>('select');

  // Connections State
  readonly connections = signal<CanvasConnection[]>([]);
  readonly selectedConnectionIds = signal<Set<string>>(new Set<string>());
  readonly inProgressConnection = signal<{
    sourceShapeId: string;
    sourceAnchor: AnchorPosition;
    currentPoint: CanvasPoint;
    targetShapeId?: string;
    targetAnchor?: AnchorPosition;
    path: string;
  } | null>(null);

  readonly hoveredConnectionId = signal<string | null>(null);
  readonly snappedAnchorPreview = signal<CanvasPoint | null>(null);
  readonly viewportSize = signal<{ width: number; height: number }>({ width: 0, height: 0 });
  readonly contextMenuState = signal<CanvasContextMenuState | null>(null);
  readonly isDragOverFile = signal<boolean>(false);
  readonly connectionStrokeWidths = [1, 2, 3, 4, 6];
  readonly shapeBorderWidths = [0, 1, 2, 3, 4, 6];
  readonly zoomPresets = [0.25, 0.5, 0.75, 1, 1.5, 2] as const;
  readonly showMinimap = signal<boolean>(false);
  readonly isFindBarOpen = signal<boolean>(false);
  readonly findQuery = signal<string>('');
  readonly activeFindMatchIndex = signal<number>(0);
  private readonly findBarComponent = viewChild(CanvasFindBarComponent);
  private readonly contextMenuAnchor = viewChild<ElementRef<HTMLElement>>('contextMenuAnchor');
  private readonly contextMenuTrigger = viewChild<MatMenuTrigger>('contextMenuTrigger');

  readonly findMatches = computed<CanvasSearchMatch[]>(() => {
    const q = this.findQuery().trim().toLowerCase();
    if (!q) {
      return [];
    }

    const matches: CanvasSearchMatch[] = [];
    for (const shape of this.shapes()) {
      if (this.isShapeMasked(shape)) {
        continue;
      }
      const haystack = `${normalizeHtmlToText(shape.text)} ${shape.authorName || ''}`.toLowerCase();
      if (haystack.includes(q)) {
        matches.push({
          kind: 'shape',
          id: shape.id,
          center: { x: shape.x + shape.width / 2, y: shape.y + shape.height / 2 },
        });
      }
    }

    for (const conn of this.renderedConnections()) {
      if ((conn.text || '').toLowerCase().includes(q)) {
        matches.push({
          kind: 'connection',
          id: conn.id,
          center: conn.midpoint,
        });
      }
    }

    return matches;
  });

  readonly matchedShapeIds = computed<Set<string>>(
    () =>
      new Set(
        this.findMatches()
          .filter((m) => m.kind === 'shape')
          .map((m) => m.id),
      ),
  );

  readonly matchedConnectionIds = computed<Set<string>>(
    () =>
      new Set(
        this.findMatches()
          .filter((m) => m.kind === 'connection')
          .map((m) => m.id),
      ),
  );

  readonly activeFindMatch = computed<CanvasSearchMatch | null>(() => {
    const matches = this.findMatches();
    if (matches.length === 0) {
      return null;
    }
    const idx = Math.min(Math.max(0, this.activeFindMatchIndex()), matches.length - 1);
    return matches[idx];
  });
  readonly connectionMarkerOptions = CONNECTION_MARKER_OPTIONS;
  readonly getConnectionMarkerUrl = getConnectionMarkerUrl;

  private hoveredAnchor: { shape: CanvasShape; anchor: AnchorPosition } | null = null;

  // Marquee selection state
  readonly marqueeBox = signal<BoundingBox | null>(null);
  private marqueeStart: CanvasPoint | null = null;

  // Alignment & Snapping state
  readonly alignmentGuides = signal<AlignmentGuide[]>([]);
  private initialMovingBounds: BoundingBox | null = null;

  // Node movement state
  private isMovingShapes = false;
  private moveStartPoint: CanvasPoint | null = null;
  private shapeInitialPositions = new Map<string, CanvasPoint>();
  private connectionInitialWaypoints = new Map<string, CanvasPoint[]>();
  private isAltDragPending = false;
  private hasClonedForAltDrag = false;
  private hasPointerCaptureForMove = false;
  private lastShapePointerDownTime = 0;
  private lastShapePointerDownId: string | null = null;
  private lastShapePointerDownPos: CanvasPoint | null = null;
  activeUmlSection: 'header' | 'attributes' | 'methods' | 'columns' | undefined;
  savedEditorRange: Range | null = null;
  private lastCanvasPointerDownTime = 0;
  private lastCanvasPointerDownPos: CanvasPoint | null = null;
  private hasPointerCaptureForMarquee = false;

  // Resize state
  private isResizing = false;
  private activeResizeHandle: ResizeHandlePosition | null = null;
  private resizeStartPoint: CanvasPoint | null = null;
  private resizeInitialShape: CanvasShape | null = null;
  private multiResizeInitialBox: BoundingBox | null = null;
  private multiResizeInitialShapes = new Map<string, CanvasShape>();

  readonly resizeHandles: ResizeHandlePosition[] = ['nw', 'n', 'ne', 'e', 'se', 's', 'sw', 'w'];

  // Selection Bounding Box computation
  readonly selectionBox = computed<BoundingBox | null>(() => {
    const selectedIds = this.selectedShapeIds();
    if (selectedIds.size === 0) {
      return null;
    }

    const selectedShapes = this.shapes().filter((s) => selectedIds.has(s.id));
    if (selectedShapes.length === 0) {
      return null;
    }

    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;

    for (const s of selectedShapes) {
      minX = Math.min(minX, s.x);
      minY = Math.min(minY, s.y);
      maxX = Math.max(maxX, s.x + s.width);
      maxY = Math.max(maxY, s.y + s.height);
    }

    return {
      minX,
      minY,
      maxX,
      maxY,
      width: maxX - minX,
      height: maxY - minY,
    };
  });

  // Contextual Selection Toolbar position (world coordinates)
  readonly selectionToolbarPos = computed<{
    x: number;
    y: number;
    placement: 'top' | 'bottom';
  } | null>(() => {
    const box = this.selectionBox();
    if (!box || this.selectedShapeIds().size === 0) {
      return null;
    }
    const screenTopY = box.minY * this.zoom() + this.panY();
    if (screenTopY < 104) {
      return {
        x: box.minX + box.width / 2,
        y: box.maxY,
        placement: 'bottom',
      };
    }
    return {
      x: box.minX + box.width / 2,
      y: box.minY,
      placement: 'top',
    };
  });

  // Contextual Selection Toolbar screen coordinates (clamped inside canvas viewport)
  readonly selectionToolbarScreenPos = computed<{
    x: number;
    y: number;
    placement: 'top' | 'bottom';
  } | null>(() => {
    const box = this.selectionBox();
    if (!box || this.selectedShapeIds().size === 0) {
      return null;
    }
    const hostEl = this.elementRef.nativeElement as HTMLElement;
    const measuredVp = this.viewportSize();
    const viewportWidth =
      measuredVp.width ||
      hostEl.clientWidth ||
      (typeof window !== 'undefined' ? window.innerWidth : 1024);
    const viewportHeight =
      measuredVp.height ||
      hostEl.clientHeight ||
      (typeof window !== 'undefined' ? window.innerHeight : 768);
    const dockEl = this.selectionToolsDockRef()?.nativeElement;
    const measuredWidth = dockEl?.offsetWidth || undefined;
    const hasSelectedFrame = this.shapes().some(
      (s) => this.selectedShapeIds().has(s.id) && s.type === 'frame',
    );

    return computeSelectionToolbarScreenPosition({
      worldBounds: box,
      zoom: this.zoom(),
      panX: this.panX(),
      panY: this.panY(),
      viewportWidth,
      viewportHeight,
      measuredWidth,
      hasSelectedFrame,
      isMultiSelect: this.selectedShapeIds().size >= 2,
    });
  });

  readonly currentSelectedShapeStrokeColor = computed<string>(() => {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return 'var(--canvas-color-default-stroke)';
    }
    const selectedShapes = this.shapes().filter((s) => selected.has(s.id));
    if (selectedShapes.length === 0) {
      return 'var(--canvas-color-default-stroke)';
    }
    return selectedShapes[0].strokeColor;
  });

  readonly currentSelectedShapeFillColor = computed<string>(() => {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return 'var(--canvas-color-default-fill)';
    }
    const selectedShapes = this.shapes().filter((s) => selected.has(s.id));
    if (selectedShapes.length === 0) {
      return 'var(--canvas-color-default-fill)';
    }
    return selectedShapes[0].fillColor;
  });

  readonly hasSelectedGroup = computed<boolean>(() => {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return false;
    }
    return this.shapes().some((s) => selected.has(s.id) && s.groupId !== undefined);
  });

  readonly areAllSelectedShapesLocked = computed<boolean>(() => {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return false;
    }
    const selectedShapes = this.shapes().filter((s) => selected.has(s.id));
    return selectedShapes.length > 0 && selectedShapes.every((s) => Boolean(s.locked));
  });

  readonly hasLockedSelectedShape = computed<boolean>(() => {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return false;
    }
    return this.shapes().some((s) => selected.has(s.id) && Boolean(s.locked));
  });

  readonly currentSelectedShapeTextColor = computed<string | undefined>(() => {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return undefined;
    }
    const first = this.shapes().find((s) => selected.has(s.id));
    return first?.textColor;
  });

  readonly currentSelectedShapeStrokeWidth = computed<number>(() => {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return SHAPE_CONSTANTS.DEFAULT_STROKE_WIDTH;
    }
    const first = this.shapes().find((s) => selected.has(s.id));
    return first?.strokeWidth ?? SHAPE_CONSTANTS.DEFAULT_STROKE_WIDTH;
  });

  readonly currentSelectedShapeStrokePattern = computed<'solid' | 'dashed' | 'dotted'>(() => {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return 'solid';
    }
    const first = this.shapes().find((s) => selected.has(s.id));
    if (first?.type === 'frame' && !first.strokePattern) {
      return 'dashed';
    }
    return first?.strokePattern ?? 'solid';
  });

  // Rendered Connections computation
  readonly renderedConnections = computed<RenderedConnection[]>(() => {
    const allShapes = this.shapes();
    const allConnections = this.connections();
    const shapeMap = new Map(allShapes.map((s) => [s.id, s]));
    const distributedEndpoints = computeDistributedAnchorPoints(allConnections, shapeMap);
    const result: RenderedConnection[] = [];

    for (const conn of allConnections) {
      const sourceShape = shapeMap.get(conn.sourceShapeId);
      if (!sourceShape) {
        continue;
      }

      const distributed = distributedEndpoints.get(conn.id);
      const start = distributed?.start ?? getShapeAnchorPoint(sourceShape, conn.sourceAnchor);
      let end: CanvasPoint;

      if (distributed?.end) {
        end = distributed.end;
      } else if (conn.targetShapeId && shapeMap.has(conn.targetShapeId) && conn.targetAnchor) {
        const targetShape = shapeMap.get(conn.targetShapeId)!;
        end = getShapeAnchorPoint(targetShape, conn.targetAnchor);
      } else if (conn.targetPoint) {
        end = conn.targetPoint;
      } else {
        continue;
      }

      const isSelfLoop =
        conn.targetShapeId === conn.sourceShapeId &&
        conn.targetAnchor !== undefined &&
        conn.sourceAnchor !== conn.targetAnchor;

      const shapeBounds =
        isSelfLoop && sourceShape
          ? {
              x: sourceShape.x,
              y: sourceShape.y,
              width: sourceShape.width,
              height: sourceShape.height,
            }
          : undefined;

      let path: string;
      let midpoint: CanvasPoint;
      let points: CanvasPoint[];

      if (
        conn.routing === 'orthogonal' &&
        !isSelfLoop &&
        (!conn.waypoints || conn.waypoints.length === 0)
      ) {
        points = computeSmartOrthogonalPoints(
          start,
          end,
          conn.sourceAnchor,
          conn.targetAnchor,
          conn.sourceShapeId,
          conn.targetShapeId,
          allShapes,
        );
        const built = this.buildPolylineSvgPathAndMidpoint(points);
        path = built.path;
        midpoint = built.midpoint;
      } else {
        const computed = computeConnectionPath(
          start,
          end,
          conn.routing,
          conn.sourceAnchor,
          conn.targetAnchor,
          conn.waypoints,
          shapeBounds,
          isSelfLoop,
        );
        path = computed.path;
        midpoint = computed.midpoint;
        points = computed.points;
      }

      let dashArray: string | undefined;
      if (conn.pattern === 'dashed') {
        dashArray = '6,4';
      } else if (conn.pattern === 'dotted') {
        dashArray = '2,3';
      }

      const segments = extractConnectionSegments(points, 30);

      result.push({
        id: conn.id,
        path,
        strokeColor: conn.strokeColor,
        strokeWidth: conn.strokeWidth,
        pattern: conn.pattern,
        routing: conn.routing,
        dashArray,
        startMarker: conn.startMarker,
        endMarker: conn.endMarker,
        startPoint: start,
        endPoint: end,
        midpoint,
        text: conn.text,
        waypoints: conn.waypoints || [],
        points,
        segments,
      });
    }

    return result;
  });

  readonly visibleShapes = computed<CanvasShape[]>(() => {
    const allShapes = this.shapes();
    const vp = this.viewportSize();
    if (allShapes.length <= 40 || vp.width <= 0 || vp.height <= 0) {
      return allShapes;
    }

    const bounds = getWorldViewportBounds(
      this.panX(),
      this.panY(),
      this.zoom(),
      vp.width,
      vp.height,
    );
    const selectedIds = this.selectedShapeIds();
    const editingId = this.editingShapeId();
    const inProg = this.inProgressConnection();
    const dragEnd = this.draggingEndpoint();
    const dragConn = dragEnd ? this.connections().find((c) => c.id === dragEnd.connId) : undefined;

    return allShapes.filter(
      (s) =>
        isShapeInWorldBounds(s, bounds) ||
        selectedIds.has(s.id) ||
        s.id === editingId ||
        s.id === this.dragSizeShapeId ||
        s.id === inProg?.sourceShapeId ||
        s.id === inProg?.targetShapeId ||
        s.id === dragConn?.sourceShapeId ||
        s.id === dragConn?.targetShapeId,
    );
  });

  readonly visibleConnections = computed<RenderedConnection[]>(() => {
    const allRendered = this.renderedConnections();
    const vp = this.viewportSize();
    if (this.shapes().length <= 40 || vp.width <= 0 || vp.height <= 0) {
      return allRendered;
    }

    const bounds = getWorldViewportBounds(
      this.panX(),
      this.panY(),
      this.zoom(),
      vp.width,
      vp.height,
    );
    const selectedConnIds = this.selectedConnectionIds();
    const editingConnId = this.editingConnectionId();

    return allRendered.filter(
      (c) =>
        isConnectionInWorldBounds(c, bounds) || selectedConnIds.has(c.id) || c.id === editingConnId,
    );
  });

  private buildPolylineSvgPathAndMidpoint(points: CanvasPoint[]): {
    path: string;
    midpoint: CanvasPoint;
  } {
    if (points.length === 0) {
      return { path: '', midpoint: { x: 0, y: 0 } };
    }
    let path = `M ${points[0].x} ${points[0].y}`;
    let totalLength = 0;
    const segLengths: number[] = [];

    for (let i = 1; i < points.length; i++) {
      path += ` L ${points[i].x} ${points[i].y}`;
      const len = Math.hypot(points[i].x - points[i - 1].x, points[i].y - points[i - 1].y);
      segLengths.push(len);
      totalLength += len;
    }

    let midpoint = points[0];
    if (totalLength > 0) {
      const halfLength = totalLength / 2;
      let accumulated = 0;
      for (let i = 0; i < segLengths.length; i++) {
        const segLen = segLengths[i];
        if (accumulated + segLen >= halfLength && segLen > 0) {
          const ratio = (halfLength - accumulated) / segLen;
          midpoint = {
            x: Math.round(points[i].x + (points[i + 1].x - points[i].x) * ratio),
            y: Math.round(points[i].y + (points[i + 1].y - points[i].y) * ratio),
          };
          break;
        }
        accumulated += segLen;
      }
    }

    return { path, midpoint };
  }

  // Single selected connection for contextual toolbar & waypoint handles
  readonly singleSelectedConnection = computed<RenderedConnection | null>(() => {
    const selectedIds = this.selectedConnectionIds();
    if (selectedIds.size !== 1) {
      return null;
    }
    const id = Array.from(selectedIds)[0];
    return this.renderedConnections().find((c) => c.id === id) || null;
  });

  // Single selected shape for contextual rich text and formatting
  readonly singleSelectedShape = computed<CanvasShape | null>(() => {
    const selectedIds = this.selectedShapeIds();
    if (selectedIds.size !== 1) {
      return null;
    }
    const id = Array.from(selectedIds)[0];
    return this.shapes().find((s) => s.id === id) || null;
  });

  readonly isSingleSelectedUmlShape = computed<boolean>(() => {
    const shape = this.singleSelectedShape();
    return shape
      ? shape.type === 'uml-class' || shape.type === 'uml-interface' || shape.type === 'er-table'
      : false;
  });

  // Inline shape rich text editing state
  readonly editingShapeId = signal<string | null>(null);

  readonly editingShape = computed<CanvasShape | null>(() => {
    const id = this.editingShapeId();
    if (!id) {
      return null;
    }
    return this.shapes().find((s) => s.id === id) || null;
  });

  readonly hasSelectedConnection = computed<boolean>(() => this.selectedConnectionIds().size > 0);

  // Connection Waypoint Dragging State
  private isDraggingWaypoint = false;
  private activeWaypointConnId: string | null = null;
  private activeWaypointIndex: number | null = null;
  private isNewWaypoint = false;

  // Orthogonal Segment Dragging State
  private isDraggingSegment = false;
  private activeSegmentConnId: string | null = null;
  private activeSegmentIndex: number | null = null;
  private activeSegmentOrientation: 'horizontal' | 'vertical' | null = null;
  private segmentDragInitialPoints: CanvasPoint[] = [];

  // Connection Endpoint Reconnecting State
  readonly draggingEndpoint = signal<{
    connId: string;
    endpoint: 'source' | 'target';
  } | null>(null);

  readonly reconnectingPreview = signal<ReconnectingPreview | null>(null);
  private initialReconnectingConn: CanvasConnection | null = null;

  // Inline connection text editing state
  readonly editingConnectionId = signal<string | null>(null);

  readonly canvasColorPresets = CANVAS_COLOR_PRESETS;
  readonly connectionColors = CANVAS_COLOR_PRESETS.map((p) => p.stroke);

  readonly shapeCatalog = SHAPE_CATALOG;
  readonly basicCatalogItems = SHAPE_CATALOG.filter((i) => i.category === 'basic');
  readonly flowchartCatalogItems = SHAPE_CATALOG.filter((i) => i.category === 'flowchart');
  readonly umlCatalogItems = SHAPE_CATALOG.filter((i) => i.category === 'uml');
  readonly stickyNoteColors = STICKY_NOTE_COLORS;

  readonly connectionToolbarPos = computed<{
    x: number;
    y: number;
    placement: 'top' | 'bottom';
  } | null>(() => {
    const conn = this.singleSelectedConnection();
    if (!conn) {
      return null;
    }

    const DOCK_WIDTH = 340;
    const DOCK_HEIGHT = 44;
    const HALF_W = DOCK_WIDTH / 2;

    // Collect obstacles to avoid: shapes, endpoint handles, segment handles, waypoints, and connector polyline
    interface Rect {
      minX: number;
      maxX: number;
      minY: number;
      maxY: number;
    }

    const obstacles: Rect[] = [];

    // 1. All shapes on board
    for (const s of this.shapes()) {
      obstacles.push({
        minX: s.x - 8,
        maxX: s.x + s.width + 8,
        minY: s.y - 8,
        maxY: s.y + s.height + 8,
      });
    }

    // 2. Connector endpoints (reconnect handles)
    obstacles.push({
      minX: conn.startPoint.x - 14,
      maxX: conn.startPoint.x + 14,
      minY: conn.startPoint.y - 14,
      maxY: conn.startPoint.y + 14,
    });
    obstacles.push({
      minX: conn.endPoint.x - 14,
      maxX: conn.endPoint.x + 14,
      minY: conn.endPoint.y - 14,
      maxY: conn.endPoint.y + 14,
    });

    // 3. Reshaping handles (segment handles or waypoints)
    if (conn.routing === 'orthogonal' && conn.segments) {
      for (const seg of conn.segments) {
        obstacles.push({
          minX: seg.midpoint.x - 16,
          maxX: seg.midpoint.x + 16,
          minY: seg.midpoint.y - 16,
          maxY: seg.midpoint.y + 16,
        });
      }
    } else {
      if (conn.waypoints) {
        for (const wp of conn.waypoints) {
          obstacles.push({
            minX: wp.x - 14,
            maxX: wp.x + 14,
            minY: wp.y - 14,
            maxY: wp.y + 14,
          });
        }
      }
    }

    // 4. Connector polyline bounding box / points (to avoid sitting right on the connector line itself)
    const pts =
      conn.points && conn.points.length > 0 ? conn.points : [conn.startPoint, conn.endPoint];
    for (let i = 0; i < pts.length - 1; i++) {
      const p1 = pts[i];
      const p2 = pts[i + 1];
      obstacles.push({
        minX: Math.min(p1.x, p2.x) - 4,
        maxX: Math.max(p1.x, p2.x) + 4,
        minY: Math.min(p1.y, p2.y) - 4,
        maxY: Math.max(p1.y, p2.y) + 4,
      });
    }

    // Helper: test if dock rect [cx - HALF_W, cx + HALF_W] x [dockMinY, dockMaxY] intersects any obstacle
    function overlaps(cx: number, dockMinY: number, dockMaxY: number): boolean {
      const dMinX = cx - HALF_W;
      const dMaxX = cx + HALF_W;
      for (const obs of obstacles) {
        const xOverlap = dMinX < obs.maxX && dMaxX > obs.minX;
        const yOverlap = dockMinY < obs.maxY && dockMaxY > obs.minY;
        if (xOverlap && yOverlap) {
          return true;
        }
      }
      return false;
    }

    // Helper: calculate total overlap area / penalty if no completely clear slot is found
    function getOverlapPenalty(cx: number, dockMinY: number, dockMaxY: number): number {
      const dMinX = cx - HALF_W;
      const dMaxX = cx + HALF_W;
      let penalty = 0;
      for (const obs of obstacles) {
        const xOverlap = Math.max(0, Math.min(dMaxX, obs.maxX) - Math.max(dMinX, obs.minX));
        const yOverlap = Math.max(0, Math.min(dockMaxY, obs.maxY) - Math.max(dockMinY, obs.minY));
        if (xOverlap > 0 && yOverlap > 0) {
          penalty += xOverlap * yOverlap;
        }
      }
      return penalty;
    }

    const mid = conn.midpoint;

    // Check Candidate Placements:
    // Placements can try 'top' (dock sits above pos.y - 12) or 'bottom' (dock sits below pos.y + 12)
    // Candidate distances: default (12px margin), expanded clearances (35px, 60px, 90px, 120px)
    const offsets = [12, 35, 60, 90, 130];
    const candidatePlacements: {
      placement: 'top' | 'bottom';
      offset: number;
      x: number;
      y: number;
      dockMinY: number;
      dockMaxY: number;
    }[] = [];

    // Try both placements with increasing clearance
    for (const offset of offsets) {
      // Top candidate
      const topDockMaxY = mid.y - offset;
      const topDockMinY = topDockMaxY - DOCK_HEIGHT;
      candidatePlacements.push({
        placement: 'top',
        offset,
        x: mid.x,
        y: mid.y - (offset - 12),
        dockMinY: topDockMinY,
        dockMaxY: topDockMaxY,
      });

      // Bottom candidate
      const btmDockMinY = mid.y + offset;
      const btmDockMaxY = btmDockMinY + DOCK_HEIGHT;
      candidatePlacements.push({
        placement: 'bottom',
        offset,
        x: mid.x,
        y: mid.y + (offset - 12),
        dockMinY: btmDockMinY,
        dockMaxY: btmDockMaxY,
      });
    }

    // Prefer candidate with 0 overlap (closest to midpoint first)
    for (const cand of candidatePlacements) {
      if (!overlaps(cand.x, cand.dockMinY, cand.dockMaxY)) {
        return {
          x: cand.x,
          y: cand.y,
          placement: cand.placement,
        };
      }
    }

    // If perfectly clear slot is not found at exact mid.x, test slight horizontal shifts (±60px, ±120px)
    const xShifts = [-60, 60, -120, 120];
    for (const dx of xShifts) {
      for (const cand of candidatePlacements) {
        if (!overlaps(cand.x + dx, cand.dockMinY, cand.dockMaxY)) {
          return {
            x: cand.x + dx,
            y: cand.y,
            placement: cand.placement,
          };
        }
      }
    }

    // Fallback: pick the candidate that minimizes total obstacle overlap penalty
    let bestCand = candidatePlacements[0];
    let minPenalty = Number.MAX_VALUE;
    for (const cand of candidatePlacements) {
      const p = getOverlapPenalty(cand.x, cand.dockMinY, cand.dockMaxY);
      if (p < minPenalty) {
        minPenalty = p;
        bestCand = cand;
      }
    }

    return {
      x: bestCand.x,
      y: bestCand.y,
      placement: bestCand.placement,
    };
  });

  // Contextual Connection Toolbar screen coordinates (clamped inside canvas viewport)
  readonly connectionToolbarScreenPos = computed<{
    x: number;
    y: number;
    placement: 'top' | 'bottom';
  } | null>(() => {
    const pos = this.connectionToolbarPos();
    if (!pos) {
      return null;
    }
    const hostEl = this.elementRef.nativeElement as HTMLElement;
    const measuredVp = this.viewportSize();
    const viewportWidth =
      measuredVp.width ||
      hostEl.clientWidth ||
      (typeof window !== 'undefined' ? window.innerWidth : 1024);
    const viewportHeight =
      measuredVp.height ||
      hostEl.clientHeight ||
      (typeof window !== 'undefined' ? window.innerHeight : 768);
    const dockEl = this.connectionToolsDockRef()?.nativeElement;
    const measuredWidth = dockEl?.offsetWidth || undefined;

    return computeConnectionToolbarScreenPosition({
      anchorWorld: { x: pos.x, y: pos.y },
      zoom: this.zoom(),
      panX: this.panX(),
      panY: this.panY(),
      viewportWidth,
      viewportHeight,
      measuredWidth,
    });
  });

  updateConnection(id: string, partial: Partial<CanvasConnection>): void {
    this.connections.update((list) =>
      list.map((c) => {
        if (c.id !== id) return c;
        const candidate = { ...c, ...partial };
        if (
          candidate.targetShapeId &&
          candidate.sourceShapeId === candidate.targetShapeId &&
          candidate.sourceAnchor === candidate.targetAnchor
        ) {
          return c;
        }
        return candidate;
      }),
    );
  }

  setConnectionRouting(routing: ConnectionRouting): void {
    const conn = this.singleSelectedConnection();
    if (conn) {
      this.pushUndoSnapshot();
      this.updateConnection(conn.id, { routing, waypoints: [] });
      this.emitDiagramChange();
    }
  }

  setConnectionPattern(pattern: ConnectionPattern): void {
    const conn = this.singleSelectedConnection();
    if (conn) {
      this.pushUndoSnapshot();
      this.updateConnection(conn.id, { pattern });
      this.emitDiagramChange();
    }
  }

  setConnectionMarkers(mode: 'none' | 'end' | 'start' | 'both'): void {
    const conn = this.singleSelectedConnection();
    if (!conn) {
      return;
    }
    this.pushUndoSnapshot();
    let startMarker: ConnectionMarker = 'none';
    let endMarker: ConnectionMarker = 'none';

    if (mode === 'end') {
      endMarker = 'arrow';
    } else if (mode === 'start') {
      startMarker = 'arrow';
    } else if (mode === 'both') {
      startMarker = 'arrow';
      endMarker = 'arrow';
    }

    this.updateConnection(conn.id, { startMarker, endMarker });
    this.emitDiagramChange();
  }

  setConnectionStartMarker(marker: ConnectionMarker): void {
    const conn = this.singleSelectedConnection();
    if (!conn) {
      return;
    }
    this.pushUndoSnapshot();
    this.updateConnection(conn.id, { startMarker: marker });
    this.emitDiagramChange();
  }

  setConnectionEndMarker(marker: ConnectionMarker): void {
    const conn = this.singleSelectedConnection();
    if (!conn) {
      return;
    }
    this.pushUndoSnapshot();
    this.updateConnection(conn.id, { endMarker: marker });
    this.emitDiagramChange();
  }

  swapConnectionMarkers(): void {
    const conn = this.singleSelectedConnection();
    if (!conn) {
      return;
    }
    this.pushUndoSnapshot();
    const currentStart: ConnectionMarker = conn.startMarker ?? 'none';
    const currentEnd: ConnectionMarker = conn.endMarker ?? 'arrow';
    this.updateConnection(conn.id, { startMarker: currentEnd, endMarker: currentStart });
    this.emitDiagramChange();
  }

  setConnectionColor(color: string): void {
    const conn = this.singleSelectedConnection();
    if (conn) {
      this.pushUndoSnapshot();
      this.updateConnection(conn.id, { strokeColor: color });
      this.emitDiagramChange();
    }
  }

  setConnectionWidth(width: number): void {
    const conn = this.singleSelectedConnection();
    if (conn) {
      this.pushUndoSnapshot();
      this.updateConnection(conn.id, { strokeWidth: width });
      this.emitDiagramChange();
    }
  }

  startEditingConnectionText(connId: string): void {
    this.selectConnection(connId);
    this.editingConnectionId.set(connId);
    queueMicrotask(() => {
      const inputEl = this.connTextInput()?.nativeElement;
      if (inputEl) {
        inputEl.focus();
        inputEl.select();
      }
    });
  }

  finishEditingConnectionText(connId: string, text: string): void {
    const currentConn = this.connections().find((c) => c.id === connId);
    const nextText = text.trim() || undefined;
    const changed = currentConn ? currentConn.text !== nextText : false;
    if (changed) {
      this.pushUndoSnapshot();
      this.updateConnection(connId, { text: nextText });
    }
    this.editingConnectionId.set(null);
    if (changed) {
      this.emitDiagramChange();
    }
  }

  startEditingShapeText(
    shapeId: string,
    section?: 'header' | 'attributes' | 'methods' | 'columns',
  ): void {
    if (this.editingShapeId() && this.editingShapeId() !== shapeId) {
      this.commitActiveEditingText();
    }
    const shape = this.shapes().find((s) => s.id === shapeId);
    if (!shape || shape.locked || shape.type === 'image' || !this.canEditShape(shape)) {
      return;
    }
    if (this.isShapeMasked(shape)) {
      return;
    }
    this.selectedShapeIds.set(new Set([shapeId]));
    this.activeUmlSection = section;
    this.editingShapeId.set(shapeId);
    this.beginHistoryGesture();
    this.focusShapeTextEditor(shape, section);
    setTimeout(() => {
      const s = this.shapes().find((x) => x.id === shapeId) || shape;
      this.focusShapeTextEditor(s, this.activeUmlSection || section);
    }, 0);
  }

  focusShapeTextEditor(
    shape: CanvasShape,
    section?: 'header' | 'attributes' | 'methods' | 'columns',
  ): void {
    if (shape.type === 'uml-class') {
      const headerEl = this.umlClassHeaderEditor()?.nativeElement;
      const attrEl = this.umlClassAttrEditor()?.nativeElement;
      const methodEl = this.umlClassMethodEditor()?.nativeElement;
      if (headerEl && attrEl && methodEl) {
        const parsed = parseUmlClassText(shape.text);
        if (headerEl.innerHTML !== parsed.className) headerEl.innerHTML = parsed.className;
        if (attrEl.innerHTML !== parsed.attributes) attrEl.innerHTML = parsed.attributes;
        if (methodEl.innerHTML !== parsed.methods) methodEl.innerHTML = parsed.methods;

        const targetEl =
          section === 'attributes' ? attrEl : section === 'methods' ? methodEl : headerEl;
        targetEl.focus();
        try {
          const selection = window.getSelection();
          if (selection) {
            const range = document.createRange();
            range.selectNodeContents(targetEl);
            range.collapse(false);
            selection.removeAllRanges();
            selection.addRange(range);
            this.savedEditorRange = range.cloneRange();
          }
        } catch {
          // Ignore selection range errors in headless or unsupported environments
        }
      }
    } else if (shape.type === 'uml-interface') {
      const headerEl = this.umlIfaceHeaderEditor()?.nativeElement;
      const methodEl = this.umlIfaceMethodEditor()?.nativeElement;
      if (headerEl && methodEl) {
        const parsed = parseUmlInterfaceText(shape.text);
        if (headerEl.innerHTML !== parsed.interfaceName) headerEl.innerHTML = parsed.interfaceName;
        if (methodEl.innerHTML !== parsed.methods) methodEl.innerHTML = parsed.methods;

        const targetEl = section === 'methods' ? methodEl : headerEl;
        targetEl.focus();
        try {
          const selection = window.getSelection();
          if (selection) {
            const range = document.createRange();
            range.selectNodeContents(targetEl);
            range.collapse(false);
            selection.removeAllRanges();
            selection.addRange(range);
            this.savedEditorRange = range.cloneRange();
          }
        } catch {
          // Ignore selection range errors in headless or unsupported environments
        }
      }
    } else if (shape.type === 'er-table') {
      const headerEl = this.erTableHeaderEditor()?.nativeElement;
      const colsEl = this.erTableColumnsEditor()?.nativeElement;
      if (headerEl && colsEl) {
        const parsed = parseErTableText(shape.text);
        const cleanHeader = sanitizePlainText(parsed.tableName) || 'EntityName';
        if (headerEl.textContent !== cleanHeader) headerEl.textContent = cleanHeader;
        if (normalizeHtmlToText(colsEl.innerHTML) !== parsed.rawColumns) {
          colsEl.textContent = parsed.rawColumns;
        }

        const targetEl = section === 'columns' ? colsEl : headerEl;
        targetEl.focus();
        try {
          const selection = window.getSelection();
          if (selection) {
            const range = document.createRange();
            range.selectNodeContents(targetEl);
            range.collapse(false);
            selection.removeAllRanges();
            selection.addRange(range);
            this.savedEditorRange = range.cloneRange();
          }
        } catch {
          // Ignore selection range errors in headless or unsupported environments
        }
      }
    } else {
      const editorEl = this.shapeRichTextEditor()?.nativeElement;
      if (editorEl) {
        if (shape.type === 'frame') {
          editorEl.textContent = sanitizePlainText(shape.text);
        } else {
          editorEl.innerHTML = shape.text || '';
        }
        editorEl.focus();
        try {
          const selection = window.getSelection();
          if (selection) {
            const range = document.createRange();
            range.selectNodeContents(editorEl);
            range.collapse(false);
            selection.removeAllRanges();
            selection.addRange(range);
            this.savedEditorRange = range.cloneRange();
          }
        } catch {
          // Ignore selection range errors in headless or unsupported environments
        }
      }
    }
  }

  private resolveAutoGrownTextBlockHeight(
    shape: CanvasShape,
    nextText: string | undefined,
    nextFontSize?: number,
    nextBold?: boolean,
    domScrollHeight?: number,
  ): number {
    const req = computeTextBlockRequiredHeight(
      nextText,
      shape.width,
      nextFontSize ?? shape.fontSize ?? 14,
      nextBold ?? Boolean(shape.isBold),
    );
    return Math.max(36, shape.height, req, domScrollHeight ?? 0);
  }

  finishEditingShapeText(shapeId: string, contentHtml: string): void {
    if (this.editingShapeId() !== null && this.editingShapeId() !== shapeId) {
      return;
    }
    this.savedEditorRange = null;
    const currentShape = this.shapes().find((s) => s.id === shapeId);
    const sanitized =
      currentShape?.type === 'frame'
        ? sanitizePlainText(contentHtml)
        : sanitizeRichText(contentHtml.trim());
    const newText = sanitized || undefined;
    const textChanged = currentShape ? currentShape.text !== newText : false;
    const nextHeight =
      currentShape?.type === 'text-block'
        ? this.resolveAutoGrownTextBlockHeight(
            currentShape,
            newText,
            undefined,
            undefined,
            this.shapeRichTextEditor()?.nativeElement?.scrollHeight,
          )
        : currentShape?.height;
    const heightChanged =
      currentShape !== undefined && nextHeight !== undefined && nextHeight !== currentShape.height;

    if (textChanged || heightChanged) {
      this.recordGestureMutationIfNeeded();
      this.shapes.update((list) =>
        list.map((s) =>
          s.id === shapeId ? { ...s, text: newText, height: nextHeight ?? s.height } : s,
        ),
      );
    }
    this.editingShapeId.set(null);
    this.endHistoryGesture();
    if (textChanged || heightChanged) {
      this.emitDiagramChange();
    }
  }

  commitActiveEditingText(): void {
    const editId = this.editingShapeId();
    if (!editId) {
      return;
    }
    const shape = this.shapes().find((s) => s.id === editId);
    if (!shape) {
      this.editingShapeId.set(null);
      this.endHistoryGesture();
      return;
    }

    if (shape.type === 'uml-class' || shape.type === 'uml-interface' || shape.type === 'er-table') {
      const activeEl = this.getActiveEditorElement();
      if (activeEl) {
        this.persistActiveEditorContent(editId, activeEl);
      }
      this.editingShapeId.set(null);
      this.endHistoryGesture();
      return;
    }

    const editorEl = this.shapeRichTextEditor()?.nativeElement;
    if (editorEl) {
      const raw =
        shape.type === 'frame' ? (editorEl.textContent ?? editorEl.innerHTML) : editorEl.innerHTML;
      this.finishEditingShapeText(editId, raw);
    } else {
      this.editingShapeId.set(null);
      this.endHistoryGesture();
    }
  }

  handleShapeTextInput(shapeId: string, contentHtml: string): void {
    const currentShape = this.shapes().find((s) => s.id === shapeId);
    const sanitized =
      currentShape?.type === 'frame'
        ? sanitizePlainText(contentHtml)
        : sanitizeRichText(contentHtml.trim());
    const newText = sanitized || undefined;
    const nextHeight =
      currentShape?.type === 'text-block'
        ? this.resolveAutoGrownTextBlockHeight(
            currentShape,
            newText,
            undefined,
            undefined,
            this.shapeRichTextEditor()?.nativeElement?.scrollHeight,
          )
        : currentShape?.height;
    const heightChanged =
      currentShape !== undefined && nextHeight !== undefined && nextHeight !== currentShape.height;

    if (currentShape && currentShape.text === newText && !heightChanged) {
      return;
    }
    this.recordGestureMutationIfNeeded();
    this.shapes.update((list) =>
      list.map((s) =>
        s.id === shapeId ? { ...s, text: newText, height: nextHeight ?? s.height } : s,
      ),
    );
    this.emitDiagramChange();
  }

  saveCurrentEditorSelection(): void {
    const sel = window.getSelection();
    if (sel && sel.rangeCount > 0) {
      const range = sel.getRangeAt(0);
      const activeEditor = this.getActiveEditorElement();
      if (
        activeEditor &&
        (activeEditor.contains(range.commonAncestorContainer) ||
          activeEditor === range.commonAncestorContainer)
      ) {
        this.savedEditorRange = range.cloneRange();
      }
    }
  }

  getActiveEditorElement(): HTMLElement | null {
    const editId = this.editingShapeId();
    if (!editId) {
      return null;
    }
    const shape = this.shapes().find((s) => s.id === editId);
    if (!shape) {
      return null;
    }

    if (shape.type === 'uml-class') {
      const headerEl = this.umlClassHeaderEditor()?.nativeElement;
      const attrEl = this.umlClassAttrEditor()?.nativeElement;
      const methodEl = this.umlClassMethodEditor()?.nativeElement;
      if (document.activeElement === attrEl) return attrEl ?? null;
      if (document.activeElement === methodEl) return methodEl ?? null;
      if (document.activeElement === headerEl) return headerEl ?? null;

      if (this.activeUmlSection === 'attributes') return attrEl ?? null;
      if (this.activeUmlSection === 'methods') return methodEl ?? null;
      return headerEl ?? null;
    }

    if (shape.type === 'uml-interface') {
      const headerEl = this.umlIfaceHeaderEditor()?.nativeElement;
      const methodEl = this.umlIfaceMethodEditor()?.nativeElement;
      if (document.activeElement === methodEl) return methodEl ?? null;
      if (document.activeElement === headerEl) return headerEl ?? null;

      if (this.activeUmlSection === 'methods') return methodEl ?? null;
      return headerEl ?? null;
    }

    if (shape.type === 'er-table') {
      const headerEl = this.erTableHeaderEditor()?.nativeElement;
      const colsEl = this.erTableColumnsEditor()?.nativeElement;
      if (document.activeElement === colsEl) return colsEl ?? null;
      if (document.activeElement === headerEl) return headerEl ?? null;

      if (this.activeUmlSection === 'columns') return colsEl ?? null;
      return headerEl ?? null;
    }

    return this.shapeRichTextEditor()?.nativeElement ?? null;
  }

  isFormatActive(shape: CanvasShape, format: 'bold' | 'italic' | 'underline'): boolean {
    if (this.editingShapeId() === shape.id) {
      try {
        if (document.queryCommandState(format)) {
          return true;
        }
      } catch {
        // Query command state might throw in non-browser/test environments
      }
    }
    if (format === 'bold') return !!shape.isBold;
    if (format === 'italic') return !!shape.isItalic;
    if (format === 'underline') return !!shape.isUnderline;
    return false;
  }

  persistActiveEditorContent(shapeId: string, editorEl: HTMLElement): void {
    const shape = this.shapes().find((s) => s.id === shapeId);
    if (!shape) {
      return;
    }

    if (shape.type === 'uml-class') {
      const headerEl = this.umlClassHeaderEditor()?.nativeElement;
      const attrEl = this.umlClassAttrEditor()?.nativeElement;
      const methodEl = this.umlClassMethodEditor()?.nativeElement;
      if (headerEl && attrEl && methodEl) {
        const sections: UmlClassSections = {
          className: sanitizeRichText(headerEl.innerHTML),
          attributes: sanitizeRichText(attrEl.innerHTML),
          methods: sanitizeRichText(methodEl.innerHTML),
        };
        const formatted = formatUmlClassText(sections);
        const calcH = computeUmlClassRequiredHeight(sections, shape.fontSize || 13, shape.width);
        const domH =
          (headerEl?.offsetHeight || 0) +
          (attrEl?.offsetHeight || 0) +
          (methodEl?.offsetHeight || 0);
        const newHeight = Math.max(calcH, domH);
        this.recordGestureMutationIfNeeded();
        this.shapes.update((list) =>
          list.map((s) => (s.id === shapeId ? { ...s, text: formatted, height: newHeight } : s)),
        );
        this.emitDiagramChange();
      }
      return;
    }

    if (shape.type === 'uml-interface') {
      const headerEl = this.umlIfaceHeaderEditor()?.nativeElement;
      const methodEl = this.umlIfaceMethodEditor()?.nativeElement;
      if (headerEl && methodEl) {
        const sections: UmlInterfaceSections = {
          interfaceName: sanitizeRichText(headerEl.innerHTML),
          methods: sanitizeRichText(methodEl.innerHTML),
        };
        const formatted = formatUmlInterfaceText(sections);
        const calcH = computeUmlInterfaceRequiredHeight(
          sections,
          shape.fontSize || 13,
          shape.width,
        );
        const domH = (headerEl?.offsetHeight || 0) + (methodEl?.offsetHeight || 0);
        const newHeight = Math.max(calcH, domH);
        this.recordGestureMutationIfNeeded();
        this.shapes.update((list) =>
          list.map((s) => (s.id === shapeId ? { ...s, text: formatted, height: newHeight } : s)),
        );
        this.emitDiagramChange();
      }
      return;
    }

    if (shape.type === 'er-table') {
      const headerEl = this.erTableHeaderEditor()?.nativeElement;
      const colsEl = this.erTableColumnsEditor()?.nativeElement;
      if (headerEl && colsEl) {
        const tableName =
          sanitizePlainText(headerEl.textContent ?? headerEl.innerHTML) || 'EntityName';
        const columnsRaw = normalizeHtmlToText(colsEl.innerHTML).trim();
        const formatted = `${tableName}\n---\n${columnsRaw}`;
        const parsed = parseErTableText(formatted);
        const calcH = computeErTableRequiredHeight(parsed, shape.fontSize || 13, shape.width);
        const domH = (headerEl.offsetHeight || 0) + (colsEl.offsetHeight || 0);
        const newHeight = Math.max(calcH, domH);
        this.recordGestureMutationIfNeeded();
        this.shapes.update((list) =>
          list.map((s) => (s.id === shapeId ? { ...s, text: formatted, height: newHeight } : s)),
        );
        this.emitDiagramChange();
      }
      return;
    }

    const sanitized =
      shape.type === 'frame'
        ? sanitizePlainText(editorEl.textContent ?? editorEl.innerHTML)
        : sanitizeRichText(editorEl.innerHTML);
    const nextHeight =
      shape.type === 'text-block'
        ? this.resolveAutoGrownTextBlockHeight(
            shape,
            sanitized || undefined,
            undefined,
            undefined,
            editorEl.scrollHeight,
          )
        : shape.height;
    this.recordGestureMutationIfNeeded();
    this.shapes.update((list) =>
      list.map((s) => (s.id === shapeId ? { ...s, text: sanitized, height: nextHeight } : s)),
    );
    this.emitDiagramChange();
  }

  private canEditShape(shape: CanvasShape): boolean {
    if (!this.readOnly()) {
      return true;
    }
    return (
      this.thinkMode() &&
      this.canViewerParticipate() &&
      shape.type === 'sticky-note' &&
      shape.authorName === this.currentUsername()
    );
  }

  toggleShapeFormat(shapeId: string, format: 'bold' | 'italic' | 'underline'): void {
    const targetShape = this.shapes().find((s) => s.id === shapeId);
    if (
      !targetShape ||
      targetShape.locked ||
      targetShape.type === 'frame' ||
      targetShape.type === 'image' ||
      !this.canEditShape(targetShape)
    ) {
      return;
    }

    const isCurrentlyEditing = this.editingShapeId() === shapeId;
    const editorEl = isCurrentlyEditing ? this.getActiveEditorElement() : null;

    if (isCurrentlyEditing && editorEl) {
      const sel = window.getSelection();
      if (
        this.savedEditorRange &&
        (!sel || sel.rangeCount === 0 || !editorEl.contains(sel.anchorNode))
      ) {
        try {
          editorEl.focus();
          sel?.removeAllRanges();
          sel?.addRange(this.savedEditorRange);
        } catch {
          // Ignored
        }
      }

      const currentSel = window.getSelection();
      const currentRange =
        currentSel && currentSel.rangeCount > 0 && !currentSel.getRangeAt(0).collapsed
          ? currentSel.getRangeAt(0)
          : this.savedEditorRange && !this.savedEditorRange.collapsed
            ? this.savedEditorRange
            : currentSel && currentSel.rangeCount > 0
              ? currentSel.getRangeAt(0)
              : this.savedEditorRange;
      const hasTextSelection =
        !!currentRange && !currentRange.collapsed && currentRange.toString().length > 0;

      if (hasTextSelection) {
        try {
          document.execCommand(format, false);
        } catch {
          // Fallback
        }
        this.persistActiveEditorContent(shapeId, editorEl);
        this.saveCurrentEditorSelection();
        editorEl.focus();
        return;
      }

      // No range selected (collapsed caret or cursor at start/end of text):
      // Toggle the format on the shape itself so that newly typed characters and the overall shape
      // take on the toggled format, and the toolbar button is visibly active.
      try {
        document.execCommand(format, false);
      } catch {
        // Fallback
      }
      this.recordGestureMutationIfNeeded();
      this.shapes.update((list) =>
        list.map((s) => {
          if (s.id !== shapeId) {
            return s;
          }
          const nextBold = format === 'bold' ? !s.isBold : s.isBold;
          const nextItalic = format === 'italic' ? !s.isItalic : s.isItalic;
          const nextUnderline = format === 'underline' ? !s.isUnderline : s.isUnderline;
          const nextHeight =
            s.type === 'text-block'
              ? this.resolveAutoGrownTextBlockHeight(s, s.text, s.fontSize, Boolean(nextBold))
              : s.height;
          return {
            ...s,
            isBold: nextBold,
            isItalic: nextItalic,
            isUnderline: nextUnderline,
            height: nextHeight,
          };
        }),
      );
      this.emitDiagramChange();
      editorEl.focus();
      this.saveCurrentEditorSelection();
      return;
    }

    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) => {
        if (s.id !== shapeId) {
          return s;
        }
        const nextBold = format === 'bold' ? !s.isBold : s.isBold;
        const nextItalic = format === 'italic' ? !s.isItalic : s.isItalic;
        const nextUnderline = format === 'underline' ? !s.isUnderline : s.isUnderline;
        const nextHeight =
          s.type === 'text-block'
            ? this.resolveAutoGrownTextBlockHeight(s, s.text, s.fontSize, Boolean(nextBold))
            : s.height;
        return {
          ...s,
          isBold: nextBold,
          isItalic: nextItalic,
          isUnderline: nextUnderline,
          height: nextHeight,
        };
      }),
    );
    this.emitDiagramChange();
  }

  adjustShapeFontSize(shapeId: string, delta: number): void {
    const targetShape = this.shapes().find((s) => s.id === shapeId);
    if (!targetShape || targetShape.locked || !this.canEditShape(targetShape)) {
      return;
    }
    this.recordGestureMutationIfNeeded();
    this.shapes.update((list) =>
      list.map((s) => {
        if (s.id !== shapeId) {
          return s;
        }
        const currentSize = s.fontSize || 14;
        const newSize = Math.max(8, Math.min(72, currentSize + delta));
        let newH = s.height;
        if (s.type === 'uml-class') {
          const sections = parseUmlClassText(s.text);
          newH = computeUmlClassRequiredHeight(sections, newSize, s.width);
        } else if (s.type === 'uml-interface') {
          const sections = parseUmlInterfaceText(s.text);
          newH = computeUmlInterfaceRequiredHeight(sections, newSize, s.width);
        } else if (s.type === 'er-table') {
          const parsed = parseErTableText(s.text);
          newH = computeErTableRequiredHeight(parsed, newSize, s.width);
        } else if (s.type === 'text-block') {
          newH = this.resolveAutoGrownTextBlockHeight(s, s.text, newSize, Boolean(s.isBold));
        }
        return { ...s, fontSize: newSize, height: newH };
      }),
    );
    this.emitDiagramChange();
  }

  setShapeFontSize(shapeId: string, size: number): void {
    const targetShape = this.shapes().find((s) => s.id === shapeId);
    if (!targetShape || targetShape.locked || !this.canEditShape(targetShape)) {
      return;
    }
    const boundedSize = Math.max(8, Math.min(72, size));
    this.recordGestureMutationIfNeeded();
    this.shapes.update((list) =>
      list.map((s) => {
        if (s.id !== shapeId) {
          return s;
        }
        let newH = s.height;
        if (s.type === 'uml-class') {
          const sections = parseUmlClassText(s.text);
          newH = computeUmlClassRequiredHeight(sections, boundedSize, s.width);
        } else if (s.type === 'uml-interface') {
          const sections = parseUmlInterfaceText(s.text);
          newH = computeUmlInterfaceRequiredHeight(sections, boundedSize, s.width);
        } else if (s.type === 'er-table') {
          const parsed = parseErTableText(s.text);
          newH = computeErTableRequiredHeight(parsed, boundedSize, s.width);
        } else if (s.type === 'text-block') {
          newH = this.resolveAutoGrownTextBlockHeight(s, s.text, boundedSize, Boolean(s.isBold));
        }
        return { ...s, fontSize: boundedSize, height: newH };
      }),
    );
    this.emitDiagramChange();
  }

  handleUmlClassSectionInput(
    shapeId: string,
    section: 'className' | 'attributes' | 'methods',
    headerEl: HTMLElement,
    attrEl: HTMLElement,
    methodEl: HTMLElement,
  ): void {
    const shape = this.shapes().find((s) => s.id === shapeId);
    if (!shape) {
      return;
    }
    const sections: UmlClassSections = {
      className: sanitizeRichText(headerEl.innerHTML),
      attributes: sanitizeRichText(attrEl.innerHTML),
      methods: sanitizeRichText(methodEl.innerHTML),
    };
    const formatted = formatUmlClassText(sections);
    const calcH = computeUmlClassRequiredHeight(sections, shape.fontSize || 13, shape.width);
    const domH =
      (headerEl?.offsetHeight || 0) + (attrEl?.offsetHeight || 0) + (methodEl?.offsetHeight || 0);
    const newHeight = Math.max(calcH, domH);

    this.recordGestureMutationIfNeeded();
    this.shapes.update((list) =>
      list.map((s) => (s.id === shapeId ? { ...s, text: formatted, height: newHeight } : s)),
    );
    this.emitDiagramChange();
  }

  handleUmlInterfaceSectionInput(
    shapeId: string,
    section: 'header' | 'methods',
    headerEl: HTMLElement,
    methodEl: HTMLElement,
  ): void {
    const shape = this.shapes().find((s) => s.id === shapeId);
    if (!shape) {
      return;
    }
    const sections: UmlInterfaceSections = {
      interfaceName: sanitizeRichText(headerEl.innerHTML),
      methods: sanitizeRichText(methodEl.innerHTML),
    };
    const formatted = formatUmlInterfaceText(sections);
    const calcH = computeUmlInterfaceRequiredHeight(sections, shape.fontSize || 13, shape.width);
    const domH = (headerEl?.offsetHeight || 0) + (methodEl?.offsetHeight || 0);
    const newHeight = Math.max(calcH, domH);

    this.recordGestureMutationIfNeeded();
    this.shapes.update((list) =>
      list.map((s) => (s.id === shapeId ? { ...s, text: formatted, height: newHeight } : s)),
    );
    this.emitDiagramChange();
  }

  handleErTableSectionInput(shapeId: string, headerEl: HTMLElement, colsEl: HTMLElement): void {
    const shape = this.shapes().find((s) => s.id === shapeId);
    if (!shape) {
      return;
    }
    const tableName = sanitizePlainText(headerEl.textContent ?? headerEl.innerHTML) || 'EntityName';
    const columnsRaw = normalizeHtmlToText(colsEl.innerHTML).trim();
    const formatted = `${tableName}\n---\n${columnsRaw}`;
    const parsed = parseErTableText(formatted);
    const calcH = computeErTableRequiredHeight(parsed, shape.fontSize || 13, shape.width);
    const domH = (headerEl.offsetHeight || 0) + (colsEl.offsetHeight || 0);
    const newHeight = Math.max(calcH, domH);

    this.recordGestureMutationIfNeeded();
    this.shapes.update((list) =>
      list.map((s) => (s.id === shapeId ? { ...s, text: formatted, height: newHeight } : s)),
    );
    this.emitDiagramChange();
  }

  handleUmlEditorFocusOut(event: FocusEvent, shapeId: string): void {
    const target = event.currentTarget as HTMLElement | null;
    const related = event.relatedTarget as Node | null;
    if (target && related && target.contains(related)) {
      return;
    }
    if (this.editingShapeId() === shapeId) {
      this.editingShapeId.set(null);
      this.endHistoryGesture();
    }
  }

  setShapeTextAlign(shapeId: string, align: 'left' | 'center' | 'right'): void {
    const targetShape = this.shapes().find((s) => s.id === shapeId);
    if (!targetShape || targetShape.locked || !this.canEditShape(targetShape)) {
      return;
    }
    this.recordGestureMutationIfNeeded();
    this.shapes.update((list) =>
      list.map((s) => (s.id === shapeId ? { ...s, textAlign: align } : s)),
    );
    this.emitDiagramChange();
  }

  setShapeVerticalAlign(shapeId: string, align: 'top' | 'middle' | 'bottom'): void {
    const targetShape = this.shapes().find((s) => s.id === shapeId);
    if (!targetShape || targetShape.locked || !this.canEditShape(targetShape)) {
      return;
    }
    this.recordGestureMutationIfNeeded();
    this.shapes.update((list) =>
      list.map((s) => (s.id === shapeId ? { ...s, verticalAlign: align } : s)),
    );
    this.emitDiagramChange();
  }

  toggleStickyAuthorVisibility(shapeId: string): void {
    const targetShape = this.shapes().find((s) => s.id === shapeId);
    if (!targetShape || !this.canEditShape(targetShape)) {
      return;
    }
    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) =>
        s.id === shapeId ? { ...s, showAuthor: s.showAuthor === false ? true : false } : s,
      ),
    );
    this.emitDiagramChange();
  }

  isShapeMasked(shape: CanvasShape): boolean {
    if (!this.thinkMode()) {
      return false;
    }
    if (this.thinkModePhase() !== 'ideate') {
      return false;
    }
    const config = this.thinkModeConfig();
    if (!config?.hideOthersWriting) {
      return false;
    }
    if (this.facilitatorReveal()) {
      return false;
    }
    if (shape.type !== 'sticky-note') {
      return false;
    }
    const current = this.currentUsername();
    if (!current) {
      return true;
    }
    if (shape.authorName === current) {
      return false;
    }
    if (config.groups && config.groups.length > 0) {
      const userGroups = config.groups.filter((g) => g.memberUsernames.includes(current));
      for (const g of userGroups) {
        if (shape.authorName && g.memberUsernames.includes(shape.authorName)) {
          return false;
        }
      }
    }
    return true;
  }

  pullStickyNoteFromPad(padShape: CanvasShape): void {
    const newX = padShape.x + padShape.width + 20;
    const newY = padShape.y;
    const note = this.createShape('sticky-note', { x: newX + 60, y: newY + 60 });
    this.selectShape(note.id);
  }

  handleStickyVote(event: { shape: CanvasShape; delta: 1 | -1 }): void {
    if (!this.isVotingPhase()) {
      return;
    }
    const username = this.currentUsername();
    if (!username) {
      return;
    }
    const currentCount = Math.max(0, Math.round(event.shape.votes?.[username] ?? 0));
    if (event.delta > 0 && this.remainingVotes() <= 0) {
      return;
    }
    if (event.delta < 0 && currentCount <= 0) {
      return;
    }

    const nextCount = currentCount + event.delta;
    const nextVotes: Record<string, number> = { ...(event.shape.votes ?? {}) };
    if (nextCount > 0) {
      nextVotes[username] = nextCount;
    } else {
      delete nextVotes[username];
    }

    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) =>
        s.id === event.shape.id
          ? { ...s, votes: Object.keys(nextVotes).length > 0 ? nextVotes : undefined }
          : s,
      ),
    );
    this.emitDiagramChange();
  }

  focusShapeById(shapeId: string): void {
    const shape = this.shapes().find((s) => s.id === shapeId);
    if (!shape) {
      return;
    }
    this.selectedShapeIds.set(new Set([shapeId]));
    this.selectedConnectionIds.set(new Set());
    this.panToWorldCenter({ x: shape.x + shape.width / 2, y: shape.y + shape.height / 2 });
  }

  getShapeFittingFontSize(shape: CanvasShape): number {
    return computeFittingFontSize(shape.text, shape.width, shape.height, shape.fontSize || 14);
  }

  handleRichTextKeydown(event: KeyboardEvent, shapeId: string, editorEl: HTMLElement): void {
    event.stopPropagation();
    const currentShape = this.shapes().find((s) => s.id === shapeId);
    if (currentShape?.type === 'frame' && event.key === 'Enter') {
      event.preventDefault();
      this.finishEditingShapeText(shapeId, editorEl.textContent ?? editorEl.innerHTML);
      return;
    }
    if (event.ctrlKey || event.metaKey) {
      const key = event.key.toLowerCase();
      if (key === 'b') {
        event.preventDefault();
        this.toggleShapeFormat(shapeId, 'bold');
        return;
      }
      if (key === 'i') {
        event.preventDefault();
        this.toggleShapeFormat(shapeId, 'italic');
        return;
      }
      if (key === 'u') {
        event.preventDefault();
        this.toggleShapeFormat(shapeId, 'underline');
        return;
      }
    }
    if (event.key === 'Escape') {
      event.preventDefault();
      const raw =
        currentShape?.type === 'frame'
          ? (editorEl.textContent ?? editorEl.innerHTML)
          : editorEl.innerHTML;
      this.finishEditingShapeText(shapeId, raw);
    }
  }

  getConnectionFillColor(strokeColor: string): string {
    const preset = this.canvasColorPresets.find((p) => p.stroke === strokeColor);
    return preset ? preset.fill : 'var(--mat-sys-surface)';
  }

  getConnectionTextColor(strokeColor: string): string {
    if (strokeColor.includes('inverse')) {
      return 'var(--canvas-color-inverse-text)';
    }
    return strokeColor;
  }

  resetConnectionWaypoints(connId: string): void {
    this.pushUndoSnapshot();
    this.updateConnection(connId, { waypoints: [] });
    this.selectConnection(connId);
  }

  handleSegmentDblClick(event: MouseEvent, connId: string): void {
    event.stopPropagation();
    this.resetConnectionWaypoints(connId);
  }

  // Interaction tracking state
  readonly isPanning = signal<boolean>(false);
  isSpacePressed = false;
  private hasDraggedDuringPan = false;
  private preventContextMenuUntil = 0;
  private lastPointerPos: CanvasPoint | null = null;
  private activePointers = new Map<number, CanvasPoint>();
  private initialPinchDistance: number | null = null;
  private initialPinchZoom = 1.0;
  private pinchStartWorldPoint: CanvasPoint | null = null;
  private isTwoFingerGesture = false;
  private touchPanStartScreenPos: CanvasPoint | null = null;
  private lastTouchWasDrag = false;
  private shapeMoveStartScreenPos: CanvasPoint | null = null;
  private hasCrossedShapeMoveThreshold = false;

  // Drag-to-size newly created shape state
  private isDragSizingNewShape = false;
  private dragSizeShapeId: string | null = null;
  private dragSizeShapeType: ShapeType | null = null;
  private dragSizeAnchorWorld: CanvasPoint | null = null;
  private dragSizeStartScreen: CanvasPoint | null = null;
  private hasCrossedDragSizeThreshold = false;

  // View child & service references
  private readonly elementRef = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly destroyRef = inject(DestroyRef);
  private readonly clipboardService = inject(CanvasClipboardService);
  readonly fullscreenService = inject(FullscreenService);
  readonly selectionToolsDockRef = viewChild<ElementRef<HTMLElement>>('selectionToolsDock');
  readonly connectionToolsDockRef = viewChild<ElementRef<HTMLElement>>('connectionToolsDock');
  readonly connTextInput = viewChild<ElementRef<HTMLInputElement>>('textInput');
  readonly shapeRichTextEditor = viewChild<ElementRef<HTMLElement>>('shapeTextEditor');
  readonly umlClassHeaderEditor = viewChild<ElementRef<HTMLElement>>('umlClassHeaderEditor');
  readonly umlClassAttrEditor = viewChild<ElementRef<HTMLElement>>('umlClassAttrEditor');
  readonly umlClassMethodEditor = viewChild<ElementRef<HTMLElement>>('umlClassMethodEditor');
  readonly umlIfaceHeaderEditor = viewChild<ElementRef<HTMLElement>>('umlIfaceHeaderEditor');
  readonly umlIfaceMethodEditor = viewChild<ElementRef<HTMLElement>>('umlIfaceMethodEditor');
  readonly erTableHeaderEditor = viewChild<ElementRef<HTMLElement>>('erTableHeaderEditor');
  readonly erTableColumnsEditor = viewChild<ElementRef<HTMLElement>>('erTableColumnsEditor');
  readonly imageFileInputRef = viewChild<ElementRef<HTMLInputElement>>('imageFileInput');

  // Persistence state tracking
  private lastLoadedDataJson: string | null | undefined = undefined;
  private lastEmittedJson: string | null = null;
  private hasLoadedInitialData = false;
  private isApplyingExternalData = false;
  private lastDragEmitTime = 0;
  private dragEmitTimer: ReturnType<typeof setTimeout> | null = null;

  private isActivelyDragging(): boolean {
    return (
      this.isMovingShapes ||
      (this.isDragSizingNewShape && this.hasCrossedDragSizeThreshold) ||
      this.isResizing ||
      this.isDraggingSegment ||
      this.isDraggingWaypoint ||
      this.draggingEndpoint() !== null
    );
  }

  private emitDiagramChange(): void {
    if (!this.hasLoadedInitialData || !this.canMutateCanvas()) {
      return;
    }
    const shapes = this.shapes();
    const connections = this.connections();
    const diagramData: CanvasDiagramData = {
      shapes,
      connections,
      zoom: this.zoom(),
      panX: this.panX(),
      panY: this.panY(),
    };
    this.lastEmittedJson = JSON.stringify({ shapes, connections });
    this.lastLoadedDataJson = JSON.stringify(diagramData);
    this.diagramChange.emit(diagramData);
  }

  private emitThrottledDragDiagramChange(): void {
    const now = performance.now();
    if (this.dragEmitTimer) {
      clearTimeout(this.dragEmitTimer);
      this.dragEmitTimer = null;
    }

    if (now - this.lastDragEmitTime > 35) {
      this.lastDragEmitTime = now;
      this.emitDiagramChange();
    } else {
      this.dragEmitTimer = setTimeout(() => {
        this.dragEmitTimer = null;
        this.lastDragEmitTime = performance.now();
        this.emitDiagramChange();
      }, 40);
    }
  }

  private flushDragDiagramChange(): void {
    if (this.dragEmitTimer) {
      clearTimeout(this.dragEmitTimer);
      this.dragEmitTimer = null;
    }
    this.lastDragEmitTime = performance.now();
    this.emitDiagramChange();
  }

  constructor() {
    const hostEl = this.elementRef.nativeElement as HTMLElement;
    const syncViewportSize = (): void => {
      const w = hostEl.clientWidth;
      const h = hostEl.clientHeight;
      if (w > 0 && h > 0) {
        this.viewportSize.set({ width: w, height: h });
      }
    };
    syncViewportSize();
    if (typeof ResizeObserver !== 'undefined') {
      const observer = new ResizeObserver(() => syncViewportSize());
      observer.observe(hostEl);
      this.destroyRef.onDestroy(() => observer.disconnect());
    }

    effect(() => {
      const editShapeId = this.editingShapeId();
      const selected = this.selectedShapeIds();
      const activeSelectionId =
        editShapeId ?? (selected.size === 1 ? Array.from(selected)[0] : null);
      const isTyping = editShapeId !== null;
      const key = `${isTyping ? '1' : '0'}:${activeSelectionId ?? ''}`;
      if (key === this.lastEmittedPresenceKey) {
        return;
      }
      this.lastEmittedPresenceKey = key;
      this.presenceChange.emit({ isTyping, activeSelectionId });
    });

    effect(() => {
      const editId = this.editingConnectionId();
      const inputRef = this.connTextInput();
      if (editId && inputRef) {
        inputRef.nativeElement.focus();
        inputRef.nativeElement.select();
      }
    });

    effect(() => {
      const editShapeId = this.editingShapeId();
      if (!editShapeId) {
        return;
      }
      const shape = untracked(() => this.shapes().find((s) => s.id === editShapeId));
      if (!shape) {
        return;
      }

      const headerEl = this.umlClassHeaderEditor()?.nativeElement;
      const attrEl = this.umlClassAttrEditor()?.nativeElement;
      const methodEl = this.umlClassMethodEditor()?.nativeElement;
      const ifaceHeaderEl = this.umlIfaceHeaderEditor()?.nativeElement;
      const ifaceMethodEl = this.umlIfaceMethodEditor()?.nativeElement;
      const erHeaderEl = this.erTableHeaderEditor()?.nativeElement;
      const erColsEl = this.erTableColumnsEditor()?.nativeElement;
      const editorEl = this.shapeRichTextEditor()?.nativeElement;

      const isAnyFocused =
        document.activeElement &&
        (document.activeElement === headerEl ||
          document.activeElement === attrEl ||
          document.activeElement === methodEl ||
          document.activeElement === ifaceHeaderEl ||
          document.activeElement === ifaceMethodEl ||
          document.activeElement === erHeaderEl ||
          document.activeElement === erColsEl ||
          document.activeElement === editorEl ||
          headerEl?.contains(document.activeElement) ||
          attrEl?.contains(document.activeElement) ||
          methodEl?.contains(document.activeElement) ||
          ifaceHeaderEl?.contains(document.activeElement) ||
          ifaceMethodEl?.contains(document.activeElement) ||
          erHeaderEl?.contains(document.activeElement) ||
          erColsEl?.contains(document.activeElement) ||
          editorEl?.contains(document.activeElement));

      if (isAnyFocused) {
        return;
      }

      this.focusShapeTextEditor(shape, this.activeUmlSection);
    });

    effect(() => {
      const dataJson = this.initialCanvasData();
      untracked(() => {
        if (!this.hasLoadedInitialData || dataJson !== this.lastLoadedDataJson) {
          this.loadCanvasData(dataJson);
        }
      });
    });

    effect(() => {
      const shapes = this.shapes();
      const connections = this.connections();
      untracked(() => {
        if (this.isApplyingExternalData) {
          this.isApplyingExternalData = false;
          return;
        }
        if (!this.hasLoadedInitialData || !this.canMutateCanvas()) {
          return;
        }
        if (this.isActivelyDragging()) {
          return;
        }
        const currentJson = JSON.stringify({ shapes, connections });
        if (currentJson === this.lastEmittedJson) {
          return;
        }
        this.lastEmittedJson = currentJson;
        const diagramData: CanvasDiagramData = {
          shapes,
          connections,
          zoom: this.zoom(),
          panX: this.panX(),
          panY: this.panY(),
        };
        this.lastLoadedDataJson = JSON.stringify(diagramData);
        this.diagramChange.emit(diagramData);
      });
    });
  }

  public applyExternalDiagramData(diagramData: CanvasDiagramData): void {
    this.isApplyingExternalData = true;
    if (this.isMovingShapes && this.shapeInitialPositions.size > 0) {
      // Preserve shapes currently being dragged locally, update all others
      const currentShapes = this.shapes();
      const draggedShapeMap = new Map<string, CanvasShape>();
      for (const s of currentShapes) {
        if (this.shapeInitialPositions.has(s.id)) {
          draggedShapeMap.set(s.id, s);
        }
      }
      const mergedShapes = diagramData.shapes.map((remoteShape) => {
        const localDragged = draggedShapeMap.get(remoteShape.id);
        return localDragged ?? remoteShape;
      });
      this.shapes.set(mergedShapes);
    } else {
      this.shapes.set(diagramData.shapes);
    }
    this.connections.set(diagramData.connections);
    this.lastEmittedJson = JSON.stringify({
      shapes: this.shapes(),
      connections: diagramData.connections,
    });
    this.lastLoadedDataJson = JSON.stringify(diagramData);
  }

  loadCanvasData(dataJson: string | null): void {
    this.lastLoadedDataJson = dataJson;
    this.hasLoadedInitialData = true;
    if (!dataJson) {
      this.shapes.set([]);
      this.connections.set([]);
      this.lastEmittedJson = JSON.stringify({ shapes: [], connections: [] });
      return;
    }

    try {
      const parsed: CanvasDiagramData = JSON.parse(dataJson);
      const shapes = Array.isArray(parsed.shapes) ? parsed.shapes : [];
      const connections = Array.isArray(parsed.connections) ? parsed.connections : [];
      this.shapes.set(shapes);
      this.connections.set(connections);
      if (typeof parsed.zoom === 'number' && parsed.zoom > 0) {
        this.zoom.set(parsed.zoom);
      }
      if (typeof parsed.panX === 'number') {
        this.panX.set(parsed.panX);
      }
      if (typeof parsed.panY === 'number') {
        this.panY.set(parsed.panY);
      }
      this.lastEmittedJson = JSON.stringify({ shapes, connections });
    } catch {
      this.shapes.set([]);
      this.connections.set([]);
      this.lastEmittedJson = JSON.stringify({ shapes: [], connections: [] });
    }
  }

  // Computed zoom percentage formatted string
  readonly zoomPercentage = computed(() => `${Math.round(this.zoom() * 100)}%`);

  // Computed CSS transform matrix for canvas content layer
  readonly contentTransform = computed(() => {
    return `matrix(${this.zoom()}, 0, 0, ${this.zoom()}, ${this.panX()}, ${this.panY()})`;
  });

  // Background styling computed with dynamic adaptive grid step based on zoom level
  readonly backgroundStyles = computed(() => {
    const scale = this.zoom();
    const bgType = this.backgroundType();
    const panX = this.panX();
    const panY = this.panY();

    let bgSize = '';
    if (bgType === BoardBackgroundType.GridLines || bgType === BoardBackgroundType.GridDots) {
      const baseSize =
        bgType === BoardBackgroundType.GridLines
          ? CANVAS_CONSTANTS.GRID_SIZE
          : CANVAS_CONSTANTS.DOT_GRID_SIZE;

      let multiplier = 1;
      while (baseSize * scale * multiplier < 18) {
        multiplier *= 2;
      }
      while (baseSize * scale * multiplier > 72) {
        multiplier /= 2;
      }

      const size = baseSize * scale * multiplier;
      bgSize = `${size}px ${size}px`;
    }

    return {
      backgroundPosition: `${panX}px ${panY}px`,
      ...(bgSize ? { backgroundSize: bgSize } : {}),
    };
  });

  readonly isGridLines = computed(() => this.backgroundType() === BoardBackgroundType.GridLines);
  readonly isGridDots = computed(() => this.backgroundType() === BoardBackgroundType.GridDots);

  // Coordinate conversion helper methods
  screenToWorld(screenPoint: CanvasPoint): CanvasPoint {
    const rect = this.elementRef.nativeElement.getBoundingClientRect();
    const relativeX = screenPoint.x - rect.left;
    const relativeY = screenPoint.y - rect.top;
    return {
      x: (relativeX - this.panX()) / this.zoom(),
      y: (relativeY - this.panY()) / this.zoom(),
    };
  }

  worldToScreen(worldPoint: CanvasPoint): CanvasPoint {
    const rect = this.elementRef.nativeElement.getBoundingClientRect();
    return {
      x: worldPoint.x * this.zoom() + this.panX() + rect.left,
      y: worldPoint.y * this.zoom() + this.panY() + rect.top,
    };
  }

  // Zoom actions
  zoomIn(): void {
    const rect = this.elementRef.nativeElement.getBoundingClientRect();
    const focal = { x: rect.width / 2, y: rect.height / 2 };
    this.zoomTo(this.zoom() * 1.25, focal);
  }

  zoomOut(): void {
    const rect = this.elementRef.nativeElement.getBoundingClientRect();
    const focal = { x: rect.width / 2, y: rect.height / 2 };
    this.zoomTo(this.zoom() / 1.25, focal);
  }

  resetZoom(): void {
    const rect = this.elementRef.nativeElement.getBoundingClientRect();
    const focal = { x: rect.width / 2, y: rect.height / 2 };
    this.zoomTo(CANVAS_CONSTANTS.DEFAULT_ZOOM, focal);
  }

  resetView(): void {
    this.zoom.set(CANVAS_CONSTANTS.DEFAULT_ZOOM);
    this.panX.set(0);
    this.panY.set(0);
    this.emitTransformChange();
  }

  zoomTo(targetZoom: number, focalPoint?: CanvasPoint): void {
    const clampedZoom = Math.min(
      CANVAS_CONSTANTS.MAX_ZOOM,
      Math.max(CANVAS_CONSTANTS.MIN_ZOOM, targetZoom),
    );

    const currentZoom = this.zoom();
    if (Math.abs(clampedZoom - currentZoom) < 0.0001) {
      return;
    }

    const focal = focalPoint ?? {
      x: this.elementRef.nativeElement.clientWidth / 2,
      y: this.elementRef.nativeElement.clientHeight / 2,
    };

    const worldX = (focal.x - this.panX()) / currentZoom;
    const worldY = (focal.y - this.panY()) / currentZoom;

    const newPanX = focal.x - worldX * clampedZoom;
    const newPanY = focal.y - worldY * clampedZoom;

    this.zoom.set(clampedZoom);
    this.panX.set(newPanX);
    this.panY.set(newPanY);
    this.emitTransformChange();
  }

  panBy(deltaX: number, deltaY: number): void {
    this.panX.update((x) => x + deltaX);
    this.panY.update((y) => y + deltaY);
    this.emitTransformChange();
  }

  // Event handlers
  handleContextMenu(event: MouseEvent): void {
    event.preventDefault();
    if (this.isPanning() || Date.now() < this.preventContextMenuUntil || this.readOnly()) {
      this.contextMenuState.set(null);
      return;
    }

    const targetEl = event.target as HTMLElement | null;
    if (this.isUiControlTarget(targetEl)) {
      return;
    }

    const hostEl = this.elementRef.nativeElement as HTMLElement;
    const hostRect = hostEl.getBoundingClientRect();
    const worldPos = this.screenToWorld({ x: event.clientX, y: event.clientY });

    const connGroupEl = targetEl?.closest('g.connection-group') as Element | null;
    const connId = connGroupEl?.getAttribute('data-connection-id');
    const shapeEl = (targetEl?.closest('.shape-container') ||
      targetEl?.closest('app-canvas-shape')) as HTMLElement | null;
    const shapeId = shapeEl?.getAttribute('data-shape-id') || this.findShapeAtPoint(worldPos)?.id;

    let menuTarget: 'shape' | 'connection' | 'canvas' = 'canvas';
    if (connId) {
      if (!this.isConnectionSelected(connId)) {
        this.selectConnection(connId, false);
      }
      menuTarget = 'connection';
    } else if (shapeId) {
      if (!this.isShapeSelected(shapeId)) {
        this.selectShape(shapeId, false);
      }
      menuTarget = 'shape';
    } else if (this.selectedShapeIds().size > 0) {
      const box = this.selectionBox();
      if (
        box &&
        worldPos.x >= box.minX &&
        worldPos.x <= box.maxX &&
        worldPos.y >= box.minY &&
        worldPos.y <= box.maxY
      ) {
        menuTarget = 'shape';
      } else {
        this.clearSelection();
      }
    }

    const menuMaxW = 220;
    const menuMaxH = 340;
    const localX = Math.max(8, Math.min(hostRect.width - menuMaxW, event.clientX - hostRect.left));
    const localY = Math.max(8, Math.min(hostRect.height - menuMaxH, event.clientY - hostRect.top));

    const nextState: CanvasContextMenuState = {
      x: Math.round(localX),
      y: Math.round(localY),
      worldPos,
      target: menuTarget,
    };
    this.contextMenuState.set(nextState);

    const anchorEl = this.contextMenuAnchor()?.nativeElement;
    if (anchorEl) {
      anchorEl.style.left = `${nextState.x}px`;
      anchorEl.style.top = `${nextState.y}px`;
    }

    const trigger = this.contextMenuTrigger();
    if (trigger) {
      if (trigger.menuOpen) {
        trigger.closeMenu();
      }
      trigger.openMenu();
    }
  }

  closeContextMenu(): void {
    if (this.contextMenuState() !== null) {
      this.contextMenuState.set(null);
    }
    const trigger = this.contextMenuTrigger();
    if (trigger?.menuOpen) {
      trigger.closeMenu();
    }
  }

  onContextMenuClosed(): void {
    if (this.contextMenuState() !== null) {
      this.contextMenuState.set(null);
    }
  }

  private lastTrackpadGestureTime = 0;

  isTrackpadWheel(event: WheelEvent): boolean {
    // 1. Line or Page deltaMode is exclusively emitted by physical mice (e.g. Firefox line scrolling).
    if (event.deltaMode !== 0) {
      return false;
    }

    const absX = Math.abs(event.deltaX);
    const absY = Math.abs(event.deltaY);

    // 2. Fractional deltas are a telltale signature of precision trackpad scrolling.
    const isFractional = absX % 1 !== 0 || absY % 1 !== 0;
    if (isFractional) {
      this.lastTrackpadGestureTime = Date.now();
      return true;
    }

    // 3. Simultaneous horizontal and vertical scrolling (2D diagonal swipe) is characteristic of trackpads.
    if (absX > 0 && absY > 0) {
      this.lastTrackpadGestureTime = Date.now();
      return true;
    }

    // 4. Very small deltas (< 20px) at the start or end of a continuous swipe indicate trackpads.
    // (Physical mouse wheels emit discrete notches: typically >= 40px, standard 100px or 120px).
    if ((absY > 0 && absY < 20) || (absX > 0 && absX < 20)) {
      this.lastTrackpadGestureTime = Date.now();
      return true;
    }

    // 5. Inertial momentum / ongoing gesture: if trackpad was detected within the last 350ms,
    // continue treating deceleration events as trackpad scrolling.
    if (Date.now() - this.lastTrackpadGestureTime < 350) {
      this.lastTrackpadGestureTime = Date.now();
      return true;
    }

    // 6. If deltaX is 0 and deltaY is a discrete large integer (>= 20px, e.g. 50, 100, 120), it's a mouse wheel.
    if (absX === 0 && absY >= 20) {
      return false;
    }

    // 7. If deltaY is 0 and deltaX is horizontal scroll (e.g. mouse thumb wheel), treat as pan.
    if (absY === 0 && absX > 0) {
      return true;
    }

    return false;
  }

  handleWheel(event: WheelEvent): void {
    event.preventDefault();
    this.closeContextMenu();
    this.userManualViewportInteraction.emit();

    const rect = this.elementRef.nativeElement.getBoundingClientRect();
    const focalPoint: CanvasPoint = {
      x: event.clientX - rect.left,
      y: event.clientY - rect.top,
    };

    if (event.ctrlKey || event.metaKey) {
      const zoomFactor = Math.exp(-event.deltaY * 0.005);
      this.zoomTo(this.zoom() * zoomFactor, focalPoint);
      return;
    }

    if (event.shiftKey) {
      const delta = event.deltaY !== 0 ? event.deltaY : event.deltaX;
      this.panBy(-delta, 0);
      return;
    }

    if (this.isTrackpadWheel(event)) {
      this.panBy(-event.deltaX, -event.deltaY);
    } else {
      // Physical mouse wheel: zoom centered at mouse cursor position
      const zoomFactor = event.deltaY > 0 ? 1 / 1.15 : 1.15;
      this.zoomTo(this.zoom() * zoomFactor, focalPoint);
    }
  }

  // Shape Management & Selection API
  isShapeSelected(id: string): boolean {
    return this.selectedShapeIds().has(id);
  }

  // Tool dragging from dock state
  readonly draggingTool = signal<ShapeType | null>(null);
  private toolDragStartPos: CanvasPoint | null = null;
  private hasToolDragStarted = false;
  private suppressNextToolClick = false;

  readonly isCatalogToolActive = computed<boolean>(() => {
    const tool = this.activeTool();
    const mainDockTools: ActiveTool[] = [
      'select',
      'pan',
      'connection',
      'comment',
      'rectangle',
      'rounded-rectangle',
      'ellipse',
      'diamond',
      'text-block',
      'sticky-note',
      'frame',
    ];
    return !mainDockTools.includes(tool);
  });

  readonly activeCatalogItem = computed<CatalogShapeItem | undefined>(() => {
    const tool = this.activeTool();
    return this.shapeCatalog.find((item) => item.type === tool);
  });

  handleToolButtonClick(tool: ActiveTool): void {
    if (this.suppressNextToolClick) {
      this.suppressNextToolClick = false;
      return;
    }
    this.setActiveTool(tool);
  }

  setActiveTool(tool: ActiveTool): void {
    if (this.suppressNextToolClick) {
      this.suppressNextToolClick = false;
      return;
    }
    if (this.readOnly() && tool !== 'select' && tool !== 'pan') {
      if (!this.thinkMode() || !this.canViewerParticipate() || tool !== 'sticky-note') {
        return;
      }
    }
    if (this.inProgressConnection()) {
      this.inProgressConnection.set(null);
      this.connectionStartScreenPos = null;
    }
    this.snappedAnchorPreview.set(null);

    if (this.isDragSizingNewShape) {
      this.isDragSizingNewShape = false;
      this.dragSizeShapeId = null;
      this.dragSizeShapeType = null;
      this.dragSizeAnchorWorld = null;
      this.dragSizeStartScreen = null;
      this.hasCrossedDragSizeThreshold = false;
    }
    this.snappedAnchorPreview.set(null);
    this.isDragSizingNewShape = false;
    this.dragSizeShapeId = null;
    this.dragSizeShapeType = null;
    this.dragSizeAnchorWorld = null;
    this.dragSizeStartScreen = null;
    this.hasCrossedDragSizeThreshold = false;
    // If user clicks an already-active shape creation tool, directly insert one into center of viewport
    if (
      tool !== 'select' &&
      tool !== 'pan' &&
      tool !== 'connection' &&
      this.activeTool() === tool
    ) {
      this.createShapeAtCenter(tool as ShapeType);
      return;
    }
    this.activeTool.set(tool);
  }

  createShapeAtCenter(type: ShapeType = 'rectangle'): CanvasShape {
    const rect = this.elementRef.nativeElement.getBoundingClientRect();
    const centerX = rect.width > 0 ? rect.left + rect.width / 2 : 400;
    const centerY = rect.height > 0 ? rect.top + rect.height / 2 : 300;
    const centerWorld = this.screenToWorld({ x: centerX, y: centerY });
    const shape = this.createShape(type, centerWorld);
    this.emitDiagramChange();
    return shape;
  }

  handleToolPointerDown(event: PointerEvent, tool: ShapeType): void {
    if (this.readOnly() || event.pointerType === 'touch') {
      return;
    }
    this.suppressNextToolClick = false;
    this.toolDragStartPos = { x: event.clientX, y: event.clientY };
    this.hasToolDragStarted = false;
    this.draggingTool.set(tool);
    try {
      (event.currentTarget as HTMLElement)?.setPointerCapture(event.pointerId);
    } catch {
      // Ignored
    }
  }

  handleToolPointerMove(event: PointerEvent): void {
    const tool = this.draggingTool();
    if (!tool || !this.toolDragStartPos) {
      return;
    }
    const dist = Math.hypot(
      event.clientX - this.toolDragStartPos.x,
      event.clientY - this.toolDragStartPos.y,
    );
    if (dist > 6) {
      this.hasToolDragStarted = true;
    }
  }

  handleToolPointerUp(event: PointerEvent): void {
    const tool = this.draggingTool();
    if (tool && this.hasToolDragStarted) {
      const dockEl = (this.elementRef.nativeElement as HTMLElement).querySelector(
        '.canvas-tools-dock',
      );
      const dockRect = dockEl?.getBoundingClientRect();
      const isReleasedOverDock =
        dockRect &&
        dockRect.width > 0 &&
        event.clientX >= dockRect.left &&
        event.clientX <= dockRect.right &&
        event.clientY >= dockRect.top &&
        event.clientY <= dockRect.bottom;

      if (!isReleasedOverDock) {
        this.suppressNextToolClick = true;
        const worldPoint = this.screenToWorld({ x: event.clientX, y: event.clientY });
        this.createShape(tool, worldPoint);
        this.activeTool.set('select');
        this.emitDiagramChange();
        setTimeout(() => {
          this.suppressNextToolClick = false;
        }, 100);
      }
    }
    this.draggingTool.set(null);
    this.toolDragStartPos = null;
    this.hasToolDragStarted = false;
  }

  handleDoubleClick(event: MouseEvent): void {
    if (this.readOnly()) {
      return;
    }
    const target = event.target as HTMLElement | null;
    if (
      target &&
      (target.closest('.canvas-tools-dock') ||
        target.closest('.canvas-controls-dock') ||
        target.closest('.connection-text-editor') ||
        target.closest('.selection-tools-dock') ||
        target.closest('.selection-toolbar-dock') ||
        target.closest('.connection-tools-dock') ||
        target.closest('.connection-toolbar-dock') ||
        target.closest('.welcome-card') ||
        target.closest('.frames-navigator-sidebar') ||
        target.closest('.shape-text-inline-editor-wrapper') ||
        target.closest('button') ||
        target.closest('[role="toolbar"]') ||
        target.closest('[role="menu"]') ||
        target.closest('[role="dialog"]') ||
        target.closest('.mat-mdc-button-base') ||
        target.closest('.mat-mdc-menu-panel') ||
        target.closest('.cdk-overlay-container'))
    ) {
      return;
    }

    // 1. If double-clicking over an existing shape (via DOM target or coordinates), start editing its text!
    const shapeEl = (target?.closest('.shape-container') ||
      target?.closest('app-canvas-shape')) as HTMLElement | null;
    const shapeIdFromDom = shapeEl?.getAttribute('data-shape-id');
    const umlSection =
      target?.closest('[data-uml-section]')?.getAttribute('data-uml-section') ||
      target?.closest('[data-er-section]')?.getAttribute('data-er-section') ||
      undefined;
    const section = umlSection as 'header' | 'attributes' | 'methods' | 'columns' | undefined;
    if (shapeIdFromDom) {
      this.startEditingShapeText(shapeIdFromDom, section);
      return;
    }

    const worldPoint = this.screenToWorld({ x: event.clientX, y: event.clientY });
    const targetShape = this.findShapeAtPoint(worldPoint);
    if (targetShape) {
      this.startEditingShapeText(targetShape.id, section);
      return;
    }

    // 2. Ignore connection layers
    if (
      target &&
      (target.closest('.canvas-connections-layer') ||
        target.closest('.canvas-connection-handles-layer') ||
        target.closest('.connection-group'))
    ) {
      return;
    }

    // 3. Double-clicking on empty canvas creates a rectangle
    const newShape = this.createShape('rectangle', worldPoint);
    this.emitDiagramChange();
    this.startEditingShapeText(newShape.id);
  }

  findShapeAtPoint(point: CanvasPoint): CanvasShape | null {
    const sorted = [...this.shapes()].sort((a, b) => b.zIndex - a.zIndex);
    for (const shape of sorted) {
      if (shape.type !== 'frame' && this.isPointInsideShape(point, shape)) {
        return shape;
      }
    }
    for (const shape of sorted) {
      if (shape.type === 'frame' && this.isPointInsideShape(point, shape)) {
        return shape;
      }
    }
    return null;
  }

  private isPointInsideShape(point: CanvasPoint, shape: CanvasShape): boolean {
    return (
      point.x >= shape.x &&
      point.x <= shape.x + shape.width &&
      point.y >= shape.y &&
      point.y <= shape.y + shape.height
    );
  }

  clearSelection(): void {
    if (this.editingShapeId()) {
      this.commitActiveEditingText();
    }
    if (this.editingConnectionId()) {
      const connId = this.editingConnectionId()!;
      const inputEl = this.connTextInput()?.nativeElement;
      if (inputEl) {
        this.finishEditingConnectionText(connId, inputEl.value);
      } else {
        this.editingConnectionId.set(null);
      }
    }
    this.selectedShapeIds.set(new Set<string>());
    this.selectedConnectionIds.set(new Set<string>());
  }

  selectAll(): void {
    if (this.readOnly()) {
      return;
    }
    if (this.editingShapeId()) {
      this.commitActiveEditingText();
    }
    const connId = this.editingConnectionId();
    if (connId) {
      const inputEl = this.connTextInput()?.nativeElement;
      if (inputEl) {
        this.finishEditingConnectionText(connId, inputEl.value);
      } else {
        this.editingConnectionId.set(null);
      }
    }
    const allShapeIds = new Set(this.shapes().map((s) => s.id));
    const allConnIds = new Set(this.connections().map((c) => c.id));
    this.selectedShapeIds.set(allShapeIds);
    this.selectedConnectionIds.set(allConnIds);
  }

  selectShape(id: string, multiSelect = false): void {
    if (this.editingShapeId() && this.editingShapeId() !== id) {
      this.commitActiveEditingText();
    }
    const current = new Set(this.selectedShapeIds());
    const targetShape = this.shapes().find((s) => s.id === id);
    const idsToSelect =
      targetShape && targetShape.groupId
        ? this.shapes()
            .filter((s) => s.groupId === targetShape.groupId)
            .map((s) => s.id)
        : [id];

    if (multiSelect) {
      const allSelected = idsToSelect.every((item) => current.has(item));
      if (allSelected) {
        idsToSelect.forEach((item) => current.delete(item));
      } else {
        idsToSelect.forEach((item) => current.add(item));
      }
    } else {
      current.clear();
      idsToSelect.forEach((item) => current.add(item));
      this.selectedConnectionIds.set(new Set<string>());
    }
    this.selectedShapeIds.set(current);
  }

  createShape(type: ShapeType, worldPoint: CanvasPoint): CanvasShape {
    this.pushUndoSnapshot();
    const catalogItem = SHAPE_CATALOG.find((i) => i.type === type);
    const width = catalogItem?.defaultWidth ?? SHAPE_CONSTANTS.DEFAULT_WIDTH;
    let height = catalogItem?.defaultHeight ?? SHAPE_CONSTANTS.DEFAULT_HEIGHT;
    const defaultText = catalogItem?.defaultText;

    if (type === 'uml-class' && defaultText) {
      const sections = parseUmlClassText(defaultText);
      height = computeUmlClassRequiredHeight(sections, 13, width);
    } else if (type === 'uml-interface' && defaultText) {
      const sections = parseUmlInterfaceText(defaultText);
      height = computeUmlInterfaceRequiredHeight(sections, 13, width);
    } else if (type === 'er-table' && defaultText) {
      const parsed = parseErTableText(defaultText);
      height = computeErTableRequiredHeight(parsed, 13, width);
    }

    const isTextBlock = type === 'text-block';
    const isSticky = type === 'sticky-note';
    const isFrame = type === 'frame';

    const frameCount = this.shapes().filter((s) => s.type === 'frame').length;
    const frameText = isFrame ? `Frame ${frameCount + 1}` : defaultText;

    const nextFrameZ = frameCount + 1;
    const maxNonFrameZ = this.shapes()
      .filter((s) => s.type !== 'frame')
      .reduce((max, s) => Math.max(max, s.zIndex), 0);

    const newShape: CanvasShape = {
      id: `shape_${Date.now()}_${Math.random().toString(36).substring(2, 7)}`,
      type,
      x: Math.round(worldPoint.x - width / 2),
      y: Math.round(worldPoint.y - height / 2),
      width,
      height,
      fillColor:
        isTextBlock || isFrame
          ? 'transparent'
          : isSticky
            ? 'var(--canvas-color-amber-fill)'
            : SHAPE_CONSTANTS.DEFAULT_FILL,
      strokeColor: isTextBlock
        ? 'transparent'
        : isFrame
          ? 'var(--canvas-frame-stroke, rgba(140, 140, 160, 0.5))'
          : isSticky
            ? 'var(--canvas-color-amber-stroke)'
            : SHAPE_CONSTANTS.DEFAULT_STROKE,
      strokeWidth: isTextBlock ? 0 : SHAPE_CONSTANTS.DEFAULT_STROKE_WIDTH,
      text: frameText,
      verticalAlign: 'middle',
      authorName: isSticky ? this.currentUsername() || 'Author' : undefined,
      showAuthor: isSticky ? !this.isAnonymousThinkMode() : undefined,
      zIndex: isFrame ? nextFrameZ : maxNonFrameZ + 1,
    };

    this.shapes.update((list) => [...list, newShape]);
    this.selectShape(newShape.id);
    if (this.activeTool() !== 'connection') {
      this.activeTool.set('select');
    }
    return newShape;
  }

  insertImageShape(
    dataUrl: string,
    width = 240,
    height = 160,
    worldPoint?: CanvasPoint,
  ): CanvasShape {
    this.pushUndoSnapshot();
    let point = worldPoint;
    if (!point) {
      const rect = this.elementRef.nativeElement.getBoundingClientRect();
      const viewW = rect.width > 0 ? rect.width : 800;
      const viewH = rect.height > 0 ? rect.height : 600;
      point = this.screenToWorld({ x: viewW / 2, y: viewH / 2 });
    }
    const maxNonFrameZ = this.shapes()
      .filter((s) => s.type !== 'frame')
      .reduce((max, s) => Math.max(max, s.zIndex), 0);

    const newShape: CanvasShape = {
      id: `shape_${Date.now()}_${Math.random().toString(36).substring(2, 7)}`,
      type: 'image',
      x: Math.round(point.x - width / 2),
      y: Math.round(point.y - height / 2),
      width: Math.max(40, Math.round(width)),
      height: Math.max(30, Math.round(height)),
      fillColor: 'transparent',
      strokeColor: 'transparent',
      strokeWidth: 0,
      imageUrl: dataUrl,
      zIndex: maxNonFrameZ + 1,
    };

    this.shapes.update((list) => [...list, newShape]);
    this.selectShape(newShape.id);
    this.activeTool.set('select');
    this.emitDiagramChange();
    return newShape;
  }

  openImageFilePicker(): void {
    this.imageFileInputRef()?.nativeElement?.click();
  }

  async handleImageFileSelected(event: Event): Promise<void> {
    const inputEl = event.target as HTMLInputElement | null;
    const file = inputEl?.files?.[0];
    if (inputEl) {
      inputEl.value = '';
    }
    if (!file || this.readOnly()) {
      return;
    }
    const processed = await processImageFileForCanvas(file);
    if (processed) {
      this.insertImageShape(processed.dataUrl, processed.width, processed.height);
    }
  }

  createFrame(preset?: FramePreset, worldPoint?: CanvasPoint): CanvasShape {
    this.pushUndoSnapshot();
    const p = preset ?? FRAME_PRESETS[0];
    let point = worldPoint;
    if (!point) {
      const rect = this.elementRef.nativeElement.getBoundingClientRect();
      const viewW = rect.width > 0 ? rect.width : 800;
      const viewH = rect.height > 0 ? rect.height : 600;
      point = this.screenToWorld({ x: viewW / 2, y: viewH / 2 });
    }
    const frameCount = this.shapes().filter((s) => s.type === 'frame').length;
    const title = p.id === 'custom' ? `Frame ${frameCount + 1}` : `${p.name} ${frameCount + 1}`;

    const newShape: CanvasShape = {
      id: `shape_${Date.now()}_${Math.random().toString(36).substring(2, 7)}`,
      type: 'frame',
      x: Math.round(point.x - p.width / 2),
      y: Math.round(point.y - p.height / 2),
      width: p.width,
      height: p.height,
      fillColor: 'transparent',
      strokeColor: 'var(--canvas-frame-stroke, rgba(140, 140, 160, 0.5))',
      strokeWidth: 2,
      text: title,
      zIndex: frameCount + 1,
    };

    this.shapes.update((list) => [...list, newShape]);
    this.selectShape(newShape.id);
    if (this.activeTool() !== 'connection') {
      this.activeTool.set('select');
    }
    return newShape;
  }

  isShapeInsideFrame(shape: CanvasShape, frame: CanvasShape): boolean {
    if (shape.id === frame.id) {
      return false;
    }
    const centerX = shape.x + shape.width / 2;
    const centerY = shape.y + shape.height / 2;
    return (
      centerX >= frame.x &&
      centerX <= frame.x + frame.width &&
      centerY >= frame.y &&
      centerY <= frame.y + frame.height
    );
  }

  getShapesInFrame(frame: CanvasShape): CanvasShape[] {
    return this.shapes().filter((s) => this.isShapeInsideFrame(s, frame));
  }

  zoomToFitBounds(
    bounds: { x: number; y: number; width: number; height: number },
    padding = 80,
  ): void {
    const rect = this.elementRef.nativeElement.getBoundingClientRect();
    const viewWidth = rect.width > 0 ? rect.width : 800;
    const viewHeight = rect.height > 0 ? rect.height : 600;

    const availableWidth = Math.max(100, viewWidth - padding * 2);
    const availableHeight = Math.max(100, viewHeight - padding * 2);

    const scaleX = availableWidth / bounds.width;
    const scaleY = availableHeight / bounds.height;
    const targetZoom = Math.min(Math.max(Math.min(scaleX, scaleY), CANVAS_CONSTANTS.MIN_ZOOM), 1.5);

    const frameCenterX = bounds.x + bounds.width / 2;
    const frameCenterY = bounds.y + bounds.height / 2;

    const newPanX = viewWidth / 2 - frameCenterX * targetZoom;
    const newPanY = viewHeight / 2 - frameCenterY * targetZoom;

    this.zoom.set(targetZoom);
    this.panX.set(newPanX);
    this.panY.set(newPanY);
    this.emitTransformChange();
  }

  setViewportTransform(panX: number, panY: number, zoom: number): void {
    if (!Number.isFinite(panX) || !Number.isFinite(panY) || !Number.isFinite(zoom)) {
      return;
    }
    const clampedZoom = Math.min(
      CANVAS_CONSTANTS.MAX_ZOOM,
      Math.max(CANVAS_CONSTANTS.MIN_ZOOM, zoom),
    );
    this.panX.set(panX);
    this.panY.set(panY);
    this.zoom.set(clampedZoom);
  }

  zoomToFrame(frameId: string, selectFrame = true): void {
    const frame = this.shapes().find((s) => s.id === frameId && s.type === 'frame');
    if (!frame) {
      return;
    }
    this.zoomToFitBounds({ x: frame.x, y: frame.y, width: frame.width, height: frame.height });
    if (selectFrame) {
      this.selectShape(frame.id);
    }
  }

  isZoomPresetActive(factor: number): boolean {
    return Math.abs(this.zoom() - factor) < 0.01;
  }

  formatZoomPreset(factor: number): string {
    return `${Math.round(factor * 100)}%`;
  }

  setZoomPreset(factor: number): void {
    this.zoomTo(factor);
  }

  panToWorldCenter(worldPoint: CanvasPoint): void {
    const rect = this.elementRef.nativeElement.getBoundingClientRect();
    const viewWidth = rect.width > 0 ? rect.width : this.viewportSize().width || 800;
    const viewHeight = rect.height > 0 ? rect.height : this.viewportSize().height || 600;
    const z = this.zoom();
    this.panX.set(viewWidth / 2 - worldPoint.x * z);
    this.panY.set(viewHeight / 2 - worldPoint.y * z);
    this.emitTransformChange();
  }

  private getEffectiveShapeHeightForBounds(shape: CanvasShape): number {
    if (shape.type === 'uml-class') {
      return Math.max(
        shape.height,
        computeUmlClassRequiredHeight(
          parseUmlClassText(shape.text),
          shape.fontSize || 13,
          shape.width,
        ),
      );
    }
    if (shape.type === 'uml-interface') {
      return Math.max(
        shape.height,
        computeUmlInterfaceRequiredHeight(
          parseUmlInterfaceText(shape.text),
          shape.fontSize || 13,
          shape.width,
        ),
      );
    }
    if (shape.type === 'er-table') {
      return Math.max(
        shape.height,
        computeErTableRequiredHeight(
          parseErTableText(shape.text),
          shape.fontSize || 13,
          shape.width,
        ),
      );
    }
    return shape.height;
  }

  private computeUnionBoundsForItems(
    targetShapes: CanvasShape[],
    targetConns: RenderedConnection[],
  ): { x: number; y: number; width: number; height: number } | null {
    if (targetShapes.length === 0 && targetConns.length === 0) {
      return null;
    }

    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;

    for (const s of targetShapes) {
      const h = this.getEffectiveShapeHeightForBounds(s);
      minX = Math.min(minX, s.x);
      minY = Math.min(minY, s.type === 'frame' ? s.y - 24 : s.y);
      maxX = Math.max(maxX, s.x + s.width);
      maxY = Math.max(maxY, s.y + h);
    }

    for (const c of targetConns) {
      const pts = c.points.length > 0 ? c.points : [c.startPoint, c.endPoint, c.midpoint];
      for (const pt of pts) {
        minX = Math.min(minX, pt.x);
        minY = Math.min(minY, pt.y);
        maxX = Math.max(maxX, pt.x);
        maxY = Math.max(maxY, pt.y);
      }
    }

    if (!Number.isFinite(minX) || !Number.isFinite(minY)) {
      return null;
    }

    return {
      x: minX,
      y: minY,
      width: Math.max(1, maxX - minX),
      height: Math.max(1, maxY - minY),
    };
  }

  zoomToFitAll(): void {
    const bounds = this.computeUnionBoundsForItems(this.shapes(), this.renderedConnections());
    if (!bounds) {
      this.resetView();
      return;
    }
    this.zoomToFitBounds(bounds, 64);
  }

  zoomToFitSelection(): void {
    const selectedS = this.selectedShapeIds();
    const selectedC = this.selectedConnectionIds();
    const targetShapes = this.shapes().filter((s) => selectedS.has(s.id));
    const targetConns = this.renderedConnections().filter((c) => selectedC.has(c.id));
    const bounds = this.computeUnionBoundsForItems(targetShapes, targetConns);
    if (!bounds) {
      return;
    }
    this.zoomToFitBounds(bounds, 80);
  }

  toggleMinimap(): void {
    this.showMinimap.update((v) => !v);
  }

  openFindBar(): void {
    this.isFindBarOpen.set(true);
    setTimeout(() => this.findBarComponent()?.focusInput(), 0);
  }

  closeFindBar(): void {
    this.isFindBarOpen.set(false);
    this.elementRef.nativeElement.focus({ preventScroll: true });
  }

  setFindQuery(query: string): void {
    this.findQuery.set(query);
    this.activeFindMatchIndex.set(0);
    if (this.findMatches().length > 0) {
      this.focusFindMatch(0);
    }
  }

  navigateFindMatch(delta: 1 | -1): void {
    const matches = this.findMatches();
    if (matches.length === 0) {
      return;
    }
    const nextIdx = (this.activeFindMatchIndex() + delta + matches.length) % matches.length;
    this.activeFindMatchIndex.set(nextIdx);
    this.focusFindMatch(nextIdx);
  }

  private focusFindMatch(index: number): void {
    const matches = this.findMatches();
    const match = matches[index];
    if (!match) {
      return;
    }
    if (match.kind === 'shape') {
      this.selectShape(match.id);
    } else {
      this.selectConnection(match.id);
    }
    if (this.zoom() < 0.6) {
      this.zoom.set(0.6);
    }
    this.panToWorldCenter(match.center);
  }

  importDiagramSnapshot(data: CanvasDiagramData): {
    shapesImported: number;
    connectionsImported: number;
  } {
    if (this.readOnly() || !data?.shapes?.length) {
      return { shapesImported: 0, connectionsImported: 0 };
    }

    this.pushUndoSnapshot();
    const existingShapes = this.shapes();

    if (existingShapes.length === 0) {
      const clonedShapes = data.shapes.map((s) => ({ ...s }));
      const clonedConns = (data.connections || []).map((c) => ({
        ...c,
        waypoints: c.waypoints ? c.waypoints.map((p) => ({ ...p })) : undefined,
        targetPoint: c.targetPoint ? { ...c.targetPoint } : undefined,
      }));
      this.shapes.set(clonedShapes);
      this.connections.set(clonedConns);
      this.selectedShapeIds.set(new Set(clonedShapes.map((s) => s.id)));
      this.selectedConnectionIds.set(new Set());
      this.zoomToFitAll();
      this.emitDiagramChange();
      return { shapesImported: clonedShapes.length, connectionsImported: clonedConns.length };
    }

    const existingMaxX = Math.max(...existingShapes.map((s) => s.x + s.width));
    const importedMinX = Math.min(...data.shapes.map((s) => s.x));
    const offsetX = Math.round(existingMaxX - importedMinX + 80);
    const baseStamp = Date.now();
    const shapeIdMap = new Map<string, string>();
    const groupIdMap = new Map<string, string>();

    let nextFrameZ = existingShapes.filter((s) => s.type === 'frame').length + 1;
    let maxNonFrameZ = existingShapes
      .filter((s) => s.type !== 'frame')
      .reduce((max, s) => Math.max(max, s.zIndex), 0);

    const newShapes: CanvasShape[] = data.shapes.map((s, idx) => {
      const newId = `shape_imp_${baseStamp}_${idx}_${Math.random().toString(36).slice(2, 6)}`;
      shapeIdMap.set(s.id, newId);
      let newGroupId: string | undefined;
      if (s.groupId) {
        newGroupId = groupIdMap.get(s.groupId);
        if (!newGroupId) {
          newGroupId = `grp_imp_${baseStamp}_${groupIdMap.size}`;
          groupIdMap.set(s.groupId, newGroupId);
        }
      }
      const zIndex = s.type === 'frame' ? nextFrameZ++ : ++maxNonFrameZ;
      return {
        ...s,
        id: newId,
        x: Math.round(s.x + offsetX),
        groupId: newGroupId,
        zIndex,
      };
    });

    const newConnections: CanvasConnection[] = (data.connections || [])
      .map((c, idx) => {
        const mappedSource = shapeIdMap.get(c.sourceShapeId);
        if (!mappedSource) {
          return null;
        }
        const mappedTarget = c.targetShapeId ? shapeIdMap.get(c.targetShapeId) : undefined;
        return {
          ...c,
          id: `conn_imp_${baseStamp}_${idx}_${Math.random().toString(36).slice(2, 6)}`,
          sourceShapeId: mappedSource,
          targetShapeId: mappedTarget,
          targetPoint: c.targetPoint
            ? { x: Math.round(c.targetPoint.x + offsetX), y: c.targetPoint.y }
            : undefined,
          waypoints: c.waypoints
            ? c.waypoints.map((wp) => ({ x: Math.round(wp.x + offsetX), y: wp.y }))
            : undefined,
        } as CanvasConnection;
      })
      .filter((c): c is CanvasConnection => c !== null);

    this.shapes.update((list) => [...list, ...newShapes]);
    this.connections.update((list) => [...list, ...newConnections]);
    this.selectedShapeIds.set(new Set(newShapes.map((s) => s.id)));
    this.selectedConnectionIds.set(new Set());
    this.zoomToFitSelection();
    this.emitDiagramChange();
    return { shapesImported: newShapes.length, connectionsImported: newConnections.length };
  }

  renameFrame(frameId: string, title: string): void {
    this.pushUndoSnapshot();
    const cleaned = sanitizePlainText(title) || 'Frame';
    this.updateShape(frameId, { text: cleaned });
  }

  deleteFrame(frameId: string): void {
    this.pushUndoSnapshot();
    this.shapes.update((list) => list.filter((s) => s.id !== frameId));
    if (this.selectedShapeIds().has(frameId)) {
      this.selectedShapeIds.update((s) => {
        const next = new Set(s);
        next.delete(frameId);
        return next;
      });
    }
    this.emitDiagramChange();
  }

  reorderFrames(frameId: string, direction: 'up' | 'down'): void {
    const currentShapes = this.shapes();
    const frameIndices: number[] = [];
    currentShapes.forEach((s, idx) => {
      if (s.type === 'frame') {
        frameIndices.push(idx);
      }
    });

    const targetPos = frameIndices.findIndex((idx) => currentShapes[idx].id === frameId);
    if (targetPos === -1) {
      return;
    }

    const swapPos = direction === 'up' ? targetPos - 1 : targetPos + 1;
    if (swapPos < 0 || swapPos >= frameIndices.length) {
      return;
    }

    this.pushUndoSnapshot();
    const fromIdx = frameIndices[targetPos];
    const toIdx = frameIndices[swapPos];

    const updated = [...currentShapes];
    const temp = updated[fromIdx];
    updated[fromIdx] = updated[toIdx];
    updated[toIdx] = temp;

    this.shapes.set(updated);
    this.emitDiagramChange();
  }

  toggleFramesNavigator(): void {
    this.openFramesNavigator.emit();
  }

  updateShape(id: string, partial: Partial<CanvasShape>): void {
    this.shapes.update((list) => list.map((s) => (s.id === id ? { ...s, ...partial } : s)));
    this.emitDiagramChange();
  }

  setSelectedShapesColor(preset: CanvasColorPreset): void {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return;
    }
    const editableIds = new Set(
      this.shapes()
        .filter((s) => selected.has(s.id) && !s.locked && this.canEditShape(s))
        .map((s) => s.id),
    );
    if (editableIds.size === 0) {
      return;
    }
    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) =>
        editableIds.has(s.id)
          ? {
              ...s,
              fillColor: preset.fill,
              strokeColor: preset.stroke,
            }
          : s,
      ),
    );
    this.emitDiagramChange();
  }

  setSelectedShapesFillColor(fillColor: string): void {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return;
    }
    const editableIds = new Set(
      this.shapes()
        .filter((s) => selected.has(s.id) && !s.locked && this.canEditShape(s))
        .map((s) => s.id),
    );
    if (editableIds.size === 0) {
      return;
    }
    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) => (editableIds.has(s.id) ? { ...s, fillColor } : s)),
    );
    this.emitDiagramChange();
  }

  setSelectedShapesStrokeColor(strokeColor: string): void {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return;
    }
    const editableIds = new Set(
      this.shapes()
        .filter((s) => selected.has(s.id) && !s.locked && this.canEditShape(s))
        .map((s) => s.id),
    );
    if (editableIds.size === 0) {
      return;
    }
    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) =>
        editableIds.has(s.id)
          ? {
              ...s,
              strokeColor,
              strokeWidth: strokeColor !== 'transparent' && s.strokeWidth === 0 ? 2 : s.strokeWidth,
            }
          : s,
      ),
    );
    this.emitDiagramChange();
  }

  setSelectedShapesStrokeWidth(strokeWidth: number): void {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return;
    }
    const editableIds = new Set(
      this.shapes()
        .filter((s) => selected.has(s.id) && !s.locked && this.canEditShape(s))
        .map((s) => s.id),
    );
    if (editableIds.size === 0) {
      return;
    }
    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) => (editableIds.has(s.id) ? { ...s, strokeWidth } : s)),
    );
    this.emitDiagramChange();
  }

  setSelectedShapesStrokePattern(strokePattern: 'solid' | 'dashed' | 'dotted'): void {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return;
    }
    const editableIds = new Set(
      this.shapes()
        .filter((s) => selected.has(s.id) && !s.locked && this.canEditShape(s))
        .map((s) => s.id),
    );
    if (editableIds.size === 0) {
      return;
    }
    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) => (editableIds.has(s.id) ? { ...s, strokePattern } : s)),
    );
    this.emitDiagramChange();
  }

  setSelectedShapesTextColor(textColor: string | undefined): void {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return;
    }
    const editableIds = new Set(
      this.shapes()
        .filter((s) => selected.has(s.id) && !s.locked && this.canEditShape(s))
        .map((s) => s.id),
    );
    if (editableIds.size === 0) {
      return;
    }
    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) => (editableIds.has(s.id) ? { ...s, textColor } : s)),
    );
    this.emitDiagramChange();
  }

  toggleLockSelectedShapes(): void {
    const selected = this.selectedShapeIds();
    if (selected.size === 0 || this.readOnly()) {
      return;
    }
    const shouldUnlock = this.areAllSelectedShapesLocked();
    if (!shouldUnlock && this.editingShapeId() && selected.has(this.editingShapeId()!)) {
      this.commitActiveEditingText();
    }
    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) => (selected.has(s.id) ? { ...s, locked: shouldUnlock ? undefined : true } : s)),
    );
    this.emitDiagramChange();
  }

  openShapeLinkEditor(): void {
    const shape = this.singleSelectedShape();
    if (!shape || this.readOnly()) {
      return;
    }
    this.editShapeLinkRequested.emit(shape);
  }

  updateShapeLink(
    shapeId: string,
    link: { linkBoardId?: string; linkFrameId?: string; externalUrl?: string },
  ): void {
    if (this.readOnly()) {
      return;
    }
    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) =>
        s.id === shapeId
          ? {
              ...s,
              linkBoardId: link.linkBoardId?.trim() || undefined,
              linkFrameId: link.linkFrameId?.trim() || undefined,
              externalUrl: link.externalUrl?.trim() || undefined,
            }
          : s,
      ),
    );
    this.emitDiagramChange();
  }

  isShapeColorActive(preset: CanvasColorPreset): boolean {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return false;
    }
    const selectedShapes = this.shapes().filter((s) => selected.has(s.id));
    return (
      selectedShapes.length > 0 && selectedShapes.every((s) => s.strokeColor === preset.stroke)
    );
  }

  deleteSelectedShapes(): void {
    const selected = this.selectedShapeIds();
    const selectedConns = this.selectedConnectionIds();

    if (selected.size === 0 && selectedConns.size === 0) {
      return;
    }
    this.pushUndoSnapshot();

    if (this.readOnly()) {
      if (!this.thinkMode() || !this.canViewerParticipate()) {
        return;
      }
      const allowedIds = new Set(
        this.shapes()
          .filter(
            (s) =>
              selected.has(s.id) &&
              s.type === 'sticky-note' &&
              s.authorName === this.currentUsername(),
          )
          .map((s) => s.id),
      );
      if (allowedIds.size === 0) {
        return;
      }
      this.shapes.update((list) => list.filter((s) => !allowedIds.has(s.id)));
      this.clearSelection();
      this.emitDiagramChange();
      return;
    }

    if (this.editingShapeId() && selected.has(this.editingShapeId()!)) {
      this.editingShapeId.set(null);
    }

    const deletableShapeIds = new Set(
      this.shapes()
        .filter((s) => selected.has(s.id) && !s.locked)
        .map((s) => s.id),
    );

    if (deletableShapeIds.size === 0 && selectedConns.size === 0) {
      return;
    }

    if (deletableShapeIds.size > 0) {
      this.shapes.update((list) => list.filter((s) => !deletableShapeIds.has(s.id)));
      // Also remove any connections linked to deleted shapes
      this.connections.update((conns) =>
        conns.filter(
          (c) =>
            !deletableShapeIds.has(c.sourceShapeId) &&
            !deletableShapeIds.has(c.targetShapeId ?? ''),
        ),
      );
    }

    if (selectedConns.size > 0) {
      this.connections.update((conns) => conns.filter((c) => !selectedConns.has(c.id)));
    }

    if (deletableShapeIds.size === selected.size) {
      this.clearSelection();
    } else {
      const remainingSelected = new Set(
        Array.from(selected).filter((id) => !deletableShapeIds.has(id)),
      );
      this.selectedShapeIds.set(remainingSelected);
      this.selectedConnectionIds.set(new Set());
    }
    this.emitDiagramChange();
  }

  // Layer Management (Z-Index / Stacking Order)
  private applyZOrderOperation(operation: ZOrderOperation, shapeIds?: string[]): void {
    const targetIds = new Set(shapeIds ?? this.selectedShapeIds());
    if (targetIds.size === 0) {
      return;
    }
    this.pushUndoSnapshot();
    this.shapes.update((list) => reorderShapesZIndex(list, targetIds, operation));
    this.emitDiagramChange();
  }

  bringToFront(shapeIds?: string[]): void {
    this.applyZOrderOperation('front', shapeIds);
  }

  sendToBack(shapeIds?: string[]): void {
    this.applyZOrderOperation('back', shapeIds);
  }

  bringForward(shapeIds?: string[]): void {
    this.applyZOrderOperation('forward', shapeIds);
  }

  sendBackward(shapeIds?: string[]): void {
    this.applyZOrderOperation('backward', shapeIds);
  }

  // Grouping API
  groupSelectedShapes(): string | null {
    const selected = this.selectedShapeIds();
    if (selected.size < 2) {
      return null;
    }
    this.pushUndoSnapshot();
    const newGroupId = `group_${Date.now()}_${Math.random().toString(36).substring(2, 7)}`;
    this.shapes.update((list) =>
      list.map((s) => (selected.has(s.id) ? { ...s, groupId: newGroupId } : s)),
    );
    this.emitDiagramChange();
    return newGroupId;
  }

  ungroupSelectedShapes(): void {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return;
    }
    const selectedShapes = this.shapes().filter((s) => selected.has(s.id));
    const targetGroupIds = new Set(selectedShapes.filter((s) => s.groupId).map((s) => s.groupId!));
    if (targetGroupIds.size === 0) {
      return;
    }
    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) =>
        s.groupId && targetGroupIds.has(s.groupId) ? { ...s, groupId: undefined } : s,
      ),
    );
    this.emitDiagramChange();
  }

  // Copy, Cut, Paste, and Duplicate API (delegated to CanvasClipboardService)
  hasClipboard(): boolean {
    return this.clipboardService.hasClipboard();
  }

  copy(): boolean {
    const copied = this.clipboardService.copySelection(
      this.shapes(),
      this.connections(),
      this.selectedShapeIds(),
      this.selectedConnectionIds(),
      this.boardId() ?? undefined,
    );
    if (!copied) {
      return false;
    }

    try {
      if (typeof navigator !== 'undefined' && navigator.clipboard?.writeText) {
        navigator.clipboard
          .writeText(
            JSON.stringify({
              type: 'opendiagrammer/clipboard',
              version: 1,
              data: copied,
            }),
          )
          .catch(() => {
            // Clipboard permission rejected or unavailable
            return;
          });
      }
    } catch {
      // Ignore clipboard permission errors
    }

    return true;
  }

  clearClipboard(): void {
    this.clipboardService.clearMemory();
  }

  // Undo / Redo History Stack
  private undoStack: CanvasDiagramData[] = [];
  private redoStack: CanvasDiagramData[] = [];
  private isApplyingHistory = false;
  private isInHistoryGesture = false;
  private hasPushedGestureSnapshot = false;

  private beginHistoryGesture(breakPrevious = true): void {
    if (this.isInHistoryGesture) {
      return;
    }
    this.isInHistoryGesture = true;
    this.hasPushedGestureSnapshot = !breakPrevious;
    if (this.useExternalHistory()) {
      if (breakPrevious) {
        this.historyGestureStart.emit();
      } else {
        this.historyGestureContinue.emit();
      }
    }
  }

  private recordGestureMutationIfNeeded(): void {
    if (!this.isInHistoryGesture) {
      this.pushUndoSnapshot();
      return;
    }
    if (!this.hasPushedGestureSnapshot) {
      this.hasPushedGestureSnapshot = true;
      if (!this.useExternalHistory()) {
        this.pushUndoSnapshot();
      }
    }
  }

  private endHistoryGesture(): void {
    if (!this.isInHistoryGesture) {
      return;
    }
    this.isInHistoryGesture = false;
    this.hasPushedGestureSnapshot = false;
    if (this.useExternalHistory()) {
      this.historyGestureEnd.emit();
    }
  }

  pushUndoSnapshot(): void {
    if (this.isApplyingHistory) {
      return;
    }
    if (this.useExternalHistory()) {
      this.historyBoundary.emit();
      return;
    }
    const current: CanvasDiagramData = {
      shapes: this.shapes().map((s) => ({ ...s })),
      connections: this.connections().map((c) => ({
        ...c,
        waypoints: c.waypoints ? c.waypoints.map((p) => ({ ...p })) : undefined,
      })),
    };
    this.undoStack.push(current);
    if (this.undoStack.length > 50) {
      this.undoStack.shift();
    }
    this.redoStack = [];
  }

  canUndo(): boolean {
    return this.useExternalHistory() ? this.externalCanUndo() : this.undoStack.length > 0;
  }

  canRedo(): boolean {
    return this.useExternalHistory() ? this.externalCanRedo() : this.redoStack.length > 0;
  }

  undo(): boolean {
    if (this.useExternalHistory()) {
      if (!this.externalCanUndo()) {
        return false;
      }
      this.clearSelection();
      this.undoRequested.emit();
      this.undoAction.emit();
      return true;
    }
    if (this.undoStack.length === 0) {
      return false;
    }
    const current: CanvasDiagramData = {
      shapes: this.shapes().map((s) => ({ ...s })),
      connections: this.connections().map((c) => ({
        ...c,
        waypoints: c.waypoints ? c.waypoints.map((p) => ({ ...p })) : undefined,
      })),
    };
    this.redoStack.push(current);

    const prev = this.undoStack.pop()!;
    this.isApplyingHistory = true;
    try {
      this.shapes.set(prev.shapes.map((s) => ({ ...s })));
      this.connections.set(
        prev.connections.map((c) => ({
          ...c,
          waypoints: c.waypoints ? c.waypoints.map((p) => ({ ...p })) : undefined,
        })),
      );
      this.clearSelection();
      this.emitDiagramChange();
      this.undoAction.emit();
    } finally {
      this.isApplyingHistory = false;
    }
    return true;
  }

  redo(): boolean {
    if (this.useExternalHistory()) {
      if (!this.externalCanRedo()) {
        return false;
      }
      this.clearSelection();
      this.redoRequested.emit();
      this.redoAction.emit();
      return true;
    }
    if (this.redoStack.length === 0) {
      return false;
    }
    const current: CanvasDiagramData = {
      shapes: this.shapes().map((s) => ({ ...s })),
      connections: this.connections().map((c) => ({
        ...c,
        waypoints: c.waypoints ? c.waypoints.map((p) => ({ ...p })) : undefined,
      })),
    };
    this.undoStack.push(current);

    const next = this.redoStack.pop()!;
    this.isApplyingHistory = true;
    try {
      this.shapes.set(next.shapes.map((s) => ({ ...s })));
      this.connections.set(
        next.connections.map((c) => ({
          ...c,
          waypoints: c.waypoints ? c.waypoints.map((p) => ({ ...p })) : undefined,
        })),
      );
      this.clearSelection();
      this.emitDiagramChange();
      this.redoAction.emit();
    } finally {
      this.isApplyingHistory = false;
    }
    return true;
  }

  cut(): boolean {
    const copied = this.copy();
    if (copied) {
      this.deleteSelectedShapes();
    }
    return copied;
  }

  handlePaste(event: ClipboardEvent): void {
    const activeEl = document.activeElement;
    if (
      activeEl &&
      (activeEl.tagName === 'INPUT' ||
        activeEl.tagName === 'TEXTAREA' ||
        activeEl.getAttribute('contenteditable') === 'true')
    ) {
      return;
    }

    if (this.readOnly()) {
      return;
    }

    const text = event.clipboardData?.getData('text/plain');
    if (text) {
      try {
        const parsed = JSON.parse(text);
        if (parsed && parsed.type === 'opendiagrammer/clipboard' && parsed.data) {
          this.clipboardService.setClipboardData(parsed.data, true);
          event.preventDefault();
          this.paste();
          return;
        }
      } catch {
        // Not serialized diagram data
      }

      const trimmedText = text.trim();
      if (/^(?:<\?xml[\s\S]*?)?<svg[\s>]/i.test(trimmedText)) {
        const converted = svgToSafeDataUrl(trimmedText);
        if (converted) {
          event.preventDefault();
          this.insertImageShape(converted.dataUrl, converted.width, converted.height);
          return;
        }
      }

      if (looksLikeMermaidCode(trimmedText)) {
        event.preventDefault();
        this.mermaidPasted.emit(trimmedText);
        return;
      }
    }

    const svgClipboardText = event.clipboardData?.getData('image/svg+xml');
    if (svgClipboardText) {
      const converted = svgToSafeDataUrl(svgClipboardText);
      if (converted) {
        event.preventDefault();
        this.insertImageShape(converted.dataUrl, converted.width, converted.height);
        return;
      }
    }

    const imageFiles: File[] = [];
    if (event.clipboardData?.files?.length) {
      for (const f of Array.from(event.clipboardData.files)) {
        if (f.type.startsWith('image/')) {
          imageFiles.push(f);
        }
      }
    } else if (event.clipboardData?.items?.length) {
      for (const item of Array.from(event.clipboardData.items)) {
        if (item.kind === 'file' && item.type.startsWith('image/')) {
          const f = item.getAsFile();
          if (f) {
            imageFiles.push(f);
          }
        }
      }
    }

    if (imageFiles.length > 0) {
      event.preventDefault();
      void processImageFileForCanvas(imageFiles[0]).then((processed) => {
        if (processed) {
          this.insertImageShape(processed.dataUrl, processed.width, processed.height);
        }
      });
      return;
    }

    if (this.hasClipboard()) {
      event.preventDefault();
      this.paste();
    }
  }

  handleDragOver(event: DragEvent): void {
    if (this.readOnly()) {
      return;
    }
    const types = event.dataTransfer?.types;
    if (types && Array.from(types).includes('Files')) {
      event.preventDefault();
      this.isDragOverFile.set(true);
    }
  }

  handleDragLeave(event: DragEvent): void {
    const related = event.relatedTarget as Node | null;
    const hostEl = this.elementRef.nativeElement as HTMLElement;
    if (!related || !hostEl.contains(related)) {
      this.isDragOverFile.set(false);
    }
  }

  handleDrop(event: DragEvent): void {
    this.isDragOverFile.set(false);
    if (this.readOnly()) {
      return;
    }
    const files = event.dataTransfer?.files;
    if (!files || files.length === 0) {
      return;
    }
    const imageFile = Array.from(files).find(
      (f) => f.type.startsWith('image/') || f.name.toLowerCase().endsWith('.svg'),
    );
    if (!imageFile) {
      return;
    }
    event.preventDefault();
    const dropWorld = this.screenToWorld({ x: event.clientX, y: event.clientY });
    void processImageFileForCanvas(imageFile).then((processed) => {
      if (processed) {
        this.insertImageShape(processed.dataUrl, processed.width, processed.height, dropWorld);
      }
    });
  }

  duplicateShapesAndConnections(
    shapesToClone: CanvasShape[],
    connectionsToClone: CanvasConnection[],
    deltaX = 0,
    deltaY = 0,
  ): { newShapes: CanvasShape[]; newConnections: CanvasConnection[] } {
    return this.clipboardService.duplicateShapesAndConnections(
      this.shapes(),
      shapesToClone,
      connectionsToClone,
      deltaX,
      deltaY,
    );
  }

  paste(): boolean {
    const viewportWidth = this.elementRef.nativeElement?.clientWidth || 1000;
    const viewportHeight = this.elementRef.nativeElement?.clientHeight || 700;
    const built = this.clipboardService.buildPastedItems(
      this.shapes(),
      {
        width: viewportWidth,
        height: viewportHeight,
        zoom: this.zoom(),
        panX: this.panX(),
        panY: this.panY(),
      },
      this.boardId() ?? undefined,
    );
    if (!built) {
      return false;
    }

    this.pushUndoSnapshot();
    const { newShapes, newConnections } = built;

    this.shapes.update((list) => [...list, ...newShapes]);
    this.connections.update((list) => [...list, ...newConnections]);

    this.clearSelection();
    if (newShapes.length > 0) {
      this.selectedShapeIds.set(new Set(newShapes.map((s) => s.id)));
    } else if (newConnections.length > 0) {
      this.selectedConnectionIds.set(new Set(newConnections.map((c) => c.id)));
    }

    return true;
  }

  private performAltDragClone(): void {
    this.hasClonedForAltDrag = true;
    const selectedIds = this.selectedShapeIds();
    if (selectedIds.size === 0) {
      return;
    }

    const shapesToClone = this.shapes().filter((s) => selectedIds.has(s.id));
    if (shapesToClone.length === 0) {
      return;
    }

    const connsToClone = this.connections().filter(
      (c) =>
        c.targetShapeId && selectedIds.has(c.sourceShapeId) && selectedIds.has(c.targetShapeId),
    );

    const { newShapes, newConnections } = this.duplicateShapesAndConnections(
      shapesToClone,
      connsToClone,
      0,
      0,
    );

    this.shapes.update((list) => [...list, ...newShapes]);
    this.connections.update((list) => [...list, ...newConnections]);

    const newShapeIds = new Set(newShapes.map((s) => s.id));
    this.selectedShapeIds.set(newShapeIds);
    this.selectedConnectionIds.set(new Set());

    this.shapeInitialPositions.clear();
    for (const s of newShapes) {
      this.shapeInitialPositions.set(s.id, { x: s.x, y: s.y });
    }

    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;
    for (const s of newShapes) {
      minX = Math.min(minX, s.x);
      minY = Math.min(minY, s.y);
      maxX = Math.max(maxX, s.x + s.width);
      maxY = Math.max(maxY, s.y + s.height);
    }
    this.initialMovingBounds =
      isFinite(minX) && isFinite(minY)
        ? { minX, minY, maxX, maxY, width: maxX - minX, height: maxY - minY }
        : null;

    this.connectionInitialWaypoints.clear();
    for (const c of newConnections) {
      const isSelfLoop =
        c.targetShapeId && c.sourceShapeId === c.targetShapeId && newShapeIds.has(c.sourceShapeId);
      const isBothEndpoints =
        c.targetShapeId && newShapeIds.has(c.sourceShapeId) && newShapeIds.has(c.targetShapeId);

      if ((isSelfLoop || isBothEndpoints) && c.waypoints?.length) {
        this.connectionInitialWaypoints.set(
          c.id,
          c.waypoints.map((p) => ({ ...p })),
        );
      }
    }
  }

  duplicate(): boolean {
    const copied = this.copy();
    if (!copied) {
      return false;
    }
    return this.paste();
  }

  // Connections API
  isConnectionSelected(id: string): boolean {
    return this.selectedConnectionIds().has(id);
  }

  selectConnection(id: string, multiSelect = false): void {
    const current = new Set(this.selectedConnectionIds());
    if (multiSelect) {
      if (current.has(id)) {
        current.delete(id);
      } else {
        current.add(id);
      }
    } else {
      current.clear();
      current.add(id);
      this.selectedShapeIds.set(new Set<string>());
    }
    this.selectedConnectionIds.set(current);
  }

  createConnection(
    sourceShapeId: string,
    sourceAnchor: AnchorPosition,
    targetShapeId?: string,
    targetAnchor?: AnchorPosition,
    targetPoint?: CanvasPoint,
  ): CanvasConnection {
    if (targetShapeId && sourceShapeId === targetShapeId && sourceAnchor === targetAnchor) {
      throw new Error('A connector cannot loop on the same connector handle');
    }

    this.pushUndoSnapshot();

    const newConn: CanvasConnection = {
      id: `conn_${Date.now()}_${Math.random().toString(36).substring(2, 7)}`,
      sourceShapeId,
      sourceAnchor,
      targetShapeId,
      targetAnchor,
      targetPoint,
      routing: 'orthogonal',
      strokeColor: SHAPE_CONSTANTS.DEFAULT_STROKE,
      strokeWidth: 2,
      pattern: 'solid',
      endMarker: 'arrow',
    };

    this.connections.update((list) => [...list, newConn]);
    this.selectConnection(newConn.id);
    return newConn;
  }

  private isPanModeActive(): boolean {
    return this.activeTool() === 'pan' || this.isSpacePressed;
  }

  private isUiControlTarget(target: EventTarget | null): boolean {
    if (!(target instanceof Element)) {
      return false;
    }
    return Boolean(
      target.closest('.canvas-tools-dock') ||
      target.closest('.canvas-controls-dock') ||
      target.closest('.selection-tools-dock') ||
      target.closest('.selection-toolbar-dock') ||
      target.closest('.connection-tools-dock') ||
      target.closest('.connection-toolbar-dock') ||
      target.closest('.connection-text-editor') ||
      target.closest('.shape-text-inline-editor-wrapper') ||
      target.closest('.canvas-context-menu') ||
      target.closest('.welcome-card') ||
      target.closest('.frames-navigator-sidebar') ||
      target.closest('.sticky-pad-pull-button') ||
      target.closest('button') ||
      target.closest('[role="toolbar"]') ||
      target.closest('[role="menu"]') ||
      target.closest('[role="dialog"]') ||
      target.closest('.cdk-overlay-container'),
    );
  }

  private isNearFrameBorder(event: PointerEvent, frame: CanvasShape): boolean {
    const worldPt = this.screenToWorld({ x: event.clientX, y: event.clientY });
    const threshold = Math.max(14 / this.zoom(), 8);
    const nearLeft = Math.abs(worldPt.x - frame.x) <= threshold;
    const nearRight = Math.abs(worldPt.x - (frame.x + frame.width)) <= threshold;
    const nearTop = Math.abs(worldPt.y - frame.y) <= threshold;
    const nearBottom = Math.abs(worldPt.y - (frame.y + frame.height)) <= threshold;
    return nearLeft || nearRight || nearTop || nearBottom;
  }

  private cancelActiveSinglePointerInteractions(): void {
    if (this.isMovingShapes) {
      if (!this.hasClonedForAltDrag && this.shapeInitialPositions.size > 0) {
        this.shapes.update((list) =>
          list.map((shape) => {
            const initial = this.shapeInitialPositions.get(shape.id);
            return initial ? { ...shape, x: initial.x, y: initial.y } : shape;
          }),
        );
      }
      if (this.connectionInitialWaypoints.size > 0) {
        this.connections.update((list) =>
          list.map((conn) => {
            const initialWps = this.connectionInitialWaypoints.get(conn.id);
            return initialWps
              ? { ...conn, waypoints: initialWps.map((p) => ({ x: p.x, y: p.y })) }
              : conn;
          }),
        );
      }
      this.isMovingShapes = false;
      this.hasCrossedShapeMoveThreshold = false;
      this.shapeMoveStartScreenPos = null;
      this.hasPointerCaptureForMove = false;
      this.moveStartPoint = null;
      this.initialMovingBounds = null;
      this.alignmentGuides.set([]);
      this.shapeInitialPositions.clear();
      this.connectionInitialWaypoints.clear();
      this.isAltDragPending = false;
      this.hasClonedForAltDrag = false;
    }

    if (this.isResizing) {
      if (this.resizeInitialShape) {
        const initial = this.resizeInitialShape;
        this.shapes.update((list) => list.map((s) => (s.id === initial.id ? { ...initial } : s)));
      } else if (this.multiResizeInitialShapes.size > 0) {
        this.shapes.update((list) =>
          list.map((s) => {
            const init = this.multiResizeInitialShapes.get(s.id);
            return init ? { ...init } : s;
          }),
        );
      }
      this.isResizing = false;
      this.activeResizeHandle = null;
      this.resizeStartPoint = null;
      this.resizeInitialShape = null;
      this.multiResizeInitialBox = null;
      this.multiResizeInitialShapes.clear();
      this.alignmentGuides.set([]);
    }

    if (this.marqueeStart) {
      this.marqueeStart = null;
      this.marqueeBox.set(null);
      this.hasPointerCaptureForMarquee = false;
    }

    if (this.inProgressConnection()) {
      this.inProgressConnection.set(null);
      this.connectionStartScreenPos = null;
    }
    this.snappedAnchorPreview.set(null);

    if (this.isDragSizingNewShape) {
      this.isDragSizingNewShape = false;
      this.dragSizeShapeId = null;
      this.dragSizeShapeType = null;
      this.dragSizeAnchorWorld = null;
      this.dragSizeStartScreen = null;
      this.hasCrossedDragSizeThreshold = false;
    }

    if (this.isDraggingSegment) {
      this.isDraggingSegment = false;
      this.activeSegmentConnId = null;
      this.activeSegmentIndex = null;
      this.activeSegmentOrientation = null;
      this.segmentDragInitialPoints = [];
    }

    if (this.isDraggingWaypoint) {
      this.isDraggingWaypoint = false;
      this.activeWaypointConnId = null;
      this.activeWaypointIndex = null;
      this.isNewWaypoint = false;
    }

    if (this.draggingEndpoint()) {
      if (this.initialReconnectingConn) {
        this.updateConnection(this.initialReconnectingConn.id, {
          sourceShapeId: this.initialReconnectingConn.sourceShapeId,
          sourceAnchor: this.initialReconnectingConn.sourceAnchor,
          targetShapeId: this.initialReconnectingConn.targetShapeId,
          targetAnchor: this.initialReconnectingConn.targetAnchor,
          targetPoint: this.initialReconnectingConn.targetPoint,
          waypoints: this.initialReconnectingConn.waypoints,
        });
      }
      this.draggingEndpoint.set(null);
      this.reconnectingPreview.set(null);
      this.initialReconnectingConn = null;
    }
    this.endHistoryGesture();
  }

  private anchorTwoFingerPinchState(): void {
    if (this.activePointers.size < 2) {
      return;
    }
    const [p1, p2] = Array.from(this.activePointers.values());
    const rect = this.elementRef.nativeElement.getBoundingClientRect();
    const midX = (p1.x + p2.x) / 2 - rect.left;
    const midY = (p1.y + p2.y) / 2 - rect.top;
    const currentZoom = this.zoom();
    this.initialPinchDistance = Math.max(1, Math.hypot(p2.x - p1.x, p2.y - p1.y));
    this.initialPinchZoom = currentZoom;
    this.pinchStartWorldPoint = {
      x: (midX - this.panX()) / currentZoom,
      y: (midY - this.panY()) / currentZoom,
    };
  }

  private registerCanvasPointerDown(event: PointerEvent): boolean {
    this.activePointers.set(event.pointerId, { x: event.clientX, y: event.clientY });
    if (this.activePointers.size >= 2) {
      this.cancelActiveSinglePointerInteractions();
      this.anchorTwoFingerPinchState();
      this.isTwoFingerGesture = true;
      this.hasDraggedDuringPan = true;
      this.lastCanvasPointerDownTime = 0;
      this.lastShapePointerDownTime = 0;
      this.isPanning.set(true);
      try {
        (this.elementRef.nativeElement as HTMLElement)?.setPointerCapture(event.pointerId);
      } catch {
        // Ignored
      }
      return true;
    }
    return false;
  }

  handleConnectionPointerDown(event: PointerEvent, connId: string): void {
    if (this.isPanModeActive()) {
      return;
    }
    if (event.button !== 0) {
      return;
    }
    event.stopPropagation();
    if (this.registerCanvasPointerDown(event)) {
      return;
    }
    const isMultiSelect = event.shiftKey || event.ctrlKey || event.metaKey;
    this.selectConnection(connId, isMultiSelect);
  }

  handleEndpointPointerDown(
    event: PointerEvent,
    connId: string,
    endpoint: 'source' | 'target',
  ): void {
    if (this.isPanModeActive()) {
      return;
    }
    if (event.button !== 0) {
      return;
    }
    event.stopPropagation();
    if (this.registerCanvasPointerDown(event)) {
      return;
    }

    const conn = this.connections().find((c) => c.id === connId);
    if (!conn) {
      return;
    }

    this.initialReconnectingConn = {
      ...conn,
      waypoints: conn.waypoints ? conn.waypoints.map((p) => ({ ...p })) : undefined,
    };
    this.draggingEndpoint.set({ connId, endpoint });

    const rendered = this.renderedConnections().find((c) => c.id === connId);
    if (rendered) {
      this.reconnectingPreview.set({
        connId,
        endpoint,
        startPoint: rendered.startPoint,
        endPoint: rendered.endPoint,
        currentPoint: endpoint === 'source' ? rendered.startPoint : rendered.endPoint,
        path: rendered.path,
        startMarker: conn.startMarker ?? 'none',
        endMarker: conn.endMarker ?? 'arrow',
        sourceShapeId: conn.sourceShapeId,
        sourceAnchor: conn.sourceAnchor,
        targetShapeId: conn.targetShapeId,
        targetAnchor: conn.targetAnchor,
      });
    }

    try {
      (this.elementRef.nativeElement as HTMLElement)?.setPointerCapture(event.pointerId);
    } catch {
      // Ignored
    }
  }

  private lastHandleClick: {
    handleKey: string;
    time: number;
    screenX: number;
    screenY: number;
  } | null = null;

  handleWaypointPointerDown(event: PointerEvent, connId: string, waypointIndex: number): void {
    if (this.isPanModeActive()) {
      return;
    }
    if (event.button !== 0) {
      return;
    }
    event.stopPropagation();
    if (this.registerCanvasPointerDown(event)) {
      return;
    }

    const now = Date.now();
    const handleKey = `waypoint_${connId}_${waypointIndex}`;
    if (
      this.lastHandleClick &&
      this.lastHandleClick.handleKey === handleKey &&
      now - this.lastHandleClick.time < 350 &&
      Math.hypot(
        event.clientX - this.lastHandleClick.screenX,
        event.clientY - this.lastHandleClick.screenY,
      ) < 10
    ) {
      this.lastHandleClick = null;
      this.isDraggingWaypoint = false;
      this.activeWaypointConnId = null;
      this.activeWaypointIndex = null;
      this.handleWaypointDblClick(event, connId, waypointIndex);
      return;
    }

    this.lastHandleClick = {
      handleKey,
      time: now,
      screenX: event.clientX,
      screenY: event.clientY,
    };

    this.isDraggingWaypoint = true;
    this.activeWaypointConnId = connId;
    this.activeWaypointIndex = waypointIndex;
    this.isNewWaypoint = false;

    try {
      (this.elementRef.nativeElement as HTMLElement)?.setPointerCapture(event.pointerId);
    } catch {
      // Ignored
    }
  }

  handleMidpointPointerDown(event: PointerEvent, connId: string, segmentIndex: number): void {
    if (this.isPanModeActive()) {
      return;
    }
    if (event.button !== 0) {
      return;
    }
    event.stopPropagation();
    if (this.registerCanvasPointerDown(event)) {
      return;
    }
    const conn = this.connections().find((c) => c.id === connId);
    if (!conn) {
      return;
    }

    const worldPoint = this.screenToWorld({ x: event.clientX, y: event.clientY });
    const currentWaypoints = [...(conn.waypoints || [])];
    currentWaypoints.splice(segmentIndex, 0, worldPoint);

    this.updateConnection(connId, { waypoints: currentWaypoints });

    this.isDraggingWaypoint = true;
    this.activeWaypointConnId = connId;
    this.activeWaypointIndex = segmentIndex;
    this.isNewWaypoint = true;

    try {
      (this.elementRef.nativeElement as HTMLElement)?.setPointerCapture(event.pointerId);
    } catch {
      // Ignored
    }
  }

  handleSegmentPointerDown(event: PointerEvent, connId: string, segment: ConnectionSegment): void {
    if (this.isPanModeActive()) {
      return;
    }
    if (event.button !== 0) {
      return;
    }
    event.stopPropagation();
    if (this.registerCanvasPointerDown(event)) {
      return;
    }
    const rendered = this.renderedConnections().find((c) => c.id === connId);
    if (!rendered) {
      return;
    }

    const now = Date.now();
    const handleKey = `segment_${connId}_${segment.index}`;
    if (
      this.lastHandleClick &&
      this.lastHandleClick.handleKey === handleKey &&
      now - this.lastHandleClick.time < 350 &&
      Math.hypot(
        event.clientX - this.lastHandleClick.screenX,
        event.clientY - this.lastHandleClick.screenY,
      ) < 10
    ) {
      this.lastHandleClick = null;
      this.isDraggingSegment = false;
      this.activeSegmentConnId = null;
      this.activeSegmentIndex = null;
      this.activeSegmentOrientation = null;
      this.segmentDragInitialPoints = [];
      this.handleSegmentDblClick(event, connId);
      return;
    }

    this.lastHandleClick = {
      handleKey,
      time: now,
      screenX: event.clientX,
      screenY: event.clientY,
    };

    this.isDraggingSegment = true;
    this.activeSegmentConnId = connId;
    this.activeSegmentIndex = segment.index;
    this.activeSegmentOrientation = segment.orientation;
    this.segmentDragInitialPoints = rendered.points.map((p) => ({ ...p }));

    try {
      (this.elementRef.nativeElement as HTMLElement)?.setPointerCapture(event.pointerId);
    } catch {
      // Ignored
    }
  }

  handleWaypointDblClick(event: MouseEvent, connId: string, waypointIndex: number): void {
    event.stopPropagation();
    const conn = this.connections().find((c) => c.id === connId);
    if (!conn || !conn.waypoints) {
      return;
    }

    this.pushUndoSnapshot();
    const updatedWaypoints = conn.waypoints.filter((_, idx) => idx !== waypointIndex);
    this.updateConnection(connId, { waypoints: updatedWaypoints });
  }

  private connectionStartScreenPos: CanvasPoint | null = null;

  handleAnchorPointerDown(payload: {
    event: PointerEvent;
    shape: CanvasShape;
    anchor: AnchorPosition;
  }): void {
    if (this.isPanModeActive()) {
      return;
    }
    if (payload.event.button !== 0) {
      return;
    }

    payload.event.stopPropagation();
    if (this.registerCanvasPointerDown(payload.event)) {
      return;
    }

    const inProg = this.inProgressConnection();

    // If a connection is already in progress (e.g. from a prior click), complete it now!
    if (inProg) {
      if (inProg.sourceShapeId !== payload.shape.id || inProg.sourceAnchor !== payload.anchor) {
        this.createConnection(
          inProg.sourceShapeId,
          inProg.sourceAnchor,
          payload.shape.id,
          payload.anchor,
        );
        this.inProgressConnection.set(null);
        this.connectionStartScreenPos = null;
        return;
      } else {
        // Clicked exact same shape handle: cannot loop on the same connector handle
        return;
      }
    }

    this.selectedShapeIds.set(new Set());
    const startPoint = getShapeAnchorPoint(payload.shape, payload.anchor);
    const { path: initialPath } = computeConnectionPath(
      startPoint,
      startPoint,
      'orthogonal',
      payload.anchor,
    );

    this.connectionStartScreenPos = { x: payload.event.clientX, y: payload.event.clientY };
    this.inProgressConnection.set({
      sourceShapeId: payload.shape.id,
      sourceAnchor: payload.anchor,
      currentPoint: startPoint,
      path: initialPath,
    });

    try {
      (this.elementRef.nativeElement as HTMLElement)?.setPointerCapture(payload.event.pointerId);
    } catch {
      // Ignored
    }
  }

  handleAnchorHover(payload: { shape: CanvasShape; anchor: AnchorPosition } | null): void {
    this.hoveredAnchor = payload;
  }

  /**
   * Finds the nearest anchor point across shapes within snapping distance.
   * If sourceShapeId and sourceAnchor are provided, allows snapping to other anchors on the same shape
   * while excluding the exact same anchor (preventing loops on the same handle).
   */
  private findNearestAnchor(
    worldPoint: CanvasPoint,
    sourceShapeId: string,
    snapThreshold = 30,
    sourceAnchor?: AnchorPosition,
  ): { shape: CanvasShape; anchor: AnchorPosition; point: CanvasPoint } | null {
    return findNearestShapeAnchor(
      this.shapes(),
      worldPoint,
      sourceShapeId,
      snapThreshold,
      sourceAnchor,
    );
  }

  // Pointer event handlers on shapes
  handleShapePointerDown(event: PointerEvent, shape: CanvasShape): void {
    if (this.isPanModeActive()) {
      return;
    }
    if (event.button !== 0) {
      return;
    }

    const currentTool = this.activeTool();
    if (currentTool === 'comment' && !this.presentationMode()) {
      event.stopPropagation();
      const worldPt = this.screenToWorld({ x: event.clientX, y: event.clientY });
      this.commentPinPlace.emit({
        worldX: worldPt.x,
        worldY: worldPt.y,
        shapeId: shape.type === 'frame' ? undefined : shape.id,
      });
      this.activeTool.set('select');
      return;
    }
    if (
      shape.type === 'frame' &&
      currentTool !== 'select' &&
      currentTool !== 'pan' &&
      currentTool !== 'connection'
    ) {
      // Allow clicking or drag-sizing new shapes cleanly inside a Frame
      return;
    }

    this.isDragSizingNewShape = false;
    this.dragSizeShapeId = null;
    this.dragSizeShapeType = null;
    this.dragSizeAnchorWorld = null;
    this.dragSizeStartScreen = null;
    this.hasCrossedDragSizeThreshold = false;

    if (event.pointerType === 'touch') {
      if (this.readOnly()) {
        const canTouchEditThinkNote =
          this.thinkMode() &&
          this.canViewerParticipate() &&
          shape.type === 'sticky-note' &&
          shape.authorName === this.currentUsername();
        if (!canTouchEditThinkNote) {
          return;
        }
      }

      if (
        shape.type === 'frame' &&
        !this.isShapeSelected(shape.id) &&
        this.activeTool() === 'select' &&
        !this.inProgressConnection()
      ) {
        const targetEl = event.target as HTMLElement | null;
        if (!targetEl?.closest('.frame-header-tab') && !this.isNearFrameBorder(event, shape)) {
          return;
        }
      }
    }

    event.stopPropagation();
    this.closeContextMenu();
    if (this.registerCanvasPointerDown(event)) {
      return;
    }

    if (!this.editingShapeId() && !this.editingConnectionId()) {
      this.elementRef.nativeElement.focus({ preventScroll: true });
    }

    if (this.editingShapeId() && this.editingShapeId() !== shape.id) {
      this.commitActiveEditingText();
    }

    const inProg = this.inProgressConnection();

    if (inProg) {
      if (inProg.sourceShapeId !== shape.id) {
        const worldPoint = this.screenToWorld({ x: event.clientX, y: event.clientY });
        const nearest = this.findNearestAnchor(worldPoint, inProg.sourceShapeId, Infinity);
        const targetAnchor: AnchorPosition =
          nearest?.shape.id === shape.id ? nearest.anchor : 'left';

        this.createConnection(inProg.sourceShapeId, inProg.sourceAnchor, shape.id, targetAnchor);
        this.inProgressConnection.set(null);
        this.connectionStartScreenPos = null;
        return;
      } else {
        // Clicked the same shape: select nearest anchor that is not the starting anchor
        const worldPoint = this.screenToWorld({ x: event.clientX, y: event.clientY });
        const eligibleAnchors = (['top', 'right', 'bottom', 'left'] as AnchorPosition[]).filter(
          (a) => a !== inProg.sourceAnchor,
        );
        let bestAnchor: AnchorPosition = eligibleAnchors[0];
        let bestDist = Infinity;
        for (const a of eligibleAnchors) {
          const pt = getShapeAnchorPoint(shape, a);
          const d = Math.hypot(pt.x - worldPoint.x, pt.y - worldPoint.y);
          if (d < bestDist) {
            bestDist = d;
            bestAnchor = a;
          }
        }
        this.createConnection(inProg.sourceShapeId, inProg.sourceAnchor, shape.id, bestAnchor);
        this.inProgressConnection.set(null);
        this.connectionStartScreenPos = null;
        return;
      }
    }

    if (this.activeTool() === 'connection') {
      if (shape.type === 'frame') {
        const frameWorldPoint = this.screenToWorld({ x: event.clientX, y: event.clientY });
        const nearbyAnchor = findNearestShapeAnchor(
          this.shapes(),
          frameWorldPoint,
          '',
          event.pointerType === 'touch' ? 48 : 36,
        );
        if (nearbyAnchor) {
          this.handleAnchorPointerDown({
            event,
            shape: nearbyAnchor.shape,
            anchor: nearbyAnchor.anchor,
          });
        }
        return;
      }

      // Start connection from nearest anchor to where the user clicked on the shape
      const worldPoint = this.screenToWorld({ x: event.clientX, y: event.clientY });
      const anchors: AnchorPosition[] = ['top', 'right', 'bottom', 'left'];
      let bestAnchor: AnchorPosition = 'right';
      let bestDist = Infinity;
      for (const a of anchors) {
        const pt = getShapeAnchorPoint(shape, a);
        const d = Math.hypot(pt.x - worldPoint.x, pt.y - worldPoint.y);
        if (d < bestDist) {
          bestDist = d;
          bestAnchor = a;
        }
      }
      this.handleAnchorPointerDown({ event, shape, anchor: bestAnchor });
      return;
    }

    const isMultiSelect = event.shiftKey || event.ctrlKey || event.metaKey;
    if (!isMultiSelect) {
      const now = performance.now();
      const isDoubleTap =
        this.lastShapePointerDownId === shape.id &&
        now - this.lastShapePointerDownTime < 450 &&
        this.lastShapePointerDownPos &&
        Math.hypot(
          event.clientX - this.lastShapePointerDownPos.x,
          event.clientY - this.lastShapePointerDownPos.y,
        ) < 12;

      this.lastShapePointerDownTime = now;
      this.lastShapePointerDownId = shape.id;
      this.lastShapePointerDownPos = { x: event.clientX, y: event.clientY };

      if (isDoubleTap) {
        this.lastShapePointerDownTime = 0;
        this.lastShapePointerDownId = null;
        this.lastShapePointerDownPos = null;
        this.isMovingShapes = false;
        this.startEditingShapeText(shape.id);
        return;
      }
    }

    if (!this.isShapeSelected(shape.id)) {
      this.selectShape(shape.id, isMultiSelect);
    } else if (isMultiSelect) {
      this.selectShape(shape.id, true);
      return;
    }

    if (this.readOnly()) {
      if (
        !this.thinkMode() ||
        !this.canViewerParticipate() ||
        shape.type !== 'sticky-note' ||
        shape.authorName !== this.currentUsername()
      ) {
        return;
      }
    }

    this.isMovingShapes = true;
    this.shapeMoveStartScreenPos = { x: event.clientX, y: event.clientY };
    this.hasCrossedShapeMoveThreshold = event.pointerType !== 'touch';
    this.moveStartPoint = this.screenToWorld({ x: event.clientX, y: event.clientY });
    this.shapeInitialPositions.clear();
    this.isAltDragPending = event.altKey;
    this.hasClonedForAltDrag = false;

    const selectedIds = this.selectedShapeIds();
    const movingIds = new Set(selectedIds);
    // If any frame is selected, all shapes contained inside that frame move with it
    for (const frame of this.shapes()) {
      if (frame.type === 'frame' && selectedIds.has(frame.id)) {
        for (const child of this.shapes()) {
          if (child.id !== frame.id && this.isShapeInsideFrame(child, frame)) {
            movingIds.add(child.id);
          }
        }
      }
    }

    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;
    for (const s of this.shapes()) {
      if (movingIds.has(s.id) && !s.locked) {
        this.shapeInitialPositions.set(s.id, { x: s.x, y: s.y });
      }
      if (selectedIds.has(s.id) && !s.locked) {
        minX = Math.min(minX, s.x);
        minY = Math.min(minY, s.y);
        maxX = Math.max(maxX, s.x + s.width);
        maxY = Math.max(maxY, s.y + s.height);
      }
    }
    if (this.shapeInitialPositions.size === 0) {
      this.isMovingShapes = false;
      this.hasCrossedShapeMoveThreshold = false;
      this.shapeMoveStartScreenPos = null;
      this.moveStartPoint = null;
      this.isAltDragPending = false;
      return;
    }
    this.initialMovingBounds =
      isFinite(minX) && isFinite(minY)
        ? { minX, minY, maxX, maxY, width: maxX - minX, height: maxY - minY }
        : null;

    this.connectionInitialWaypoints.clear();
    for (const c of this.connections()) {
      const isSelfLoop =
        c.targetShapeId &&
        c.sourceShapeId === c.targetShapeId &&
        this.shapeInitialPositions.has(c.sourceShapeId);
      const isBothEndpoints =
        c.targetShapeId &&
        this.shapeInitialPositions.has(c.sourceShapeId) &&
        this.shapeInitialPositions.has(c.targetShapeId);

      if ((isSelfLoop || isBothEndpoints) && c.waypoints?.length) {
        this.connectionInitialWaypoints.set(
          c.id,
          c.waypoints.map((p) => ({ ...p })),
        );
      }
    }
  }

  // Pointer event handlers on resize handles
  handleResizePointerDown(event: PointerEvent, handle: ResizeHandlePosition): void {
    if (this.isPanModeActive()) {
      return;
    }
    if (event.button !== 0) {
      return;
    }

    event.stopPropagation();
    this.closeContextMenu();
    if (this.registerCanvasPointerDown(event)) {
      return;
    }

    const selectedIds = this.selectedShapeIds();
    if (selectedIds.size === 0 || this.areAllSelectedShapesLocked()) {
      return;
    }

    if (selectedIds.size === 1) {
      const shapeId = Array.from(selectedIds)[0];
      const shape = this.shapes().find((s) => s.id === shapeId);
      if (!shape || shape.locked) {
        return;
      }

      if (
        shape.type === 'uml-class' ||
        shape.type === 'uml-interface' ||
        shape.type === 'er-table'
      ) {
        if (handle !== 'w' && handle !== 'e') {
          return;
        }
      }

      if (this.readOnly()) {
        if (
          !this.thinkMode() ||
          !this.canViewerParticipate() ||
          shape.type !== 'sticky-note' ||
          shape.authorName !== this.currentUsername()
        ) {
          return;
        }
      }

      this.isResizing = true;
      this.activeResizeHandle = handle;
      this.resizeStartPoint = this.screenToWorld({ x: event.clientX, y: event.clientY });
      this.resizeInitialShape = { ...shape };
      this.multiResizeInitialBox = null;
      this.multiResizeInitialShapes.clear();
    } else {
      if (this.readOnly()) {
        return;
      }
      const box = this.selectionBox();
      if (!box) {
        return;
      }
      const unlockedSnapshot = new Map<string, CanvasShape>();
      for (const s of this.shapes()) {
        if (selectedIds.has(s.id) && !s.locked) {
          unlockedSnapshot.set(s.id, { ...s });
        }
      }
      if (unlockedSnapshot.size === 0) {
        return;
      }

      this.isResizing = true;
      this.activeResizeHandle = handle;
      this.resizeStartPoint = this.screenToWorld({ x: event.clientX, y: event.clientY });
      this.resizeInitialShape = null;
      this.multiResizeInitialBox = { ...box };
      this.multiResizeInitialShapes = unlockedSnapshot;
    }

    try {
      (this.elementRef.nativeElement as HTMLElement)?.setPointerCapture(event.pointerId);
    } catch {
      // Ignored
    }
  }

  handlePointerDown(event: PointerEvent): void {
    // Prevent canvas interactions if clicking inside floating docks or UI controls
    if (this.isUiControlTarget(event.target)) {
      return;
    }
    this.closeContextMenu();

    if (this.registerCanvasPointerDown(event)) {
      return;
    }

    const isMiddleClick = event.button === 1;
    const isRightClick = event.button === 2;
    const isPanToolOrSpaceDrag = event.button === 0 && this.isPanModeActive();

    if (isMiddleClick || isRightClick || isPanToolOrSpaceDrag) {
      if (this.editingShapeId()) {
        this.commitActiveEditingText();
      }
      this.isPanning.set(true);
      this.hasDraggedDuringPan = false;
      this.touchPanStartScreenPos = { x: event.clientX, y: event.clientY };
      this.lastPointerPos = { x: event.clientX, y: event.clientY };
      try {
        (this.elementRef.nativeElement as HTMLElement)?.setPointerCapture(event.pointerId);
      } catch {
        // Ignored if capture unsupported
      }
      return;
    }

    const target = event.target as HTMLElement | null;
    if (
      !target?.closest('input, textarea, [contenteditable="true"]') &&
      !this.editingShapeId() &&
      !this.editingConnectionId()
    ) {
      this.elementRef.nativeElement.focus({ preventScroll: true });
    }

    // Left click on empty canvas
    if (event.button === 0) {
      const worldPoint = this.screenToWorld({ x: event.clientX, y: event.clientY });
      const currentTool = this.activeTool();

      if (currentTool === 'comment' && !this.presentationMode()) {
        this.commentPinPlace.emit({ worldX: worldPoint.x, worldY: worldPoint.y });
        this.activeTool.set('select');
        return;
      }

      // If a connection was in-progress and user clicked on canvas:
      const inProg = this.inProgressConnection();
      if (inProg) {
        const snappedTarget = findNearestShapeAnchor(
          this.shapes(),
          worldPoint,
          inProg.sourceShapeId,
          event.pointerType === 'touch' ? 48 : 36,
          inProg.sourceAnchor,
        );
        if (snappedTarget) {
          this.createConnection(
            inProg.sourceShapeId,
            inProg.sourceAnchor,
            snappedTarget.shape.id,
            snappedTarget.anchor,
          );
        } else {
          this.createConnection(
            inProg.sourceShapeId,
            inProg.sourceAnchor,
            undefined,
            undefined,
            worldPoint,
          );
        }
        this.inProgressConnection.set(null);
        this.snappedAnchorPreview.set(null);
        this.connectionStartScreenPos = null;
        return;
      }

      if (currentTool === 'connection') {
        if (!this.readOnly()) {
          const snappedStart = findNearestShapeAnchor(
            this.shapes(),
            worldPoint,
            '',
            event.pointerType === 'touch' ? 48 : 36,
          );
          if (snappedStart) {
            this.handleAnchorPointerDown({
              event,
              shape: snappedStart.shape,
              anchor: snappedStart.anchor,
            });
          }
        }
        return;
      }

      if (currentTool !== 'select' && currentTool !== 'pan') {
        if (this.readOnly()) {
          if (!this.thinkMode() || !this.canViewerParticipate() || currentTool !== 'sticky-note') {
            return;
          }
        }
        const toolType = currentTool as ShapeType;
        const newShape = this.createShape(toolType, worldPoint);
        this.isDragSizingNewShape = true;
        this.dragSizeShapeId = newShape.id;
        this.dragSizeShapeType = toolType;
        this.dragSizeAnchorWorld = worldPoint;
        this.dragSizeStartScreen = { x: event.clientX, y: event.clientY };
        this.hasCrossedDragSizeThreshold = false;
        try {
          (this.elementRef.nativeElement as HTMLElement)?.setPointerCapture(event.pointerId);
        } catch {
          // Ignored
        }
        return;
      }

      if (event.pointerType === 'touch') {
        if (this.editingShapeId()) {
          this.commitActiveEditingText();
        }
        if (this.editingConnectionId()) {
          const connId = this.editingConnectionId()!;
          const inputEl = this.connTextInput()?.nativeElement;
          if (inputEl) {
            this.finishEditingConnectionText(connId, inputEl.value);
          } else {
            this.editingConnectionId.set(null);
          }
        }

        if (!this.readOnly() && currentTool === 'select') {
          const now = performance.now();
          const isCanvasDoubleTap =
            !this.lastTouchWasDrag &&
            now - this.lastCanvasPointerDownTime < 450 &&
            this.lastCanvasPointerDownPos &&
            Math.hypot(
              event.clientX - this.lastCanvasPointerDownPos.x,
              event.clientY - this.lastCanvasPointerDownPos.y,
            ) < 18;

          if (isCanvasDoubleTap) {
            this.lastCanvasPointerDownTime = 0;
            this.lastCanvasPointerDownPos = null;
            this.activePointers.delete(event.pointerId);
            this.isPanning.set(false);
            this.handleDoubleClick(event);
            return;
          }

          this.lastCanvasPointerDownTime = now;
          this.lastCanvasPointerDownPos = { x: event.clientX, y: event.clientY };
          this.lastTouchWasDrag = false;
        }

        this.isPanning.set(true);
        this.hasDraggedDuringPan = false;
        this.touchPanStartScreenPos = { x: event.clientX, y: event.clientY };
        this.lastPointerPos = { x: event.clientX, y: event.clientY };
        try {
          (this.elementRef.nativeElement as HTMLElement)?.setPointerCapture(event.pointerId);
        } catch {
          // Ignored
        }
        return;
      }

      if (!event.shiftKey && !event.ctrlKey && !event.metaKey) {
        this.clearSelection();
      }

      if (currentTool === 'select') {
        const isMultiSelect = event.shiftKey || event.ctrlKey || event.metaKey;
        if (!isMultiSelect) {
          const now = performance.now();
          const isCanvasDoubleTap =
            now - this.lastCanvasPointerDownTime < 450 &&
            this.lastCanvasPointerDownPos &&
            Math.hypot(
              event.clientX - this.lastCanvasPointerDownPos.x,
              event.clientY - this.lastCanvasPointerDownPos.y,
            ) < 12;

          this.lastCanvasPointerDownTime = now;
          this.lastCanvasPointerDownPos = { x: event.clientX, y: event.clientY };

          if (isCanvasDoubleTap) {
            this.lastCanvasPointerDownTime = 0;
            this.lastCanvasPointerDownPos = null;
            this.marqueeStart = null;
            this.marqueeBox.set(null);
            this.handleDoubleClick(event);
            return;
          }
        }

        this.marqueeStart = worldPoint;
        this.hasPointerCaptureForMarquee = false;
        this.marqueeBox.set({
          minX: worldPoint.x,
          minY: worldPoint.y,
          maxX: worldPoint.x,
          maxY: worldPoint.y,
          width: 0,
          height: 0,
        });
      }
    }
  }

  private lastCursorEmitTime = 0;

  handlePointerMove(event: PointerEvent): void {
    const canvasPt = this.screenToWorld({ x: event.clientX, y: event.clientY });
    const now = performance.now();
    if (now - this.lastCursorEmitTime > 40) {
      this.lastCursorEmitTime = now;
      this.cursorMove.emit(canvasPt);
    }

    if (this.activePointers.has(event.pointerId)) {
      this.activePointers.set(event.pointerId, { x: event.clientX, y: event.clientY });
    }

    // Two finger pinch zoom & pan
    if (this.activePointers.size >= 2 && this.initialPinchDistance && this.pinchStartWorldPoint) {
      const [p1, p2] = Array.from(this.activePointers.values());
      const currentDistance = Math.max(1, Math.hypot(p2.x - p1.x, p2.y - p1.y));
      const rect = this.elementRef.nativeElement.getBoundingClientRect();
      const curMidX = (p1.x + p2.x) / 2 - rect.left;
      const curMidY = (p1.y + p2.y) / 2 - rect.top;

      const rawZoom = this.initialPinchZoom * (currentDistance / this.initialPinchDistance);
      const clampedZoom = Math.min(
        CANVAS_CONSTANTS.MAX_ZOOM,
        Math.max(CANVAS_CONSTANTS.MIN_ZOOM, rawZoom),
      );

      const newPanX = curMidX - this.pinchStartWorldPoint.x * clampedZoom;
      const newPanY = curMidY - this.pinchStartWorldPoint.y * clampedZoom;

      this.zoom.set(clampedZoom);
      this.panX.set(newPanX);
      this.panY.set(newPanY);
      this.hasDraggedDuringPan = true;
      this.emitTransformChange();
      return;
    }

    // Canvas Panning
    if (this.isPanning() && this.lastPointerPos) {
      if (this.activePointers.size === 1 && !this.activePointers.has(event.pointerId)) {
        return;
      }

      const deltaX = event.clientX - this.lastPointerPos.x;
      const deltaY = event.clientY - this.lastPointerPos.y;

      if (event.pointerType === 'touch') {
        const startPos = this.touchPanStartScreenPos ?? this.lastPointerPos;
        if (Math.hypot(event.clientX - startPos.x, event.clientY - startPos.y) > 5) {
          this.hasDraggedDuringPan = true;
          this.lastTouchWasDrag = true;
          this.lastCanvasPointerDownTime = 0;
        }
      } else if (Math.abs(deltaX) > 1 || Math.abs(deltaY) > 1) {
        this.hasDraggedDuringPan = true;
      }

      if (deltaX !== 0 || deltaY !== 0) {
        this.userManualViewportInteraction.emit();
      }
      this.panBy(deltaX, deltaY);
      this.lastPointerPos = { x: event.clientX, y: event.clientY };
      return;
    }

    const currentWorld = this.screenToWorld({ x: event.clientX, y: event.clientY });

    // In-progress connection drawing
    const inProg = this.inProgressConnection();
    if (inProg) {
      const sourceShape = this.shapes().find((s) => s.id === inProg.sourceShapeId);
      if (sourceShape) {
        const startPoint = getShapeAnchorPoint(sourceShape, inProg.sourceAnchor);
        let endPoint = currentWorld;
        let targetShapeId: string | undefined;
        let targetAnchor: AnchorPosition | undefined;

        // 1. Try hoveredAnchor if available and not the exact same handle
        const isHoveredSameHandle =
          this.hoveredAnchor &&
          this.hoveredAnchor.shape.id === inProg.sourceShapeId &&
          this.hoveredAnchor.anchor === inProg.sourceAnchor;

        if (this.hoveredAnchor && !isHoveredSameHandle) {
          endPoint = getShapeAnchorPoint(this.hoveredAnchor.shape, this.hoveredAnchor.anchor);
          targetShapeId = this.hoveredAnchor.shape.id;
          targetAnchor = this.hoveredAnchor.anchor;
        } else {
          // 2. Proximity geometric snapping (within 24px desktop / 36px touch)
          const snapped = this.findNearestAnchor(
            currentWorld,
            inProg.sourceShapeId,
            event.pointerType === 'touch' ? 36 : 24,
            inProg.sourceAnchor,
          );
          if (snapped) {
            endPoint = snapped.point;
            targetShapeId = snapped.shape.id;
            targetAnchor = snapped.anchor;
          }
        }

        const isSelfLoop =
          targetShapeId === inProg.sourceShapeId &&
          targetAnchor !== undefined &&
          targetAnchor !== inProg.sourceAnchor;

        const shapeBounds =
          isSelfLoop && sourceShape
            ? {
                x: sourceShape.x,
                y: sourceShape.y,
                width: sourceShape.width,
                height: sourceShape.height,
              }
            : undefined;

        const { path } = computeConnectionPath(
          startPoint,
          endPoint,
          'orthogonal',
          inProg.sourceAnchor,
          targetAnchor,
          undefined,
          shapeBounds,
          isSelfLoop,
        );

        this.snappedAnchorPreview.set(targetShapeId ? endPoint : null);
        this.inProgressConnection.set({
          ...inProg,
          currentPoint: endPoint,
          targetShapeId,
          targetAnchor,
          path,
        });
      }
      return;
    }

    // Orthogonal Segment dragging (Miro-style 1D displacement with magnetic alignment snapping)
    if (
      this.isDraggingSegment &&
      this.activeSegmentConnId &&
      this.activeSegmentIndex !== null &&
      this.activeSegmentOrientation &&
      this.segmentDragInitialPoints.length >= 2
    ) {
      const conn = this.connections().find((c) => c.id === this.activeSegmentConnId);
      if (conn) {
        const segIdx = this.activeSegmentIndex;
        const pts = this.segmentDragInitialPoints.map((p) => ({ ...p }));
        if (segIdx < pts.length - 1) {
          const SNAP_THRESHOLD = 12;

          if (this.activeSegmentOrientation === 'horizontal') {
            // Horizontal segment moves vertically (targetY)
            let targetY = Math.round(currentWorld.y);

            // Snap targets: check neighboring horizontal coordinates (e.g. endpoints or neighboring bends)
            const snapTargets: number[] = [];
            if (segIdx > 1) {
              snapTargets.push(pts[segIdx - 2].y);
            }
            if (segIdx + 2 < pts.length) {
              snapTargets.push(pts[segIdx + 2].y);
            }
            // Also check start and end points
            snapTargets.push(pts[0].y, pts[pts.length - 1].y);

            for (const snapY of snapTargets) {
              if (Math.abs(targetY - snapY) <= SNAP_THRESHOLD) {
                targetY = snapY;
                break;
              }
            }

            pts[segIdx].y = targetY;
            pts[segIdx + 1].y = targetY;
          } else {
            // Vertical segment moves horizontally (targetX)
            let targetX = Math.round(currentWorld.x);

            // Snap targets: check neighboring vertical coordinates
            const snapTargets: number[] = [];
            if (segIdx > 1) {
              snapTargets.push(pts[segIdx - 2].x);
            }
            if (segIdx + 2 < pts.length) {
              snapTargets.push(pts[segIdx + 2].x);
            }
            // Also check start and end points
            snapTargets.push(pts[0].x, pts[pts.length - 1].x);

            for (const snapX of snapTargets) {
              if (Math.abs(targetX - snapX) <= SNAP_THRESHOLD) {
                targetX = snapX;
                break;
              }
            }

            pts[segIdx].x = targetX;
            pts[segIdx + 1].x = targetX;
          }

          // Extract inner points as waypoints (exclude start and end endpoints)
          const newWaypoints = pts.slice(1, -1);
          this.beginHistoryGesture();
          this.recordGestureMutationIfNeeded();
          this.updateConnection(conn.id, { waypoints: newWaypoints });
          this.emitThrottledDragDiagramChange();
        }
      }
      return;
    }

    // Waypoint dragging (for curved and straight lines)
    if (this.isDraggingWaypoint && this.activeWaypointConnId && this.activeWaypointIndex !== null) {
      const conn = this.connections().find((c) => c.id === this.activeWaypointConnId);
      if (conn && conn.waypoints) {
        const updatedWaypoints = [...conn.waypoints];
        updatedWaypoints[this.activeWaypointIndex] = {
          x: Math.round(currentWorld.x),
          y: Math.round(currentWorld.y),
        };
        this.beginHistoryGesture();
        this.recordGestureMutationIfNeeded();
        this.updateConnection(conn.id, { waypoints: updatedWaypoints });
        this.emitThrottledDragDiagramChange();
      }
      return;
    }

    // Endpoint reconnect dragging preview
    const dragEnd = this.draggingEndpoint();
    if (dragEnd) {
      const conn = this.connections().find((c) => c.id === dragEnd.connId);
      if (conn) {
        const shapeMap = new Map(this.shapes().map((s) => [s.id, s]));

        if (dragEnd.endpoint === 'target') {
          // Fixed source
          const sourceShape = shapeMap.get(conn.sourceShapeId);
          if (sourceShape) {
            const startPoint = getShapeAnchorPoint(sourceShape, conn.sourceAnchor);
            let endPoint = currentWorld;
            let targetShapeId: string | undefined;
            let targetAnchor: AnchorPosition | undefined;

            // 1. Try hoveredAnchor if available and not same handle
            const isHoveredSameHandle =
              this.hoveredAnchor &&
              this.hoveredAnchor.shape.id === conn.sourceShapeId &&
              this.hoveredAnchor.anchor === conn.sourceAnchor;

            if (this.hoveredAnchor && !isHoveredSameHandle) {
              endPoint = getShapeAnchorPoint(this.hoveredAnchor.shape, this.hoveredAnchor.anchor);
              targetShapeId = this.hoveredAnchor.shape.id;
              targetAnchor = this.hoveredAnchor.anchor;
            } else {
              // 2. Proximity geometric snapping (within 24px desktop / 36px touch)
              const snapped = this.findNearestAnchor(
                currentWorld,
                conn.sourceShapeId,
                event.pointerType === 'touch' ? 36 : 24,
                conn.sourceAnchor,
              );
              if (snapped) {
                endPoint = snapped.point;
                targetShapeId = snapped.shape.id;
                targetAnchor = snapped.anchor;
              }
            }

            const isSelfLoop =
              targetShapeId === conn.sourceShapeId &&
              targetAnchor !== undefined &&
              targetAnchor !== conn.sourceAnchor;

            const shapeBounds =
              isSelfLoop && sourceShape
                ? {
                    x: sourceShape.x,
                    y: sourceShape.y,
                    width: sourceShape.width,
                    height: sourceShape.height,
                  }
                : undefined;

            const { path } = computeConnectionPath(
              startPoint,
              endPoint,
              conn.routing,
              conn.sourceAnchor,
              targetAnchor,
              undefined,
              shapeBounds,
              isSelfLoop,
            );

            this.snappedAnchorPreview.set(targetShapeId ? endPoint : null);
            this.reconnectingPreview.set({
              connId: conn.id,
              endpoint: 'target',
              startPoint,
              endPoint,
              currentPoint: endPoint,
              path,
              startMarker: conn.startMarker ?? 'none',
              endMarker: conn.endMarker ?? 'arrow',
              sourceShapeId: conn.sourceShapeId,
              sourceAnchor: conn.sourceAnchor,
              targetShapeId,
              targetAnchor,
            });
          }
        } else {
          // Fixed target (dragging source)
          let endPoint: CanvasPoint;
          let targetShape: CanvasShape | undefined;
          if (conn.targetShapeId && shapeMap.has(conn.targetShapeId) && conn.targetAnchor) {
            targetShape = shapeMap.get(conn.targetShapeId)!;
            endPoint = getShapeAnchorPoint(targetShape, conn.targetAnchor);
          } else if (conn.targetPoint) {
            endPoint = conn.targetPoint;
          } else {
            endPoint = currentWorld;
          }

          let startPoint = currentWorld;
          let sourceShapeId: string | undefined;
          let sourceAnchor: AnchorPosition | undefined;

          // 1. Try hoveredAnchor
          const isHoveredSameHandle =
            this.hoveredAnchor &&
            conn.targetShapeId &&
            this.hoveredAnchor.shape.id === conn.targetShapeId &&
            this.hoveredAnchor.anchor === conn.targetAnchor;

          if (this.hoveredAnchor && !isHoveredSameHandle) {
            startPoint = getShapeAnchorPoint(this.hoveredAnchor.shape, this.hoveredAnchor.anchor);
            sourceShapeId = this.hoveredAnchor.shape.id;
            sourceAnchor = this.hoveredAnchor.anchor;
          } else {
            // 2. Proximity geometric snapping
            const snapped = this.findNearestAnchor(
              currentWorld,
              conn.targetShapeId ?? '',
              event.pointerType === 'touch' ? 36 : 24,
              conn.targetAnchor,
            );
            if (snapped) {
              startPoint = snapped.point;
              sourceShapeId = snapped.shape.id;
              sourceAnchor = snapped.anchor;
            }
          }

          const isSelfLoop =
            sourceShapeId !== undefined &&
            sourceShapeId === conn.targetShapeId &&
            sourceAnchor !== undefined &&
            sourceAnchor !== conn.targetAnchor;

          const shapeBounds =
            isSelfLoop && targetShape
              ? {
                  x: targetShape.x,
                  y: targetShape.y,
                  width: targetShape.width,
                  height: targetShape.height,
                }
              : undefined;

          const { path } = computeConnectionPath(
            startPoint,
            endPoint,
            conn.routing,
            sourceAnchor,
            conn.targetAnchor,
            undefined,
            shapeBounds,
            isSelfLoop,
          );

          this.snappedAnchorPreview.set(sourceShapeId ? startPoint : null);
          this.reconnectingPreview.set({
            connId: conn.id,
            endpoint: 'source',
            startPoint,
            endPoint,
            currentPoint: startPoint,
            path,
            startMarker: conn.startMarker ?? 'none',
            endMarker: conn.endMarker ?? 'arrow',
            sourceShapeId,
            sourceAnchor,
            targetShapeId: conn.targetShapeId,
            targetAnchor: conn.targetAnchor,
          });
        }
      }
      return;
    }

    // Moving shapes
    if (this.isMovingShapes && this.moveStartPoint) {
      if (!this.hasCrossedShapeMoveThreshold && this.shapeMoveStartScreenPos) {
        const screenDist = Math.hypot(
          event.clientX - this.shapeMoveStartScreenPos.x,
          event.clientY - this.shapeMoveStartScreenPos.y,
        );
        if (screenDist < 5) {
          return;
        }
        this.hasCrossedShapeMoveThreshold = true;
      }

      const rawDeltaX = currentWorld.x - this.moveStartPoint.x;
      const rawDeltaY = currentWorld.y - this.moveStartPoint.y;

      if (!this.hasPointerCaptureForMove && Math.hypot(rawDeltaX, rawDeltaY) >= 3) {
        this.hasPointerCaptureForMove = true;
        try {
          (this.elementRef.nativeElement as HTMLElement)?.setPointerCapture(event.pointerId);
        } catch {
          // Ignored
        }
      }

      if (this.isAltDragPending && !this.hasClonedForAltDrag) {
        if (Math.hypot(rawDeltaX, rawDeltaY) >= 3) {
          this.pushUndoSnapshot();
          this.performAltDragClone();
        } else {
          return;
        }
      }

      let deltaX = rawDeltaX;
      let deltaY = rawDeltaY;

      const shouldSnap = !event.altKey || this.hasClonedForAltDrag;
      if (this.initialMovingBounds && shouldSnap) {
        const selectedIds = this.selectedShapeIds();
        const otherShapes = this.shapes().filter((s) => !selectedIds.has(s.id));
        const gridSize =
          this.backgroundType() === BoardBackgroundType.GridLines
            ? CANVAS_CONSTANTS.GRID_SIZE
            : this.backgroundType() === BoardBackgroundType.GridDots
              ? CANVAS_CONSTANTS.DOT_GRID_SIZE
              : undefined;

        const snap = computeShapeMovementSnapping(
          this.initialMovingBounds,
          otherShapes,
          rawDeltaX,
          rawDeltaY,
          8,
          gridSize,
        );
        deltaX = snap.snappedDeltaX;
        deltaY = snap.snappedDeltaY;
        this.alignmentGuides.set(snap.guides);
      } else {
        this.alignmentGuides.set([]);
      }

      this.beginHistoryGesture();
      this.recordGestureMutationIfNeeded();
      this.shapes.update((list) =>
        list.map((shape) => {
          const initial = this.shapeInitialPositions.get(shape.id);
          if (initial) {
            return {
              ...shape,
              x: Math.round(initial.x + deltaX),
              y: Math.round(initial.y + deltaY),
            };
          }
          return shape;
        }),
      );

      if (this.connectionInitialWaypoints.size > 0) {
        this.connections.update((list) =>
          list.map((c) => {
            const initialWps = this.connectionInitialWaypoints.get(c.id);
            if (initialWps) {
              return {
                ...c,
                waypoints: initialWps.map((p) => ({
                  x: Math.round(p.x + deltaX),
                  y: Math.round(p.y + deltaY),
                })),
              };
            }
            return c;
          }),
        );
      }
      this.emitThrottledDragDiagramChange();
      return;
    }

    // Resizing shape
    if (
      this.isResizing &&
      this.resizeStartPoint &&
      (this.resizeInitialShape || this.multiResizeInitialBox) &&
      this.activeResizeHandle
    ) {
      this.beginHistoryGesture();
      this.recordGestureMutationIfNeeded();
      const keep1to1 = event.ctrlKey || event.metaKey;
      const shouldSnap = !event.altKey;
      this.applyResize(currentWorld, event.shiftKey, keep1to1, shouldSnap);
      this.emitThrottledDragDiagramChange();
      return;
    }

    // Drag-to-size newly created shape
    if (
      this.isDragSizingNewShape &&
      this.dragSizeShapeId &&
      this.dragSizeShapeType &&
      this.dragSizeAnchorWorld &&
      this.dragSizeStartScreen
    ) {
      const dragDist = Math.hypot(
        event.clientX - this.dragSizeStartScreen.x,
        event.clientY - this.dragSizeStartScreen.y,
      );
      if (!this.hasCrossedDragSizeThreshold && dragDist <= 8) {
        return;
      }
      this.hasCrossedDragSizeThreshold = true;
      this.beginHistoryGesture(false);
      const gridSize =
        this.backgroundType() === BoardBackgroundType.GridLines
          ? CANVAS_CONSTANTS.GRID_SIZE
          : this.backgroundType() === BoardBackgroundType.GridDots
            ? CANVAS_CONSTANTS.DOT_GRID_SIZE
            : 0;
      const shouldSnap = !event.altKey && gridSize > 0;
      const rect = computeDragSizedRect(
        this.dragSizeAnchorWorld,
        currentWorld,
        this.dragSizeShapeType,
        event.shiftKey || event.ctrlKey || event.metaKey,
        shouldSnap,
        gridSize,
      );
      const targetId = this.dragSizeShapeId;
      this.shapes.update((list) =>
        list.map((s) =>
          s.id === targetId
            ? { ...s, x: rect.x, y: rect.y, width: rect.width, height: rect.height }
            : s,
        ),
      );
      this.emitThrottledDragDiagramChange();
      return;
    }

    // Drag selection marquee
    if (this.marqueeStart) {
      const minX = Math.min(this.marqueeStart.x, currentWorld.x);
      const minY = Math.min(this.marqueeStart.y, currentWorld.y);
      const maxX = Math.max(this.marqueeStart.x, currentWorld.x);
      const maxY = Math.max(this.marqueeStart.y, currentWorld.y);

      if (!this.hasPointerCaptureForMarquee) {
        const dist = Math.hypot(
          currentWorld.x - this.marqueeStart.x,
          currentWorld.y - this.marqueeStart.y,
        );
        if (dist > 3) {
          this.hasPointerCaptureForMarquee = true;
          try {
            (this.elementRef.nativeElement as HTMLElement)?.setPointerCapture(event.pointerId);
          } catch {
            // Ignored
          }
        }
      }

      this.marqueeBox.set({
        minX,
        minY,
        maxX,
        maxY,
        width: maxX - minX,
        height: maxY - minY,
      });
      return;
    }

    if (!this.readOnly() && this.activeTool() === 'connection') {
      const snapped = findNearestShapeAnchor(
        this.shapes(),
        currentWorld,
        '',
        event.pointerType === 'touch' ? 48 : 36,
      );
      this.snappedAnchorPreview.set(snapped ? snapped.point : null);
    } else if (this.snappedAnchorPreview() !== null) {
      this.snappedAnchorPreview.set(null);
    }
  }

  handlePointerUp(event: PointerEvent): void {
    const wasTwoFinger = this.isTwoFingerGesture;
    const wasPanningWithoutDrag = this.isPanning() && !this.hasDraggedDuringPan && !wasTwoFinger;
    const didMoveShapes = this.isMovingShapes && this.hasCrossedShapeMoveThreshold;
    const didDragSizeNewShape = this.isDragSizingNewShape && this.hasCrossedDragSizeThreshold;
    const wasDraggingInteraction =
      didMoveShapes ||
      didDragSizeNewShape ||
      this.isResizing ||
      this.isDraggingSegment ||
      this.isDraggingWaypoint;
    const createdTextBlockId =
      this.isDragSizingNewShape && this.dragSizeShapeType === 'text-block'
        ? this.dragSizeShapeId
        : null;

    if (this.isDragSizingNewShape) {
      this.isDragSizingNewShape = false;
      this.dragSizeShapeId = null;
      this.dragSizeShapeType = null;
      this.dragSizeAnchorWorld = null;
      this.dragSizeStartScreen = null;
      this.hasCrossedDragSizeThreshold = false;
    }

    this.activePointers.delete(event.pointerId);

    if (this.activePointers.size >= 2) {
      this.anchorTwoFingerPinchState();
      return;
    }

    if (this.activePointers.size === 1 && wasTwoFinger) {
      const remaining = Array.from(this.activePointers.values())[0];
      this.initialPinchDistance = null;
      this.pinchStartWorldPoint = null;
      this.lastPointerPos = { x: remaining.x, y: remaining.y };
      this.isPanning.set(true);
      return;
    }

    if (this.activePointers.size === 0) {
      this.initialPinchDistance = null;
      this.pinchStartWorldPoint = null;
      this.isTwoFingerGesture = false;
      this.touchPanStartScreenPos = null;
      if (this.hasDraggedDuringPan && event.button === 2) {
        this.preventContextMenuUntil = Date.now() + 400;
      }
      if (
        event.pointerType === 'touch' &&
        wasPanningWithoutDrag &&
        this.activeTool() === 'select' &&
        !event.shiftKey &&
        !event.ctrlKey &&
        !event.metaKey
      ) {
        this.clearSelection();
      }
      this.isPanning.set(false);
      this.lastPointerPos = null;
    }

    // Finish in-progress connection
    const inProg = this.inProgressConnection();
    if (inProg) {
      const dragDistance = this.connectionStartScreenPos
        ? Math.hypot(
            event.clientX - this.connectionStartScreenPos.x,
            event.clientY - this.connectionStartScreenPos.y,
          )
        : 0;

      // If user dragged (> 5px), finalize the connection on pointer up
      if (dragDistance > 5) {
        const currentWorld = this.screenToWorld({ x: event.clientX, y: event.clientY });
        if (inProg.targetShapeId && inProg.targetAnchor) {
          if (
            inProg.targetShapeId !== inProg.sourceShapeId ||
            inProg.targetAnchor !== inProg.sourceAnchor
          ) {
            this.createConnection(
              inProg.sourceShapeId,
              inProg.sourceAnchor,
              inProg.targetShapeId,
              inProg.targetAnchor,
            );
          } else {
            this.createConnection(
              inProg.sourceShapeId,
              inProg.sourceAnchor,
              undefined,
              undefined,
              currentWorld,
            );
          }
        } else {
          // Connect to empty world point
          this.createConnection(
            inProg.sourceShapeId,
            inProg.sourceAnchor,
            undefined,
            undefined,
            currentWorld,
          );
        }
        this.inProgressConnection.set(null);
        this.connectionStartScreenPos = null;
      }
      // If dragDistance <= 5px, it was a click to start! Keep inProgressConnection active
      // so user can click a target anchor or shape to complete the connection.
    }

    if (this.isDraggingSegment) {
      this.isDraggingSegment = false;
      this.activeSegmentConnId = null;
      this.activeSegmentIndex = null;
      this.activeSegmentOrientation = null;
      this.segmentDragInitialPoints = [];
    }

    if (this.isDraggingWaypoint) {
      this.isDraggingWaypoint = false;
      this.activeWaypointConnId = null;
      this.activeWaypointIndex = null;
      this.isNewWaypoint = false;
    }

    const preview = this.reconnectingPreview();
    if (preview && this.draggingEndpoint()) {
      const conn = this.connections().find((c) => c.id === preview.connId);
      if (conn) {
        this.pushUndoSnapshot();
        if (preview.endpoint === 'target') {
          if (preview.targetShapeId && preview.targetAnchor) {
            this.updateConnection(conn.id, {
              targetShapeId: preview.targetShapeId,
              targetAnchor: preview.targetAnchor,
              targetPoint: undefined,
              waypoints: undefined,
            });
          } else {
            this.updateConnection(conn.id, {
              targetShapeId: undefined,
              targetAnchor: undefined,
              targetPoint: preview.currentPoint,
              waypoints: undefined,
            });
          }
        } else {
          // Dragging source: must connect to a valid shape anchor
          if (preview.sourceShapeId && preview.sourceAnchor) {
            this.updateConnection(conn.id, {
              sourceShapeId: preview.sourceShapeId,
              sourceAnchor: preview.sourceAnchor,
              waypoints: undefined,
            });
          } else if (this.initialReconnectingConn) {
            this.updateConnection(conn.id, {
              sourceShapeId: this.initialReconnectingConn.sourceShapeId,
              sourceAnchor: this.initialReconnectingConn.sourceAnchor,
            });
          }
        }
      }

      this.reconnectingPreview.set(null);
      this.draggingEndpoint.set(null);
      this.initialReconnectingConn = null;
    } else if (this.draggingEndpoint()) {
      this.draggingEndpoint.set(null);
      this.reconnectingPreview.set(null);
      this.initialReconnectingConn = null;
    }

    if (this.isMovingShapes) {
      this.isMovingShapes = false;
      this.hasCrossedShapeMoveThreshold = false;
      this.shapeMoveStartScreenPos = null;
      this.hasPointerCaptureForMove = false;
      this.moveStartPoint = null;
      this.initialMovingBounds = null;
      this.alignmentGuides.set([]);
      this.shapeInitialPositions.clear();
      this.connectionInitialWaypoints.clear();
    }
    this.isAltDragPending = false;
    this.hasClonedForAltDrag = false;

    if (this.isResizing) {
      this.isResizing = false;
      this.activeResizeHandle = null;
      this.resizeStartPoint = null;
      this.resizeInitialShape = null;
      this.multiResizeInitialBox = null;
      this.multiResizeInitialShapes.clear();
      this.alignmentGuides.set([]);
    }

    if (wasDraggingInteraction) {
      this.flushDragDiagramChange();
    }
    this.endHistoryGesture();
    this.snappedAnchorPreview.set(null);

    if (createdTextBlockId) {
      this.startEditingShapeText(createdTextBlockId);
    }

    if (this.marqueeStart) {
      const box = this.marqueeBox();
      if (box && box.width > 2 && box.height > 2) {
        const isMultiSelect = event.shiftKey || event.ctrlKey || event.metaKey;
        const matchingIds = new Set<string>(isMultiSelect ? this.selectedShapeIds() : []);
        for (const shape of this.shapes()) {
          const intersects =
            shape.x < box.maxX &&
            shape.x + shape.width > box.minX &&
            shape.y < box.maxY &&
            shape.y + shape.height > box.minY;

          if (intersects) {
            matchingIds.add(shape.id);
          }
        }
        this.selectedShapeIds.set(matchingIds);
      }
      this.hasPointerCaptureForMarquee = false;
      this.marqueeStart = null;
      this.marqueeBox.set(null);
    }
  }

  private applyResize(
    currentWorld: CanvasPoint,
    maintainAspectRatio: boolean,
    keep1to1 = false,
    shouldSnap = true,
  ): void {
    if (!this.resizeStartPoint || !this.activeResizeHandle) {
      return;
    }

    const handle = this.activeResizeHandle;
    const rawDeltaX = currentWorld.x - this.resizeStartPoint.x;
    const rawDeltaY = currentWorld.y - this.resizeStartPoint.y;

    if (this.multiResizeInitialBox && this.multiResizeInitialShapes.size > 0) {
      this.alignmentGuides.set([]);
      const updates = computeMultiShapeResize(
        this.multiResizeInitialBox,
        this.multiResizeInitialShapes,
        handle,
        rawDeltaX,
        rawDeltaY,
        maintainAspectRatio || keep1to1,
      );
      this.shapes.update((list) =>
        list.map((s) => {
          const u = updates.get(s.id);
          return u ? { ...s, x: u.x, y: u.y, width: u.width, height: u.height } : s;
        }),
      );
      return;
    }

    if (!this.resizeInitialShape) {
      return;
    }

    const init = this.resizeInitialShape;

    if (!shouldSnap) {
      this.alignmentGuides.set([]);
      const res = computeShapeResizeSnapping(
        init,
        handle,
        rawDeltaX,
        rawDeltaY,
        [],
        0,
        maintainAspectRatio,
        keep1to1,
      );
      this.commitResizedShape(init, res);
      return;
    }

    const otherShapes = this.shapes().filter((s) => s.id !== init.id);

    const res = computeShapeResizeSnapping(
      init,
      handle,
      rawDeltaX,
      rawDeltaY,
      otherShapes,
      8,
      maintainAspectRatio,
      keep1to1,
    );

    this.alignmentGuides.set(res.guides);
    this.commitResizedShape(init, res);
  }

  private commitResizedShape(init: CanvasShape, res: ResizeSnappingResult): void {
    const isUmlClass = init.type === 'uml-class';
    const isUmlInterface = init.type === 'uml-interface';
    const isErTable = init.type === 'er-table';
    if (isUmlClass || isUmlInterface || isErTable) {
      let reqH: number;
      if (isUmlClass) {
        const sections = parseUmlClassText(init.text);
        reqH = computeUmlClassRequiredHeight(sections, init.fontSize || 13, res.newWidth);
      } else if (isUmlInterface) {
        const sections = parseUmlInterfaceText(init.text);
        reqH = computeUmlInterfaceRequiredHeight(sections, init.fontSize || 13, res.newWidth);
      } else {
        const parsed = parseErTableText(init.text);
        reqH = computeErTableRequiredHeight(parsed, init.fontSize || 13, res.newWidth);
      }
      this.shapes.update((list) =>
        list.map((s) =>
          s.id === init.id
            ? {
                ...s,
                x: res.newX,
                y: init.y,
                width: res.newWidth,
                height: reqH,
              }
            : s,
        ),
      );
      return;
    }

    this.shapes.update((list) =>
      list.map((s) =>
        s.id === init.id
          ? {
              ...s,
              x: res.newX,
              y: res.newY,
              width: res.newWidth,
              height: res.newHeight,
            }
          : s,
      ),
    );
  }

  handleKeyDown(event: KeyboardEvent): void {
    if (this.presentationMode()) {
      return;
    }

    const target = event.target as HTMLElement | null;
    if (
      target instanceof HTMLInputElement ||
      target instanceof HTMLTextAreaElement ||
      target?.isContentEditable ||
      target?.closest('input, textarea, [contenteditable="true"]') ||
      target?.closest(
        '.cdk-overlay-container, mat-dialog-container, .mat-mdc-dialog-container, .mat-mdc-menu-panel, .frames-navigator-sidebar, .canvas-find-bar',
      ) ||
      document.querySelector('.cdk-overlay-container .mat-mdc-dialog-container')
    ) {
      return;
    }

    if (event.code === 'Space' || event.key === ' ') {
      this.isSpacePressed = true;
    }

    if (event.key === 'Escape') {
      if (this.editingShapeId()) {
        this.commitActiveEditingText();
        return;
      }
      if (this.isResizing && this.resizeInitialShape) {
        const initial = this.resizeInitialShape;
        this.shapes.update((list) => list.map((s) => (s.id === initial.id ? { ...initial } : s)));
        this.isResizing = false;
        this.activeResizeHandle = null;
        this.resizeStartPoint = null;
        this.resizeInitialShape = null;
        this.alignmentGuides.set([]);
        return;
      }
      if (this.draggingEndpoint() && this.initialReconnectingConn) {
        this.updateConnection(this.initialReconnectingConn.id, {
          sourceShapeId: this.initialReconnectingConn.sourceShapeId,
          sourceAnchor: this.initialReconnectingConn.sourceAnchor,
          targetShapeId: this.initialReconnectingConn.targetShapeId,
          targetAnchor: this.initialReconnectingConn.targetAnchor,
          targetPoint: this.initialReconnectingConn.targetPoint,
          waypoints: this.initialReconnectingConn.waypoints,
        });
        this.draggingEndpoint.set(null);
        this.reconnectingPreview.set(null);
        this.initialReconnectingConn = null;
        return;
      }
      if (this.contextMenuState()) {
        this.closeContextMenu();
        return;
      }
      if (this.inProgressConnection()) {
        this.inProgressConnection.set(null);
        this.connectionStartScreenPos = null;
      }
      this.setActiveTool('select');
      this.clearSelection();
      return;
    }

    if (
      (event.ctrlKey || event.metaKey) &&
      event.shiftKey &&
      (event.key === 'l' || event.key === 'L')
    ) {
      event.preventDefault();
      this.toggleLockSelectedShapes();
      return;
    }

    if ((event.ctrlKey || event.metaKey) && (event.key === 'a' || event.key === 'A')) {
      event.preventDefault();
      this.selectAll();
      return;
    }

    if (
      event.key === 'Delete' ||
      event.key === 'Backspace' ||
      ((event.ctrlKey || event.metaKey) && (event.key === 'Backspace' || event.key === 'Delete'))
    ) {
      event.preventDefault();
      this.deleteSelectedShapes();
      return;
    }

    if (event.shiftKey && !event.ctrlKey && !event.metaKey && !event.altKey) {
      if (event.code === 'Digit1' || event.key === '!') {
        event.preventDefault();
        this.zoomToFitAll();
        return;
      }
      if (event.code === 'Digit2' || event.key === '@') {
        event.preventDefault();
        this.zoomToFitSelection();
        return;
      }
    }

    if (!event.ctrlKey && !event.metaKey && !event.altKey) {
      if (!event.shiftKey && (event.key === 'm' || event.key === 'M')) {
        event.preventDefault();
        this.toggleMinimap();
        return;
      }
      if (!event.shiftKey && (event.key === 'k' || event.key === 'K')) {
        event.preventDefault();
        this.setActiveTool('comment');
        return;
      }
      if (event.key === 'Enter') {
        const singleShape = this.singleSelectedShape();
        if (singleShape && !this.editingShapeId() && !this.readOnly()) {
          event.preventDefault();
          this.startEditingShapeText(singleShape.id);
          return;
        }
      }
      if (event.key === 'v' || event.key === 'V') {
        this.setActiveTool('select');
        return;
      }
      if (event.key === 'h' || event.key === 'H') {
        this.setActiveTool('pan');
        return;
      }
      if (event.key === 'c' || event.key === 'C') {
        this.setActiveTool('connection');
        return;
      }
      if (event.key === 'r' || event.key === 'R') {
        this.setActiveTool('rectangle');
        return;
      }
      if (event.key === 'o' || event.key === 'O') {
        this.setActiveTool('ellipse');
        return;
      }
      if (event.key === 'd' || event.key === 'D') {
        this.setActiveTool('diamond');
        return;
      }
      if (event.key === 't' || event.key === 'T') {
        this.setActiveTool('text-block');
        return;
      }
      if (event.key === 'n' || event.key === 'N') {
        this.setActiveTool('sticky-note');
        return;
      }
      if (event.key === 'f' || event.key === 'F') {
        this.setActiveTool('frame');
        return;
      }
    }

    if ((event.ctrlKey || event.metaKey) && (event.key === '+' || event.key === '=')) {
      event.preventDefault();
      this.zoomIn();
      return;
    }

    if ((event.ctrlKey || event.metaKey) && event.key === '-') {
      event.preventDefault();
      this.zoomOut();
      return;
    }

    if ((event.ctrlKey || event.metaKey) && event.key === '0') {
      event.preventDefault();
      this.resetZoom();
      return;
    }

    if ((event.ctrlKey || event.metaKey) && (event.key === 'g' || event.key === 'G')) {
      event.preventDefault();
      if (event.shiftKey) {
        this.ungroupSelectedShapes();
      } else {
        this.groupSelectedShapes();
      }
      return;
    }

    if ((event.ctrlKey || event.metaKey) && event.key === ']') {
      event.preventDefault();
      if (event.shiftKey) {
        this.bringToFront();
      } else {
        this.bringForward();
      }
      return;
    }

    if ((event.ctrlKey || event.metaKey) && event.key === '[') {
      event.preventDefault();
      if (event.shiftKey) {
        this.sendToBack();
      } else {
        this.sendBackward();
      }
      return;
    }

    if ((event.ctrlKey || event.metaKey) && (event.key === 'z' || event.key === 'Z')) {
      event.preventDefault();
      if (event.shiftKey) {
        this.redo();
      } else {
        this.undo();
      }
      return;
    }

    if ((event.ctrlKey || event.metaKey) && (event.key === 'y' || event.key === 'Y')) {
      event.preventDefault();
      this.redo();
      return;
    }

    if ((event.ctrlKey || event.metaKey) && (event.key === 'c' || event.key === 'C')) {
      event.preventDefault();
      this.copy();
      return;
    }

    if ((event.ctrlKey || event.metaKey) && (event.key === 'x' || event.key === 'X')) {
      event.preventDefault();
      this.cut();
      return;
    }

    if ((event.ctrlKey || event.metaKey) && (event.key === 'v' || event.key === 'V')) {
      event.preventDefault();
      this.paste();
      return;
    }

    if ((event.ctrlKey || event.metaKey) && (event.key === 'd' || event.key === 'D')) {
      event.preventDefault();
      this.duplicate();
      return;
    }

    const selectedCount = this.selectedShapeIds().size;
    const step = event.shiftKey ? 10 : 1;

    if (selectedCount > 0) {
      if (event.key === 'ArrowUp') {
        event.preventDefault();
        this.nudgeSelectedShapes(0, -step);
        return;
      }
      if (event.key === 'ArrowDown') {
        event.preventDefault();
        this.nudgeSelectedShapes(0, step);
        return;
      }
      if (event.key === 'ArrowLeft') {
        event.preventDefault();
        this.nudgeSelectedShapes(-step, 0);
        return;
      }
      if (event.key === 'ArrowRight') {
        event.preventDefault();
        this.nudgeSelectedShapes(step, 0);
        return;
      }
    } else {
      const panStep = event.shiftKey ? 50 : 20;
      if (event.key === 'ArrowUp') {
        event.preventDefault();
        this.panBy(0, panStep);
      } else if (event.key === 'ArrowDown') {
        event.preventDefault();
        this.panBy(0, -panStep);
      } else if (event.key === 'ArrowLeft') {
        event.preventDefault();
        this.panBy(panStep, 0);
      } else if (event.key === 'ArrowRight') {
        event.preventDefault();
        this.panBy(-panStep, 0);
      }
    }
  }

  nudgeSelectedShapes(deltaX: number, deltaY: number): void {
    const selected = this.selectedShapeIds();
    if (selected.size === 0) {
      return;
    }
    const unlockedIds = new Set(
      this.shapes()
        .filter((s) => selected.has(s.id) && !s.locked)
        .map((s) => s.id),
    );
    if (unlockedIds.size === 0) {
      return;
    }
    this.pushUndoSnapshot();
    this.shapes.update((list) =>
      list.map((s) => (unlockedIds.has(s.id) ? { ...s, x: s.x + deltaX, y: s.y + deltaY } : s)),
    );

    this.connections.update((list) =>
      list.map((c) => {
        const isSelfLoop =
          c.targetShapeId &&
          c.sourceShapeId === c.targetShapeId &&
          unlockedIds.has(c.sourceShapeId);
        const isBothEndpoints =
          c.targetShapeId && unlockedIds.has(c.sourceShapeId) && unlockedIds.has(c.targetShapeId);

        if ((isSelfLoop || isBothEndpoints) && c.waypoints?.length) {
          return {
            ...c,
            waypoints: c.waypoints.map((p) => ({
              x: Math.round(p.x + deltaX),
              y: Math.round(p.y + deltaY),
            })),
          };
        }
        return c;
      }),
    );
  }

  alignSelectedShapes(alignment: ShapeAlignment): void {
    const selected = this.selectedShapeIds();
    if (selected.size < 2) {
      return;
    }

    const selectedShapes = this.shapes().filter((s) => selected.has(s.id));
    if (selectedShapes.length < 2) {
      return;
    }

    this.pushUndoSnapshot();
    this.shapes.update((list) => computeAlignedShapes(list, selected, alignment));
    this.emitDiagramChange();
  }

  distributeSelectedShapes(direction: 'horizontal' | 'vertical'): void {
    const selected = this.selectedShapeIds();
    if (selected.size < 3) {
      return;
    }

    const selectedShapes = this.shapes().filter((s) => selected.has(s.id));
    if (selectedShapes.length < 3) {
      return;
    }

    this.pushUndoSnapshot();
    this.shapes.update((list) => computeDistributedShapes(list, selected, direction));
    this.emitDiagramChange();
  }

  matchSelectedShapesSize(dimension: 'width' | 'height'): void {
    const selected = this.selectedShapeIds();
    if (selected.size < 2 || this.areAllSelectedShapesLocked()) {
      return;
    }

    const selectedShapes = this.shapes().filter((s) => selected.has(s.id));
    if (selectedShapes.length < 2) {
      return;
    }

    this.pushUndoSnapshot();
    this.shapes.update((list) => computeMatchedSizeShapes(list, selected, dimension));
    this.emitDiagramChange();
  }

  handleKeyUp(event: KeyboardEvent): void {
    if (event.code === 'Space' || event.key === ' ') {
      this.isSpacePressed = false;
    }
  }

  handleBlur(): void {
    this.isSpacePressed = false;
    this.activePointers.clear();
    this.initialPinchDistance = null;
    this.pinchStartWorldPoint = null;
    this.isTwoFingerGesture = false;
    this.isPanning.set(false);
    this.lastPointerPos = null;
    this.touchPanStartScreenPos = null;
    this.alignmentGuides.set([]);
    if (!this.editingShapeId() && !this.editingConnectionId()) {
      this.endHistoryGesture();
    }
  }

  private emitTransformChange(): void {
    this.transformChange.emit({
      zoom: this.zoom(),
      panX: this.panX(),
      panY: this.panY(),
    });
  }
}

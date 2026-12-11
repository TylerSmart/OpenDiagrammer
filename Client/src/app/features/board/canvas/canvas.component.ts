import {
  Component,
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
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  BoardBackgroundType,
  CanvasCursorDto,
  ThinkModeConfig,
} from '../../../core/models/board.models';
import { FullscreenService } from '../../../core/services/fullscreen/fullscreen.service';
import {
  CANVAS_CONSTANTS,
  CanvasClipboardData,
  CanvasDiagramData,
  CanvasPoint,
  CanvasTransform,
} from './canvas.models';
import {
  AnchorPosition,
  CanvasConnection,
  ConnectionMarker,
  ConnectionPattern,
  ConnectionRouting,
  ConnectionSegment,
  RenderedConnection,
  computeConnectionPath,
  extractConnectionSegments,
  getShapeAnchorPoint,
} from './connection.models';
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
  sanitizeRichText,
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
  computeUmlClassRequiredHeight,
  computeUmlInterfaceRequiredHeight,
} from './shape.models';
import { CanvasShapeComponent } from './shape/canvas-shape.component';

export interface ReconnectingPreview {
  connId: string;
  endpoint: 'source' | 'target';
  startPoint: CanvasPoint;
  endPoint: CanvasPoint;
  currentPoint: CanvasPoint;
  path: string;
  startMarker?: boolean;
  endMarker?: boolean;
  targetShapeId?: string;
  targetAnchor?: AnchorPosition;
  sourceShapeId?: string;
  sourceAnchor?: AnchorPosition;
}

@Component({
  imports: [
    FormsModule,
    MatButtonModule,
    MatIconModule,
    MatMenuModule,
    MatTooltipModule,
    CanvasShapeComponent,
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
    '(blur)': 'handleBlur()',
  },
})
export class CanvasComponent {
  // Inputs for board settings and canvas persistence
  readonly boardId = input<string | null>(null);
  readonly backgroundType = input<BoardBackgroundType>(BoardBackgroundType.GridLines);
  readonly initialCanvasData = input<string | null>(null);
  readonly readOnly = input<boolean>(false);
  readonly liveCursors = input<CanvasCursorDto[]>([]);
  readonly showLiveCursors = input<boolean>(true);
  readonly currentUsername = input<string | null | undefined>(null);
  readonly thinkMode = input<boolean>(false);
  readonly thinkModeConfig = input<ThinkModeConfig | null>(null);
  readonly canViewerParticipate = input<boolean>(false);
  readonly facilitatorReveal = input<boolean>(false);
  readonly isFramesNavigatorOpen = input<boolean>(false);

  // Transform and diagram change output events
  readonly transformChange = output<CanvasTransform>();
  readonly diagramChange = output<CanvasDiagramData>();
  readonly cursorMove = output<CanvasPoint>();
  readonly openFramesNavigator = output<void>();
  readonly undoAction = output<void>();
  readonly redoAction = output<void>();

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
  activeUmlSection: 'header' | 'attributes' | 'methods' | undefined;
  savedEditorRange: Range | null = null;
  private lastCanvasPointerDownTime = 0;
  private lastCanvasPointerDownPos: CanvasPoint | null = null;
  private hasPointerCaptureForMarquee = false;

  // Resize state
  private isResizing = false;
  private activeResizeHandle: ResizeHandlePosition | null = null;
  private resizeStartPoint: CanvasPoint | null = null;
  private resizeInitialShape: CanvasShape | null = null;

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
    const pos = this.selectionToolbarPos();
    if (!pos) {
      return null;
    }
    const hostEl = this.elementRef.nativeElement as HTMLElement;
    const viewportW =
      hostEl.clientWidth || (typeof window !== 'undefined' ? window.innerWidth : 1024);
    const viewportH =
      hostEl.clientHeight || (typeof window !== 'undefined' ? window.innerHeight : 768);
    const margin = 8;
    const estimatedHalfW =
      this.selectedShapeIds().size >= 2
        ? Math.min(240, (viewportW - margin * 2) / 2)
        : Math.min(220, (viewportW - margin * 2) / 2);
    const rawX = pos.x * this.zoom() + this.panX();
    const rawY = pos.y * this.zoom() + this.panY();
    const clampedX = Math.max(
      margin + estimatedHalfW,
      Math.min(viewportW - margin - estimatedHalfW, rawX),
    );
    const clampedY =
      pos.placement === 'top'
        ? Math.max(96, Math.min(viewportH - 56, rawY))
        : Math.max(56, Math.min(viewportH - 96, rawY));
    return {
      x: clampedX,
      y: clampedY,
      placement: pos.placement,
    };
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

  // Rendered Connections computation
  readonly renderedConnections = computed<RenderedConnection[]>(() => {
    const shapeMap = new Map(this.shapes().map((s) => [s.id, s]));
    const result: RenderedConnection[] = [];

    for (const conn of this.connections()) {
      const sourceShape = shapeMap.get(conn.sourceShapeId);
      if (!sourceShape) {
        continue;
      }

      const start = getShapeAnchorPoint(sourceShape, conn.sourceAnchor);
      let end: CanvasPoint;

      if (conn.targetShapeId && shapeMap.has(conn.targetShapeId) && conn.targetAnchor) {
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

      const { path, midpoint, points } = computeConnectionPath(
        start,
        end,
        conn.routing,
        conn.sourceAnchor,
        conn.targetAnchor,
        conn.waypoints,
        shapeBounds,
        isSelfLoop,
      );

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
    return shape ? shape.type === 'uml-class' || shape.type === 'uml-interface' : false;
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
    const viewportW =
      hostEl.clientWidth || (typeof window !== 'undefined' ? window.innerWidth : 1024);
    const viewportH =
      hostEl.clientHeight || (typeof window !== 'undefined' ? window.innerHeight : 768);
    const margin = 8;
    const halfW = Math.min(170, (viewportW - margin * 2) / 2);
    const rawX = pos.x * this.zoom() + this.panX();
    const rawY = pos.y * this.zoom() + this.panY();
    const clampedX = Math.max(margin + halfW, Math.min(viewportW - margin - halfW, rawX));
    const clampedY =
      pos.placement === 'top'
        ? Math.max(96, Math.min(viewportH - 56, rawY))
        : Math.max(56, Math.min(viewportH - 96, rawY));
    return {
      x: clampedX,
      y: clampedY,
      placement: pos.placement,
    };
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
      this.updateConnection(conn.id, { routing, waypoints: [] });
      this.emitDiagramChange();
    }
  }

  setConnectionPattern(pattern: ConnectionPattern): void {
    const conn = this.singleSelectedConnection();
    if (conn) {
      this.updateConnection(conn.id, { pattern });
      this.emitDiagramChange();
    }
  }

  setConnectionMarkers(mode: 'none' | 'end' | 'start' | 'both'): void {
    const conn = this.singleSelectedConnection();
    if (!conn) {
      return;
    }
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

  setConnectionColor(color: string): void {
    const conn = this.singleSelectedConnection();
    if (conn) {
      this.updateConnection(conn.id, { strokeColor: color });
      this.emitDiagramChange();
    }
  }

  setConnectionWidth(width: number): void {
    const conn = this.singleSelectedConnection();
    if (conn) {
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
    this.updateConnection(connId, { text: text.trim() || undefined });
    this.editingConnectionId.set(null);
    this.emitDiagramChange();
  }

  startEditingShapeText(shapeId: string, section?: 'header' | 'attributes' | 'methods'): void {
    if (this.editingShapeId() && this.editingShapeId() !== shapeId) {
      this.commitActiveEditingText();
    }
    const shape = this.shapes().find((s) => s.id === shapeId);
    if (!shape) {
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
    if (this.isShapeMasked(shape)) {
      return;
    }
    this.selectedShapeIds.set(new Set([shapeId]));
    this.activeUmlSection = section;
    this.editingShapeId.set(shapeId);
    this.focusShapeTextEditor(shape, section);
    setTimeout(() => {
      const s = this.shapes().find((x) => x.id === shapeId) || shape;
      this.focusShapeTextEditor(s, this.activeUmlSection || section);
    }, 0);
  }

  focusShapeTextEditor(shape: CanvasShape, section?: 'header' | 'attributes' | 'methods'): void {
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
    } else {
      const editorEl = this.shapeRichTextEditor()?.nativeElement;
      if (editorEl) {
        editorEl.innerHTML = shape.text || '';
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

  finishEditingShapeText(shapeId: string, contentHtml: string): void {
    if (this.editingShapeId() !== null && this.editingShapeId() !== shapeId) {
      return;
    }
    this.savedEditorRange = null;
    const sanitized = sanitizeRichText(contentHtml.trim());
    const currentShape = this.shapes().find((s) => s.id === shapeId);
    const newText = sanitized || undefined;
    const textChanged = currentShape ? currentShape.text !== newText : false;

    if (textChanged) {
      this.shapes.update((list) =>
        list.map((s) => (s.id === shapeId ? { ...s, text: newText } : s)),
      );
    }
    this.editingShapeId.set(null);
    if (textChanged) {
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
      return;
    }

    if (shape.type === 'uml-class' || shape.type === 'uml-interface') {
      const activeEl = this.getActiveEditorElement();
      if (activeEl) {
        this.persistActiveEditorContent(editId, activeEl);
      }
      this.editingShapeId.set(null);
      return;
    }

    const editorEl = this.shapeRichTextEditor()?.nativeElement;
    if (editorEl) {
      this.finishEditingShapeText(editId, editorEl.innerHTML);
    } else {
      this.editingShapeId.set(null);
    }
  }

  handleShapeTextInput(shapeId: string, contentHtml: string): void {
    const sanitized = sanitizeRichText(contentHtml.trim());
    const currentShape = this.shapes().find((s) => s.id === shapeId);
    const newText = sanitized || undefined;
    if (currentShape && currentShape.text === newText) {
      return;
    }
    this.shapes.update((list) => list.map((s) => (s.id === shapeId ? { ...s, text: newText } : s)));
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
        this.shapes.update((list) =>
          list.map((s) => (s.id === shapeId ? { ...s, text: formatted, height: newHeight } : s)),
        );
        this.emitDiagramChange();
      }
      return;
    }

    const sanitized = sanitizeRichText(editorEl.innerHTML);
    this.shapes.update((list) =>
      list.map((s) => (s.id === shapeId ? { ...s, text: sanitized } : s)),
    );
    this.emitDiagramChange();
  }

  toggleShapeFormat(shapeId: string, format: 'bold' | 'italic' | 'underline'): void {
    if (this.readOnly()) {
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
      this.shapes.update((list) =>
        list.map((s) => {
          if (s.id !== shapeId) {
            return s;
          }
          if (format === 'bold') return { ...s, isBold: !s.isBold };
          if (format === 'italic') return { ...s, isItalic: !s.isItalic };
          if (format === 'underline') return { ...s, isUnderline: !s.isUnderline };
          return s;
        }),
      );
      this.emitDiagramChange();
      editorEl.focus();
      this.saveCurrentEditorSelection();
      return;
    }

    this.shapes.update((list) =>
      list.map((s) => {
        if (s.id !== shapeId) {
          return s;
        }
        if (format === 'bold') {
          return { ...s, isBold: !s.isBold };
        }
        if (format === 'italic') {
          return { ...s, isItalic: !s.isItalic };
        }
        if (format === 'underline') {
          return { ...s, isUnderline: !s.isUnderline };
        }
        return s;
      }),
    );
    this.emitDiagramChange();
  }

  adjustShapeFontSize(shapeId: string, delta: number): void {
    if (this.readOnly()) {
      return;
    }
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
        }
        return { ...s, fontSize: newSize, height: newH };
      }),
    );
    this.emitDiagramChange();
  }

  setShapeFontSize(shapeId: string, size: number): void {
    if (this.readOnly()) {
      return;
    }
    const boundedSize = Math.max(8, Math.min(72, size));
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
    }
  }

  setShapeTextAlign(shapeId: string, align: 'left' | 'center' | 'right'): void {
    if (this.readOnly()) {
      return;
    }
    this.shapes.update((list) =>
      list.map((s) => (s.id === shapeId ? { ...s, textAlign: align } : s)),
    );
    this.emitDiagramChange();
  }

  setShapeVerticalAlign(shapeId: string, align: 'top' | 'middle' | 'bottom'): void {
    if (this.readOnly()) {
      return;
    }
    this.shapes.update((list) =>
      list.map((s) => (s.id === shapeId ? { ...s, verticalAlign: align } : s)),
    );
    this.emitDiagramChange();
  }

  toggleStickyAuthorVisibility(shapeId: string): void {
    if (this.readOnly()) {
      return;
    }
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

  getShapeFittingFontSize(shape: CanvasShape): number {
    return computeFittingFontSize(shape.text, shape.width, shape.height, shape.fontSize || 14);
  }

  handleRichTextKeydown(event: KeyboardEvent, shapeId: string, editorEl: HTMLElement): void {
    event.stopPropagation();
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
      this.finishEditingShapeText(shapeId, editorEl.innerHTML);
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

  // View child references
  private readonly elementRef = inject<ElementRef<HTMLElement>>(ElementRef);
  readonly fullscreenService = inject(FullscreenService);
  readonly connTextInput = viewChild<ElementRef<HTMLInputElement>>('textInput');
  readonly shapeRichTextEditor = viewChild<ElementRef<HTMLElement>>('shapeTextEditor');
  readonly umlClassHeaderEditor = viewChild<ElementRef<HTMLElement>>('umlClassHeaderEditor');
  readonly umlClassAttrEditor = viewChild<ElementRef<HTMLElement>>('umlClassAttrEditor');
  readonly umlClassMethodEditor = viewChild<ElementRef<HTMLElement>>('umlClassMethodEditor');
  readonly umlIfaceHeaderEditor = viewChild<ElementRef<HTMLElement>>('umlIfaceHeaderEditor');
  readonly umlIfaceMethodEditor = viewChild<ElementRef<HTMLElement>>('umlIfaceMethodEditor');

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
      this.isResizing ||
      this.isDraggingSegment ||
      this.isDraggingWaypoint ||
      this.draggingEndpoint() !== null
    );
  }

  private emitDiagramChange(): void {
    if (!this.hasLoadedInitialData || this.readOnly()) {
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
      const editorEl = this.shapeRichTextEditor()?.nativeElement;

      const isAnyFocused =
        document.activeElement &&
        (document.activeElement === headerEl ||
          document.activeElement === attrEl ||
          document.activeElement === methodEl ||
          document.activeElement === ifaceHeaderEl ||
          document.activeElement === ifaceMethodEl ||
          document.activeElement === editorEl ||
          headerEl?.contains(document.activeElement) ||
          attrEl?.contains(document.activeElement) ||
          methodEl?.contains(document.activeElement) ||
          ifaceHeaderEl?.contains(document.activeElement) ||
          ifaceMethodEl?.contains(document.activeElement) ||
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
        if (!this.hasLoadedInitialData || this.readOnly()) {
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
    if (this.isPanning() || Date.now() < this.preventContextMenuUntil) {
      event.preventDefault();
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
      'rectangle',
      'rounded-rectangle',
      'ellipse',
      'diamond',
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
    const umlSection = (target?.closest('[data-uml-section]')?.getAttribute('data-uml-section') ||
      undefined) as 'header' | 'attributes' | 'methods' | undefined;
    if (shapeIdFromDom) {
      this.startEditingShapeText(shapeIdFromDom, umlSection);
      return;
    }

    const worldPoint = this.screenToWorld({ x: event.clientX, y: event.clientY });
    const targetShape = this.findShapeAtPoint(worldPoint);
    if (targetShape) {
      this.startEditingShapeText(targetShape.id, umlSection);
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
    }

    const isTextBlock = type === 'text-block';
    const isSticky = type === 'sticky-note';
    const isFrame = type === 'frame';

    const frameCount = this.shapes().filter((s) => s.type === 'frame').length;
    const frameText = isFrame ? `Frame ${frameCount + 1}` : defaultText;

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
      showAuthor: isSticky ? true : undefined,
      zIndex: isFrame ? 0 : this.shapes().length + 1,
    };

    this.shapes.update((list) => [...list, newShape]);
    this.selectShape(newShape.id);
    if (this.activeTool() !== 'connection') {
      this.activeTool.set('select');
    }
    return newShape;
  }

  createFrame(preset?: FramePreset, worldPoint?: CanvasPoint): CanvasShape {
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
      zIndex: 0,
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

  zoomToFrame(frameId: string): void {
    const frame = this.shapes().find((s) => s.id === frameId && s.type === 'frame');
    if (!frame) {
      return;
    }
    this.zoomToFitBounds({ x: frame.x, y: frame.y, width: frame.width, height: frame.height });
    this.selectShape(frame.id);
  }

  renameFrame(frameId: string, title: string): void {
    this.updateShape(frameId, { text: title });
  }

  deleteFrame(frameId: string): void {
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
    this.shapes.update((list) =>
      list.map((s) =>
        selected.has(s.id)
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

    if (selected.size > 0) {
      this.shapes.update((list) => list.filter((s) => !selected.has(s.id)));
      // Also remove any connections linked to deleted shapes
      this.connections.update((conns) =>
        conns.filter((c) => !selected.has(c.sourceShapeId) && !selected.has(c.targetShapeId ?? '')),
      );
    }

    if (selectedConns.size > 0) {
      this.connections.update((conns) => conns.filter((c) => !selectedConns.has(c.id)));
    }

    this.clearSelection();
    this.emitDiagramChange();
  }

  // Layer Management (Z-Index / Stacking Order)
  bringToFront(shapeIds?: string[]): void {
    const targetIds = new Set(shapeIds ?? this.selectedShapeIds());
    if (targetIds.size === 0) {
      return;
    }
    const all = [...this.shapes()].sort((a, b) => a.zIndex - b.zIndex);
    const nonSelected = all.filter((s) => !targetIds.has(s.id));
    const selected = all.filter((s) => targetIds.has(s.id));
    const reordered = [...nonSelected, ...selected];
    const newZIndexMap = new Map<string, number>();
    reordered.forEach((s, idx) => newZIndexMap.set(s.id, idx + 1));
    this.shapes.update((list) =>
      list.map((s) => ({ ...s, zIndex: newZIndexMap.get(s.id) ?? s.zIndex })),
    );
    this.emitDiagramChange();
  }

  sendToBack(shapeIds?: string[]): void {
    const targetIds = new Set(shapeIds ?? this.selectedShapeIds());
    if (targetIds.size === 0) {
      return;
    }
    const all = [...this.shapes()].sort((a, b) => a.zIndex - b.zIndex);
    const nonSelected = all.filter((s) => !targetIds.has(s.id));
    const selected = all.filter((s) => targetIds.has(s.id));
    const reordered = [...selected, ...nonSelected];
    const newZIndexMap = new Map<string, number>();
    reordered.forEach((s, idx) => newZIndexMap.set(s.id, idx + 1));
    this.shapes.update((list) =>
      list.map((s) => ({ ...s, zIndex: newZIndexMap.get(s.id) ?? s.zIndex })),
    );
    this.emitDiagramChange();
  }

  bringForward(shapeIds?: string[]): void {
    const targetIds = new Set(shapeIds ?? this.selectedShapeIds());
    if (targetIds.size === 0) {
      return;
    }
    const all = [...this.shapes()].sort((a, b) => a.zIndex - b.zIndex);
    for (let i = all.length - 2; i >= 0; i--) {
      if (targetIds.has(all[i].id) && !targetIds.has(all[i + 1].id)) {
        const temp = all[i];
        all[i] = all[i + 1];
        all[i + 1] = temp;
      }
    }
    const newZIndexMap = new Map<string, number>();
    all.forEach((s, idx) => newZIndexMap.set(s.id, idx + 1));
    this.shapes.update((list) =>
      list.map((s) => ({ ...s, zIndex: newZIndexMap.get(s.id) ?? s.zIndex })),
    );
    this.emitDiagramChange();
  }

  sendBackward(shapeIds?: string[]): void {
    const targetIds = new Set(shapeIds ?? this.selectedShapeIds());
    if (targetIds.size === 0) {
      return;
    }
    const all = [...this.shapes()].sort((a, b) => a.zIndex - b.zIndex);
    for (let i = 1; i < all.length; i++) {
      if (targetIds.has(all[i].id) && !targetIds.has(all[i - 1].id)) {
        const temp = all[i];
        all[i] = all[i - 1];
        all[i - 1] = temp;
      }
    }
    const newZIndexMap = new Map<string, number>();
    all.forEach((s, idx) => newZIndexMap.set(s.id, idx + 1));
    this.shapes.update((list) =>
      list.map((s) => ({ ...s, zIndex: newZIndexMap.get(s.id) ?? s.zIndex })),
    );
    this.emitDiagramChange();
  }

  // Grouping API
  groupSelectedShapes(): string | null {
    const selected = this.selectedShapeIds();
    if (selected.size < 2) {
      return null;
    }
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
    this.shapes.update((list) =>
      list.map((s) =>
        s.groupId && targetGroupIds.has(s.groupId) ? { ...s, groupId: undefined } : s,
      ),
    );
    this.emitDiagramChange();
  }

  // Copy, Cut, Paste, and Duplicate API (Within and Across Boards)
  private clipboard: CanvasClipboardData | null = null;
  private pasteOffsetCount = 0;

  hasClipboard(): boolean {
    if (
      this.clipboard !== null &&
      (this.clipboard.shapes.length > 0 || this.clipboard.connections.length > 0)
    ) {
      return true;
    }
    try {
      const stored = localStorage.getItem('opendiagrammer_clipboard');
      if (stored) {
        const parsed = JSON.parse(stored) as CanvasClipboardData;
        return Boolean(parsed && (parsed.shapes?.length > 0 || parsed.connections?.length > 0));
      }
    } catch {
      // Ignore storage errors
    }
    return false;
  }

  copy(): boolean {
    const selectedShapeIds = this.selectedShapeIds();
    const selectedConnIds = this.selectedConnectionIds();

    if (selectedShapeIds.size === 0 && selectedConnIds.size === 0) {
      return false;
    }

    const shapesToCopy = this.shapes().filter((s) => selectedShapeIds.has(s.id));

    // Include connections connecting between selected shapes, or explicitly selected connections
    const connsToCopy = this.connections().filter((c) => {
      if (selectedConnIds.has(c.id)) {
        return true;
      }
      if (
        c.targetShapeId &&
        selectedShapeIds.has(c.sourceShapeId) &&
        selectedShapeIds.has(c.targetShapeId)
      ) {
        return true;
      }
      return false;
    });

    const clipboardData: CanvasClipboardData = {
      sourceBoardId: this.boardId() ?? undefined,
      copiedAt: Date.now(),
      shapes: shapesToCopy.map((s) => ({ ...s })),
      connections: connsToCopy.map((c) => ({
        ...c,
        waypoints: c.waypoints ? c.waypoints.map((p) => ({ ...p })) : undefined,
      })),
    };

    this.clipboard = clipboardData;
    this.pasteOffsetCount = 0;

    // Persist to cross-board storage (localStorage)
    try {
      localStorage.setItem('opendiagrammer_clipboard', JSON.stringify(clipboardData));
    } catch {
      // Ignore quota errors
    }

    // System clipboard integration
    try {
      if (typeof navigator !== 'undefined' && navigator.clipboard?.writeText) {
        navigator.clipboard
          .writeText(
            JSON.stringify({
              type: 'opendiagrammer/clipboard',
              version: 1,
              data: clipboardData,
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
    this.clipboard = null;
  }

  // Undo / Redo History Stack
  private undoStack: CanvasDiagramData[] = [];
  private redoStack: CanvasDiagramData[] = [];
  private isApplyingHistory = false;

  pushUndoSnapshot(): void {
    if (this.isApplyingHistory) {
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
    return this.undoStack.length > 0;
  }

  canRedo(): boolean {
    return this.redoStack.length > 0;
  }

  undo(): boolean {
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

    const text = event.clipboardData?.getData('text/plain');
    if (text) {
      try {
        const parsed = JSON.parse(text);
        if (parsed && parsed.type === 'opendiagrammer/clipboard' && parsed.data) {
          this.clipboard = parsed.data;
          try {
            localStorage.setItem('opendiagrammer_clipboard', JSON.stringify(parsed.data));
          } catch {
            // Ignore
          }
          event.preventDefault();
          this.paste();
          return;
        }
      } catch {
        // Not serialized diagram data
      }
    }

    if (this.hasClipboard()) {
      event.preventDefault();
      this.paste();
    }
  }

  duplicateShapesAndConnections(
    shapesToClone: CanvasShape[],
    connectionsToClone: CanvasConnection[],
    deltaX = 0,
    deltaY = 0,
  ): { newShapes: CanvasShape[]; newConnections: CanvasConnection[] } {
    const idMap = new Map<string, string>();
    const groupMap = new Map<string, string>();

    const maxZ = this.shapes().reduce((max, s) => Math.max(max, s.zIndex), 0);

    const newShapes: CanvasShape[] = shapesToClone.map((s, idx) => {
      const newId = `shape_${Date.now()}_${Math.random().toString(36).substring(2, 7)}_${idx}`;
      idMap.set(s.id, newId);

      let newGroupId: string | undefined;
      if (s.groupId) {
        if (!groupMap.has(s.groupId)) {
          groupMap.set(
            s.groupId,
            `group_${Date.now()}_${Math.random().toString(36).substring(2, 7)}`,
          );
        }
        newGroupId = groupMap.get(s.groupId);
      }

      return {
        ...s,
        id: newId,
        x: s.x + deltaX,
        y: s.y + deltaY,
        zIndex: maxZ + idx + 1,
        groupId: newGroupId,
      };
    });

    const newConnections: CanvasConnection[] = connectionsToClone.map((c, idx) => {
      const newId = `conn_${Date.now()}_${Math.random().toString(36).substring(2, 7)}_${idx}`;
      const newSourceShapeId = idMap.get(c.sourceShapeId) ?? c.sourceShapeId;
      const newTargetShapeId = c.targetShapeId
        ? (idMap.get(c.targetShapeId) ?? c.targetShapeId)
        : undefined;
      const newTargetPoint = c.targetPoint
        ? { x: c.targetPoint.x + deltaX, y: c.targetPoint.y + deltaY }
        : undefined;
      const newWaypoints = c.waypoints
        ? c.waypoints.map((p) => ({ x: p.x + deltaX, y: p.y + deltaY }))
        : undefined;

      return {
        ...c,
        id: newId,
        sourceShapeId: newSourceShapeId,
        targetShapeId: newTargetShapeId,
        targetPoint: newTargetPoint,
        waypoints: newWaypoints,
      };
    });

    return { newShapes, newConnections };
  }

  paste(): boolean {
    let clipboardToUse = this.clipboard;

    try {
      const stored = localStorage.getItem('opendiagrammer_clipboard');
      if (stored) {
        const parsed = JSON.parse(stored) as CanvasClipboardData;
        if (parsed && (parsed.shapes?.length > 0 || parsed.connections?.length > 0)) {
          if (
            !clipboardToUse ||
            (parsed.copiedAt &&
              (!clipboardToUse.copiedAt || parsed.copiedAt > clipboardToUse.copiedAt))
          ) {
            clipboardToUse = parsed;
            this.clipboard = parsed;
          }
        }
      }
    } catch {
      // Ignore storage errors
    }

    if (
      !clipboardToUse ||
      (clipboardToUse.shapes.length === 0 && clipboardToUse.connections.length === 0)
    ) {
      return false;
    }

    this.pushUndoSnapshot();

    this.pasteOffsetCount++;
    const OFFSET_STEP = 24;

    const isCrossBoard =
      Boolean(clipboardToUse.sourceBoardId) &&
      clipboardToUse.sourceBoardId !== (this.boardId() ?? undefined);

    let deltaX = OFFSET_STEP * this.pasteOffsetCount;
    let deltaY = OFFSET_STEP * this.pasteOffsetCount;

    if (isCrossBoard && this.pasteOffsetCount === 1 && clipboardToUse.shapes.length > 0) {
      // When pasting into a different board for the first time, center the pasted items in the current canvas viewport
      const minX = Math.min(...clipboardToUse.shapes.map((s) => s.x));
      const minY = Math.min(...clipboardToUse.shapes.map((s) => s.y));
      const maxX = Math.max(...clipboardToUse.shapes.map((s) => s.x + s.width));
      const maxY = Math.max(...clipboardToUse.shapes.map((s) => s.y + s.height));
      const groupCenterX = (minX + maxX) / 2;
      const groupCenterY = (minY + maxY) / 2;

      const viewportWidth = this.elementRef.nativeElement?.clientWidth || 1000;
      const viewportHeight = this.elementRef.nativeElement?.clientHeight || 700;
      const currentZoom = this.zoom();
      const viewportCenterX = (viewportWidth / 2 - this.panX()) / currentZoom;
      const viewportCenterY = (viewportHeight / 2 - this.panY()) / currentZoom;

      deltaX = Math.round(viewportCenterX - groupCenterX);
      deltaY = Math.round(viewportCenterY - groupCenterY);
    }

    const { newShapes, newConnections } = this.duplicateShapesAndConnections(
      clipboardToUse.shapes,
      clipboardToUse.connections,
      deltaX,
      deltaY,
    );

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
      }
      this.isResizing = false;
      this.activeResizeHandle = null;
      this.resizeStartPoint = null;
      this.resizeInitialShape = null;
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
        startMarker: conn.startMarker === 'arrow',
        endMarker: conn.endMarker === 'arrow',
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
    const anchors: AnchorPosition[] = ['top', 'right', 'bottom', 'left'];
    let nearest: { shape: CanvasShape; anchor: AnchorPosition; point: CanvasPoint } | null = null;
    let minDistance = snapThreshold;

    for (const shape of this.shapes()) {
      for (const anchor of anchors) {
        if (shape.id === sourceShapeId) {
          if (!sourceAnchor || anchor === sourceAnchor) {
            continue;
          }
        }

        const pt = getShapeAnchorPoint(shape, anchor);
        const dist = Math.hypot(pt.x - worldPoint.x, pt.y - worldPoint.y);
        if (dist < minDistance) {
          minDistance = dist;
          nearest = { shape, anchor, point: pt };
        }
      }
    }

    return nearest;
  }

  // Pointer event handlers on shapes
  handleShapePointerDown(event: PointerEvent, shape: CanvasShape): void {
    if (this.isPanModeActive()) {
      return;
    }
    if (event.button !== 0) {
      return;
    }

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
      if (movingIds.has(s.id)) {
        this.shapeInitialPositions.set(s.id, { x: s.x, y: s.y });
      }
      if (selectedIds.has(s.id)) {
        minX = Math.min(minX, s.x);
        minY = Math.min(minY, s.y);
        maxX = Math.max(maxX, s.x + s.width);
        maxY = Math.max(maxY, s.y + s.height);
      }
    }
    this.initialMovingBounds =
      isFinite(minX) && isFinite(minY)
        ? { minX, minY, maxX, maxY, width: maxX - minX, height: maxY - minY }
        : null;

    this.connectionInitialWaypoints.clear();
    for (const c of this.connections()) {
      const isSelfLoop =
        c.targetShapeId && c.sourceShapeId === c.targetShapeId && movingIds.has(c.sourceShapeId);
      const isBothEndpoints =
        c.targetShapeId && movingIds.has(c.sourceShapeId) && movingIds.has(c.targetShapeId);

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
    if (this.registerCanvasPointerDown(event)) {
      return;
    }

    const selectedIds = this.selectedShapeIds();
    if (selectedIds.size !== 1) {
      return;
    }

    const shapeId = Array.from(selectedIds)[0];
    const shape = this.shapes().find((s) => s.id === shapeId);
    if (!shape) {
      return;
    }

    if (shape.type === 'uml-class' || shape.type === 'uml-interface') {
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

      // If a connection was in-progress and user clicked on empty canvas:
      const inProg = this.inProgressConnection();
      if (inProg) {
        this.createConnection(
          inProg.sourceShapeId,
          inProg.sourceAnchor,
          undefined,
          undefined,
          worldPoint,
        );
        this.inProgressConnection.set(null);
        this.connectionStartScreenPos = null;
        return;
      }

      if (currentTool !== 'select' && currentTool !== 'pan' && currentTool !== 'connection') {
        if (this.readOnly()) {
          if (!this.thinkMode() || !this.canViewerParticipate() || currentTool !== 'sticky-note') {
            return;
          }
        }
        const newShape = this.createShape(currentTool as ShapeType, worldPoint);
        this.isMovingShapes = true;
        this.shapeMoveStartScreenPos = { x: event.clientX, y: event.clientY };
        this.hasCrossedShapeMoveThreshold = true;
        this.moveStartPoint = worldPoint;
        this.shapeInitialPositions.clear();
        this.shapeInitialPositions.set(newShape.id, { x: newShape.x, y: newShape.y });
        this.isAltDragPending = false;
        this.hasClonedForAltDrag = false;
        this.initialMovingBounds = {
          minX: newShape.x,
          minY: newShape.y,
          maxX: newShape.x + newShape.width,
          maxY: newShape.y + newShape.height,
          width: newShape.width,
          height: newShape.height,
        };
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

            this.reconnectingPreview.set({
              connId: conn.id,
              endpoint: 'target',
              startPoint,
              endPoint,
              currentPoint: endPoint,
              path,
              startMarker: conn.startMarker === 'arrow',
              endMarker: conn.endMarker === 'arrow',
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

          this.reconnectingPreview.set({
            connId: conn.id,
            endpoint: 'source',
            startPoint,
            endPoint,
            currentPoint: startPoint,
            path,
            startMarker: conn.startMarker === 'arrow',
            endMarker: conn.endMarker === 'arrow',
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
      this.resizeInitialShape &&
      this.activeResizeHandle
    ) {
      const keep1to1 = event.ctrlKey || event.metaKey;
      const shouldSnap = !event.altKey;
      this.applyResize(currentWorld, event.shiftKey, keep1to1, shouldSnap);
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
    }
  }

  handlePointerUp(event: PointerEvent): void {
    const wasTwoFinger = this.isTwoFingerGesture;
    const wasPanningWithoutDrag = this.isPanning() && !this.hasDraggedDuringPan && !wasTwoFinger;
    const didMoveShapes = this.isMovingShapes && this.hasCrossedShapeMoveThreshold;
    const wasDraggingInteraction =
      didMoveShapes || this.isResizing || this.isDraggingSegment || this.isDraggingWaypoint;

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
      this.alignmentGuides.set([]);
    }

    if (wasDraggingInteraction) {
      this.flushDragDiagramChange();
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
    if (!this.resizeInitialShape || !this.resizeStartPoint || !this.activeResizeHandle) {
      return;
    }

    const init = this.resizeInitialShape;
    const rawDeltaX = currentWorld.x - this.resizeStartPoint.x;
    const rawDeltaY = currentWorld.y - this.resizeStartPoint.y;
    const handle = this.activeResizeHandle;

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
    if (isUmlClass || isUmlInterface) {
      let reqH: number;
      if (isUmlClass) {
        const sections = parseUmlClassText(init.text);
        reqH = computeUmlClassRequiredHeight(sections, init.fontSize || 13, res.newWidth);
      } else {
        const sections = parseUmlInterfaceText(init.text);
        reqH = computeUmlInterfaceRequiredHeight(sections, init.fontSize || 13, res.newWidth);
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
    const target = event.target as HTMLElement | null;
    if (
      target instanceof HTMLInputElement ||
      target instanceof HTMLTextAreaElement ||
      target?.isContentEditable ||
      target?.closest('input, textarea, [contenteditable="true"]') ||
      target?.closest(
        '.cdk-overlay-container, mat-dialog-container, .mat-mdc-dialog-container, .mat-mdc-menu-panel, .frames-navigator-sidebar',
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
      if (this.inProgressConnection()) {
        this.inProgressConnection.set(null);
        this.connectionStartScreenPos = null;
      }
      this.setActiveTool('select');
      this.clearSelection();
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

    if (!event.ctrlKey && !event.metaKey && !event.altKey) {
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
    this.shapes.update((list) =>
      list.map((s) => (selected.has(s.id) ? { ...s, x: s.x + deltaX, y: s.y + deltaY } : s)),
    );

    this.connections.update((list) =>
      list.map((c) => {
        const isSelfLoop =
          c.targetShapeId && c.sourceShapeId === c.targetShapeId && selected.has(c.sourceShapeId);
        const isBothEndpoints =
          c.targetShapeId && selected.has(c.sourceShapeId) && selected.has(c.targetShapeId);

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

  alignSelectedShapes(alignment: 'left' | 'center' | 'right' | 'top' | 'middle' | 'bottom'): void {
    const selected = this.selectedShapeIds();
    if (selected.size < 2) {
      return;
    }

    const selectedShapes = this.shapes().filter((s) => selected.has(s.id));
    if (selectedShapes.length < 2) {
      return;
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

    const centerX = (minX + maxX) / 2;
    const centerY = (minY + maxY) / 2;

    this.shapes.update((list) =>
      list.map((s) => {
        if (!selected.has(s.id)) {
          return s;
        }
        let newX = s.x;
        let newY = s.y;

        switch (alignment) {
          case 'left':
            newX = minX;
            break;
          case 'center':
            newX = Math.round(centerX - s.width / 2);
            break;
          case 'right':
            newX = maxX - s.width;
            break;
          case 'top':
            newY = minY;
            break;
          case 'middle':
            newY = Math.round(centerY - s.height / 2);
            break;
          case 'bottom':
            newY = maxY - s.height;
            break;
        }

        return { ...s, x: newX, y: newY };
      }),
    );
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

    if (direction === 'horizontal') {
      const sorted = [...selectedShapes].sort((a, b) => a.x - b.x);
      const first = sorted[0];
      const last = sorted[sorted.length - 1];
      const totalSpan = last.x + last.width - first.x;
      const totalWidths = sorted.reduce((sum, s) => sum + s.width, 0);
      const totalGap = totalSpan - totalWidths;
      const gap = totalGap / (sorted.length - 1);

      let currentX = first.x;
      const newXMap = new Map<string, number>();
      for (const s of sorted) {
        newXMap.set(s.id, Math.round(currentX));
        currentX += s.width + gap;
      }

      this.shapes.update((list) =>
        list.map((s) => {
          if (newXMap.has(s.id)) {
            return { ...s, x: newXMap.get(s.id)! };
          }
          return s;
        }),
      );
    } else {
      const sorted = [...selectedShapes].sort((a, b) => a.y - b.y);
      const first = sorted[0];
      const last = sorted[sorted.length - 1];
      const totalSpan = last.y + last.height - first.y;
      const totalHeights = sorted.reduce((sum, s) => sum + s.height, 0);
      const totalGap = totalSpan - totalHeights;
      const gap = totalGap / (sorted.length - 1);

      let currentY = first.y;
      const newYMap = new Map<string, number>();
      for (const s of sorted) {
        newYMap.set(s.id, Math.round(currentY));
        currentY += s.height + gap;
      }

      this.shapes.update((list) =>
        list.map((s) => {
          if (newYMap.has(s.id)) {
            return { ...s, y: newYMap.get(s.id)! };
          }
          return s;
        }),
      );
    }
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
  }

  private emitTransformChange(): void {
    this.transformChange.emit({
      zoom: this.zoom(),
      panX: this.panX(),
      panY: this.panY(),
    });
  }
}

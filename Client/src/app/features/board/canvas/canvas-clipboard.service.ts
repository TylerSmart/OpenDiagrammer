import { Service } from '@angular/core';
import { CanvasClipboardData } from './canvas.models';
import { CanvasConnection } from './connection.models';
import { CanvasShape } from './shape.models';

const STORAGE_CLIPBOARD_KEY = 'opendiagrammer_clipboard';

@Service()
export class CanvasClipboardService {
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
      const stored = localStorage.getItem(STORAGE_CLIPBOARD_KEY);
      if (stored) {
        const parsed = JSON.parse(stored) as CanvasClipboardData;
        return Boolean(parsed && (parsed.shapes?.length > 0 || parsed.connections?.length > 0));
      }
    } catch {
      // Ignore storage errors
    }
    return false;
  }

  copySelection(
    allShapes: CanvasShape[],
    allConnections: CanvasConnection[],
    selectedShapeIds: Set<string>,
    selectedConnectionIds: Set<string>,
    boardId?: string,
  ): CanvasClipboardData | null {
    if (selectedShapeIds.size === 0 && selectedConnectionIds.size === 0) {
      return null;
    }

    const shapesToCopy = allShapes.filter((s) => selectedShapeIds.has(s.id));
    const connsToCopy = allConnections.filter((c) => {
      if (selectedConnectionIds.has(c.id)) {
        return true;
      }
      return (
        selectedShapeIds.has(c.sourceShapeId) &&
        c.targetShapeId !== undefined &&
        selectedShapeIds.has(c.targetShapeId)
      );
    });

    if (shapesToCopy.length === 0 && connsToCopy.length === 0) {
      return null;
    }

    const payload: CanvasClipboardData = {
      shapes: shapesToCopy.map((s) => ({ ...s })),
      connections: connsToCopy.map((c) => ({
        ...c,
        waypoints: c.waypoints ? c.waypoints.map((p) => ({ ...p })) : undefined,
      })),
      sourceBoardId: boardId,
      copiedAt: Date.now(),
    };

    this.clipboard = payload;
    this.pasteOffsetCount = 0;

    try {
      localStorage.setItem(STORAGE_CLIPBOARD_KEY, JSON.stringify(payload));
    } catch {
      // Ignore storage errors
    }

    return payload;
  }

  setClipboardData(data: CanvasClipboardData, persist = true): void {
    this.clipboard = data;
    this.pasteOffsetCount = 0;
    if (persist) {
      try {
        localStorage.setItem(STORAGE_CLIPBOARD_KEY, JSON.stringify(data));
      } catch {
        // Ignore storage errors
      }
    }
  }

  getClipboardData(): CanvasClipboardData | null {
    let clipboardToUse = this.clipboard;
    try {
      const stored = localStorage.getItem(STORAGE_CLIPBOARD_KEY);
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
    return clipboardToUse;
  }

  clearMemory(): void {
    this.clipboard = null;
    this.pasteOffsetCount = 0;
  }

  duplicateShapesAndConnections(
    existingShapes: CanvasShape[],
    shapesToClone: CanvasShape[],
    connectionsToClone: CanvasConnection[],
    deltaX = 0,
    deltaY = 0,
  ): { newShapes: CanvasShape[]; newConnections: CanvasConnection[] } {
    const idMap = new Map<string, string>();
    const groupMap = new Map<string, string>();

    const maxNonFrameZ = existingShapes
      .filter((s) => s.type !== 'frame')
      .reduce((max, s) => Math.max(max, s.zIndex), 0);
    const maxFrameZ = existingShapes
      .filter((s) => s.type === 'frame')
      .reduce((max, s) => Math.max(max, s.zIndex), 0);

    let frameOffset = 0;
    let nonFrameOffset = 0;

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

      const nextZ =
        s.type === 'frame' ? maxFrameZ + ++frameOffset : maxNonFrameZ + ++nonFrameOffset;

      return {
        ...s,
        id: newId,
        x: s.x + deltaX,
        y: s.y + deltaY,
        zIndex: nextZ,
        locked: undefined,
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

  buildPastedItems(
    existingShapes: CanvasShape[],
    viewport: { width: number; height: number; zoom: number; panX: number; panY: number },
    targetBoardId?: string,
  ): { newShapes: CanvasShape[]; newConnections: CanvasConnection[] } | null {
    const clipboardToUse = this.getClipboardData();
    if (
      !clipboardToUse ||
      (clipboardToUse.shapes.length === 0 && clipboardToUse.connections.length === 0)
    ) {
      return null;
    }

    this.pasteOffsetCount++;
    const OFFSET_STEP = 24;

    const isCrossBoard =
      Boolean(clipboardToUse.sourceBoardId) && clipboardToUse.sourceBoardId !== targetBoardId;

    let deltaX = OFFSET_STEP * this.pasteOffsetCount;
    let deltaY = OFFSET_STEP * this.pasteOffsetCount;

    if (isCrossBoard && this.pasteOffsetCount === 1 && clipboardToUse.shapes.length > 0) {
      const minX = Math.min(...clipboardToUse.shapes.map((s) => s.x));
      const minY = Math.min(...clipboardToUse.shapes.map((s) => s.y));
      const maxX = Math.max(...clipboardToUse.shapes.map((s) => s.x + s.width));
      const maxY = Math.max(...clipboardToUse.shapes.map((s) => s.y + s.height));
      const groupCenterX = (minX + maxX) / 2;
      const groupCenterY = (minY + maxY) / 2;

      const currentZoom = viewport.zoom || 1;
      const viewportCenterX = (viewport.width / 2 - viewport.panX) / currentZoom;
      const viewportCenterY = (viewport.height / 2 - viewport.panY) / currentZoom;

      deltaX = Math.round(viewportCenterX - groupCenterX);
      deltaY = Math.round(viewportCenterY - groupCenterY);
    }

    return this.duplicateShapesAndConnections(
      existingShapes,
      clipboardToUse.shapes,
      clipboardToUse.connections,
      deltaX,
      deltaY,
    );
  }
}

import { CANVAS_CONSTANTS, CanvasPoint } from './canvas.models';
import { RenderedConnection } from './connection.models';
import {
  BoundingBox,
  CanvasShape,
  SHAPE_CONSTANTS,
  ShapeType,
  ResizeHandlePosition,
  computeErTableRequiredHeight,
  computeUmlClassRequiredHeight,
  computeUmlInterfaceRequiredHeight,
  parseErTableText,
  parseUmlClassText,
  parseUmlInterfaceText,
} from './shape.models';

export const FRAME_Z_MAX = 4999;
export const CONNECTIONS_LAYER_Z = 5000;
export const SHAPE_Z_BASE = 5001;
export const SHAPE_Z_MAX = 9990;

export type ShapeAlignment = 'left' | 'center' | 'right' | 'top' | 'middle' | 'bottom';
export type ZOrderOperation = 'front' | 'back' | 'forward' | 'backward';

export function computeShapeRenderZIndex(shape: CanvasShape): number {
  if (shape.type === 'frame') {
    return Math.min(FRAME_Z_MAX, Math.max(1, shape.zIndex));
  }
  return Math.min(SHAPE_Z_MAX, SHAPE_Z_BASE + Math.max(0, shape.zIndex));
}

function computeGroupZIndexMap(
  group: CanvasShape[],
  targetIds: Set<string>,
  operation: ZOrderOperation,
): Map<string, number> {
  const sorted = [...group].sort((a, b) => a.zIndex - b.zIndex);
  let reordered = sorted;

  if (operation === 'front') {
    const nonSelected = sorted.filter((s) => !targetIds.has(s.id));
    const selected = sorted.filter((s) => targetIds.has(s.id));
    reordered = [...nonSelected, ...selected];
  } else if (operation === 'back') {
    const nonSelected = sorted.filter((s) => !targetIds.has(s.id));
    const selected = sorted.filter((s) => targetIds.has(s.id));
    reordered = [...selected, ...nonSelected];
  } else if (operation === 'forward') {
    for (let i = sorted.length - 2; i >= 0; i--) {
      if (targetIds.has(sorted[i].id) && !targetIds.has(sorted[i + 1].id)) {
        const temp = sorted[i];
        sorted[i] = sorted[i + 1];
        sorted[i + 1] = temp;
      }
    }
  } else {
    for (let i = 1; i < sorted.length; i++) {
      if (targetIds.has(sorted[i].id) && !targetIds.has(sorted[i - 1].id)) {
        const temp = sorted[i];
        sorted[i] = sorted[i - 1];
        sorted[i - 1] = temp;
      }
    }
  }

  const map = new Map<string, number>();
  reordered.forEach((s, idx) => map.set(s.id, idx + 1));
  return map;
}

/**
 * Reorders shape zIndex within strictly separate frame and non-frame tiers
 * so frames remain behind connections and non-frame shapes remain in front.
 */
export function reorderShapesZIndex(
  shapes: CanvasShape[],
  targetIds: Set<string>,
  operation: ZOrderOperation,
): CanvasShape[] {
  const hasSelectedFrames = shapes.some((s) => s.type === 'frame' && targetIds.has(s.id));
  const hasSelectedNonFrames = shapes.some((s) => s.type !== 'frame' && targetIds.has(s.id));

  const frameMap = hasSelectedFrames
    ? computeGroupZIndexMap(
        shapes.filter((s) => s.type === 'frame'),
        targetIds,
        operation,
      )
    : null;

  const nonFrameMap = hasSelectedNonFrames
    ? computeGroupZIndexMap(
        shapes.filter((s) => s.type !== 'frame'),
        targetIds,
        operation,
      )
    : null;

  return shapes.map((s) => {
    if (s.type === 'frame' && frameMap) {
      return { ...s, zIndex: frameMap.get(s.id) ?? s.zIndex };
    }
    if (s.type !== 'frame' && nonFrameMap) {
      return { ...s, zIndex: nonFrameMap.get(s.id) ?? s.zIndex };
    }
    return s;
  });
}

export function computeAlignedShapes(
  shapes: CanvasShape[],
  selectedIds: Set<string>,
  alignment: ShapeAlignment,
): CanvasShape[] {
  const selectedShapes = shapes.filter((s) => selectedIds.has(s.id));
  if (selectedShapes.length < 2) {
    return shapes;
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

  return shapes.map((s) => {
    if (!selectedIds.has(s.id) || s.locked) {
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
  });
}

export function computeDistributedShapes(
  shapes: CanvasShape[],
  selectedIds: Set<string>,
  direction: 'horizontal' | 'vertical',
): CanvasShape[] {
  const selectedShapes = shapes.filter((s) => selectedIds.has(s.id));
  if (selectedShapes.length < 3) {
    return shapes;
  }

  if (direction === 'horizontal') {
    const sorted = [...selectedShapes].sort((a, b) => a.x - b.x);
    const first = sorted[0];
    const last = sorted[sorted.length - 1];
    const totalSpan = last.x + last.width - first.x;
    const totalWidths = sorted.reduce((sum, s) => sum + s.width, 0);
    const gap = (totalSpan - totalWidths) / (sorted.length - 1);

    let currentX = first.x;
    const newXMap = new Map<string, number>();
    for (const s of sorted) {
      newXMap.set(s.id, Math.round(currentX));
      currentX += s.width + gap;
    }

    return shapes.map((s) =>
      !s.locked && newXMap.has(s.id) ? { ...s, x: newXMap.get(s.id)! } : s,
    );
  }

  const sorted = [...selectedShapes].sort((a, b) => a.y - b.y);
  const first = sorted[0];
  const last = sorted[sorted.length - 1];
  const totalSpan = last.y + last.height - first.y;
  const totalHeights = sorted.reduce((sum, s) => sum + s.height, 0);
  const gap = (totalSpan - totalHeights) / (sorted.length - 1);

  let currentY = first.y;
  const newYMap = new Map<string, number>();
  for (const s of sorted) {
    newYMap.set(s.id, Math.round(currentY));
    currentY += s.height + gap;
  }

  return shapes.map((s) => (!s.locked && newYMap.has(s.id) ? { ...s, y: newYMap.get(s.id)! } : s));
}

function clampShapeMinHeight(shape: CanvasShape, width: number, candidateHeight: number): number {
  const baseH = Math.max(SHAPE_CONSTANTS.MIN_HEIGHT, candidateHeight);
  if (shape.type === 'uml-class') {
    const req = computeUmlClassRequiredHeight(
      parseUmlClassText(shape.text),
      shape.fontSize || 13,
      width,
    );
    return Math.max(baseH, req);
  }
  if (shape.type === 'uml-interface') {
    const req = computeUmlInterfaceRequiredHeight(
      parseUmlInterfaceText(shape.text),
      shape.fontSize || 13,
      width,
    );
    return Math.max(baseH, req);
  }
  if (shape.type === 'er-table') {
    const req = computeErTableRequiredHeight(
      parseErTableText(shape.text),
      shape.fontSize || 13,
      width,
    );
    return Math.max(baseH, req);
  }
  return baseH;
}

export function computeMatchedSizeShapes(
  shapes: CanvasShape[],
  selectedIds: Set<string>,
  dimension: 'width' | 'height' | 'both',
): CanvasShape[] {
  const selectedShapes = shapes.filter((s) => selectedIds.has(s.id));
  if (selectedShapes.length < 2) {
    return shapes;
  }

  const maxWidth = Math.max(...selectedShapes.map((s) => s.width));
  const maxHeight = Math.max(...selectedShapes.map((s) => s.height));

  return shapes.map((s) => {
    if (!selectedIds.has(s.id) || s.locked) {
      return s;
    }
    const nextWidth = dimension === 'width' || dimension === 'both' ? maxWidth : s.width;
    const rawHeight = dimension === 'height' || dimension === 'both' ? maxHeight : s.height;
    const nextHeight = clampShapeMinHeight(s, nextWidth, rawHeight);
    return {
      ...s,
      width: Math.round(nextWidth),
      height: Math.round(nextHeight),
    };
  });
}

export function computeMultiShapeResize(
  initialBox: BoundingBox,
  initialShapes: Map<string, CanvasShape>,
  handle: ResizeHandlePosition,
  rawDeltaX: number,
  rawDeltaY: number,
  maintainAspectRatio = false,
): Map<string, { x: number; y: number; width: number; height: number }> {
  let newMinX = initialBox.minX;
  let newMaxX = initialBox.maxX;
  let newMinY = initialBox.minY;
  let newMaxY = initialBox.maxY;

  const minBoxW = 40;
  const minBoxH = 30;

  if (handle.includes('w')) {
    newMinX = Math.min(initialBox.maxX - minBoxW, initialBox.minX + rawDeltaX);
  } else if (handle.includes('e')) {
    newMaxX = Math.max(initialBox.minX + minBoxW, initialBox.maxX + rawDeltaX);
  }

  if (handle.includes('n')) {
    newMinY = Math.min(initialBox.maxY - minBoxH, initialBox.minY + rawDeltaY);
  } else if (handle.includes('s')) {
    newMaxY = Math.max(initialBox.minY + minBoxH, initialBox.maxY + rawDeltaY);
  }

  if (maintainAspectRatio && handle.length === 2 && initialBox.width > 0 && initialBox.height > 0) {
    const aspect = initialBox.width / initialBox.height;
    const curW = newMaxX - newMinX;
    const curH = newMaxY - newMinY;
    if (curW / aspect > curH) {
      const targetH = Math.max(minBoxH, curW / aspect);
      if (handle.includes('n')) {
        newMinY = initialBox.maxY - targetH;
      } else {
        newMaxY = initialBox.minY + targetH;
      }
    } else {
      const targetW = Math.max(minBoxW, curH * aspect);
      if (handle.includes('w')) {
        newMinX = initialBox.maxX - targetW;
      } else {
        newMaxX = initialBox.minX + targetW;
      }
    }
  }

  const newBoxW = Math.max(minBoxW, newMaxX - newMinX);
  const newBoxH = Math.max(minBoxH, newMaxY - newMinY);
  const scaleX = initialBox.width > 0 ? newBoxW / initialBox.width : 1;
  const scaleY = initialBox.height > 0 ? newBoxH / initialBox.height : 1;

  const updates = new Map<string, { x: number; y: number; width: number; height: number }>();
  for (const [id, init] of initialShapes.entries()) {
    if (init.locked) {
      continue;
    }
    const relX = initialBox.width > 0 ? (init.x - initialBox.minX) / initialBox.width : 0;
    const relY = initialBox.height > 0 ? (init.y - initialBox.minY) / initialBox.height : 0;
    const nextWidth = Math.max(SHAPE_CONSTANTS.MIN_WIDTH, Math.round(init.width * scaleX));
    const rawHeight = Math.max(SHAPE_CONSTANTS.MIN_HEIGHT, Math.round(init.height * scaleY));
    const nextHeight = clampShapeMinHeight(init, nextWidth, rawHeight);

    updates.set(id, {
      x: Math.round(newMinX + relX * newBoxW),
      y: Math.round(newMinY + relY * newBoxH),
      width: nextWidth,
      height: nextHeight,
    });
  }

  return updates;
}

export function getMinShapeDragSize(shapeType: ShapeType): { minW: number; minH: number } {
  if (shapeType === 'frame') {
    return { minW: 160, minH: 120 };
  }
  if (shapeType === 'text-block') {
    return { minW: 80, minH: 36 };
  }
  return { minW: 40, minH: 30 };
}

export function computeDragSizedRect(
  startWorld: CanvasPoint,
  currentWorld: CanvasPoint,
  shapeType: ShapeType,
  keepSquare = false,
  snapToGrid = false,
  gridSize: number = CANVAS_CONSTANTS.GRID_SIZE,
): { x: number; y: number; width: number; height: number } {
  const { minW, minH } = getMinShapeDragSize(shapeType);
  const snapVal = (v: number): number =>
    snapToGrid && gridSize > 0 ? Math.round(v / gridSize) * gridSize : Math.round(v);

  const sx = snapVal(startWorld.x);
  const sy = snapVal(startWorld.y);
  const cx = snapVal(currentWorld.x);
  const cy = snapVal(currentWorld.y);

  const dx = cx - sx;
  const dy = cy - sy;

  let width = Math.max(minW, Math.abs(dx));
  let height = Math.max(minH, Math.abs(dy));

  if (keepSquare) {
    const side = Math.max(width, height);
    width = side;
    height = side;
  }

  const x = dx >= 0 ? sx : sx - width;
  const y = dy >= 0 ? sy : sy - height;

  return {
    x: Math.round(x),
    y: Math.round(y),
    width: Math.round(width),
    height: Math.round(height),
  };
}

export function getWorldViewportBounds(
  panX: number,
  panY: number,
  zoom: number,
  viewportWidth: number,
  viewportHeight: number,
  screenMarginPx = 250,
): BoundingBox {
  const safeZoom = Math.max(0.05, zoom);
  const minX = (-screenMarginPx - panX) / safeZoom;
  const minY = (-screenMarginPx - panY) / safeZoom;
  const maxX = (viewportWidth + screenMarginPx - panX) / safeZoom;
  const maxY = (viewportHeight + screenMarginPx - panY) / safeZoom;
  return {
    minX,
    minY,
    maxX,
    maxY,
    width: Math.max(0, maxX - minX),
    height: Math.max(0, maxY - minY),
  };
}

export function isShapeInWorldBounds(shape: CanvasShape, bounds: BoundingBox): boolean {
  const frameTitlePadTop = shape.type === 'frame' ? 40 : 0;
  return (
    shape.x + shape.width >= bounds.minX &&
    shape.x <= bounds.maxX &&
    shape.y + shape.height >= bounds.minY &&
    shape.y - frameTitlePadTop <= bounds.maxY
  );
}

export function isConnectionInWorldBounds(
  conn: RenderedConnection,
  bounds: BoundingBox,
  pad = 40,
): boolean {
  const pts =
    conn.points && conn.points.length > 0 ? conn.points : [conn.startPoint, conn.endPoint];
  let minX = Infinity;
  let minY = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;

  for (const pt of pts) {
    minX = Math.min(minX, pt.x);
    minY = Math.min(minY, pt.y);
    maxX = Math.max(maxX, pt.x);
    maxY = Math.max(maxY, pt.y);
  }

  minX = Math.min(minX, conn.midpoint.x - 60);
  maxX = Math.max(maxX, conn.midpoint.x + 60);
  minY = Math.min(minY, conn.midpoint.y - 24);
  maxY = Math.max(maxY, conn.midpoint.y + 24);

  return (
    maxX + pad >= bounds.minX &&
    minX - pad <= bounds.maxX &&
    maxY + pad >= bounds.minY &&
    minY - pad <= bounds.maxY
  );
}

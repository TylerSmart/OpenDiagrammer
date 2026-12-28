import { describe, expect, it } from 'vitest';
import {
  CONNECTIONS_LAYER_Z,
  FRAME_Z_MAX,
  SHAPE_Z_BASE,
  computeAlignedShapes,
  computeDistributedShapes,
  computeDragSizedRect,
  computeMatchedSizeShapes,
  computeMultiShapeResize,
  computeShapeRenderZIndex,
  getWorldViewportBounds,
  isConnectionInWorldBounds,
  isShapeInWorldBounds,
  reorderShapesZIndex,
} from './canvas-geometry.util';
import { RenderedConnection } from './connection.models';
import { CanvasShape } from './shape.models';

function makeShape(overrides: Partial<CanvasShape> = {}): CanvasShape {
  return {
    id: overrides.id ?? 's1',
    type: overrides.type ?? 'rectangle',
    x: overrides.x ?? 100,
    y: overrides.y ?? 100,
    width: overrides.width ?? 120,
    height: overrides.height ?? 80,
    fillColor: overrides.fillColor ?? '#ffffff',
    strokeColor: overrides.strokeColor ?? '#333333',
    strokeWidth: overrides.strokeWidth ?? 2,
    zIndex: overrides.zIndex ?? 1,
    ...overrides,
  };
}

describe('canvas-geometry.util', () => {
  it('stratifies render zIndex strictly between frame tier, connection tier, and non-frame shapes', () => {
    const frame = makeShape({ id: 'f1', type: 'frame', zIndex: 10000 });
    const shape = makeShape({ id: 'r1', type: 'rectangle', zIndex: 1 });

    const frameZ = computeShapeRenderZIndex(frame);
    const shapeZ = computeShapeRenderZIndex(shape);

    expect(frameZ).toBeLessThanOrEqual(FRAME_Z_MAX);
    expect(frameZ).toBeLessThan(CONNECTIONS_LAYER_Z);
    expect(shapeZ).toBeGreaterThanOrEqual(SHAPE_Z_BASE);
    expect(shapeZ).toBeGreaterThan(CONNECTIONS_LAYER_Z);
  });

  it('reorders frames and non-frame shapes strictly within their own strata', () => {
    const f1 = makeShape({ id: 'f1', type: 'frame', zIndex: 1 });
    const f2 = makeShape({ id: 'f2', type: 'frame', zIndex: 2 });
    const r1 = makeShape({ id: 'r1', type: 'rectangle', zIndex: 1 });
    const r2 = makeShape({ id: 'r2', type: 'rectangle', zIndex: 2 });

    const afterFrameFront = reorderShapesZIndex([f1, f2, r1, r2], new Set(['f1']), 'front');
    expect(afterFrameFront.find((s) => s.id === 'f1')!.zIndex).toBe(2);
    expect(afterFrameFront.find((s) => s.id === 'f2')!.zIndex).toBe(1);
    expect(afterFrameFront.find((s) => s.id === 'r1')!.zIndex).toBe(1);
    expect(afterFrameFront.find((s) => s.id === 'r2')!.zIndex).toBe(2);

    const afterShapeBack = reorderShapesZIndex([f1, f2, r1, r2], new Set(['r2']), 'back');
    expect(afterShapeBack.find((s) => s.id === 'r2')!.zIndex).toBe(1);
    expect(afterShapeBack.find((s) => s.id === 'r1')!.zIndex).toBe(2);
    expect(computeShapeRenderZIndex(afterShapeBack.find((s) => s.id === 'r2')!)).toBeGreaterThan(
      CONNECTIONS_LAYER_Z,
    );
  });

  it('computes drag-to-size bounds across directions and respects shape minimum sizes', () => {
    const draggedFrame = computeDragSizedRect(
      { x: 100, y: 120 },
      { x: 460, y: 380 },
      'frame',
      false,
      false,
    );
    expect(draggedFrame).toEqual({ x: 100, y: 120, width: 360, height: 260 });

    const reverseTinyShape = computeDragSizedRect(
      { x: 300, y: 300 },
      { x: 290, y: 290 },
      'rectangle',
      false,
      false,
    );
    expect(reverseTinyShape).toEqual({ x: 260, y: 270, width: 40, height: 30 });

    const minFrame = computeDragSizedRect(
      { x: 50, y: 50 },
      { x: 80, y: 90 },
      'frame',
      false,
      false,
    );
    expect(minFrame).toEqual({ x: 50, y: 50, width: 160, height: 120 });
  });

  it('aligns and distributes shapes deterministically', () => {
    const s1 = makeShape({ id: 's1', x: 100, y: 50, width: 80, height: 40 });
    const s2 = makeShape({ id: 's2', x: 250, y: 150, width: 100, height: 60 });
    const s3 = makeShape({ id: 's3', x: 460, y: 90, width: 80, height: 40 });

    const aligned = computeAlignedShapes([s1, s2, s3], new Set(['s1', 's2', 's3']), 'top');
    expect(aligned.map((s) => s.y)).toEqual([50, 50, 50]);

    const distributed = computeDistributedShapes(
      [s1, s2, s3],
      new Set(['s1', 's2', 's3']),
      'horizontal',
    );
    expect(distributed.find((s) => s.id === 's1')!.x).toBe(100);
    expect(distributed.find((s) => s.id === 's2')!.x).toBe(270);
    expect(distributed.find((s) => s.id === 's3')!.x).toBe(460);
  });

  it('culls shapes and connections outside expanded world viewport bounds', () => {
    const bounds = getWorldViewportBounds(0, 0, 1, 1000, 800, 250);
    const inViewShape = makeShape({ id: 'in', x: 500, y: 300, width: 120, height: 80 });
    const farShape = makeShape({ id: 'far', x: 3200, y: 2600, width: 120, height: 80 });

    expect(isShapeInWorldBounds(inViewShape, bounds)).toBe(true);
    expect(isShapeInWorldBounds(farShape, bounds)).toBe(false);

    const farConn: RenderedConnection = {
      id: 'c-far',
      path: 'M 3000 3000 L 3500 3000',
      strokeColor: '#000',
      strokeWidth: 2,
      pattern: 'solid',
      routing: 'straight',
      endMarker: 'arrow',
      startPoint: { x: 3000, y: 3000 },
      endPoint: { x: 3500, y: 3000 },
      midpoint: { x: 3250, y: 3000 },
      waypoints: [],
      points: [
        { x: 3000, y: 3000 },
        { x: 3500, y: 3000 },
      ],
      segments: [],
    };
    expect(isConnectionInWorldBounds(farConn, bounds)).toBe(false);
  });

  it('matches width/height and proportionally multi-resizes unlocked shapes while preserving locked ones', () => {
    const s1 = makeShape({ id: 's1', x: 100, y: 100, width: 100, height: 60 });
    const s2 = makeShape({ id: 's2', x: 250, y: 120, width: 180, height: 100 });
    const s3 = makeShape({ id: 's3', x: 500, y: 120, width: 80, height: 40, locked: true });

    const matchedW = computeMatchedSizeShapes([s1, s2, s3], new Set(['s1', 's2', 's3']), 'width');
    expect(matchedW.find((s) => s.id === 's1')!.width).toBe(180);
    expect(matchedW.find((s) => s.id === 's2')!.width).toBe(180);
    expect(matchedW.find((s) => s.id === 's3')!.width).toBe(80); // Locked untouched

    const alignedLocked = computeAlignedShapes([s1, s3], new Set(['s1', 's3']), 'bottom');
    expect(alignedLocked.find((s) => s.id === 's3')!.y).toBe(120);

    const initBox = { minX: 100, minY: 100, maxX: 430, maxY: 220, width: 330, height: 120 };
    const snap = new Map<string, CanvasShape>([
      ['s1', s1],
      ['s2', s2],
      ['s3', s3],
    ]);
    const scaled = computeMultiShapeResize(initBox, snap, 'se', 330, 120, false);
    expect(scaled.get('s1')!.width).toBe(200);
    expect(scaled.get('s2')!.width).toBe(360);
    expect(scaled.has('s3')).toBe(false);
  });
});

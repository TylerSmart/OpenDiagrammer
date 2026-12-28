import { describe, expect, it } from 'vitest';
import {
  computeDistributedAnchorPoints,
  computeSmartOrthogonalPoints,
  findNearestShapeAnchor,
} from './canvas-routing.util';
import { CanvasConnection } from './connection.models';
import { CanvasShape } from './shape.models';

function makeShape(
  id: string,
  x: number,
  y: number,
  width = 120,
  height = 80,
  type: CanvasShape['type'] = 'rectangle',
): CanvasShape {
  return {
    id,
    type,
    x,
    y,
    width,
    height,
    fillColor: '#ffffff',
    strokeColor: '#333333',
    strokeWidth: 2,
    zIndex: 1,
  };
}

describe('canvas-routing.util', () => {
  it('distributes multiple endpoints sharing the same perimeter anchor without overlapping', () => {
    const hub = makeShape('hub', 100, 100, 120, 140);
    const t1 = makeShape('t1', 420, 20);
    const t2 = makeShape('t2', 420, 130);
    const t3 = makeShape('t3', 420, 240);

    const shapeMap = new Map<string, CanvasShape>([
      ['hub', hub],
      ['t1', t1],
      ['t2', t2],
      ['t3', t3],
    ]);

    const connections: CanvasConnection[] = [
      {
        id: 'c1',
        sourceShapeId: 'hub',
        sourceAnchor: 'right',
        targetShapeId: 't1',
        targetAnchor: 'left',
        routing: 'orthogonal',
        strokeColor: '#333',
        strokeWidth: 2,
        pattern: 'solid',
        endMarker: 'arrow',
      },
      {
        id: 'c2',
        sourceShapeId: 'hub',
        sourceAnchor: 'right',
        targetShapeId: 't2',
        targetAnchor: 'left',
        routing: 'orthogonal',
        strokeColor: '#333',
        strokeWidth: 2,
        pattern: 'solid',
        endMarker: 'arrow',
      },
      {
        id: 'c3',
        sourceShapeId: 'hub',
        sourceAnchor: 'right',
        targetShapeId: 't3',
        targetAnchor: 'left',
        routing: 'orthogonal',
        strokeColor: '#333',
        strokeWidth: 2,
        pattern: 'solid',
        endMarker: 'arrow',
      },
    ];

    const ports = computeDistributedAnchorPoints(connections, shapeMap);
    const y1 = ports.get('c1')!.start.y;
    const y2 = ports.get('c2')!.start.y;
    const y3 = ports.get('c3')!.start.y;

    expect(y1).toBeLessThan(y2);
    expect(y2).toBeLessThan(y3);
    expect(y1).toBeGreaterThan(hub.y);
    expect(y3).toBeLessThan(hub.y + hub.height);
  });

  it('routes orthogonal connections around intervening obstacle shapes via A*', () => {
    const src = makeShape('src', 100, 200, 120, 80);
    const blocker = makeShape('blocker', 320, 180, 140, 120);
    const dst = makeShape('dst', 560, 200, 120, 80);

    const points = computeSmartOrthogonalPoints(
      { x: 220, y: 240 },
      { x: 560, y: 240 },
      'right',
      'left',
      'src',
      'dst',
      [src, blocker, dst],
    );

    expect(points.length).toBeGreaterThan(4);
    for (let i = 0; i < points.length - 1; i++) {
      const p1 = points[i];
      const p2 = points[i + 1];
      if (Math.abs(p1.y - p2.y) <= 0.5) {
        const minX = Math.min(p1.x, p2.x);
        const maxX = Math.max(p1.x, p2.x);
        const hitsHoriz =
          p1.y > blocker.y &&
          p1.y < blocker.y + blocker.height &&
          maxX > blocker.x &&
          minX < blocker.x + blocker.width;
        expect(hitsHoriz).toBe(false);
      } else {
        const minY = Math.min(p1.y, p2.y);
        const maxY = Math.max(p1.y, p2.y);
        const hitsVert =
          p1.x > blocker.x &&
          p1.x < blocker.x + blocker.width &&
          maxY > blocker.y &&
          minY < blocker.y + blocker.height;
        expect(hitsVert).toBe(false);
      }
    }
  });

  it('snaps to nearest non-frame shape anchor within threshold and ignores frames', () => {
    const frame = makeShape('f1', 50, 50, 400, 400, 'frame');
    const rect = makeShape('r1', 150, 150, 100, 80, 'rectangle');

    const hitFrameEdge = findNearestShapeAnchor([frame], { x: 250, y: 55 }, '', 36);
    expect(hitFrameEdge).toBeNull();

    const hitRectAnchor = findNearestShapeAnchor([frame, rect], { x: 265, y: 192 }, '', 36);
    expect(hitRectAnchor?.shape.id).toBe('r1');
    expect(hitRectAnchor?.anchor).toBe('right');
  });
});

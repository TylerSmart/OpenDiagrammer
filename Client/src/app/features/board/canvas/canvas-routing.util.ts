import { CanvasPoint } from './canvas.models';
import {
  AnchorPosition,
  CanvasConnection,
  computeConnectionPath,
  getShapeAnchorPoint,
} from './connection.models';
import { CanvasShape } from './shape.models';

export interface DistributedEndpointCoords {
  start: CanvasPoint;
  end?: CanvasPoint;
}

interface EndpointBucketEntry {
  connectionId: string;
  isSource: boolean;
  peerCoord: number;
}

function roundCoord(value: number): number {
  return Math.round(value * 100) / 100;
}

function getEdgePointAtFraction(
  shape: CanvasShape,
  anchor: AnchorPosition,
  index: number,
  count: number,
): CanvasPoint {
  if (count <= 1) {
    return getShapeAnchorPoint(shape, anchor);
  }
  const isHorizontalEdge = anchor === 'top' || anchor === 'bottom';
  const edgeLen = isHorizontalEdge ? shape.width : shape.height;
  const margin = Math.min(edgeLen * 0.4, Math.max(12, edgeLen * 0.18));
  const span = Math.max(0, edgeLen - 2 * margin);
  const t = index / (count - 1);
  const offset = margin + span * t;

  switch (anchor) {
    case 'top':
      return { x: roundCoord(shape.x + offset), y: roundCoord(shape.y) };
    case 'bottom':
      return { x: roundCoord(shape.x + offset), y: roundCoord(shape.y + shape.height) };
    case 'left':
      return { x: roundCoord(shape.x), y: roundCoord(shape.y + offset) };
    case 'right':
      return { x: roundCoord(shape.x + shape.width), y: roundCoord(shape.y + offset) };
  }
}

/**
 * Distributes connection endpoints along a shape edge when multiple connectors share
 * the same perimeter anchor, sorting ports by peer coordinate to avoid crossings.
 */
export function computeDistributedAnchorPoints(
  connections: CanvasConnection[],
  shapeMap: Map<string, CanvasShape>,
): Map<string, DistributedEndpointCoords> {
  const result = new Map<string, DistributedEndpointCoords>();
  const buckets = new Map<string, EndpointBucketEntry[]>();

  const addEntry = (
    shapeId: string,
    anchor: AnchorPosition,
    connectionId: string,
    isSource: boolean,
    peerPoint: CanvasPoint,
  ): void => {
    const key = `${shapeId}:${anchor}`;
    const list = buckets.get(key) ?? [];
    const peerCoord = anchor === 'top' || anchor === 'bottom' ? peerPoint.x : peerPoint.y;
    list.push({ connectionId, isSource, peerCoord });
    buckets.set(key, list);
  };

  for (const conn of connections) {
    const srcShape = shapeMap.get(conn.sourceShapeId);
    if (!srcShape) {
      continue;
    }

    const rawStart = getShapeAnchorPoint(srcShape, conn.sourceAnchor);
    let rawEnd: CanvasPoint | undefined;

    if (conn.targetShapeId && conn.targetAnchor && shapeMap.has(conn.targetShapeId)) {
      rawEnd = getShapeAnchorPoint(shapeMap.get(conn.targetShapeId)!, conn.targetAnchor);
    } else if (conn.targetPoint) {
      rawEnd = conn.targetPoint;
    }

    result.set(conn.id, { start: rawStart, end: rawEnd });

    if (rawEnd) {
      addEntry(conn.sourceShapeId, conn.sourceAnchor, conn.id, true, rawEnd);
      if (conn.targetShapeId && conn.targetAnchor && shapeMap.has(conn.targetShapeId)) {
        addEntry(conn.targetShapeId, conn.targetAnchor, conn.id, false, rawStart);
      }
    }
  }

  for (const [key, entries] of buckets.entries()) {
    if (entries.length < 2) {
      continue;
    }

    const sepIdx = key.lastIndexOf(':');
    const shapeId = key.slice(0, sepIdx);
    const anchor = key.slice(sepIdx + 1) as AnchorPosition;
    const shape = shapeMap.get(shapeId);
    if (!shape) {
      continue;
    }

    entries.sort((a, b) => {
      if (a.peerCoord !== b.peerCoord) {
        return a.peerCoord - b.peerCoord;
      }
      if (a.connectionId !== b.connectionId) {
        return a.connectionId < b.connectionId ? -1 : 1;
      }
      return Number(b.isSource) - Number(a.isSource);
    });

    entries.forEach((entry, idx) => {
      const distributedPt = getEdgePointAtFraction(shape, anchor, idx, entries.length);
      const current = result.get(entry.connectionId);
      if (!current) {
        return;
      }
      if (entry.isSource) {
        current.start = distributedPt;
      } else {
        current.end = distributedPt;
      }
    });
  }

  return result;
}

interface ObstacleRect {
  left: number;
  top: number;
  right: number;
  bottom: number;
}

function segmentIntersectsRect(p1: CanvasPoint, p2: CanvasPoint, rect: ObstacleRect): boolean {
  const minX = Math.min(p1.x, p2.x);
  const maxX = Math.max(p1.x, p2.x);
  const minY = Math.min(p1.y, p2.y);
  const maxY = Math.max(p1.y, p2.y);

  if (Math.abs(p1.y - p2.y) <= 0.5) {
    return p1.y > rect.top && p1.y < rect.bottom && maxX > rect.left && minX < rect.right;
  }
  if (Math.abs(p1.x - p2.x) <= 0.5) {
    return p1.x > rect.left && p1.x < rect.right && maxY > rect.top && minY < rect.bottom;
  }

  return maxX > rect.left && minX < rect.right && maxY > rect.top && minY < rect.bottom;
}

function polylineIntersectsObstacles(points: CanvasPoint[], obstacles: ObstacleRect[]): boolean {
  for (let i = 0; i < points.length - 1; i++) {
    for (const obs of obstacles) {
      if (segmentIntersectsRect(points[i], points[i + 1], obs)) {
        return true;
      }
    }
  }
  return false;
}

function getAnchorStubPoint(point: CanvasPoint, anchor?: AnchorPosition, stub = 20): CanvasPoint {
  if (!anchor) {
    return { ...point };
  }
  switch (anchor) {
    case 'top':
      return { x: point.x, y: point.y - stub };
    case 'bottom':
      return { x: point.x, y: point.y + stub };
    case 'left':
      return { x: point.x - stub, y: point.y };
    case 'right':
      return { x: point.x + stub, y: point.y };
  }
}

function deduplicateSortedCoords(coords: number[], eps = 1.0): number[] {
  const sorted = [...coords].sort((a, b) => a - b);
  const unique: number[] = [];
  for (const c of sorted) {
    if (unique.length === 0 || Math.abs(c - unique[unique.length - 1]) > eps) {
      unique.push(roundCoord(c));
    }
  }
  return unique;
}

function findNearestCoordIndex(sorted: number[], target: number): number {
  let bestIdx = 0;
  let bestDiff = Infinity;
  for (let i = 0; i < sorted.length; i++) {
    const diff = Math.abs(sorted[i] - target);
    if (diff < bestDiff) {
      bestDiff = diff;
      bestIdx = i;
    }
  }
  return bestIdx;
}

function simplifyOrthogonalPoints(points: CanvasPoint[], tolerance = 4): CanvasPoint[] {
  const simplified: CanvasPoint[] = [];
  for (const pt of points) {
    if (simplified.length >= 2) {
      const p1 = simplified[simplified.length - 2];
      const p2 = simplified[simplified.length - 1];
      if (
        (Math.abs(p1.x - p2.x) <= tolerance && Math.abs(p2.x - pt.x) <= tolerance) ||
        (Math.abs(p1.y - p2.y) <= tolerance && Math.abs(p2.y - pt.y) <= tolerance)
      ) {
        simplified[simplified.length - 1] = pt;
        continue;
      }
    }
    simplified.push(pt);
  }
  return simplified.length >= 2 ? simplified : points;
}

interface AStarState {
  key: number;
  ix: number;
  iy: number;
  dir: number; // 0 = start/none, 1 = horiz, 2 = vert
  g: number;
  f: number;
}

class MinStateHeap {
  private readonly items: AStarState[] = [];

  get size(): number {
    return this.items.length;
  }

  push(item: AStarState): void {
    this.items.push(item);
    let idx = this.items.length - 1;
    while (idx > 0) {
      const parent = (idx - 1) >> 1;
      if (this.items[parent].f <= this.items[idx].f) {
        break;
      }
      const tmp = this.items[parent];
      this.items[parent] = this.items[idx];
      this.items[idx] = tmp;
      idx = parent;
    }
  }

  pop(): AStarState | undefined {
    if (this.items.length === 0) {
      return undefined;
    }
    const top = this.items[0];
    const last = this.items.pop()!;
    if (this.items.length > 0) {
      this.items[0] = last;
      let idx = 0;
      const len = this.items.length;
      while (true) {
        const left = idx * 2 + 1;
        const right = left + 1;
        let smallest = idx;
        if (left < len && this.items[left].f < this.items[smallest].f) {
          smallest = left;
        }
        if (right < len && this.items[right].f < this.items[smallest].f) {
          smallest = right;
        }
        if (smallest === idx) {
          break;
        }
        const tmp = this.items[idx];
        this.items[idx] = this.items[smallest];
        this.items[smallest] = tmp;
        idx = smallest;
      }
    }
    return top;
  }
}

/**
 * Computes an obstacle-avoiding orthogonal polyline between two endpoints using a Hanan grid A* search,
 * falling back cleanly to the fast heuristic route when the path is clear.
 */
export function computeSmartOrthogonalPoints(
  start: CanvasPoint,
  end: CanvasPoint,
  sourceAnchor: AnchorPosition | undefined,
  targetAnchor: AnchorPosition | undefined,
  sourceShapeId: string,
  targetShapeId: string | undefined,
  shapes: readonly CanvasShape[],
  stub = 20,
): CanvasPoint[] {
  const baseResult = computeConnectionPath(
    start,
    end,
    'orthogonal',
    sourceAnchor,
    targetAnchor,
    undefined,
  );
  const heuristicPoints = baseResult.points;

  const candidateShapes = shapes.filter(
    (s) => s.type !== 'frame' && s.id !== sourceShapeId && s.id !== targetShapeId,
  );
  if (candidateShapes.length === 0) {
    return heuristicPoints;
  }

  const fastCheckObstacles: ObstacleRect[] = candidateShapes.map((s) => ({
    left: s.x - 14,
    top: s.y - 14,
    right: s.x + s.width + 14,
    bottom: s.y + s.height + 14,
  }));

  if (!polylineIntersectsObstacles(heuristicPoints, fastCheckObstacles)) {
    return heuristicPoints;
  }

  const pStartStub = getAnchorStubPoint(start, sourceAnchor, stub);
  const pEndStub = getAnchorStubPoint(end, targetAnchor, stub);

  const corridorPad = 160;
  const corrMinX = Math.min(start.x, pStartStub.x, end.x, pEndStub.x) - corridorPad;
  const corrMaxX = Math.max(start.x, pStartStub.x, end.x, pEndStub.x) + corridorPad;
  const corrMinY = Math.min(start.y, pStartStub.y, end.y, pEndStub.y) - corridorPad;
  const corrMaxY = Math.max(start.y, pStartStub.y, end.y, pEndStub.y) + corridorPad;
  const midWorldX = (start.x + end.x) / 2;
  const midWorldY = (start.y + end.y) / 2;

  const nearbyShapes = candidateShapes
    .filter(
      (s) =>
        s.x + s.width >= corrMinX &&
        s.x <= corrMaxX &&
        s.y + s.height >= corrMinY &&
        s.y <= corrMaxY,
    )
    .sort((a, b) => {
      const da = Math.hypot(a.x + a.width / 2 - midWorldX, a.y + a.height / 2 - midWorldY);
      const db = Math.hypot(b.x + b.width / 2 - midWorldX, b.y + b.height / 2 - midWorldY);
      return da - db;
    })
    .slice(0, 40);

  if (nearbyShapes.length === 0) {
    return heuristicPoints;
  }

  const pad = 16;
  const obstacles: ObstacleRect[] = nearbyShapes.map((s) => ({
    left: s.x - pad,
    top: s.y - pad,
    right: s.x + s.width + pad,
    bottom: s.y + s.height + pad,
  }));

  const softObstacles: ObstacleRect[] = [];
  for (const s of shapes) {
    if (s.id === sourceShapeId || s.id === targetShapeId) {
      softObstacles.push({
        left: s.x + 2,
        top: s.y + 2,
        right: s.x + s.width - 2,
        bottom: s.y + s.height - 2,
      });
    }
  }

  const xsRaw: number[] = [
    pStartStub.x,
    pEndStub.x,
    (pStartStub.x + pEndStub.x) / 2,
    Math.min(pStartStub.x, pEndStub.x) - 48,
    Math.max(pStartStub.x, pEndStub.x) + 48,
  ];
  const ysRaw: number[] = [
    pStartStub.y,
    pEndStub.y,
    (pStartStub.y + pEndStub.y) / 2,
    Math.min(pStartStub.y, pEndStub.y) - 48,
    Math.max(pStartStub.y, pEndStub.y) + 48,
  ];

  for (const obs of obstacles) {
    xsRaw.push(obs.left, obs.right);
    ysRaw.push(obs.top, obs.bottom);
  }

  const xs = deduplicateSortedCoords(xsRaw);
  const ys = deduplicateSortedCoords(ysRaw);
  const nx = xs.length;
  const ny = ys.length;

  const startIx = findNearestCoordIndex(xs, pStartStub.x);
  const startIy = findNearestCoordIndex(ys, pStartStub.y);
  const goalIx = findNearestCoordIndex(xs, pEndStub.x);
  const goalIy = findNearestCoordIndex(ys, pEndStub.y);

  const initialDir =
    sourceAnchor === 'left' || sourceAnchor === 'right'
      ? 1
      : sourceAnchor === 'top' || sourceAnchor === 'bottom'
        ? 2
        : 0;

  const encodeKey = (ix: number, iy: number, dir: number): number => (iy * nx + ix) * 3 + dir;

  const startKey = encodeKey(startIx, startIy, initialDir);
  const heap = new MinStateHeap();
  const bestG = new Map<number, number>([[startKey, 0]]);
  const cameFrom = new Map<number, number>();
  const stateCoords = new Map<number, { ix: number; iy: number }>([
    [startKey, { ix: startIx, iy: startIy }],
  ]);

  const hGoal = (ix: number, iy: number): number =>
    Math.abs(xs[ix] - xs[goalIx]) + Math.abs(ys[iy] - ys[goalIy]);

  heap.push({
    key: startKey,
    ix: startIx,
    iy: startIy,
    dir: initialDir,
    g: 0,
    f: hGoal(startIx, startIy),
  });

  const dirs: readonly [number, number, number][] = [
    [1, 0, 1],
    [-1, 0, 1],
    [0, 1, 2],
    [0, -1, 2],
  ];

  const bendPenalty = 35;
  const softPenalty = 500;
  const maxExpanded = 2500;
  let expanded = 0;
  let goalKey: number | null = null;

  while (heap.size > 0 && expanded < maxExpanded) {
    const curr = heap.pop()!;
    const knownBest = bestG.get(curr.key);
    if (knownBest !== undefined && curr.g > knownBest) {
      continue;
    }

    if (curr.ix === goalIx && curr.iy === goalIy) {
      goalKey = curr.key;
      break;
    }

    expanded++;
    const currPt: CanvasPoint = { x: xs[curr.ix], y: ys[curr.iy] };

    for (const [dx, dy, moveDir] of dirs) {
      const nix = curr.ix + dx;
      const niy = curr.iy + dy;
      if (nix < 0 || nix >= nx || niy < 0 || niy >= ny) {
        continue;
      }

      const nextPt: CanvasPoint = { x: xs[nix], y: ys[niy] };
      if (polylineIntersectsObstacles([currPt, nextPt], obstacles)) {
        continue;
      }

      let edgeCost = Math.abs(nextPt.x - currPt.x) + Math.abs(nextPt.y - currPt.y);
      if (curr.dir !== 0 && curr.dir !== moveDir) {
        edgeCost += bendPenalty;
      }
      if (
        softObstacles.length > 0 &&
        polylineIntersectsObstacles([currPt, nextPt], softObstacles)
      ) {
        edgeCost += softPenalty;
      }

      const nextG = curr.g + edgeCost;
      const nextKey = encodeKey(nix, niy, moveDir);
      const prevG = bestG.get(nextKey);

      if (prevG === undefined || nextG < prevG) {
        bestG.set(nextKey, nextG);
        cameFrom.set(nextKey, curr.key);
        stateCoords.set(nextKey, { ix: nix, iy: niy });
        heap.push({
          key: nextKey,
          ix: nix,
          iy: niy,
          dir: moveDir,
          g: nextG,
          f: nextG + hGoal(nix, niy),
        });
      }
    }
  }

  if (goalKey === null) {
    return heuristicPoints;
  }

  const gridPath: CanvasPoint[] = [];
  let traceKey: number | undefined = goalKey;
  while (traceKey !== undefined) {
    const coord = stateCoords.get(traceKey);
    if (coord) {
      gridPath.push({ x: xs[coord.ix], y: ys[coord.iy] });
    }
    traceKey = cameFrom.get(traceKey);
  }
  gridPath.reverse();

  const fullPath = [start, ...gridPath, end];
  return simplifyOrthogonalPoints(fullPath, 4);
}

/**
 * Finds the nearest shape perimeter anchor within snapThreshold world pixels,
 * ignoring Frame shapes which cannot anchor connectors.
 */
export function findNearestShapeAnchor(
  shapes: readonly CanvasShape[],
  worldPoint: CanvasPoint,
  sourceShapeId: string,
  snapThreshold = 30,
  sourceAnchor?: AnchorPosition,
): { shape: CanvasShape; anchor: AnchorPosition; point: CanvasPoint } | null {
  const anchors: AnchorPosition[] = ['top', 'right', 'bottom', 'left'];
  let nearest: { shape: CanvasShape; anchor: AnchorPosition; point: CanvasPoint } | null = null;
  let minDistance = snapThreshold;

  for (const shape of shapes) {
    if (shape.type === 'frame') {
      continue;
    }
    for (const anchor of anchors) {
      if (shape.id === sourceShapeId && (!sourceAnchor || anchor === sourceAnchor)) {
        continue;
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

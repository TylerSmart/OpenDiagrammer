import { describe, expect, it, beforeEach, afterEach } from 'vitest';
import { TestBed } from '@angular/core/testing';
import { CrdtService } from './crdt.service';
import { CanvasDiagramData } from '../../../features/board/canvas/canvas.models';
import { CanvasShape } from '../../../features/board/canvas/shape.models';
import { CanvasConnection } from '../../../features/board/canvas/connection.models';

describe('CrdtService', () => {
  let service: CrdtService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [CrdtService],
    });
    service = TestBed.inject(CrdtService);
  });

  afterEach(() => {
    service.destroy();
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
    expect(service.diagramData().shapes).toEqual([]);
    expect(service.diagramData().connections).toEqual([]);
  });

  it('should initialize board with initial data', async () => {
    const dummyShape: CanvasShape = {
      id: 'shape-1',
      type: 'rectangle',
      x: 100,
      y: 100,
      width: 120,
      height: 80,
      strokeColor: '#000000',
      fillColor: '#ffffff',
      strokeWidth: 2,
      zIndex: 1,
    };
    const dummyConn: CanvasConnection = {
      id: 'conn-1',
      sourceShapeId: 'shape-1',
      sourceAnchor: 'right',
      targetPoint: { x: 300, y: 100 },
      strokeColor: '#000000',
      strokeWidth: 2,
      pattern: 'solid',
      routing: 'straight',
      endMarker: 'arrow',
    };

    const initialData: CanvasDiagramData = {
      shapes: [dummyShape],
      connections: [dummyConn],
    };

    await service.initBoard('board-123', initialData);

    const data = service.getDiagramData();
    expect(data.shapes.length).toBe(1);
    expect(data.shapes[0].id).toBe('shape-1');
    expect(data.connections.length).toBe(1);
    expect(data.connections[0].id).toBe('conn-1');
  });

  it('should emit local updates when applying local diagram changes', async () => {
    await service.initBoard('board-456');

    let emittedUpdate: Uint8Array | null = null;
    service.localUpdate$.subscribe((update) => {
      emittedUpdate = update;
    });

    const newShape: CanvasShape = {
      id: 'shape-2',
      type: 'ellipse',
      x: 50,
      y: 50,
      width: 100,
      height: 100,
      strokeColor: '#000000',
      fillColor: '#ff0000',
      strokeWidth: 2,
      zIndex: 1,
    };

    service.applyLocalDiagramChange({
      shapes: [newShape],
      connections: [],
    });

    expect(emittedUpdate).toBeTruthy();
    expect(service.diagramData().shapes.length).toBe(1);
    expect(service.diagramData().shapes[0].id).toBe('shape-2');
  });

  it('should apply remote updates and update diagramData without emitting local update', async () => {
    // Service A creates an update
    const serviceA = new CrdtService();
    await serviceA.initBoard('board-test');
    serviceA.updateShape({
      id: 'shape-remote',
      type: 'rectangle',
      x: 200,
      y: 200,
      width: 150,
      height: 100,
      strokeColor: '#000000',
      fillColor: '#ffffff',
      strokeWidth: 2,
      zIndex: 1,
    });
    const updateBytes = serviceA.encodeStateAsUpdate();

    // Service B receives remote update
    await service.initBoard('board-test');

    let localUpdateEmitted = false;
    service.localUpdate$.subscribe(() => {
      localUpdateEmitted = true;
    });

    service.applyRemoteUpdate(updateBytes);

    expect(service.diagramData().shapes.length).toBe(1);
    expect(service.diagramData().shapes[0].id).toBe('shape-remote');
    expect(localUpdateEmitted).toBe(false);

    serviceA.destroy();
  });

  it('should support updating and deleting individual shapes and connections', async () => {
    await service.initBoard('board-crud');

    const shape: CanvasShape = {
      id: 's1',
      type: 'diamond',
      x: 10,
      y: 10,
      width: 50,
      height: 50,
      strokeColor: '#000000',
      fillColor: '#ffffff',
      strokeWidth: 2,
      zIndex: 1,
    };
    service.updateShape(shape);
    expect(service.diagramData().shapes.length).toBe(1);

    service.deleteShape('s1');
    expect(service.diagramData().shapes.length).toBe(0);

    const conn: CanvasConnection = {
      id: 'c1',
      sourceShapeId: 's1',
      sourceAnchor: 'bottom',
      targetPoint: { x: 50, y: 100 },
      strokeColor: '#000000',
      strokeWidth: 2,
      pattern: 'solid',
      routing: 'straight',
      endMarker: 'arrow',
    };
    service.updateConnection(conn);
    expect(service.diagramData().connections.length).toBe(1);

    service.deleteConnection('c1');
    expect(service.diagramData().connections.length).toBe(0);
  });

  it('should normalize BigInt values from Yjs CRDT payloads into numbers', async () => {
    await service.initBoard('board-bigint');

    service.getRawDoc().transact(() => {
      service
        .getRawDoc()
        .getMap('shapes')
        .set('s-bigint', {
          id: 's-bigint',
          type: 'rectangle',
          x: 100,
          y: 120,
          width: 140,
          height: 80,
          strokeColor: '#000000',
          fillColor: '#ffffff',
          strokeWidth: 2,
          zIndex: BigInt(3),
        });
    }, 'remote');

    const shape = service.diagramData().shapes[0];
    expect(typeof shape.zIndex).toBe('number');
    expect(shape.zIndex).toBe(3);
    expect(() => JSON.stringify(service.diagramData())).not.toThrow();
  });

  it('should merge concurrent edits to distinct properties of the same shape including verticalAlign', async () => {
    const baseShape: CanvasShape = {
      id: 'shared-1',
      type: 'rectangle',
      x: 100,
      y: 100,
      width: 140,
      height: 80,
      strokeColor: '#000000',
      fillColor: '#ffffff',
      strokeWidth: 2,
      text: 'Original',
      verticalAlign: 'middle',
      zIndex: 1,
    };

    const peerA = new CrdtService();
    const peerB = new CrdtService();
    await peerA.initBoard('board-merge', { shapes: [baseShape], connections: [] });
    const seed = peerA.encodeStateAsUpdate();
    await peerB.initBoard('board-merge');
    peerB.applyRemoteUpdate(seed);

    // Peer A changes only position
    peerA.applyLocalDiagramChange({
      shapes: [{ ...baseShape, x: 350, y: 220 }],
      connections: [],
    });

    // Peer B concurrently changes only text and verticalAlign
    peerB.applyLocalDiagramChange({
      shapes: [{ ...baseShape, text: 'Updated Text', verticalAlign: 'top' }],
      connections: [],
    });

    const deltaB = peerB.encodeStateAsUpdate();
    peerA.applyRemoteUpdate(deltaB);

    const merged = peerA.diagramData().shapes[0];
    expect(merged.x).toBe(350);
    expect(merged.y).toBe(220);
    expect(merged.text).toBe('Updated Text');
    expect(merged.verticalAlign).toBe('top');

    peerA.destroy();
    peerB.destroy();
  });

  it('should undo and redo local edits via Y.UndoManager without reverting remote peer additions', async () => {
    await service.initBoard('board-undo');
    expect(service.canUndo()).toBe(false);
    expect(service.canRedo()).toBe(false);

    const s1: CanvasShape = {
      id: 'u-1',
      type: 'rectangle',
      x: 50,
      y: 50,
      width: 120,
      height: 80,
      strokeColor: '#000000',
      fillColor: '#ffffff',
      strokeWidth: 2,
      text: 'Step 1',
      zIndex: 1,
    };

    service.applyLocalDiagramChange({ shapes: [s1], connections: [] });
    service.stopUndoCapturing();
    service.applyLocalDiagramChange({
      shapes: [{ ...s1, x: 240, verticalAlign: 'bottom' }],
      connections: [],
    });
    expect(service.canUndo()).toBe(true);

    // Remote peer adds another shape
    const remotePeer = new CrdtService();
    await remotePeer.initBoard('board-undo');
    remotePeer.applyRemoteUpdate(service.encodeStateAsUpdate());
    const remoteShape: CanvasShape = {
      id: 'remote-1',
      type: 'ellipse',
      x: 500,
      y: 300,
      width: 100,
      height: 100,
      strokeColor: '#111',
      fillColor: '#eee',
      strokeWidth: 2,
      zIndex: 2,
    };
    remotePeer.applyLocalDiagramChange({
      shapes: [{ ...s1, x: 240, verticalAlign: 'bottom' }, remoteShape],
      connections: [],
    });
    service.applyRemoteUpdate(remotePeer.encodeStateAsUpdate());
    expect(service.diagramData().shapes.length).toBe(2);

    // Undo should revert ONLY local move/verticalAlign on u-1 and keep remote-1 intact
    let historyEvents = 0;
    service.historyDiagramData$.subscribe(() => {
      historyEvents++;
    });

    expect(service.undo()).toBe(true);
    expect(historyEvents).toBeGreaterThan(0);
    const shapesAfterUndo = service.diagramData().shapes;
    expect(shapesAfterUndo.length).toBe(2);
    expect(shapesAfterUndo.find((s) => s.id === 'remote-1')).toBeTruthy();
    expect(shapesAfterUndo.find((s) => s.id === 'u-1')?.x).toBe(50);

    expect(service.canRedo()).toBe(true);
    expect(service.redo()).toBe(true);
    expect(service.diagramData().shapes.find((s) => s.id === 'u-1')?.x).toBe(240);
    expect(service.diagramData().shapes.find((s) => s.id === 'u-1')?.verticalAlign).toBe('bottom');

    remotePeer.destroy();
  });

  it('should reset diagramData and undo flags on destroy to prevent cross-board state leakage', async () => {
    await service.initBoard('board-leak-a');
    service.applyLocalDiagramChange({
      shapes: [
        {
          id: 'leak-1',
          type: 'rectangle',
          x: 20,
          y: 20,
          width: 100,
          height: 60,
          strokeColor: '#000',
          fillColor: '#fff',
          strokeWidth: 2,
          zIndex: 1,
        },
      ],
      connections: [],
    });
    expect(service.diagramData().shapes.length).toBe(1);
    expect(service.canUndo()).toBe(true);

    service.destroy();
    expect(service.diagramData()).toEqual({ shapes: [], connections: [] });
    expect(service.isIndexedDbSynced()).toBe(false);
    expect(service.canUndo()).toBe(false);
    expect(service.canRedo()).toBe(false);
  });

  it('should sync and clear C4 drill-down link fields through CRDT', async () => {
    await service.initBoard('board-c4-links');
    service.applyLocalDiagramChange({
      shapes: [
        {
          id: 'c4-1',
          type: 'rounded-rectangle',
          x: 10,
          y: 10,
          width: 140,
          height: 80,
          strokeColor: '#000',
          fillColor: '#fff',
          strokeWidth: 2,
          zIndex: 1,
          linkBoardId: 'target-board-guid',
          linkFrameId: 'target-frame-id',
          externalUrl: 'https://docs.example.com/svc',
        },
      ],
      connections: [],
    });

    const synced = service.diagramData().shapes[0];
    expect(synced.linkBoardId).toBe('target-board-guid');
    expect(synced.linkFrameId).toBe('target-frame-id');
    expect(synced.externalUrl).toBe('https://docs.example.com/svc');

    service.applyLocalDiagramChange({
      shapes: [
        {
          ...synced,
          linkBoardId: undefined,
          linkFrameId: undefined,
          externalUrl: undefined,
        },
      ],
      connections: [],
    });

    const cleared = service.diagramData().shapes[0];
    expect(cleared.linkBoardId).toBeUndefined();
    expect(cleared.linkFrameId).toBeUndefined();
    expect(cleared.externalUrl).toBeUndefined();
  });

  it('should sync sticky note dot votes through CRDT', async () => {
    await service.initBoard('board-votes');
    service.applyLocalDiagramChange({
      shapes: [
        {
          id: 'sv-1',
          type: 'sticky-note',
          x: 10,
          y: 10,
          width: 120,
          height: 120,
          strokeColor: '#000',
          fillColor: '#fff',
          strokeWidth: 2,
          zIndex: 1,
          votes: { alice: 2, bob: 1 },
        },
      ],
      connections: [],
    });

    expect(service.diagramData().shapes[0].votes).toEqual({ alice: 2, bob: 1 });
  });
});

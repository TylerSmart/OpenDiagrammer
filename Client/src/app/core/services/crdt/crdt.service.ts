import { Service, signal } from '@angular/core';
import { Observable, Subject } from 'rxjs';
import * as Y from 'yjs';
import { IndexeddbPersistence } from 'y-indexeddb';
import { CanvasDiagramData } from '../../../features/board/canvas/canvas.models';
import { CanvasShape } from '../../../features/board/canvas/shape.models';
import { CanvasConnection } from '../../../features/board/canvas/connection.models';

export function uint8ArrayToBase64(bytes: Uint8Array): string {
  let binary = '';
  const len = bytes.byteLength;
  for (let i = 0; i < len; i++) {
    binary += String.fromCharCode(bytes[i]);
  }
  return btoa(binary);
}

export function base64ToUint8Array(base64: string): Uint8Array {
  const binaryString = atob(base64);
  const len = binaryString.length;
  const bytes = new Uint8Array(len);
  for (let i = 0; i < len; i++) {
    bytes[i] = binaryString.charCodeAt(i);
  }
  return bytes;
}

@Service()
export class CrdtService {
  private doc: Y.Doc = new Y.Doc();
  private shapesMap: Y.Map<CanvasShape> = this.doc.getMap<CanvasShape>('shapes');
  private connectionsMap: Y.Map<CanvasConnection> =
    this.doc.getMap<CanvasConnection>('connections');
  private indexeddbProvider: IndexeddbPersistence | null = null;
  private currentBoardId: string | null = null;
  private isApplyingRemoteUpdate = false;

  private readonly localUpdateSubject$ = new Subject<Uint8Array>();
  public readonly localUpdate$: Observable<Uint8Array> = this.localUpdateSubject$.asObservable();

  private readonly remoteDiagramDataSubject$ = new Subject<CanvasDiagramData>();
  public readonly remoteDiagramData$: Observable<CanvasDiagramData> =
    this.remoteDiagramDataSubject$.asObservable();

  public readonly diagramData = signal<CanvasDiagramData>({
    shapes: [],
    connections: [],
  });

  public readonly isIndexedDbSynced = signal<boolean>(false);
  private undoManager: Y.UndoManager | null = null;

  constructor() {
    this.setupListeners();
  }

  private setupListeners(): void {
    this.undoManager = new Y.UndoManager([this.shapesMap, this.connectionsMap], {
      trackedOrigins: new Set(['local', null, undefined]),
    });

    this.doc.on('update', (update: Uint8Array, origin: unknown) => {
      this.syncDiagramDataFromDoc();
      if (origin !== 'remote' && origin !== 'indexeddb') {
        this.localUpdateSubject$.next(update);
      } else {
        this.remoteDiagramDataSubject$.next(this.diagramData());
      }
    });
  }

  public async initBoard(
    boardId: string,
    initialData?: CanvasDiagramData | null,
    crdtStateBase64?: string | null,
  ): Promise<void> {
    this.destroy();

    this.currentBoardId = boardId;
    this.doc = new Y.Doc();
    this.shapesMap = this.doc.getMap<CanvasShape>('shapes');
    this.connectionsMap = this.doc.getMap<CanvasConnection>('connections');
    this.isIndexedDbSynced.set(false);

    this.setupListeners();

    // 1. Initialize IndexedDB persistence for offline fallback if available
    if (typeof indexedDB !== 'undefined') {
      try {
        this.indexeddbProvider = new IndexeddbPersistence(`board-${boardId}`, this.doc);
        await this.indexeddbProvider.whenSynced;
        this.isIndexedDbSynced.set(true);
      } catch {
        this.isIndexedDbSynced.set(true);
      }
    } else {
      this.isIndexedDbSynced.set(true);
    }

    // 2. If initial server CRDT state is present, apply it
    if (crdtStateBase64) {
      try {
        const update = base64ToUint8Array(crdtStateBase64);
        Y.applyUpdate(this.doc, update, 'remote');
      } catch {
        // Fallback to initial diagram data if binary decode fails
      }
    }

    // 3. If doc is still empty, populate from initial canvas JSON data
    if (this.shapesMap.size === 0 && this.connectionsMap.size === 0 && initialData) {
      this.doc.transact(() => {
        for (const shape of initialData.shapes) {
          this.shapesMap.set(shape.id, shape);
        }
        for (const conn of initialData.connections) {
          this.connectionsMap.set(conn.id, conn);
        }
      }, 'init');
    }

    this.syncDiagramDataFromDoc();
    this.undoManager?.clear();
  }

  public applyRemoteUpdate(update: Uint8Array): void {
    this.isApplyingRemoteUpdate = true;
    try {
      Y.applyUpdate(this.doc, update, 'remote');
    } finally {
      this.isApplyingRemoteUpdate = false;
    }
  }

  public applyLocalDiagramChange(data: CanvasDiagramData): void {
    if (this.isApplyingRemoteUpdate) {
      return;
    }

    this.doc.transact(() => {
      // Track existing IDs to remove deleted ones
      const incomingShapeIds = new Set(data.shapes.map((s) => s.id));
      for (const key of this.shapesMap.keys()) {
        if (!incomingShapeIds.has(key)) {
          this.shapesMap.delete(key);
        }
      }

      for (const shape of data.shapes) {
        const existing = this.shapesMap.get(shape.id);
        if (!existing || !this.isShapeEqual(existing, shape)) {
          this.shapesMap.set(shape.id, shape);
        }
      }

      const incomingConnIds = new Set(data.connections.map((c) => c.id));
      for (const key of this.connectionsMap.keys()) {
        if (!incomingConnIds.has(key)) {
          this.connectionsMap.delete(key);
        }
      }

      for (const conn of data.connections) {
        const existing = this.connectionsMap.get(conn.id);
        if (!existing || !this.isConnectionEqual(existing, conn)) {
          this.connectionsMap.set(conn.id, conn);
        }
      }
    }, 'local');
  }

  private isShapeEqual(a: CanvasShape, b: CanvasShape): boolean {
    return (
      a.id === b.id &&
      Math.round(a.x) === Math.round(b.x) &&
      Math.round(a.y) === Math.round(b.y) &&
      Math.round(a.width) === Math.round(b.width) &&
      Math.round(a.height) === Math.round(b.height) &&
      a.zIndex === b.zIndex &&
      a.type === b.type &&
      (a.strokeColor ?? '') === (b.strokeColor ?? '') &&
      (a.fillColor ?? '') === (b.fillColor ?? '') &&
      a.strokeWidth === b.strokeWidth &&
      (a.text ?? '') === (b.text ?? '') &&
      (a.textAlign ?? 'center') === (b.textAlign ?? 'center') &&
      (a.fontSize ?? 14) === (b.fontSize ?? 14) &&
      !!a.isBold === !!b.isBold &&
      !!a.isItalic === !!b.isItalic &&
      !!a.isUnderline === !!b.isUnderline &&
      (a.authorName ?? '') === (b.authorName ?? '') &&
      !!a.showAuthor === !!b.showAuthor &&
      !!a.locked === !!b.locked &&
      (a.groupId ?? '') === (b.groupId ?? '')
    );
  }

  private isConnectionEqual(a: CanvasConnection, b: CanvasConnection): boolean {
    if (
      a.id !== b.id ||
      a.sourceShapeId !== b.sourceShapeId ||
      a.sourceAnchor !== b.sourceAnchor ||
      a.targetShapeId !== b.targetShapeId ||
      a.targetAnchor !== b.targetAnchor ||
      a.routing !== b.routing ||
      a.strokeColor !== b.strokeColor ||
      a.strokeWidth !== b.strokeWidth ||
      a.pattern !== b.pattern ||
      a.endMarker !== b.endMarker ||
      a.startMarker !== b.startMarker ||
      a.text !== b.text
    ) {
      return false;
    }
    if (a.targetPoint?.x !== b.targetPoint?.x || a.targetPoint?.y !== b.targetPoint?.y) {
      return false;
    }
    const aWps = a.waypoints;
    const bWps = b.waypoints;
    if (!aWps && !bWps) {
      return true;
    }
    if (!aWps || !bWps || aWps.length !== bWps.length) {
      return false;
    }
    for (let i = 0; i < aWps.length; i++) {
      if (aWps[i].x !== bWps[i].x || aWps[i].y !== bWps[i].y) {
        return false;
      }
    }
    return true;
  }

  public updateShape(shape: CanvasShape): void {
    this.shapesMap.set(shape.id, shape);
  }

  public deleteShape(shapeId: string): void {
    this.shapesMap.delete(shapeId);
  }

  public updateConnection(connection: CanvasConnection): void {
    this.connectionsMap.set(connection.id, connection);
  }

  public deleteConnection(connectionId: string): void {
    this.connectionsMap.delete(connectionId);
  }

  public encodeStateAsUpdate(): Uint8Array {
    return Y.encodeStateAsUpdate(this.doc);
  }

  public encodeStateAsBase64(): string {
    return uint8ArrayToBase64(this.encodeStateAsUpdate());
  }

  public getDiagramData(): CanvasDiagramData {
    return this.diagramData();
  }

  public getRawDoc(): Y.Doc {
    return this.doc;
  }

  private syncDiagramDataFromDoc(): void {
    const shapes: CanvasShape[] = [];
    for (const shape of this.shapesMap.values()) {
      shapes.push(this.normalizeCrdtValue(shape));
    }

    const connections: CanvasConnection[] = [];
    for (const conn of this.connectionsMap.values()) {
      connections.push(this.normalizeCrdtValue(conn));
    }

    this.diagramData.set({ shapes, connections });
  }

  private normalizeCrdtValue<T>(value: T): T {
    if (typeof value === 'bigint') {
      return Number(value) as unknown as T;
    }
    if (Array.isArray(value)) {
      return value.map((item: unknown) => this.normalizeCrdtValue(item)) as unknown as T;
    }
    if (value !== null && typeof value === 'object') {
      const normalized: Record<string, unknown> = {};
      for (const [key, entry] of Object.entries(value as Record<string, unknown>)) {
        normalized[key] = this.normalizeCrdtValue(entry);
      }
      return normalized as T;
    }
    return value;
  }

  public undo(): void {
    this.undoManager?.undo();
  }

  public redo(): void {
    this.undoManager?.redo();
  }

  public canUndo(): boolean {
    return (this.undoManager?.undoStack.length ?? 0) > 0;
  }

  public canRedo(): boolean {
    return (this.undoManager?.redoStack.length ?? 0) > 0;
  }

  public destroy(): void {
    if (this.undoManager) {
      this.undoManager.destroy();
      this.undoManager = null;
    }
    if (this.indexeddbProvider) {
      this.indexeddbProvider.destroy();
      this.indexeddbProvider = null;
    }
    this.doc.destroy();
    this.currentBoardId = null;
  }
}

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

const SHAPE_KEYS: readonly (keyof CanvasShape)[] = [
  'id',
  'type',
  'x',
  'y',
  'width',
  'height',
  'fillColor',
  'strokeColor',
  'strokeWidth',
  'text',
  'textAlign',
  'verticalAlign',
  'fontSize',
  'isBold',
  'isItalic',
  'isUnderline',
  'authorName',
  'showAuthor',
  'zIndex',
  'locked',
  'groupId',
  'strokePattern',
  'textColor',
  'imageUrl',
  'linkBoardId',
  'linkFrameId',
  'externalUrl',
  'votes',
];

const CONNECTION_KEYS: readonly (keyof CanvasConnection)[] = [
  'id',
  'sourceShapeId',
  'sourceAnchor',
  'targetShapeId',
  'targetAnchor',
  'targetPoint',
  'routing',
  'strokeColor',
  'strokeWidth',
  'pattern',
  'endMarker',
  'startMarker',
  'text',
  'waypoints',
];

const DEFAULT_UNDO_CAPTURE_TIMEOUT_MS = 400;
const GESTURE_UNDO_CAPTURE_TIMEOUT_MS = 300_000;

@Service()
export class CrdtService {
  private doc: Y.Doc = new Y.Doc();
  private shapesMap: Y.Map<unknown> = this.doc.getMap<unknown>('shapes');
  private connectionsMap: Y.Map<unknown> = this.doc.getMap<unknown>('connections');
  private indexeddbProvider: IndexeddbPersistence | null = null;
  private currentBoardId: string | null = null;
  private isApplyingRemoteUpdate = false;

  private readonly localUpdateSubject$ = new Subject<Uint8Array>();
  public readonly localUpdate$: Observable<Uint8Array> = this.localUpdateSubject$.asObservable();

  private readonly remoteDiagramDataSubject$ = new Subject<CanvasDiagramData>();
  public readonly remoteDiagramData$: Observable<CanvasDiagramData> =
    this.remoteDiagramDataSubject$.asObservable();

  private readonly historyDiagramDataSubject$ = new Subject<CanvasDiagramData>();
  public readonly historyDiagramData$: Observable<CanvasDiagramData> =
    this.historyDiagramDataSubject$.asObservable();

  public readonly diagramData = signal<CanvasDiagramData>({
    shapes: [],
    connections: [],
  });

  public readonly isIndexedDbSynced = signal<boolean>(false);
  public readonly canUndo = signal<boolean>(false);
  public readonly canRedo = signal<boolean>(false);
  private undoManager: Y.UndoManager | null = null;

  constructor() {
    this.setupListeners();
  }

  private setupListeners(): void {
    const undoManager = new Y.UndoManager([this.shapesMap, this.connectionsMap], {
      trackedOrigins: new Set(['local', null, undefined]),
      captureTimeout: DEFAULT_UNDO_CAPTURE_TIMEOUT_MS,
    });
    this.undoManager = undoManager;

    undoManager.on('stack-item-added', () => this.syncUndoRedoFlags());
    undoManager.on('stack-item-updated', () => this.syncUndoRedoFlags());
    undoManager.on('stack-item-popped', () => this.syncUndoRedoFlags());
    undoManager.on('stack-cleared', () => this.syncUndoRedoFlags());

    this.doc.on('update', (update: Uint8Array, origin: unknown) => {
      this.syncDiagramDataFromDoc();
      this.syncUndoRedoFlags();

      if (origin === undoManager) {
        this.localUpdateSubject$.next(update);
        this.historyDiagramDataSubject$.next(this.diagramData());
      } else if (origin !== 'remote' && origin !== 'indexeddb' && origin !== 'init') {
        this.localUpdateSubject$.next(update);
      } else if (origin === 'remote' || origin === 'indexeddb') {
        this.remoteDiagramDataSubject$.next(this.diagramData());
      }
    });

    this.syncUndoRedoFlags();
  }

  private syncUndoRedoFlags(): void {
    this.canUndo.set(this.undoManager?.canUndo() ?? false);
    this.canRedo.set(this.undoManager?.canRedo() ?? false);
  }

  public async initBoard(
    boardId: string,
    initialData?: CanvasDiagramData | null,
    crdtStateBase64?: string | null,
  ): Promise<void> {
    this.destroy();

    this.currentBoardId = boardId;
    this.doc = new Y.Doc();
    this.shapesMap = this.doc.getMap<unknown>('shapes');
    this.connectionsMap = this.doc.getMap<unknown>('connections');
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

    // 3. If doc is still empty, populate from initial canvas JSON data using nested Y.Maps
    if (this.shapesMap.size === 0 && this.connectionsMap.size === 0 && initialData) {
      this.doc.transact(() => {
        for (const shape of initialData.shapes) {
          this.shapesMap.set(shape.id, this.createEntityYMap(shape, SHAPE_KEYS));
        }
        for (const conn of initialData.connections) {
          this.connectionsMap.set(conn.id, this.createEntityYMap(conn, CONNECTION_KEYS));
        }
      }, 'init');
    }

    this.syncDiagramDataFromDoc();
    this.undoManager?.clear();
    this.syncUndoRedoFlags();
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
      const incomingShapeIds = new Set(data.shapes.map((s) => s.id));
      for (const key of Array.from(this.shapesMap.keys())) {
        if (!incomingShapeIds.has(key)) {
          this.shapesMap.delete(key);
        }
      }

      for (const shape of data.shapes) {
        const existing = this.shapesMap.get(shape.id);
        if (existing instanceof Y.Map) {
          this.patchEntityYMap(existing, shape, SHAPE_KEYS);
        } else {
          const normalizedExisting = existing
            ? (this.normalizeCrdtValue(existing) as CanvasShape)
            : null;
          if (!normalizedExisting || !this.isShapeEqual(normalizedExisting, shape)) {
            this.shapesMap.set(shape.id, this.createEntityYMap(shape, SHAPE_KEYS));
          }
        }
      }

      const incomingConnIds = new Set(data.connections.map((c) => c.id));
      for (const key of Array.from(this.connectionsMap.keys())) {
        if (!incomingConnIds.has(key)) {
          this.connectionsMap.delete(key);
        }
      }

      for (const conn of data.connections) {
        const existing = this.connectionsMap.get(conn.id);
        if (existing instanceof Y.Map) {
          this.patchEntityYMap(existing, conn, CONNECTION_KEYS);
        } else {
          const normalizedExisting = existing
            ? (this.normalizeCrdtValue(existing) as CanvasConnection)
            : null;
          if (!normalizedExisting || !this.isConnectionEqual(normalizedExisting, conn)) {
            this.connectionsMap.set(conn.id, this.createEntityYMap(conn, CONNECTION_KEYS));
          }
        }
      }
    }, 'local');
  }

  private createEntityYMap<T extends object>(
    entity: T,
    keys: readonly (keyof T)[],
  ): Y.Map<unknown> {
    const map = new Y.Map<unknown>();
    for (const key of keys) {
      const val = entity[key];
      if (val !== undefined && val !== null) {
        map.set(String(key), this.cloneValueForCrdt(val));
      }
    }
    return map;
  }

  private patchEntityYMap<T extends object>(
    map: Y.Map<unknown>,
    entity: T,
    keys: readonly (keyof T)[],
  ): void {
    for (const key of keys) {
      const keyStr = String(key);
      const nextVal = entity[key];
      const hasKey = map.has(keyStr);

      if (nextVal === undefined || nextVal === null) {
        if (hasKey) {
          map.delete(keyStr);
        }
        continue;
      }

      const currentNormalized = hasKey ? this.normalizeCrdtValue(map.get(keyStr)) : undefined;
      if (!hasKey || !this.areFieldValuesEqual(currentNormalized, nextVal)) {
        map.set(keyStr, this.cloneValueForCrdt(nextVal));
      }
    }
  }

  private cloneValueForCrdt<T>(val: T): T {
    if (Array.isArray(val)) {
      return val.map((item: unknown) => this.cloneValueForCrdt(item)) as unknown as T;
    }
    if (val !== null && typeof val === 'object') {
      return { ...(val as Record<string, unknown>) } as T;
    }
    return val;
  }

  private areFieldValuesEqual(a: unknown, b: unknown): boolean {
    if (a === b) {
      return true;
    }
    if (a === null || a === undefined || b === null || b === undefined) {
      return false;
    }
    if (Array.isArray(a) && Array.isArray(b)) {
      if (a.length !== b.length) {
        return false;
      }
      for (let i = 0; i < a.length; i++) {
        if (!this.areFieldValuesEqual(a[i], b[i])) {
          return false;
        }
      }
      return true;
    }
    if (typeof a === 'object' && typeof b === 'object') {
      const entriesA = Object.entries(a as Record<string, unknown>);
      const objB = b as Record<string, unknown>;
      if (entriesA.length !== Object.keys(objB).length) {
        return false;
      }
      for (const [k, v] of entriesA) {
        if (!this.areFieldValuesEqual(v, objB[k])) {
          return false;
        }
      }
      return true;
    }
    return false;
  }

  private isShapeEqual(a: CanvasShape, b: CanvasShape): boolean {
    return (
      a.id === b.id &&
      a.x === b.x &&
      a.y === b.y &&
      a.width === b.width &&
      a.height === b.height &&
      a.zIndex === b.zIndex &&
      a.type === b.type &&
      (a.strokeColor ?? '') === (b.strokeColor ?? '') &&
      (a.fillColor ?? '') === (b.fillColor ?? '') &&
      a.strokeWidth === b.strokeWidth &&
      (a.text ?? '') === (b.text ?? '') &&
      (a.textAlign ?? 'center') === (b.textAlign ?? 'center') &&
      (a.verticalAlign ?? 'middle') === (b.verticalAlign ?? 'middle') &&
      (a.fontSize ?? 14) === (b.fontSize ?? 14) &&
      !!a.isBold === !!b.isBold &&
      !!a.isItalic === !!b.isItalic &&
      !!a.isUnderline === !!b.isUnderline &&
      (a.authorName ?? '') === (b.authorName ?? '') &&
      !!a.showAuthor === !!b.showAuthor &&
      !!a.locked === !!b.locked &&
      (a.groupId ?? '') === (b.groupId ?? '') &&
      (a.strokePattern ?? 'solid') === (b.strokePattern ?? 'solid') &&
      (a.textColor ?? '') === (b.textColor ?? '') &&
      (a.imageUrl ?? '') === (b.imageUrl ?? '') &&
      (a.linkBoardId ?? '') === (b.linkBoardId ?? '') &&
      (a.linkFrameId ?? '') === (b.linkFrameId ?? '') &&
      (a.externalUrl ?? '') === (b.externalUrl ?? '') &&
      this.areFieldValuesEqual(a.votes ?? {}, b.votes ?? {})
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
    return this.areFieldValuesEqual(a.waypoints ?? [], b.waypoints ?? []);
  }

  public updateShape(shape: CanvasShape): void {
    const existing = this.shapesMap.get(shape.id);
    if (existing instanceof Y.Map) {
      this.doc.transact(() => {
        this.patchEntityYMap(existing, shape, SHAPE_KEYS);
      }, 'local');
    } else {
      this.shapesMap.set(shape.id, this.createEntityYMap(shape, SHAPE_KEYS));
    }
  }

  public deleteShape(shapeId: string): void {
    this.shapesMap.delete(shapeId);
  }

  public updateConnection(connection: CanvasConnection): void {
    const existing = this.connectionsMap.get(connection.id);
    if (existing instanceof Y.Map) {
      this.doc.transact(() => {
        this.patchEntityYMap(existing, connection, CONNECTION_KEYS);
      }, 'local');
    } else {
      this.connectionsMap.set(connection.id, this.createEntityYMap(connection, CONNECTION_KEYS));
    }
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
    for (const rawEntry of this.shapesMap.values()) {
      const plain = rawEntry instanceof Y.Map ? rawEntry.toJSON() : rawEntry;
      if (plain && typeof plain === 'object') {
        shapes.push(this.normalizeCrdtValue(plain as CanvasShape));
      }
    }

    const connections: CanvasConnection[] = [];
    for (const rawEntry of this.connectionsMap.values()) {
      const plain = rawEntry instanceof Y.Map ? rawEntry.toJSON() : rawEntry;
      if (plain && typeof plain === 'object') {
        connections.push(this.normalizeCrdtValue(plain as CanvasConnection));
      }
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

  public stopUndoCapturing(): void {
    this.undoManager?.stopCapturing();
  }

  public beginUndoGroup(breakPrevious = true): void {
    if (!this.undoManager) {
      return;
    }
    if (breakPrevious) {
      this.undoManager.stopCapturing();
    }
    this.undoManager.captureTimeout = GESTURE_UNDO_CAPTURE_TIMEOUT_MS;
  }

  public endUndoGroup(): void {
    if (!this.undoManager) {
      return;
    }
    this.undoManager.captureTimeout = DEFAULT_UNDO_CAPTURE_TIMEOUT_MS;
    this.undoManager.stopCapturing();
  }

  public undo(): boolean {
    if (!this.undoManager || !this.undoManager.canUndo()) {
      return false;
    }
    const popped = this.undoManager.undo();
    this.syncUndoRedoFlags();
    return popped !== null;
  }

  public redo(): boolean {
    if (!this.undoManager || !this.undoManager.canRedo()) {
      return false;
    }
    const popped = this.undoManager.redo();
    this.syncUndoRedoFlags();
    return popped !== null;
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
    this.isIndexedDbSynced.set(false);
    this.diagramData.set({ shapes: [], connections: [] });
    this.canUndo.set(false);
    this.canRedo.set(false);
  }
}

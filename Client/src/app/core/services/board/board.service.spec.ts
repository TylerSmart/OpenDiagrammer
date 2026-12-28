import { TestBed } from '@angular/core/testing';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { BoardService } from './board.service';
import { BoardBackgroundType, BoardMode, BoardRole } from '../../models/board.models';

describe('BoardService', () => {
  let service: BoardService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [BoardService, provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(BoardService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('should get all boards', () => {
    const mockBoards = [
      {
        id: 'b1',
        name: 'Board 1',
        description: null,
        ownerId: 'u1',
        ownerUsername: 'owner',
        userRole: BoardRole.Owner,
        backgroundType: BoardBackgroundType.GridLines,
        backgroundColor: '#ffffff',
        backgroundOpacity: 1,
        mode: BoardMode.Normal,
        memberCount: 1,
        createdAt: '2026-10-10T00:00:00Z',
        modifiedAt: '2026-10-10T00:00:00Z',
      },
    ];

    service.getBoards().subscribe((boards) => {
      expect(boards).toEqual(mockBoards);
    });

    const req = httpMock.expectOne('/api/boards');
    expect(req.request.method).toBe('GET');
    req.flush(mockBoards);
  });

  it('should get board by id', () => {
    const mockBoard = {
      id: 'b1',
      name: 'Board 1',
      description: null,
      ownerId: 'u1',
      ownerUsername: 'owner',
      userRole: BoardRole.Owner,
      backgroundType: BoardBackgroundType.GridLines,
      backgroundColor: '#ffffff',
      backgroundOpacity: 1,
      mode: BoardMode.Normal,
      thinkModeConfigJson: null,
      createdAt: '2026-10-10T00:00:00Z',
      modifiedAt: '2026-10-10T00:00:00Z',
      members: [],
    };

    service.getBoardById('b1').subscribe((board) => {
      expect(board).toEqual(mockBoard);
    });

    const req = httpMock.expectOne('/api/boards/b1');
    expect(req.request.method).toBe('GET');
    req.flush(mockBoard);
  });

  it('should create board', () => {
    const createReq = {
      name: 'New Board',
      description: 'Desc',
      backgroundType: BoardBackgroundType.GridDots,
      backgroundColor: '#ffffff',
      backgroundOpacity: 1,
    };

    service.createBoard(createReq).subscribe((board) => {
      expect(board.name).toBe('New Board');
    });

    const req = httpMock.expectOne('/api/boards');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(createReq);
    req.flush({ id: 'b2', ...createReq, members: [] });
  });

  it('should delete board', () => {
    service.deleteBoard('b1').subscribe();

    const req = httpMock.expectOne('/api/boards/b1');
    expect(req.request.method).toBe('DELETE');
    req.flush(null);
  });

  it('should get members of board', () => {
    service.getMembers('b1').subscribe((members) => {
      expect(members.length).toBe(1);
    });

    const req = httpMock.expectOne('/api/boards/b1/members');
    expect(req.request.method).toBe('GET');
    req.flush([
      {
        id: 'm1',
        boardId: 'b1',
        userId: 'u1',
        username: 'user1',
        email: 'u1@example.com',
        role: BoardRole.Owner,
        createdAt: '2026-10-10T00:00:00Z',
      },
    ]);
  });

  it('should update canvas data of board', () => {
    const updateReq = { canvasDataJson: '{"shapes":[]}' };
    service.updateCanvasData('b1', updateReq).subscribe((board) => {
      expect(board.id).toBe('b1');
    });

    const req = httpMock.expectOne('/api/boards/b1/canvas');
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual(updateReq);
    req.flush({ id: 'b1', canvasDataJson: '{"shapes":[]}' });
  });

  it('should call Diagram-as-Code export and import endpoints', () => {
    service.exportMermaid('b1', 'flowchart-lr').subscribe((res) => {
      expect(res.diagramType).toBe('flowchart-lr');
    });
    const exportReq = httpMock.expectOne('/api/boards/b1/mermaid?type=flowchart-lr');
    expect(exportReq.request.method).toBe('GET');
    exportReq.flush({
      boardId: 'b1',
      boardName: 'Board',
      diagramType: 'flowchart-lr',
      mermaidCode: 'flowchart LR\n  a --> b',
    });

    service.importMermaid('b1', { mermaidCode: 'flowchart LR\n  a --> b' }).subscribe();
    const mermaidReq = httpMock.expectOne('/api/boards/b1/import/mermaid');
    expect(mermaidReq.request.method).toBe('POST');
    mermaidReq.flush({ boardId: 'b1', totalShapes: 2, totalConnections: 1 });

    service.importSqlErd('b1', { sqlDdl: 'CREATE TABLE t (id int PRIMARY KEY);' }).subscribe();
    const sqlReq = httpMock.expectOne('/api/boards/b1/import/sql-erd');
    expect(sqlReq.request.method).toBe('POST');
    sqlReq.flush({ boardId: 'b1', totalShapes: 1, totalConnections: 0 });

    service
      .importArchitecture('b1', { specContent: 'services:\n  api:\n    image: x' })
      .subscribe();
    const archReq = httpMock.expectOne('/api/boards/b1/import/architecture');
    expect(archReq.request.method).toBe('POST');
    archReq.flush({ boardId: 'b1', totalShapes: 1, totalConnections: 0 });
  });

  it('should call share link management and public board endpoints', () => {
    service.getShareLinks('b1').subscribe();
    const listReq = httpMock.expectOne('/api/boards/b1/share-links');
    expect(listReq.request.method).toBe('GET');
    listReq.flush([]);

    service.createShareLink('b1', { label: 'Docs', allowEmbed: true }).subscribe();
    const createReq = httpMock.expectOne('/api/boards/b1/share-links');
    expect(createReq.request.method).toBe('POST');
    createReq.flush({ id: 'l1', token: 'tok1' });

    service.revokeShareLink('b1', 'l1').subscribe();
    const revokeReq = httpMock.expectOne('/api/boards/b1/share-links/l1');
    expect(revokeReq.request.method).toBe('DELETE');
    revokeReq.flush(null);

    service.getPublicSharedBoard('tok1').subscribe();
    const pubReq = httpMock.expectOne('/api/public/share/tok1');
    expect(pubReq.request.method).toBe('GET');
    pubReq.flush({ boardId: 'b1', boardName: 'Shared' });
  });

  it('should call synthesizeThinkMode endpoint', () => {
    service.synthesizeThinkMode('b1', { applyClusterColors: true }).subscribe();
    const req = httpMock.expectOne('/api/boards/b1/think-mode/synthesize');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ applyClusterColors: true });
    req.flush({ boardId: 'b1', clustersCreated: 1 });
  });
});

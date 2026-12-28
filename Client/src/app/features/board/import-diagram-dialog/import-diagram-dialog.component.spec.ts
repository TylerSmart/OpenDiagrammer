import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { of, throwError } from 'rxjs';
import { BoardService } from '../../../core/services/board/board.service';
import { ImportDiagramDialogComponent } from './import-diagram-dialog.component';

describe('ImportDiagramDialogComponent', () => {
  let component: ImportDiagramDialogComponent;
  let fixture: ComponentFixture<ImportDiagramDialogComponent>;
  let mockBoardService: {
    importMermaid: ReturnType<typeof vi.fn>;
    importSqlErd: ReturnType<typeof vi.fn>;
    importArchitecture: ReturnType<typeof vi.fn>;
  };
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  const mutationResult = {
    boardId: 'b-1',
    boardName: 'Test Board',
    boardPath: '/board/b-1',
    totalShapes: 2,
    totalFrames: 0,
    totalConnections: 1,
    upsertedShapeIds: ['s1', 's2'],
    upsertedConnectionIds: ['c1'],
    deletedShapeIds: [],
    deletedConnectionIds: [],
  };

  beforeEach(async () => {
    mockBoardService = {
      importMermaid: vi.fn().mockReturnValue(of(mutationResult)),
      importSqlErd: vi.fn().mockReturnValue(of(mutationResult)),
      importArchitecture: vi.fn().mockReturnValue(of(mutationResult)),
    };
    mockDialogRef = { close: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [ImportDiagramDialogComponent],
      providers: [
        { provide: BoardService, useValue: mockBoardService },
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: { boardId: 'b-1', initialTab: 'mermaid' } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ImportDiagramDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('imports Mermaid example and closes with mermaid source', () => {
    component.loadMermaidExample();
    component.submit();

    expect(mockBoardService.importMermaid).toHaveBeenCalled();
    expect(mockDialogRef.close).toHaveBeenCalledWith({
      result: mutationResult,
      source: 'mermaid',
    });
  });

  it('imports SQL DDL on tab 1', () => {
    component.onTabChange(1);
    component.loadSqlExample();
    component.submit();
    expect(mockBoardService.importSqlErd).toHaveBeenCalled();
  });

  it('imports architecture spec on tab 2 with replace option', () => {
    component.onTabChange(2);
    component.loadComposeExample();
    component.replaceExisting.set(true);
    component.submit();
    expect(mockBoardService.importArchitecture).toHaveBeenCalledWith(
      'b-1',
      expect.objectContaining({ format: 'docker-compose', replaceExisting: true }),
    );
  });

  it('displays error message when backend rejects input', () => {
    mockBoardService.importSqlErd.mockReturnValue(
      throwError(() => ({ error: { detail: 'No valid CREATE TABLE statements found.' } })),
    );

    component.onTabChange(1);
    component.sqlDdl.set('SELECT 1;');
    component.submit();

    expect(component.errorMessage()).toBe('No valid CREATE TABLE statements found.');
    expect(mockDialogRef.close).not.toHaveBeenCalled();
  });
});

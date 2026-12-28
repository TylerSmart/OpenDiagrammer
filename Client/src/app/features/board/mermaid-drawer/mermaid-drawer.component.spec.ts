import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of, throwError } from 'rxjs';
import { BoardService } from '../../../core/services/board/board.service';
import { MermaidDrawerComponent } from './mermaid-drawer.component';

describe('MermaidDrawerComponent', () => {
  let component: MermaidDrawerComponent;
  let fixture: ComponentFixture<MermaidDrawerComponent>;
  let mockBoardService: {
    exportMermaid: ReturnType<typeof vi.fn>;
    importMermaid: ReturnType<typeof vi.fn>;
  };
  let mockSnackBar: { open: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockBoardService = {
      exportMermaid: vi.fn().mockReturnValue(
        of({
          boardId: 'b-1',
          boardName: 'Test Board',
          diagramType: 'flowchart-lr',
          mermaidCode: 'flowchart LR\n  a["API"] --> b[("DB")]',
        }),
      ),
      importMermaid: vi.fn().mockReturnValue(
        of({
          boardId: 'b-1',
          boardName: 'Test Board',
          boardPath: '/board/b-1',
          totalShapes: 2,
          totalFrames: 0,
          totalConnections: 1,
          upsertedShapeIds: ['a', 'b'],
          upsertedConnectionIds: ['c1'],
          deletedShapeIds: [],
          deletedConnectionIds: [],
        }),
      ),
    };
    mockSnackBar = { open: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [MermaidDrawerComponent],
      providers: [
        { provide: BoardService, useValue: mockBoardService },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(MermaidDrawerComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('boardId', 'b-1');
    fixture.detectChanges();
  });

  it('loads Mermaid export on init and applies edited code to canvas', () => {
    expect(mockBoardService.exportMermaid).toHaveBeenCalledWith('b-1', 'auto');
    expect(component.code()).toContain('flowchart LR');

    const appliedSpy = vi.fn();
    component.applied.subscribe(appliedSpy);

    component.code.set('flowchart TD\n  x --> y');
    component.isDirty.set(true);
    component.applyToCanvas();

    expect(mockBoardService.importMermaid).toHaveBeenCalledWith('b-1', {
      mermaidCode: 'flowchart TD\n  x --> y',
      replaceExisting: true,
    });
    expect(appliedSpy).toHaveBeenCalledTimes(1);
    expect(component.isDirty()).toBe(false);
  });

  it('surfaces backend validation errors on apply failure', () => {
    mockBoardService.importMermaid.mockReturnValue(
      throwError(() => ({ error: { detail: 'Unsupported Mermaid diagram header' } })),
    );

    component.code.set('pie title Invalid');
    component.applyToCanvas();

    expect(component.errorMessage()).toBe('Unsupported Mermaid diagram header');
  });

  it('seeds initialCode and initialError when opened from failed paste', () => {
    fixture.componentRef.setInput('initialCode', 'flowchart LR\n  broken');
    fixture.componentRef.setInput('initialError', 'Parse error');
    fixture.detectChanges();

    expect(component.code()).toBe('flowchart LR\n  broken');
    expect(component.errorMessage()).toBe('Parse error');
    expect(component.replaceExisting()).toBe(false);
  });
});

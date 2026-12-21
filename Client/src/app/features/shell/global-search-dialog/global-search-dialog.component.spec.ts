import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { BoardBackgroundType, BoardMode, BoardRole } from '../../../core/models/board.models';
import { AccountService } from '../../../core/services/account/account.service';
import { BoardService } from '../../../core/services/board/board.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { GlobalSearchDialogComponent } from './global-search-dialog.component';

describe('GlobalSearchDialogComponent', () => {
  let fixture: ComponentFixture<GlobalSearchDialogComponent>;
  let component: GlobalSearchDialogComponent;
  let mockDialogClose: ReturnType<typeof vi.fn>;
  let router: Router;

  const mockBoards = [
    {
      id: 'brd-1',
      name: 'System Architecture',
      description: 'Core topology diagram',
      ownerId: 'u-1',
      ownerUsername: 'alice',
      userRole: BoardRole.Owner,
      backgroundType: BoardBackgroundType.GridLines,
      backgroundColor: null,
      backgroundOpacity: 1,
      mode: BoardMode.Normal,
      memberCount: 2,
      createdAt: '2026-01-01T00:00:00Z',
      modifiedAt: '2026-01-02T00:00:00Z',
    },
  ];

  const mockBoardService = {
    getBoards: vi.fn().mockReturnValue(of(mockBoards)),
    createBoard: vi.fn(),
  };

  beforeEach(async () => {
    mockDialogClose = vi.fn();
    mockBoardService.getBoards.mockClear();

    await TestBed.configureTestingModule({
      imports: [GlobalSearchDialogComponent],
      providers: [
        provideRouter([]),
        { provide: MatDialogRef, useValue: { close: mockDialogClose } },
        {
          provide: MatDialog,
          useValue: { open: vi.fn().mockReturnValue({ afterClosed: () => of(undefined) }) },
        },
        { provide: BoardService, useValue: mockBoardService },
        { provide: AccountService, useValue: { openAccountSettingsDialog: vi.fn() } },
        { provide: ThemeService, useValue: { openThemeSettingsDialog: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    router = TestBed.inject(Router);
    vi.spyOn(router, 'navigate').mockResolvedValue(true);

    fixture = TestBed.createComponent(GlobalSearchDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads boards and renders Quick Actions and Boards sections', () => {
    expect(mockBoardService.getBoards).toHaveBeenCalled();
    const text = fixture.nativeElement.textContent;
    expect(text).toContain('Quick Actions');
    expect(text).toContain('Boards');
    expect(text).toContain('New Board');
    expect(text).toContain('System Architecture');
  });

  it('filters boards by query, shows empty state, and supports clear + keyboard Enter navigation', () => {
    const input = fixture.nativeElement.querySelector(
      '[data-testid="global-search-input"]',
    ) as HTMLInputElement;
    input.value = 'architecture';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('System Architecture');
    expect(fixture.nativeElement.textContent).not.toContain('Customize Theme...');

    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }));
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', bubbles: true }));
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    expect(mockDialogClose).toHaveBeenCalledTimes(1);
    expect(router.navigate).toHaveBeenCalledWith(['/board', 'brd-1']);

    input.value = 'xyznomatch';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No matches for "xyznomatch"');

    component.clearQuery();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('New Board');
  });
});

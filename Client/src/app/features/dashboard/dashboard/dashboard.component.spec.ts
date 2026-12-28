import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import {
  BoardBackgroundType,
  BoardMode,
  BoardRole,
  BoardSummaryDto,
} from '../../../core/models/board.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { BoardService } from '../../../core/services/board/board.service';
import { DashboardComponent } from './dashboard.component';

describe('DashboardComponent', () => {
  let component: DashboardComponent;
  let fixture: ComponentFixture<DashboardComponent>;

  const mockBoards: BoardSummaryDto[] = [
    {
      id: 'b-1',
      name: 'System Design',
      description: 'Microservices diagram',
      ownerId: 'u-1',
      ownerUsername: 'alice',
      userRole: BoardRole.Owner,
      backgroundType: BoardBackgroundType.GridLines,
      backgroundColor: '#ffffff',
      backgroundOpacity: 1,
      mode: BoardMode.Normal,
      memberCount: 2,
      createdAt: '2026-10-10T00:00:00Z',
      modifiedAt: '2026-10-10T00:00:00Z',
    },
    {
      id: 'b-2',
      name: 'User Flow',
      description: 'Signup and onboarding',
      ownerId: 'u-2',
      ownerUsername: 'bob',
      userRole: BoardRole.Editor,
      backgroundType: BoardBackgroundType.GridDots,
      backgroundColor: '#ffffff',
      backgroundOpacity: 1,
      mode: BoardMode.Normal,
      memberCount: 3,
      createdAt: '2026-10-10T00:00:00Z',
      modifiedAt: '2026-10-10T00:00:00Z',
    },
  ];

  let mockBoardService: {
    getBoards: ReturnType<typeof vi.fn>;
    createBoard: ReturnType<typeof vi.fn>;
    deleteBoard: ReturnType<typeof vi.fn>;
    getBoardThumbnailSvg: ReturnType<typeof vi.fn>;
    duplicateBoard: ReturnType<typeof vi.fn>;
    favoriteBoard: ReturnType<typeof vi.fn>;
    unfavoriteBoard: ReturnType<typeof vi.fn>;
  };

  let mockAuthService: {
    currentUser: ReturnType<typeof vi.fn>;
    hasRole: ReturnType<typeof vi.fn>;
  };

  let mockRouter: {
    navigate: ReturnType<typeof vi.fn>;
  };

  let mockDialog: {
    open: ReturnType<typeof vi.fn>;
  };

  let mockSnackBar: {
    open: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
    mockBoardService = {
      getBoards: vi.fn().mockReturnValue(of(mockBoards)),
      createBoard: vi.fn().mockReturnValue(
        of({
          id: 'b-new',
          name: 'Brand New Board',
          description: null,
          ownerId: 'u-1',
          ownerUsername: 'alice',
          userRole: BoardRole.Owner,
          backgroundType: BoardBackgroundType.GridLines,
          backgroundColor: '#ffffff',
          backgroundOpacity: 1,
          mode: BoardMode.Normal,
          thinkModeConfigJson: null,
          createdAt: '2026-10-10T00:00:00Z',
          modifiedAt: '2026-10-10T00:00:00Z',
          members: [],
        }),
      ),
      deleteBoard: vi.fn().mockReturnValue(of(undefined)),
      getBoardThumbnailSvg: vi
        .fn()
        .mockReturnValue(of('<svg xmlns="http://www.w3.org/2000/svg"></svg>')),
      duplicateBoard: vi.fn().mockReturnValue(
        of({
          id: 'b-copy',
          name: 'System Design (Copy)',
        }),
      ),
      favoriteBoard: vi.fn().mockReturnValue(of({ boardId: 'b-1', isFavorite: true })),
      unfavoriteBoard: vi.fn().mockReturnValue(of({ boardId: 'b-1', isFavorite: false })),
    };

    mockAuthService = {
      currentUser: vi.fn().mockReturnValue({
        id: 'u-1',
        email: 'alice@example.com',
        username: 'alice',
        isAdmin: false,
        role: 'User',
      }),
      hasRole: vi.fn().mockReturnValue(true),
    };

    mockRouter = {
      navigate: vi.fn(),
    };

    mockDialog = {
      open: vi.fn(),
    };

    mockSnackBar = {
      open: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [DashboardComponent],
      providers: [
        { provide: BoardService, useValue: mockBoardService },
        { provide: AuthService, useValue: mockAuthService },
        { provide: Router, useValue: mockRouter },
        { provide: MatDialog, useValue: mockDialog },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(DashboardComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create the component and load boards', () => {
    expect(component).toBeTruthy();
    expect(mockBoardService.getBoards).toHaveBeenCalled();
    expect(component['boards']().length).toBe(2);
  });

  it('should filter boards based on search query', () => {
    component['searchQuery'].set('System');
    expect(component['filteredBoards']().length).toBe(1);
    expect(component['filteredBoards']()[0].name).toBe('System Design');

    component['searchQuery'].set('onboarding');
    expect(component['filteredBoards']().length).toBe(1);
    expect(component['filteredBoards']()[0].name).toBe('User Flow');

    component['searchQuery'].set('nonexistent');
    expect(component['filteredBoards']().length).toBe(0);
  });

  it('should filter by role, sort boards, and reset filters', () => {
    component['selectedRole'].set(BoardRole.Editor);
    expect(component['filteredBoards']().length).toBe(1);
    expect(component['filteredBoards']()[0].name).toBe('User Flow');

    component.resetFilters();
    expect(component['selectedRole']()).toBe('all');
    expect(component['filteredBoards']().length).toBe(2);

    component['sortBy'].set('name');
    expect(component['filteredBoards']().map((b) => b.name)).toEqual([
      'System Design',
      'User Flow',
    ]);

    component['searchQuery'].set('User');
    component.clearSearch();
    expect(component['searchQuery']()).toBe('');
  });

  it('should navigate to board on click', () => {
    component.navigateToBoard('b-1');
    expect(mockRouter.navigate).toHaveBeenCalledWith(['/board', 'b-1']);
  });

  it('should delete board when confirmed', () => {
    mockDialog.open.mockReturnValue({
      afterClosed: () => of(true),
    });

    component.deleteBoard(mockBoards[0]);

    expect(mockBoardService.deleteBoard).toHaveBeenCalledWith('b-1');
    expect(component['boards']().length).toBe(1);
    expect(mockSnackBar.open).toHaveBeenCalled();
  });

  it('should load cached boards from localStorage when API request fails offline', () => {
    localStorage.setItem('opendiagrammer_boards_cache', JSON.stringify(mockBoards));
    mockBoardService.getBoards.mockReturnValue(throwError(() => new Error('Offline')));

    component.loadBoards();

    expect(component['isShowingOfflineCache']()).toBe(true);
    expect(component['errorMessage']()).toBeNull();
    expect(component['boards']().length).toBe(2);
    localStorage.removeItem('opendiagrammer_boards_cache');
  });

  it('should toggle favorite state optimistically and filter starred boards', () => {
    const evt = { stopPropagation: vi.fn() } as unknown as Event;
    component.toggleFavorite(mockBoards[0], evt);
    expect(evt.stopPropagation).toHaveBeenCalled();
    expect(mockBoardService.favoriteBoard).toHaveBeenCalledWith('b-1');
    expect(component['boards']()[0].isFavorite).toBe(true);

    component.toggleFavoritesFilter();
    expect(component['filteredBoards']().map((b) => b.id)).toEqual(['b-1']);
  });

  it('should duplicate a board and reload the list', () => {
    component.duplicateBoard(mockBoards[0]);
    expect(mockBoardService.duplicateBoard).toHaveBeenCalledWith('b-1');
    expect(mockSnackBar.open).toHaveBeenCalled();
  });
});

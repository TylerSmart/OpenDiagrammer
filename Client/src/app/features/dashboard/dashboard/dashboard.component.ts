import { DatePipe } from '@angular/common';
import { Component, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { DomSanitizer, SafeUrl } from '@angular/platform-browser';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatChipSelectionChange, MatChipsModule } from '@angular/material/chips';
import { MatRippleModule } from '@angular/material/core';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router } from '@angular/router';
import { APP_STORAGE_PREFIX } from '../../../app.branding';
import {
  BoardBackgroundType,
  BoardMode,
  BoardRole,
  BoardSummaryDto,
  CreateBoardRequest,
  canDeleteBoard,
  canManageBoardSettings,
  canManageMembers,
  getRoleName,
} from '../../../core/models/board.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { BoardService } from '../../../core/services/board/board.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import {
  parseBooleanFlagParam,
  parseEnumParam,
  queryParamsMatch,
} from '../../../core/utils/query-param-state';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import {
  BoardMembersDialogComponent,
  BoardMembersDialogData,
} from '../../board/board-members-dialog/board-members-dialog.component';
import {
  BoardSettingsDialogComponent,
  BoardSettingsDialogData,
  BoardSettingsDialogResult,
} from '../../board/board-settings-dialog/board-settings-dialog.component';
import { NON_BLANK_BOARD_TEMPLATES } from '../board-templates';
import {
  CreateBoardDialogComponent,
  CreateBoardDialogData,
} from '../create-board-dialog/create-board-dialog.component';

export type DashboardSortOption = 'modified' | 'name' | 'created';

export interface RoleFilterOption {
  role: BoardRole;
  label: string;
  count: number;
}

const BOARDS_CACHE_KEY = `${APP_STORAGE_PREFIX}_boards_cache`;

@Component({
  imports: [
    DatePipe,
    MatCardModule,
    MatChipsModule,
    MatButtonModule,
    MatRippleModule,
    MatIconModule,
    MatMenuModule,
    MatTooltipModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatDividerModule,
    MatProgressSpinnerModule,
  ],
  selector: 'app-dashboard',
  styleUrl: './dashboard.component.scss',
  templateUrl: './dashboard.component.html',
})
export class DashboardComponent implements OnInit {
  private readonly authService = inject(AuthService);
  private readonly boardService = inject(BoardService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly themeService = inject(ThemeService, { optional: true });
  private readonly sanitizer = inject(DomSanitizer);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly quickTemplates = NON_BLANK_BOARD_TEMPLATES;
  protected readonly boards = signal<BoardSummaryDto[]>([]);
  protected readonly thumbnails = signal<Record<string, SafeUrl>>({});
  protected readonly searchQuery = signal<string>('');
  protected readonly selectedRole = signal<BoardRole | 'all'>('all');
  protected readonly favoritesOnly = signal<boolean>(false);
  protected readonly sortBy = signal<DashboardSortOption>('modified');
  protected readonly isLoading = signal<boolean>(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly isShowingOfflineCache = signal<boolean>(false);
  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  protected readonly canCreateBoard = computed(() => this.authService.hasRole('User', 'Admin'));
  protected readonly showAllInstanceBoards = signal<boolean>(false);
  private lastThumbnailTheme: boolean | null = null;
  private initializedQueryParams = false;

  protected readonly BoardBackgroundType = BoardBackgroundType;
  protected readonly BoardMode = BoardMode;
  protected readonly BoardRole = BoardRole;
  protected readonly getRoleName = getRoleName;
  protected readonly canManageSettings = canManageBoardSettings;
  protected readonly canManageMembers = canManageMembers;
  protected readonly canDelete = canDeleteBoard;

  protected readonly favoriteCount = computed(
    () => this.boards().filter((b) => Boolean(b.isFavorite)).length,
  );

  constructor() {
    effect(() => {
      const isDark = this.themeService?.isDark() ?? false;
      if (this.lastThumbnailTheme !== null && this.lastThumbnailTheme !== isDark) {
        const list = untracked(() => this.boards());
        this.loadThumbnails(list, isDark);
      }
      this.lastThumbnailTheme = isDark;
    });
  }

  protected readonly roleFilterOptions = computed<RoleFilterOption[]>(() => {
    const counts = new Map<BoardRole, number>();
    for (const board of this.boards()) {
      counts.set(board.userRole, (counts.get(board.userRole) ?? 0) + 1);
    }
    const orderedRoles: BoardRole[] = [
      BoardRole.Owner,
      BoardRole.Admin,
      BoardRole.Editor,
      BoardRole.Viewer,
    ];
    return orderedRoles
      .filter((role) => (counts.get(role) ?? 0) > 0)
      .map((role) => ({
        role,
        label: getRoleName(role),
        count: counts.get(role) ?? 0,
      }));
  });

  protected readonly hasActiveFilters = computed(
    () =>
      this.searchQuery().trim().length > 0 || this.selectedRole() !== 'all' || this.favoritesOnly(),
  );

  protected readonly filteredBoards = computed(() => {
    const query = this.searchQuery().toLowerCase().trim();
    const roleFilter = this.selectedRole();
    const starredOnly = this.favoritesOnly();
    const sort = this.sortBy();

    const filtered = this.boards().filter((b) => {
      if (starredOnly && !b.isFavorite) {
        return false;
      }
      if (roleFilter !== 'all' && b.userRole !== roleFilter) {
        return false;
      }
      if (!query) {
        return true;
      }
      return (
        b.name.toLowerCase().includes(query) ||
        (b.description && b.description.toLowerCase().includes(query))
      );
    });

    return [...filtered].sort((a, b) => {
      if (sort === 'name') {
        return a.name.localeCompare(b.name);
      }
      if (sort === 'created') {
        return new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime();
      }
      return new Date(b.modifiedAt).getTime() - new Date(a.modifiedAt).getTime();
    });
  });

  ngOnInit(): void {
    this.hydrateFiltersFromQueryParams();
    this.initializedQueryParams = true;
    this.loadBoards();
  }

  private hydrateFiltersFromQueryParams(): void {
    const params = this.route?.snapshot?.queryParamMap;
    if (!params) {
      return;
    }

    const q = params.get('q');
    if (q) {
      this.searchQuery.set(q);
    }

    const roleRaw = params.get('role');
    if (roleRaw) {
      const parsedRole = parseEnumParam(roleRaw, ['owner', 'admin', 'editor', 'viewer'], 'owner');
      const roleMap: Record<string, BoardRole> = {
        owner: BoardRole.Owner,
        admin: BoardRole.Admin,
        editor: BoardRole.Editor,
        viewer: BoardRole.Viewer,
      };
      if (roleRaw in roleMap) {
        this.selectedRole.set(roleMap[parsedRole]);
      }
    }

    this.sortBy.set(
      parseEnumParam<DashboardSortOption>(
        params.get('sort'),
        ['modified', 'name', 'created'],
        'modified',
      ),
    );
    this.favoritesOnly.set(parseBooleanFlagParam(params.get('starred')));

    if (params.get('scope') === 'all' && this.isAdmin()) {
      this.showAllInstanceBoards.set(true);
    }
  }

  private syncQueryParams(): void {
    if (!this.initializedQueryParams || !this.route) {
      return;
    }

    const role = this.selectedRole();
    const roleParam = role === 'all' ? null : getRoleName(role).toLowerCase();
    const sort = this.sortBy();
    const nextParams: Record<string, string | null> = {
      q: this.searchQuery().trim() || null,
      role: roleParam,
      sort: sort === 'modified' ? null : sort,
      starred: this.favoritesOnly() ? '1' : null,
      scope: this.showAllInstanceBoards() && this.isAdmin() ? 'all' : null,
    };

    const current = this.route.snapshot?.queryParamMap;
    if (current && queryParamsMatch(current, nextParams)) {
      return;
    }

    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: nextParams,
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  loadBoards(): void {
    this.isLoading.set(true);
    this.errorMessage.set(null);
    this.isShowingOfflineCache.set(false);

    const includeAll = this.showAllInstanceBoards() && this.isAdmin();
    this.boardService.getBoards(includeAll).subscribe({
      next: (list) => {
        this.boards.set(list);
        this.isLoading.set(false);
        this.loadThumbnails(list, this.themeService?.isDark() ?? false);
        if (!includeAll && typeof localStorage !== 'undefined') {
          try {
            localStorage.setItem(BOARDS_CACHE_KEY, JSON.stringify(list));
          } catch {
            // Ignore quota errors
          }
        }
      },
      error: (err) => {
        if (!includeAll && typeof localStorage !== 'undefined') {
          try {
            const cached = localStorage.getItem(BOARDS_CACHE_KEY);
            if (cached) {
              const parsed = JSON.parse(cached) as BoardSummaryDto[];
              if (Array.isArray(parsed)) {
                this.boards.set(parsed);
                this.isShowingOfflineCache.set(true);
                this.isLoading.set(false);
                return;
              }
            }
          } catch {
            // Ignore malformed cached boards JSON
          }
        }
        this.isLoading.set(false);
        this.errorMessage.set(err?.error?.detail || err?.error?.title || 'Failed to load boards.');
      },
    });
  }

  private loadThumbnails(list: BoardSummaryDto[], isDark: boolean): void {
    if (typeof this.boardService.getBoardThumbnailSvg !== 'function') {
      return;
    }

    const activeIds = new Set(list.map((b) => b.id));
    this.thumbnails.update((prev) => {
      const next: Record<string, SafeUrl> = {};
      for (const [id, url] of Object.entries(prev)) {
        if (activeIds.has(id)) {
          next[id] = url;
        }
      }
      return next;
    });

    for (const board of list.slice(0, 24)) {
      this.boardService.getBoardThumbnailSvg(board.id, isDark).subscribe({
        next: (svg) => {
          if (!svg) {
            return;
          }
          const dataUrl = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}`;
          this.thumbnails.update((prev) => ({
            ...prev,
            [board.id]: this.sanitizer.bypassSecurityTrustUrl(dataUrl),
          }));
        },
        error: () => {
          // Silently keep decorative fallback preview
        },
      });
    }
  }

  toggleAllInstanceBoards(): void {
    this.showAllInstanceBoards.update((current) => !current);
    this.syncQueryParams();
    this.loadBoards();
  }

  onSearchChange(event: Event): void {
    const target = event.target as HTMLInputElement;
    this.searchQuery.set(target.value);
    this.syncQueryParams();
  }

  setRoleFilter(role: BoardRole | 'all'): void {
    this.selectedRole.set(role);
    this.syncQueryParams();
  }

  onFavoritesChipSelection(event: MatChipSelectionChange): void {
    if (!event.isUserInput) {
      return;
    }
    this.favoritesOnly.set(event.selected);
    this.syncQueryParams();
  }

  onRoleChipChange(role: BoardRole | 'all' | null | undefined): void {
    this.setRoleFilter(role ?? 'all');
  }

  setSortBy(sort: DashboardSortOption): void {
    this.sortBy.set(sort);
    this.syncQueryParams();
  }

  toggleFavoritesFilter(): void {
    this.favoritesOnly.update((prev) => !prev);
    this.syncQueryParams();
  }

  toggleFavorite(board: BoardSummaryDto, event: Event): void {
    event.stopPropagation();
    const nextValue = !board.isFavorite;
    this.boards.update((list) =>
      list.map((b) => (b.id === board.id ? { ...b, isFavorite: nextValue } : b)),
    );

    const req$ = nextValue
      ? this.boardService.favoriteBoard(board.id)
      : this.boardService.unfavoriteBoard(board.id);

    req$.subscribe({
      error: () => {
        this.boards.update((list) =>
          list.map((b) => (b.id === board.id ? { ...b, isFavorite: !nextValue } : b)),
        );
        this.snackBar.open('Failed to update starred status.', 'Close', { duration: 3000 });
      },
    });
  }

  duplicateBoard(board: BoardSummaryDto): void {
    this.boardService.duplicateBoard(board.id).subscribe({
      next: (copy) => {
        const ref = this.snackBar.open(`Duplicated "${copy.name}"`, 'Open', { duration: 4000 });
        ref?.onAction?.().subscribe(() => this.navigateToBoard(copy.id));
        this.loadBoards();
      },
      error: (err) => {
        this.snackBar.open(err?.error?.detail || 'Failed to duplicate board', 'Close', {
          duration: 4000,
        });
      },
    });
  }

  clearSearch(): void {
    this.searchQuery.set('');
    this.syncQueryParams();
  }

  resetFilters(): void {
    this.searchQuery.set('');
    this.selectedRole.set('all');
    this.favoritesOnly.set(false);
    this.syncQueryParams();
  }

  getBackgroundLabel(type: BoardBackgroundType): string {
    switch (type) {
      case BoardBackgroundType.GridLines:
        return 'Grid';
      case BoardBackgroundType.GridDots:
        return 'Dots';
      case BoardBackgroundType.None:
        return 'Blank';
      default:
        return 'Grid';
    }
  }

  getBackgroundClass(type: BoardBackgroundType): string {
    switch (type) {
      case BoardBackgroundType.GridLines:
        return 'preview-grid-lines';
      case BoardBackgroundType.GridDots:
        return 'preview-grid-dots';
      case BoardBackgroundType.None:
        return 'preview-blank';
      default:
        return 'preview-grid-lines';
    }
  }

  openCreateBoardDialog(initialTemplateId?: string): void {
    const dialogRef = this.dialog.open<
      CreateBoardDialogComponent,
      CreateBoardDialogData,
      CreateBoardRequest
    >(CreateBoardDialogComponent, {
      width: '520px',
      maxWidth: '95vw',
      data: initialTemplateId ? { initialTemplateId } : undefined,
    });

    dialogRef.afterClosed().subscribe((result: CreateBoardRequest | undefined) => {
      if (!result) {
        return;
      }

      this.boardService.createBoard(result).subscribe({
        next: (newBoard) => {
          this.snackBar.open(`Board "${newBoard.name}" created`, 'Close', {
            duration: 3000,
          });
          this.navigateToBoard(newBoard.id);
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to create board', 'Close', {
            duration: 4000,
          });
        },
      });
    });
  }

  openSettingsDialog(board: BoardSummaryDto): void {
    const isOwner = board.userRole === BoardRole.Owner;
    const isAdmin = board.userRole === BoardRole.Admin;

    const dialogRef = this.dialog.open<
      BoardSettingsDialogComponent,
      BoardSettingsDialogData,
      BoardSettingsDialogResult
    >(BoardSettingsDialogComponent, {
      width: '520px',
      maxWidth: '95vw',
      data: {
        board,
        isOwner,
        isAdmin,
      },
    });

    dialogRef.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }

      if (result.action === 'deleted') {
        this.boards.update((list) => list.filter((b) => b.id !== board.id));
      } else if (result.action === 'updated' || result.action === 'transferred') {
        this.loadBoards();
      }
    });
  }

  openMembersDialog(board: BoardSummaryDto): void {
    const currentUser = this.authService.currentUser();
    const dialogRef = this.dialog.open<
      BoardMembersDialogComponent,
      BoardMembersDialogData,
      boolean
    >(BoardMembersDialogComponent, {
      width: '560px',
      maxWidth: '95vw',
      data: {
        boardId: board.id,
        currentUserRole: board.userRole,
        currentUserId: currentUser?.id || '',
      },
    });

    dialogRef.afterClosed().subscribe((hasChanges) => {
      if (hasChanges) {
        this.loadBoards();
      }
    });
  }

  deleteBoard(board: BoardSummaryDto): void {
    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Board',
        message: `Are you sure you want to delete "${board.name}"? This action cannot be undone.`,
        confirmText: 'Delete',
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed) => {
      if (!confirmed) {
        return;
      }

      this.boardService.deleteBoard(board.id).subscribe({
        next: () => {
          this.boards.update((list) => list.filter((b) => b.id !== board.id));
          this.snackBar.open(`Board "${board.name}" deleted`, 'Close', {
            duration: 3000,
          });
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to delete board', 'Close', {
            duration: 4000,
          });
        },
      });
    });
  }

  navigateToBoard(id: string): void {
    this.router.navigate(['/board', id]);
  }
}

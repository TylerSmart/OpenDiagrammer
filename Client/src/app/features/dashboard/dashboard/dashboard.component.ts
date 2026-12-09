import { DatePipe } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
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
import { Router } from '@angular/router';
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
import { CreateBoardDialogComponent } from '../create-board-dialog/create-board-dialog.component';

export type DashboardSortOption = 'modified' | 'name' | 'created';

export interface RoleFilterOption {
  role: BoardRole;
  label: string;
  count: number;
}

@Component({
  imports: [
    DatePipe,
    MatCardModule,
    MatButtonModule,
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
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly boards = signal<BoardSummaryDto[]>([]);
  protected readonly searchQuery = signal<string>('');
  protected readonly selectedRole = signal<BoardRole | 'all'>('all');
  protected readonly sortBy = signal<DashboardSortOption>('modified');
  protected readonly isLoading = signal<boolean>(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  protected readonly canCreateBoard = computed(() => this.authService.hasRole('User', 'Admin'));
  protected readonly showAllInstanceBoards = signal<boolean>(false);

  protected readonly BoardBackgroundType = BoardBackgroundType;
  protected readonly BoardMode = BoardMode;
  protected readonly BoardRole = BoardRole;
  protected readonly getRoleName = getRoleName;
  protected readonly canManageSettings = canManageBoardSettings;
  protected readonly canManageMembers = canManageMembers;
  protected readonly canDelete = canDeleteBoard;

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
    () => this.searchQuery().trim().length > 0 || this.selectedRole() !== 'all',
  );

  protected readonly filteredBoards = computed(() => {
    const query = this.searchQuery().toLowerCase().trim();
    const roleFilter = this.selectedRole();
    const sort = this.sortBy();

    const filtered = this.boards().filter((b) => {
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
    this.loadBoards();
  }

  loadBoards(): void {
    this.isLoading.set(true);
    this.errorMessage.set(null);

    this.boardService.getBoards(this.showAllInstanceBoards() && this.isAdmin()).subscribe({
      next: (list) => {
        this.boards.set(list);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.errorMessage.set(err?.error?.detail || err?.error?.title || 'Failed to load boards.');
      },
    });
  }

  toggleAllInstanceBoards(): void {
    this.showAllInstanceBoards.update((current) => !current);
    this.loadBoards();
  }

  onSearchChange(event: Event): void {
    const target = event.target as HTMLInputElement;
    this.searchQuery.set(target.value);
  }

  clearSearch(): void {
    this.searchQuery.set('');
  }

  resetFilters(): void {
    this.searchQuery.set('');
    this.selectedRole.set('all');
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

  openCreateBoardDialog(): void {
    const dialogRef = this.dialog.open(CreateBoardDialogComponent, {
      width: '480px',
      maxWidth: '95vw',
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

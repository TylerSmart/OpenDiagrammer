import { A11yModule } from '@angular/cdk/a11y';
import {
  Component,
  ElementRef,
  OnInit,
  ViewChild,
  afterNextRender,
  computed,
  inject,
  signal,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatListModule } from '@angular/material/list';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router } from '@angular/router';
import {
  BoardMode,
  BoardSummaryDto,
  CreateBoardRequest,
  getRoleName,
} from '../../../core/models/board.models';
import { AccountService } from '../../../core/services/account/account.service';
import { BoardService } from '../../../core/services/board/board.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { CreateBoardDialogComponent } from '../../dashboard/create-board-dialog/create-board-dialog.component';

export type SearchSectionLabel = 'Quick Actions' | 'Boards';

export type SpotlightItem =
  | {
      readonly kind: 'action';
      readonly section: 'Quick Actions';
      readonly id: 'new-board' | 'my-boards' | 'customize-theme' | 'account-settings';
      readonly title: string;
      readonly subtitle: string;
      readonly icon: string;
      readonly badge: string;
    }
  | {
      readonly kind: 'board';
      readonly section: 'Boards';
      readonly id: string;
      readonly title: string;
      readonly subtitle: string;
      readonly icon: string;
      readonly badge: string;
      readonly boardId: string;
    };

const QUICK_ACTIONS: readonly Extract<SpotlightItem, { kind: 'action' }>[] = [
  {
    kind: 'action',
    section: 'Quick Actions',
    id: 'new-board',
    title: 'New Board',
    subtitle: 'Create a new collaborative whiteboard diagram',
    icon: 'add_circle',
    badge: 'Action',
  },
  {
    kind: 'action',
    section: 'Quick Actions',
    id: 'my-boards',
    title: 'My Boards',
    subtitle: 'Browse all diagrams and shared boards',
    icon: 'space_dashboard',
    badge: 'Navigate',
  },
  {
    kind: 'action',
    section: 'Quick Actions',
    id: 'customize-theme',
    title: 'Customize Theme...',
    subtitle: 'Switch light, dark, or accent theme palette',
    icon: 'palette',
    badge: 'Action',
  },
  {
    kind: 'action',
    section: 'Quick Actions',
    id: 'account-settings',
    title: 'Account Settings',
    subtitle: 'Manage profile, API tokens, and security',
    icon: 'manage_accounts',
    badge: 'Action',
  },
];

/** Global Spotlight search & quick command dialog for OpenDiagrammer boards. */
@Component({
  imports: [
    A11yModule,
    MatButtonModule,
    MatDividerModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatListModule,
    MatProgressSpinnerModule,
  ],
  selector: 'app-global-search-dialog',
  templateUrl: './global-search-dialog.component.html',
  styleUrl: './global-search-dialog.component.scss',
  host: {
    '(keydown.arrowdown)': 'onArrowDown($event)',
    '(keydown.arrowup)': 'onArrowUp($event)',
    '(keydown.enter)': 'onEnter($event)',
  },
})
export class GlobalSearchDialogComponent implements OnInit {
  private readonly hostRef = inject(ElementRef<HTMLElement>);
  private readonly boardService = inject(BoardService);
  private readonly accountService = inject(AccountService);
  private readonly themeService = inject(ThemeService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly router = inject(Router);
  protected readonly dialogRef = inject(MatDialogRef<GlobalSearchDialogComponent>);

  @ViewChild('searchInput') private readonly searchInputRef?: ElementRef<HTMLInputElement>;

  protected readonly query = signal('');
  protected readonly isLoading = signal(false);
  protected readonly activeIndex = signal(0);
  protected readonly boards = signal<readonly BoardSummaryDto[]>([]);

  protected readonly entries = computed<readonly SpotlightItem[]>(() => {
    const q = this.query().trim().toLowerCase();
    const matchedActions = q
      ? QUICK_ACTIONS.filter(
          (a) => a.title.toLowerCase().includes(q) || a.subtitle.toLowerCase().includes(q),
        )
      : [...QUICK_ACTIONS];

    const matchedBoards: SpotlightItem[] = this.boards()
      .filter((b) => {
        if (!q) {
          return true;
        }
        const roleLabel = getRoleName(b.userRole).toLowerCase();
        return (
          b.name.toLowerCase().includes(q) ||
          (b.description?.toLowerCase().includes(q) ?? false) ||
          b.ownerUsername.toLowerCase().includes(q) ||
          roleLabel.includes(q)
        );
      })
      .slice(0, 12)
      .map((b) => {
        const modeTag = b.mode === BoardMode.ThinkMode ? 'Think Mode • ' : '';
        return {
          kind: 'board' as const,
          section: 'Boards' as const,
          id: b.id,
          title: b.name,
          subtitle: b.description?.trim()
            ? b.description
            : `${modeTag}${b.memberCount} member${b.memberCount === 1 ? '' : 's'} • Owner: ${b.ownerUsername}`,
          icon: b.mode === BoardMode.ThinkMode ? 'psychology' : 'draw',
          badge: getRoleName(b.userRole),
          boardId: b.id,
        };
      });

    return [...matchedActions, ...matchedBoards];
  });

  constructor() {
    afterNextRender(() => {
      this.searchInputRef?.nativeElement.focus();
    });
  }

  ngOnInit(): void {
    this.isLoading.set(true);
    this.boardService.getBoards().subscribe({
      next: (list) => {
        this.boards.set(list);
        this.isLoading.set(false);
      },
      error: () => {
        this.isLoading.set(false);
      },
    });
  }

  onQueryInput(event: Event): void {
    const val = (event.target as HTMLInputElement).value;
    this.query.set(val);
    this.activeIndex.set(0);
  }

  clearQuery(): void {
    this.query.set('');
    this.activeIndex.set(0);
    this.searchInputRef?.nativeElement.focus();
  }

  onArrowDown(event: Event): void {
    event.preventDefault();
    const count = this.entries().length;
    if (count > 0) {
      this.activeIndex.update((i) => (i + 1) % count);
      this.scrollActiveIntoView();
    }
  }

  onArrowUp(event: Event): void {
    event.preventDefault();
    const count = this.entries().length;
    if (count > 0) {
      this.activeIndex.update((i) => (i - 1 + count) % count);
      this.scrollActiveIntoView();
    }
  }

  onEnter(event: Event): void {
    const target = event.target as HTMLElement | null;
    if (target?.tagName === 'BUTTON') {
      return;
    }
    const items = this.entries();
    const idx = this.activeIndex();
    if (idx >= 0 && idx < items.length) {
      event.preventDefault();
      this.activateItem(items[idx]);
    }
  }

  private scrollActiveIntoView(): void {
    setTimeout(() => {
      const activeEl = this.hostRef.nativeElement.querySelector(
        '.result-item.active',
      ) as HTMLElement | null;
      if (typeof activeEl?.scrollIntoView === 'function') {
        activeEl.scrollIntoView({ block: 'nearest' });
      }
    });
  }

  activateItem(item: SpotlightItem): void {
    if (item.kind === 'board') {
      this.dialogRef.close();
      void this.router.navigate(['/board', item.boardId]);
      return;
    }

    this.dialogRef.close();
    switch (item.id) {
      case 'my-boards':
        void this.router.navigate(['/dashboard']);
        break;
      case 'customize-theme':
        this.themeService.openThemeSettingsDialog();
        break;
      case 'account-settings':
        this.accountService.openAccountSettingsDialog();
        break;
      case 'new-board':
        this.openCreateBoardFlow();
        break;
    }
  }

  private openCreateBoardFlow(): void {
    const ref = this.dialog.open(CreateBoardDialogComponent, {
      width: '480px',
      maxWidth: '95vw',
    });
    ref.afterClosed().subscribe((req: CreateBoardRequest | undefined) => {
      if (!req) {
        return;
      }
      this.boardService.createBoard(req).subscribe({
        next: (created) => {
          this.snackBar.open(`Board "${created.name}" created`, 'Close', { duration: 3000 });
          void this.router.navigate(['/board', created.id]);
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to create board', 'Close', {
            duration: 4000,
          });
        },
      });
    });
  }
}

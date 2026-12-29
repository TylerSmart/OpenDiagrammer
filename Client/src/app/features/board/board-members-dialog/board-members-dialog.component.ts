import { A11yModule } from '@angular/cdk/a11y';
import { NgTemplateOutlet } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import {
  MAT_DIALOG_DATA,
  MatDialog,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatListModule } from '@angular/material/list';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTabsModule } from '@angular/material/tabs';
import {
  BoardMemberDto,
  BoardRole,
  BoardShareLinkDto,
  canManageMembers,
  getRoleName,
} from '../../../core/models/board.models';
import { BoardService } from '../../../core/services/board/board.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import { UserSearchFieldComponent } from '../../../shared/components/user-search-field/user-search-field.component';

export interface BoardMembersDialogData {
  boardId: string;
  currentUserRole: BoardRole;
  currentUserId: string;
  boardName?: string;
  frames?: { id: string; title: string }[];
}

@Component({
  imports: [
    A11yModule,
    NgTemplateOutlet,
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatCardModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatInputModule,
    MatListModule,
    MatSelectModule,
    MatTabsModule,
    MatButtonModule,
    MatIconModule,
    MatProgressSpinnerModule,
    UserSearchFieldComponent,
  ],
  selector: 'app-board-members-dialog',
  templateUrl: './board-members-dialog.component.html',
  styleUrl: './board-members-dialog.component.scss',
})
export class BoardMembersDialogComponent implements OnInit {
  protected readonly data = inject<BoardMembersDialogData>(MAT_DIALOG_DATA);
  protected readonly dialogRef = inject(MatDialogRef<BoardMembersDialogComponent>);
  private readonly boardService = inject(BoardService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly dialog = inject(MatDialog);

  protected readonly BoardRole = BoardRole;
  protected readonly getRoleName = getRoleName;

  protected readonly members = signal<BoardMemberDto[]>([]);
  protected readonly excludedUserIds = computed<readonly string[]>(() =>
    this.members().map((m) => m.userId),
  );
  protected readonly isLoading = signal<boolean>(false);
  protected readonly isAdding = signal<boolean>(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly hasChanges = signal<boolean>(false);

  protected readonly shareLinks = signal<BoardShareLinkDto[]>([]);
  protected readonly shareLinksLoaded = signal<boolean>(false);
  protected readonly isLoadingShareLinks = signal<boolean>(false);
  protected readonly isCreatingShareLink = signal<boolean>(false);
  protected readonly shareLinkLabel = signal<string>('');
  protected readonly shareLinkFrameId = signal<string>('');
  protected readonly shareLinkExpiresInDays = signal<number | null>(null);
  protected readonly shareLinkAllowEmbed = signal<boolean>(true);

  protected readonly addMemberForm = new FormGroup({
    emailOrUsername: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required],
    }),
    role: new FormControl<BoardRole>(BoardRole.Editor, {
      nonNullable: true,
      validators: [Validators.required],
    }),
  });

  ngOnInit(): void {
    this.loadMembers();
  }

  loadMembers(): void {
    this.isLoading.set(true);
    this.boardService.getMembers(this.data.boardId).subscribe({
      next: (list) => {
        this.members.set(list);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.errorMessage.set(err?.error?.detail || err?.error?.title || 'Failed to load members.');
      },
    });
  }

  canAddMembers(): boolean {
    return canManageMembers(this.data.currentUserRole);
  }

  canChangeRoleOf(member: BoardMemberDto): boolean {
    if (member.role === BoardRole.Owner) {
      return false;
    }
    if (this.data.currentUserRole === BoardRole.Owner) {
      return true;
    }
    if (this.data.currentUserRole === BoardRole.Admin) {
      return member.role === BoardRole.Editor || member.role === BoardRole.Viewer;
    }
    return false;
  }

  canRemove(member: BoardMemberDto): boolean {
    if (member.role === BoardRole.Owner) {
      return false;
    }
    if (this.data.currentUserRole === BoardRole.Owner) {
      return true;
    }
    if (this.data.currentUserRole === BoardRole.Admin) {
      return member.role === BoardRole.Editor || member.role === BoardRole.Viewer;
    }
    return false;
  }

  onAddMember(): void {
    if (this.addMemberForm.invalid) {
      this.addMemberForm.markAllAsTouched();
      return;
    }

    this.isAdding.set(true);
    this.errorMessage.set(null);

    const formVal = this.addMemberForm.getRawValue();
    this.boardService
      .addMember(this.data.boardId, {
        emailOrUsername: formVal.emailOrUsername.trim(),
        role: formVal.role,
      })
      .subscribe({
        next: (newMember) => {
          this.isAdding.set(false);
          this.members.update((list) => [...list, newMember]);
          this.hasChanges.set(true);
          this.addMemberForm.controls.emailOrUsername.reset();
          this.snackBar.open(`Added ${newMember.username} to board`, 'Close', {
            duration: 3000,
          });
        },
        error: (err) => {
          this.isAdding.set(false);
          this.errorMessage.set(
            err?.error?.detail || err?.error?.title || 'Failed to add member to board.',
          );
        },
      });
  }

  onChangeRole(member: BoardMemberDto, newRole: BoardRole): void {
    this.errorMessage.set(null);
    this.boardService
      .updateMemberRole(this.data.boardId, member.userId, { role: newRole })
      .subscribe({
        next: (updated) => {
          this.members.update((list) =>
            list.map((m) => (m.userId === updated.userId ? updated : m)),
          );
          this.hasChanges.set(true);
          this.snackBar.open(`Updated ${member.username}'s role`, 'Close', {
            duration: 2500,
          });
        },
        error: (err) => {
          this.errorMessage.set(
            err?.error?.detail ||
              err?.error?.title ||
              `Failed to update role for ${member.username}.`,
          );
        },
      });
  }

  onRemoveMember(member: BoardMemberDto): void {
    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Remove Member',
        message: `Remove "${member.username}" from this board?`,
        confirmText: 'Remove',
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed) => {
      if (!confirmed) {
        return;
      }

      this.boardService.removeMember(this.data.boardId, member.userId).subscribe({
        next: () => {
          this.members.update((list) => list.filter((m) => m.userId !== member.userId));
          this.hasChanges.set(true);
          this.snackBar.open(`Removed ${member.username}`, 'Close', {
            duration: 2500,
          });
        },
        error: (err) => {
          this.errorMessage.set(
            err?.error?.detail || err?.error?.title || `Failed to remove ${member.username}.`,
          );
        },
      });
    });
  }

  onTabIndexChange(index: number): void {
    if (index === 1 && !this.shareLinksLoaded() && this.canAddMembers()) {
      this.loadShareLinks();
    }
  }

  loadShareLinks(): void {
    this.isLoadingShareLinks.set(true);
    this.errorMessage.set(null);
    this.boardService.getShareLinks(this.data.boardId).subscribe({
      next: (links) => {
        this.shareLinks.set(links);
        this.shareLinksLoaded.set(true);
        this.isLoadingShareLinks.set(false);
      },
      error: (err) => {
        this.isLoadingShareLinks.set(false);
        this.errorMessage.set(
          err?.error?.detail || err?.error?.title || 'Failed to load public share links.',
        );
      },
    });
  }

  onCreateShareLink(): void {
    if (this.isCreatingShareLink()) {
      return;
    }
    this.isCreatingShareLink.set(true);
    this.errorMessage.set(null);

    this.boardService
      .createShareLink(this.data.boardId, {
        label: this.shareLinkLabel().trim() || null,
        frameId: this.shareLinkFrameId().trim() || null,
        allowEmbed: this.shareLinkAllowEmbed(),
        expiresInDays: this.shareLinkExpiresInDays(),
      })
      .subscribe({
        next: (created) => {
          this.isCreatingShareLink.set(false);
          this.shareLinks.update((list) => [created, ...list]);
          this.shareLinkLabel.set('');
          this.shareLinkFrameId.set('');
          this.shareLinkExpiresInDays.set(null);
          this.shareLinkAllowEmbed.set(true);
          this.snackBar.open('Public share link created.', 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.isCreatingShareLink.set(false);
          this.errorMessage.set(
            err?.error?.detail || err?.error?.title || 'Failed to create share link.',
          );
        },
      });
  }

  onRevokeShareLink(link: BoardShareLinkDto): void {
    this.errorMessage.set(null);
    this.boardService.revokeShareLink(this.data.boardId, link.id).subscribe({
      next: () => {
        this.shareLinks.update((list) =>
          list.map((item) =>
            item.id === link.id
              ? { ...item, isActive: false, revokedAt: new Date().toISOString() }
              : item,
          ),
        );
        this.snackBar.open('Share link revoked.', 'Close', { duration: 2500 });
      },
      error: (err) => {
        this.errorMessage.set(
          err?.error?.detail || err?.error?.title || 'Failed to revoke share link.',
        );
      },
    });
  }

  private getOrigin(): string {
    return typeof window !== 'undefined' && window.location?.origin ? window.location.origin : '';
  }

  getShareUrl(link: BoardShareLinkDto): string {
    return `${this.getOrigin()}/share/${link.token}`;
  }

  getEmbedCode(link: BoardShareLinkDto): string {
    const title = (this.data.boardName || link.label || 'OpenDiagrammer Board').replace(
      /"/g,
      '&quot;',
    );
    return `<iframe src="${this.getOrigin()}/embed/${link.token}" title="${title}" width="100%" height="520" frameborder="0" loading="lazy"></iframe>`;
  }

  getMarkdownSvgSnippet(link: BoardShareLinkDto): string {
    const alt = link.label || this.data.boardName || 'Diagram';
    return `![${alt}](${this.getOrigin()}/api/public/share/${link.token}/svg)`;
  }

  getFrameTitle(frameId: string | null): string {
    if (!frameId) {
      return '';
    }
    return this.data.frames?.find((f) => f.id === frameId)?.title || frameId;
  }

  async copySnippet(value: string, label: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(value);
      this.snackBar.open(`${label} copied to clipboard.`, 'Close', { duration: 2500 });
    } catch {
      this.snackBar.open(`Unable to copy ${label.toLowerCase()}.`, 'Close', { duration: 3000 });
    }
  }
}

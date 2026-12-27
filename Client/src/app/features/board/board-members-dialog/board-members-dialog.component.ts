import { A11yModule } from '@angular/cdk/a11y';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialog,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import {
  BoardMemberDto,
  BoardRole,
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
}

@Component({
  imports: [
    A11yModule,
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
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
}

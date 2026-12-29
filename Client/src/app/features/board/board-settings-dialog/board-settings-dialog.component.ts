import { A11yModule } from '@angular/cdk/a11y';
import { Component, OnInit, inject, signal } from '@angular/core';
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
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatRadioModule } from '@angular/material/radio';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { catchError, of } from 'rxjs';
import { UserDirectoryEntryDto } from '../../../core/models/account.models';
import {
  BoardBackgroundType,
  BoardDetailDto,
  BoardMode,
  BoardSummaryDto,
  UpdateBoardRequest,
} from '../../../core/models/board.models';
import { BoardService } from '../../../core/services/board/board.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import { UserSearchFieldComponent } from '../../../shared/components/user-search-field/user-search-field.component';

export interface BoardSettingsDialogData {
  board: BoardDetailDto | BoardSummaryDto;
  isOwner: boolean;
  isAdmin: boolean;
}

export type BoardSettingsDialogResult =
  { action: 'updated'; board: BoardDetailDto } | { action: 'deleted' } | { action: 'transferred' };

@Component({
  imports: [
    A11yModule,
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatCardModule,
    MatFormFieldModule,
    MatInputModule,
    MatRadioModule,
    MatSelectModule,
    MatButtonModule,
    MatIconModule,
    UserSearchFieldComponent,
  ],
  selector: 'app-board-settings-dialog',
  templateUrl: './board-settings-dialog.component.html',
  styleUrl: './board-settings-dialog.component.scss',
})
export class BoardSettingsDialogComponent implements OnInit {
  protected readonly data = inject<BoardSettingsDialogData>(MAT_DIALOG_DATA);
  protected readonly dialogRef =
    inject<MatDialogRef<BoardSettingsDialogComponent, BoardSettingsDialogResult>>(MatDialogRef);
  private readonly boardService = inject(BoardService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly dialog = inject(MatDialog);

  protected readonly BoardBackgroundType = BoardBackgroundType;
  protected readonly BoardMode = BoardMode;

  protected readonly backgroundOptions: {
    type: BoardBackgroundType;
    label: string;
    previewClass: string;
  }[] = [
    { type: BoardBackgroundType.GridLines, label: 'Grid Lines', previewClass: 'bg-grid-lines' },
    { type: BoardBackgroundType.GridDots, label: 'Grid Dots', previewClass: 'bg-grid-dots' },
    { type: BoardBackgroundType.None, label: 'Blank', previewClass: 'bg-blank' },
  ];

  protected readonly isSaving = signal<boolean>(false);
  protected readonly isTransferring = signal<boolean>(false);
  protected readonly isDeleting = signal<boolean>(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly boardMemberCandidates = signal<readonly UserDirectoryEntryDto[]>([]);
  protected readonly selectedNewOwner = signal<UserDirectoryEntryDto | null>(null);

  protected readonly form = new FormGroup({
    name: new FormControl(this.data.board.name, {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(200)],
    }),
    description: new FormControl<string | null>(this.data.board.description, {
      validators: [Validators.maxLength(2000)],
    }),
    backgroundType: new FormControl<BoardBackgroundType>(this.data.board.backgroundType, {
      nonNullable: true,
    }),
    mode: new FormControl<BoardMode>(this.data.board.mode, {
      nonNullable: true,
    }),
  });

  protected readonly newOwnerIdControl = new FormControl('', {
    nonNullable: true,
    validators: [
      Validators.required,
      Validators.pattern(
        /^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/,
      ),
    ],
  });

  ngOnInit(): void {
    if (!this.data.isOwner) {
      return;
    }

    if ('members' in this.data.board && this.data.board.members.length > 0) {
      this.boardMemberCandidates.set(
        this.data.board.members
          .filter((m) => m.userId !== this.data.board.ownerId)
          .map((m) => ({ id: m.userId, username: m.username, email: m.email })),
      );
      return;
    }

    if (typeof this.boardService.getMembers === 'function') {
      this.boardService
        .getMembers(this.data.board.id)
        .pipe(catchError(() => of([])))
        .subscribe((members) => {
          this.boardMemberCandidates.set(
            members
              .filter((m) => m.userId !== this.data.board.ownerId)
              .map((m) => ({ id: m.userId, username: m.username, email: m.email })),
          );
        });
    }
  }

  selectBackground(type: BoardBackgroundType): void {
    this.form.controls.backgroundType.setValue(type);
  }

  onSave(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.isSaving.set(true);
    this.errorMessage.set(null);

    const value = this.form.getRawValue();
    const existingThinkModeConfig =
      'thinkModeConfigJson' in this.data.board ? this.data.board.thinkModeConfigJson : null;
    const updateRequest: UpdateBoardRequest = {
      name: value.name.trim(),
      description: value.description?.trim() || null,
      backgroundType: value.backgroundType,
      backgroundColor: this.data.board.backgroundColor ?? null,
      backgroundOpacity: this.data.board.backgroundOpacity ?? 1.0,
      mode: value.mode,
      thinkModeConfigJson: value.mode === BoardMode.Normal ? null : existingThinkModeConfig,
    };

    this.boardService.updateBoard(this.data.board.id, updateRequest).subscribe({
      next: (updatedBoard) => {
        this.isSaving.set(false);
        this.snackBar.open('Board settings updated', 'Close', {
          duration: 3000,
        });
        this.dialogRef.close({ action: 'updated', board: updatedBoard });
      },
      error: (err) => {
        this.isSaving.set(false);
        this.errorMessage.set(err?.error?.detail || err?.error?.title || 'Failed to update board.');
      },
    });
  }

  onTransferOwnership(): void {
    if (this.newOwnerIdControl.invalid) {
      return;
    }

    const newOwnerId = this.newOwnerIdControl.value.trim();
    this.isTransferring.set(true);
    this.errorMessage.set(null);

    this.boardService.transferOwnership(this.data.board.id, { newOwnerId }).subscribe({
      next: () => {
        this.isTransferring.set(false);
        this.snackBar.open('Ownership transferred successfully', 'Close', {
          duration: 3000,
        });
        this.dialogRef.close({ action: 'transferred' });
      },
      error: (err) => {
        this.isTransferring.set(false);
        this.errorMessage.set(
          err?.error?.detail || err?.error?.title || 'Failed to transfer ownership.',
        );
      },
    });
  }

  onDeleteBoard(): void {
    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Board',
        message: `Are you sure you want to delete "${this.data.board.name}"? All diagram data will be lost.`,
        confirmText: 'Delete Board',
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed) => {
      if (!confirmed) {
        return;
      }

      this.isDeleting.set(true);
      this.boardService.deleteBoard(this.data.board.id).subscribe({
        next: () => {
          this.isDeleting.set(false);
          this.snackBar.open('Board deleted', 'Close', { duration: 3000 });
          this.dialogRef.close({ action: 'deleted' });
        },
        error: (err) => {
          this.isDeleting.set(false);
          this.errorMessage.set(
            err?.error?.detail || err?.error?.title || 'Failed to delete board.',
          );
        },
      });
    });
  }
}

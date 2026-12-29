import { A11yModule } from '@angular/cdk/a11y';
import { Component, OnInit, inject, signal, viewChild } from '@angular/core';
import { DatePipe } from '@angular/common';
import { DomSanitizer, SafeUrl } from '@angular/platform-browser';
import { FormBuilder, FormGroupDirective, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatListModule } from '@angular/material/list';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  BoardDetailDto,
  BoardRevisionSummaryDto,
  BoardRole,
  canCreateRevision,
  canManageRevisions,
} from '../../../core/models/board.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { BoardService } from '../../../core/services/board/board.service';
import { ThemeService } from '../../../core/services/theme/theme.service';

export interface RevisionHistoryDialogData {
  boardId: string;
  userRole: BoardRole;
}

export interface RevisionHistoryDialogResult {
  restoredBoard?: BoardDetailDto;
  createdBoard?: BoardDetailDto;
}

@Component({
  selector: 'app-revision-history-dialog',
  imports: [
    A11yModule,
    ReactiveFormsModule,
    DatePipe,
    MatDialogModule,
    MatButtonModule,
    MatCardModule,
    MatFormFieldModule,
    MatInputModule,
    MatListModule,
    MatIconModule,
    MatProgressSpinnerModule,
    MatTooltipModule,
  ],
  templateUrl: './revision-history-dialog.component.html',
  styleUrl: './revision-history-dialog.component.scss',
})
export class RevisionHistoryDialogComponent implements OnInit {
  protected readonly data = inject<RevisionHistoryDialogData>(MAT_DIALOG_DATA);
  protected readonly dialogRef = inject(
    MatDialogRef<RevisionHistoryDialogComponent, RevisionHistoryDialogResult>,
  );
  private readonly fb = inject(FormBuilder);
  private readonly boardService = inject(BoardService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly sanitizer = inject(DomSanitizer);
  private readonly themeService = inject(ThemeService, { optional: true });
  private readonly authService = inject(AuthService, { optional: true });

  readonly revisions = signal<BoardRevisionSummaryDto[]>([]);
  readonly isLoading = signal<boolean>(true);
  readonly isCreating = signal<boolean>(false);
  readonly restoringId = signal<string | null>(null);
  readonly duplicatingId = signal<string | null>(null);
  readonly selectedPreviewId = signal<string | null>(null);
  readonly selectedPreviewTitle = signal<string>('');
  readonly previewUrl = signal<SafeUrl | null>(null);
  readonly previewEmpty = signal<boolean>(false);
  readonly isLoadingPreview = signal<boolean>(false);

  readonly canCreateSnapshot = canCreateRevision(this.data.userRole);
  readonly canRestore = canManageRevisions(this.data.userRole);
  readonly canCreateBoardFromRevision = this.authService
    ? this.authService.hasRole('User', 'Admin')
    : true;
  private readonly snapshotFormDir = viewChild<FormGroupDirective>('snapshotFormDir');

  readonly form = this.fb.group({
    title: ['', [Validators.required, Validators.maxLength(200)]],
    description: ['', [Validators.maxLength(2000)]],
  });

  ngOnInit(): void {
    this.loadRevisions();
  }

  loadRevisions(): void {
    this.isLoading.set(true);
    this.boardService.getRevisions(this.data.boardId).subscribe({
      next: (list) => {
        this.revisions.set(list);
        this.isLoading.set(false);
      },
      error: () => {
        this.isLoading.set(false);
        this.snackBar.open('Failed to load revision history.', 'Dismiss', { duration: 3000 });
      },
    });
  }

  handleCreateSnapshot(): void {
    if (this.form.invalid || this.isCreating()) {
      return;
    }

    const { title, description } = this.form.value;
    if (!title?.trim()) {
      return;
    }

    this.isCreating.set(true);
    this.boardService
      .createRevision(this.data.boardId, {
        title: title.trim(),
        description: description?.trim() || null,
      })
      .subscribe({
        next: (created) => {
          this.isCreating.set(false);
          const dir = this.snapshotFormDir();
          if (dir) {
            dir.resetForm({ title: '', description: '' });
          } else {
            this.form.reset({ title: '', description: '' });
          }
          this.revisions.update((list) => [
            {
              id: created.id,
              boardId: created.boardId,
              title: created.title,
              description: created.description,
              createdById: created.createdById,
              createdByUsername: created.createdByUsername,
              createdAt: created.createdAt,
            },
            ...list,
          ]);
          this.snackBar.open(`Snapshot "${created.title}" created.`, undefined, { duration: 2500 });
        },
        error: () => {
          this.isCreating.set(false);
          this.snackBar.open('Failed to create snapshot.', 'Dismiss', { duration: 3000 });
        },
      });
  }

  handlePreview(revision: BoardRevisionSummaryDto): void {
    if (this.selectedPreviewId() === revision.id) {
      this.closePreview();
      return;
    }

    this.selectedPreviewId.set(revision.id);
    this.selectedPreviewTitle.set(revision.title);
    this.previewUrl.set(null);
    this.previewEmpty.set(false);
    this.isLoadingPreview.set(true);

    const isDark = this.themeService?.isDark() ?? false;
    this.boardService.getRevisionSvg(this.data.boardId, revision.id, isDark).subscribe({
      next: (svg) => {
        if (this.selectedPreviewId() !== revision.id) {
          return;
        }
        this.isLoadingPreview.set(false);
        if (!svg) {
          this.previewEmpty.set(true);
          return;
        }
        const dataUrl = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}`;
        this.previewUrl.set(this.sanitizer.bypassSecurityTrustUrl(dataUrl));
      },
      error: () => {
        if (this.selectedPreviewId() !== revision.id) {
          return;
        }
        this.isLoadingPreview.set(false);
        this.closePreview();
        this.snackBar.open('Failed to load snapshot preview.', 'Dismiss', { duration: 3000 });
      },
    });
  }

  closePreview(): void {
    this.selectedPreviewId.set(null);
    this.selectedPreviewTitle.set('');
    this.previewUrl.set(null);
    this.previewEmpty.set(false);
    this.isLoadingPreview.set(false);
  }

  handleRestoreAsNew(revision: BoardRevisionSummaryDto): void {
    if (this.duplicatingId() !== null || this.restoringId() !== null) {
      return;
    }

    this.duplicatingId.set(revision.id);
    this.boardService.restoreRevisionAsNewBoard(this.data.boardId, revision.id).subscribe({
      next: (createdBoard) => {
        this.duplicatingId.set(null);
        this.snackBar.open(`Created "${createdBoard.name}" from snapshot.`, undefined, {
          duration: 3000,
        });
        this.dialogRef.close({ createdBoard });
      },
      error: () => {
        this.duplicatingId.set(null);
        this.snackBar.open('Failed to create board from snapshot.', 'Dismiss', { duration: 3000 });
      },
    });
  }

  handleRestore(revision: BoardRevisionSummaryDto): void {
    if (this.restoringId() !== null || this.duplicatingId() !== null) {
      return;
    }

    this.restoringId.set(revision.id);
    this.boardService.restoreRevision(this.data.boardId, revision.id).subscribe({
      next: (restoredBoard) => {
        this.restoringId.set(null);
        this.snackBar.open(`Restored board to "${revision.title}".`, undefined, { duration: 3000 });
        this.dialogRef.close({ restoredBoard });
      },
      error: () => {
        this.restoringId.set(null);
        this.snackBar.open('Failed to restore snapshot.', 'Dismiss', { duration: 3000 });
      },
    });
  }

  handleClose(): void {
    this.dialogRef.close();
  }
}

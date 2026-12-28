import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { BoardSummaryDto } from '../../../core/models/board.models';
import { BoardService } from '../../../core/services/board/board.service';
import { isSafeExternalUrl } from '../canvas/shape.models';

export interface ShapeLinkDialogData {
  currentBoardId: string;
  shapeLabel: string;
  frames: { id: string; title: string }[];
  linkBoardId?: string;
  linkFrameId?: string;
  externalUrl?: string;
}

export interface ShapeLinkDialogResult {
  linkBoardId?: string;
  linkFrameId?: string;
  externalUrl?: string;
}

@Component({
  selector: 'app-shape-link-dialog',
  imports: [
    MatDialogModule,
    MatButtonModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatSelectModule,
  ],
  templateUrl: './shape-link-dialog.component.html',
  styleUrl: './shape-link-dialog.component.scss',
})
export class ShapeLinkDialogComponent implements OnInit {
  private readonly boardService = inject(BoardService);
  private readonly dialogRef = inject(MatDialogRef<ShapeLinkDialogComponent>);
  protected readonly data = inject<ShapeLinkDialogData>(MAT_DIALOG_DATA);

  readonly boards = signal<BoardSummaryDto[]>([]);
  readonly linkBoardId = signal<string>(this.data.linkBoardId ?? '');
  readonly linkFrameId = signal<string>(this.data.linkFrameId ?? '');
  readonly externalUrl = signal<string>(this.data.externalUrl ?? '');

  readonly showLocalFramePicker = computed(
    () =>
      this.data.frames.length > 0 &&
      (!this.linkBoardId() || this.linkBoardId() === this.data.currentBoardId),
  );

  readonly externalUrlError = computed<string | null>(() => {
    const trimmed = this.externalUrl().trim();
    if (!trimmed) {
      return null;
    }
    return isSafeExternalUrl(trimmed)
      ? null
      : 'URL must start with https:// or http:// (javascript: and data: links are blocked).';
  });

  readonly hasAnyExistingOrCurrentLink = computed(() =>
    Boolean(
      this.data.linkBoardId ||
      this.data.linkFrameId ||
      this.data.externalUrl ||
      this.linkBoardId() ||
      this.linkFrameId().trim() ||
      this.externalUrl().trim(),
    ),
  );

  ngOnInit(): void {
    this.boardService.getBoards().subscribe({
      next: (list) => this.boards.set(list),
      error: () => this.boards.set([]),
    });
  }

  onLocalFrameSelect(frameId: string): void {
    this.linkFrameId.set(frameId);
  }

  clearLink(): void {
    this.dialogRef.close({} satisfies ShapeLinkDialogResult);
  }

  save(): void {
    if (this.externalUrlError()) {
      return;
    }

    const result: ShapeLinkDialogResult = {
      linkBoardId: this.linkBoardId().trim() || undefined,
      linkFrameId: this.linkFrameId().trim() || undefined,
      externalUrl: this.externalUrl().trim() || undefined,
    };
    this.dialogRef.close(result);
  }
}

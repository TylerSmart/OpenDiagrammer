import { Component, effect, inject, input, output, signal, untracked } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { DiagramMutationResultDto } from '../../../core/models/board.models';
import { BoardService } from '../../../core/services/board/board.service';

export type MermaidExportTypeOption =
  'auto' | 'flowchart-lr' | 'flowchart-td' | 'classDiagram' | 'erDiagram';

@Component({
  selector: 'app-mermaid-drawer',
  imports: [
    MatButtonModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTooltipModule,
  ],
  templateUrl: './mermaid-drawer.component.html',
  styleUrl: './mermaid-drawer.component.scss',
})
export class MermaidDrawerComponent {
  private readonly boardService = inject(BoardService);
  private readonly snackBar = inject(MatSnackBar);

  readonly boardId = input.required<string>();
  readonly readOnly = input<boolean>(false);
  readonly diagramRevision = input<number>(0);
  readonly initialCode = input<string | null>(null);
  readonly initialError = input<string | null>(null);

  readonly closeDrawer = output<void>();
  readonly applied = output<DiagramMutationResultDto>();

  readonly code = signal<string>('');
  readonly diagramType = signal<MermaidExportTypeOption>('auto');
  readonly replaceExisting = signal<boolean>(true);
  readonly isLoading = signal<boolean>(false);
  readonly isApplying = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);
  readonly isDirty = signal<boolean>(false);

  private lastInitialCode: string | null = null;
  private initializedForBoardId: string | null = null;

  constructor() {
    effect(() => {
      const id = this.boardId();
      const seedCode = this.initialCode();
      const seedError = this.initialError();
      const rev = this.diagramRevision();

      untracked(() => {
        if (seedCode !== null && seedCode !== this.lastInitialCode) {
          this.lastInitialCode = seedCode;
          this.initializedForBoardId = id;
          this.code.set(seedCode);
          this.replaceExisting.set(false);
          this.errorMessage.set(seedError);
          this.isDirty.set(true);
          return;
        }

        if (this.initializedForBoardId !== id) {
          this.initializedForBoardId = id;
          this.lastInitialCode = seedCode;
          this.refreshFromCanvas(true);
          return;
        }

        if (rev > 0 && !this.isDirty() && !this.isApplying()) {
          this.refreshFromCanvas(false);
        }
      });
    });
  }

  onTypeChange(eventOrValue: Event | MermaidExportTypeOption): void {
    const value =
      typeof eventOrValue === 'string'
        ? eventOrValue
        : ((eventOrValue.target as HTMLSelectElement).value as MermaidExportTypeOption);
    this.diagramType.set(value);
    this.isDirty.set(false);
    this.refreshFromCanvas(true);
  }

  onCodeInput(event: Event): void {
    const value = (event.target as HTMLTextAreaElement).value;
    this.code.set(value);
    this.isDirty.set(true);
    if (this.errorMessage()) {
      this.errorMessage.set(null);
    }
  }

  onReplaceToggle(checked: boolean): void {
    this.replaceExisting.set(checked);
  }

  onTextareaKeydown(event: KeyboardEvent): void {
    event.stopPropagation();
    if ((event.ctrlKey || event.metaKey) && event.key === 'Enter' && !this.readOnly()) {
      event.preventDefault();
      this.applyToCanvas();
    }
  }

  refreshFromCanvas(clearError = true): void {
    const id = this.boardId();
    if (!id) {
      return;
    }

    this.isLoading.set(true);
    if (clearError) {
      this.errorMessage.set(null);
    }

    this.boardService.exportMermaid(id, this.diagramType()).subscribe({
      next: (result) => {
        this.code.set(result.mermaidCode || '');
        this.isDirty.set(false);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.errorMessage.set(
          err?.error?.detail || err?.error?.title || 'Failed to export Mermaid from canvas.',
        );
      },
    });
  }

  async copyCode(): Promise<void> {
    const content = this.code();
    if (!content.trim()) {
      return;
    }

    try {
      await navigator.clipboard.writeText(content);
      this.snackBar.open('Mermaid code copied to clipboard.', 'Dismiss', { duration: 2500 });
    } catch {
      this.snackBar.open('Unable to copy Mermaid code.', 'Dismiss', { duration: 3000 });
    }
  }

  applyToCanvas(): void {
    if (this.readOnly() || this.isApplying()) {
      return;
    }

    const trimmed = this.code().trim();
    if (!trimmed) {
      this.errorMessage.set('Enter Mermaid syntax before applying to the canvas.');
      return;
    }

    this.isApplying.set(true);
    this.errorMessage.set(null);

    this.boardService
      .importMermaid(this.boardId(), {
        mermaidCode: trimmed,
        replaceExisting: this.replaceExisting(),
      })
      .subscribe({
        next: (result) => {
          this.isApplying.set(false);
          this.isDirty.set(false);
          this.errorMessage.set(null);
          this.applied.emit(result);
        },
        error: (err) => {
          this.isApplying.set(false);
          this.errorMessage.set(
            err?.error?.detail || err?.error?.title || 'Failed to import Mermaid diagram.',
          );
        },
      });
  }
}

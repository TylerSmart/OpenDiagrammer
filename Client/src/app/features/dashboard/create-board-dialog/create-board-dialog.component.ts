import { A11yModule } from '@angular/cdk/a11y';
import { Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatRadioModule } from '@angular/material/radio';
import { BoardBackgroundType, CreateBoardRequest } from '../../../core/models/board.models';
import { BOARD_TEMPLATES, BoardTemplateDefinition } from '../board-templates';

export interface CreateBoardDialogData {
  initialTemplateId?: string;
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
    MatButtonModule,
    MatIconModule,
    MatRadioModule,
  ],
  selector: 'app-create-board-dialog',
  templateUrl: './create-board-dialog.component.html',
  styleUrl: './create-board-dialog.component.scss',
})
export class CreateBoardDialogComponent {
  protected readonly dialogRef = inject(MatDialogRef<CreateBoardDialogComponent>);
  private readonly dialogData = inject<CreateBoardDialogData | null>(MAT_DIALOG_DATA, {
    optional: true,
  });
  protected readonly BoardBackgroundType = BoardBackgroundType;
  protected readonly templates = BOARD_TEMPLATES;
  protected readonly selectedTemplateId = signal<string>('blank');

  protected readonly backgroundOptions: {
    type: BoardBackgroundType;
    label: string;
    previewClass: string;
  }[] = [
    { type: BoardBackgroundType.GridLines, label: 'Grid Lines', previewClass: 'bg-grid-lines' },
    { type: BoardBackgroundType.GridDots, label: 'Grid Dots', previewClass: 'bg-grid-dots' },
    { type: BoardBackgroundType.None, label: 'Blank', previewClass: 'bg-blank' },
  ];

  protected readonly form = new FormGroup({
    name: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(200)],
    }),
    description: new FormControl<string | null>(null, {
      validators: [Validators.maxLength(2000)],
    }),
    backgroundType: new FormControl<BoardBackgroundType>(BoardBackgroundType.GridLines, {
      nonNullable: true,
    }),
  });

  constructor() {
    const initialId = this.dialogData?.initialTemplateId;
    if (initialId) {
      const match = this.templates.find((t) => t.id === initialId);
      if (match) {
        this.selectTemplate(match);
      }
    }
  }

  selectTemplate(template: BoardTemplateDefinition): void {
    this.selectedTemplateId.set(template.id);
    this.form.controls.backgroundType.setValue(template.backgroundType);
    if (template.id !== 'blank' && !this.form.controls.name.value.trim()) {
      this.form.controls.name.setValue(template.suggestedBoardName);
    }
  }

  selectTemplateById(id: string): void {
    const match = this.templates.find((t) => t.id === id);
    if (match) {
      this.selectTemplate(match);
    }
  }

  selectBackground(type: BoardBackgroundType): void {
    this.form.controls.backgroundType.setValue(type);
  }

  onSubmit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const template = this.templates.find((t) => t.id === this.selectedTemplateId());
    const canvasData = template?.buildCanvasData() ?? null;
    const request: CreateBoardRequest = {
      name: value.name.trim(),
      description: value.description?.trim() || null,
      backgroundType: value.backgroundType,
      backgroundColor: null,
      backgroundOpacity: 1.0,
      ...(canvasData ? { canvasDataJson: JSON.stringify(canvasData) } : {}),
    };

    this.dialogRef.close(request);
  }
}

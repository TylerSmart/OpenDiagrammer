import { A11yModule } from '@angular/cdk/a11y';
import { Component, inject } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import {
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { BoardBackgroundType, CreateBoardRequest } from '../../../core/models/board.models';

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
  ],
  selector: 'app-create-board-dialog',
  templateUrl: './create-board-dialog.component.html',
  styleUrl: './create-board-dialog.component.scss',
})
export class CreateBoardDialogComponent {
  protected readonly dialogRef = inject(MatDialogRef<CreateBoardDialogComponent>);
  protected readonly BoardBackgroundType = BoardBackgroundType;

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

  selectBackground(type: BoardBackgroundType): void {
    this.form.controls.backgroundType.setValue(type);
  }

  onSubmit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const request: CreateBoardRequest = {
      name: value.name.trim(),
      description: value.description?.trim() || null,
      backgroundType: value.backgroundType,
      backgroundColor: null,
      backgroundOpacity: 1.0,
    };

    this.dialogRef.close(request);
  }
}

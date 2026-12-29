import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatRadioModule } from '@angular/material/radio';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import {
  CanvasExportService,
  ExportBackground,
  ExportFormat,
  ExportScope,
  computeExportBounds,
  filterSelectionForExport,
} from '../canvas/canvas-export.service';
import { CanvasConnection, RenderedConnection } from '../canvas/connection.models';
import { CanvasShape } from '../canvas/shape.models';

export interface ExportDialogData {
  boardName: string;
  shapes: CanvasShape[];
  connections: RenderedConnection[];
  rawConnections?: CanvasConnection[];
  frames: CanvasShape[];
  selectedShapeIds?: string[];
  selectedConnectionIds?: string[];
  isDark: boolean;
}

@Component({
  selector: 'app-export-dialog',
  imports: [
    FormsModule,
    MatDialogModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatFormFieldModule,
    MatSelectModule,
    MatRadioModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './export-dialog.component.html',
  styleUrl: './export-dialog.component.scss',
})
export class ExportDialogComponent {
  protected readonly data = inject<ExportDialogData>(MAT_DIALOG_DATA);
  protected readonly dialogRef = inject(MatDialogRef<ExportDialogComponent>);
  private readonly exportService = inject(CanvasExportService);
  private readonly snackBar = inject(MatSnackBar);

  readonly selectedFormat = signal<ExportFormat>('png');
  readonly selectedArea = signal<string>('full'); // 'full' | 'selection' | 'frames-deck' | frameId
  readonly selectedBackground = signal<ExportBackground>('theme');
  readonly selectedScale = signal<1 | 2 | 4>(2);
  readonly isExporting = signal<boolean>(false);
  readonly isCopying = signal<'svg' | 'png' | null>(null);

  readonly availableScales: readonly (1 | 2 | 4)[] = [1, 2, 4];

  readonly hasSelection = computed(
    () =>
      (this.data.selectedShapeIds?.length ?? 0) > 0 ||
      (this.data.selectedConnectionIds?.length ?? 0) > 0,
  );

  readonly isFramesDeckSelected = computed(() => this.selectedArea() === 'frames-deck');

  readonly isRasterFormat = computed(
    () =>
      this.selectedFormat() === 'png' ||
      this.selectedFormat() === 'jpeg' ||
      this.selectedFormat() === 'pdf',
  );

  readonly effectiveExportData = computed(() => {
    const rawConnections = this.data.rawConnections ?? [];
    if (this.selectedArea() !== 'selection') {
      return {
        shapes: this.data.shapes,
        connections: this.data.connections,
        rawConnections,
      };
    }

    return filterSelectionForExport(
      this.data.shapes,
      this.data.connections,
      rawConnections,
      new Set(this.data.selectedShapeIds ?? []),
      new Set(this.data.selectedConnectionIds ?? []),
    );
  });

  readonly selectedAreaIcon = computed(() => {
    const area = this.selectedArea();
    if (area === 'full') return 'select_all';
    if (area === 'selection') return 'filter_center_focus';
    if (area === 'frames-deck') return 'auto_stories';
    return 'crop_free';
  });

  readonly selectedAreaLabel = computed(() => {
    const area = this.selectedArea();
    if (area === 'full') {
      return 'Entire Board (All content)';
    }
    if (area === 'selection') {
      const sel = this.effectiveExportData();
      return `Selected Items (${sel.shapes.length} shapes, ${sel.connections.length} connectors)`;
    }
    if (area === 'frames-deck') {
      return `All Frames — Multi-Page PDF Deck (${this.data.frames.length} slides)`;
    }
    const frame = this.data.frames?.find((f) => f.id === area);
    if (frame) {
      return `Frame: ${frame.text || 'Untitled Frame'} (${frame.width} × ${frame.height})`;
    }
    return 'Entire Board (All content)';
  });

  readonly availableFormats: {
    format: ExportFormat;
    label: string;
    description: string;
    icon: string;
  }[] = [
    {
      format: 'png',
      label: 'PNG Image',
      description: 'Crisp raster graphic with transparency',
      icon: 'image',
    },
    {
      format: 'svg',
      label: 'SVG Vector',
      description: 'Scalable vector graphics for editing',
      icon: 'code',
    },
    {
      format: 'jpeg',
      label: 'JPEG Image',
      description: 'Compact photo format with solid fill',
      icon: 'photo_camera',
    },
    {
      format: 'pdf',
      label: 'PDF Document',
      description: 'Printable layout & multi-slide frame decks',
      icon: 'picture_as_pdf',
    },
    {
      format: 'json',
      label: 'JSON Snapshot',
      description: 'Portable board backup for instant re-import',
      icon: 'data_object',
    },
  ];

  readonly estimatedBounds = computed(() => {
    const area = this.selectedArea();
    if (area === 'frames-deck' && this.data.frames?.length) {
      return computeExportBounds(this.data.shapes, this.data.connections, this.data.frames[0].id);
    }
    const exportData = this.effectiveExportData();
    const frameId = area === 'full' || area === 'selection' || area === 'frames-deck' ? null : area;
    return computeExportBounds(exportData.shapes, exportData.connections, frameId);
  });

  selectFormat(format: ExportFormat): void {
    this.selectedFormat.set(format);
    if (format !== 'pdf' && this.selectedArea() === 'frames-deck') {
      this.selectedArea.set('full');
    }
  }

  selectArea(area: string): void {
    this.selectedArea.set(area);
    if (area === 'frames-deck') {
      this.selectedFormat.set('pdf');
    }
  }

  async handleExport(): Promise<void> {
    if (this.isExporting() || this.isCopying()) {
      return;
    }

    this.isExporting.set(true);

    try {
      const area = this.selectedArea();
      const isDeck = area === 'frames-deck';
      const isSelection = area === 'selection';
      const frameId = area === 'full' || isDeck || isSelection ? null : area;
      const scope: ExportScope = isSelection ? 'selection' : frameId ? 'frame' : 'full';
      const exportData = this.effectiveExportData();

      await this.exportService.downloadExport({
        shapes: exportData.shapes,
        connections: exportData.connections,
        rawConnections: exportData.rawConnections,
        frameId,
        format: this.selectedFormat(),
        background: this.selectedBackground(),
        isDark: this.data.isDark,
        boardName: this.data.boardName || 'board',
        scale: this.selectedScale(),
        scope,
        exportFramesDeck: isDeck,
        frames: isDeck ? this.data.frames : undefined,
      });

      this.snackBar.open(
        `Export completed: ${this.selectedFormat().toUpperCase()} downloaded.`,
        'Close',
        { duration: 3500 },
      );

      this.dialogRef.close(true);
    } catch (err) {
      console.error('Export failed:', err);
      this.snackBar.open(
        `Export failed: ${err instanceof Error ? err.message : 'Unknown error'}`,
        'Close',
        { duration: 5000 },
      );
    } finally {
      this.isExporting.set(false);
    }
  }

  async handleCopyToClipboard(kind: 'svg' | 'png'): Promise<void> {
    if (this.isExporting() || this.isCopying() || this.isFramesDeckSelected()) {
      return;
    }

    this.isCopying.set(kind);
    try {
      const area = this.selectedArea();
      const frameId =
        area === 'full' || area === 'selection' || area === 'frames-deck' ? null : area;
      const exportData = this.effectiveExportData();

      if (kind === 'svg') {
        await this.exportService.copySvgToClipboard({
          shapes: exportData.shapes,
          connections: exportData.connections,
          frameId,
          background: this.selectedBackground(),
          isDark: this.data.isDark,
        });
        this.snackBar.open('SVG copied to clipboard.', 'Close', { duration: 3000 });
      } else {
        await this.exportService.copyPngToClipboard({
          shapes: exportData.shapes,
          connections: exportData.connections,
          frameId,
          background: this.selectedBackground(),
          isDark: this.data.isDark,
          scale: this.selectedScale(),
        });
        this.snackBar.open('PNG copied to clipboard.', 'Close', { duration: 3000 });
      }
    } catch (err) {
      console.error('Clipboard copy failed:', err);
      this.snackBar.open(
        `Copy failed: ${err instanceof Error ? err.message : 'Clipboard unavailable'}`,
        'Close',
        { duration: 4500 },
      );
    } finally {
      this.isCopying.set(null);
    }
  }

  handleCancel(): void {
    this.dialogRef.close(false);
  }
}

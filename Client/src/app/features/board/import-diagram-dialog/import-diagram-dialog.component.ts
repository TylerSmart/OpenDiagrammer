import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatTabsModule } from '@angular/material/tabs';
import { DiagramLayoutModeName, DiagramMutationResultDto } from '../../../core/models/board.models';
import { BoardService } from '../../../core/services/board/board.service';

export type ImportDiagramTab = 'mermaid' | 'sql' | 'architecture';

export interface ImportDiagramDialogData {
  boardId: string;
  initialTab?: ImportDiagramTab;
}

export interface ImportDiagramDialogResult {
  result: DiagramMutationResultDto;
  source: 'mermaid' | 'sql-erd' | 'architecture';
}

const EXAMPLE_MERMAID = `flowchart LR
  client(["Web Client"]) --> gw["API Gateway"]
  gw --> auth{"Valid JWT?"}
  auth -->|yes| svc["Order Service"]
  svc --> db[("Orders DB")]`;

const EXAMPLE_SQL = `CREATE TABLE users (
  id uuid PRIMARY KEY,
  email varchar(255) UNIQUE NOT NULL
);

CREATE TABLE orders (
  id uuid PRIMARY KEY,
  user_id uuid NOT NULL REFERENCES users(id),
  total decimal(10, 2) NOT NULL
);`;

const EXAMPLE_COMPOSE = `services:
  nginx:
    image: nginx:alpine
    ports:
      - "80:80"
    depends_on:
      - api
  api:
    build: ./api
    depends_on:
      - postgres
  postgres:
    image: postgres:16`;

const EXAMPLE_OPENAPI = `{
  "openapi": "3.0.3",
  "info": { "title": "Orders API", "version": "1.0.0" },
  "paths": {
    "/orders": {
      "get": {
        "tags": ["Orders"],
        "responses": {
          "200": {
            "content": {
              "application/json": {
                "schema": { "$ref": "#/components/schemas/Order" }
              }
            }
          }
        }
      }
    }
  },
  "components": {
    "schemas": {
      "Order": {
        "type": "object",
        "properties": {
          "id": { "type": "string" },
          "total": { "type": "number" }
        }
      }
    }
  }
}`;

@Component({
  selector: 'app-import-diagram-dialog',
  imports: [
    MatDialogModule,
    MatTabsModule,
    MatButtonModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './import-diagram-dialog.component.html',
  styleUrl: './import-diagram-dialog.component.scss',
})
export class ImportDiagramDialogComponent {
  private readonly boardService = inject(BoardService);
  private readonly dialogRef = inject(MatDialogRef<ImportDiagramDialogComponent>);
  protected readonly data = inject<ImportDiagramDialogData>(MAT_DIALOG_DATA);

  readonly selectedTabIndex = signal<number>(this.resolveInitialTabIndex(this.data.initialTab));
  readonly mermaidCode = signal<string>('');
  readonly sqlDdl = signal<string>('');
  readonly archSpec = signal<string>('');
  readonly archFormat = signal<'auto' | 'docker-compose' | 'openapi'>('auto');
  readonly layoutMode = signal<DiagramLayoutModeName | 'auto'>('auto');
  readonly replaceExisting = signal<boolean>(false);
  readonly isSubmitting = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);

  private resolveInitialTabIndex(tab?: ImportDiagramTab): number {
    switch (tab) {
      case 'sql':
        return 1;
      case 'architecture':
        return 2;
      default:
        return 0;
    }
  }

  onTabChange(index: number): void {
    this.selectedTabIndex.set(index);
    this.errorMessage.set(null);
  }

  loadMermaidExample(): void {
    this.mermaidCode.set(EXAMPLE_MERMAID);
    this.errorMessage.set(null);
  }

  loadSqlExample(): void {
    this.sqlDdl.set(EXAMPLE_SQL);
    this.errorMessage.set(null);
  }

  loadComposeExample(): void {
    this.archFormat.set('docker-compose');
    this.archSpec.set(EXAMPLE_COMPOSE);
    this.errorMessage.set(null);
  }

  loadOpenApiExample(): void {
    this.archFormat.set('openapi');
    this.archSpec.set(EXAMPLE_OPENAPI);
    this.errorMessage.set(null);
  }

  async onFileSelected(event: Event, target: ImportDiagramTab): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) {
      return;
    }

    try {
      const text = await file.text();
      if (target === 'mermaid') {
        this.mermaidCode.set(text);
      } else if (target === 'sql') {
        this.sqlDdl.set(text);
      } else {
        this.archSpec.set(text);
      }
      this.errorMessage.set(null);
    } catch {
      this.errorMessage.set('Unable to read the selected file.');
    }
  }

  canSubmit(): boolean {
    if (this.isSubmitting()) {
      return false;
    }
    const idx = this.selectedTabIndex();
    if (idx === 0) {
      return this.mermaidCode().trim().length > 0;
    }
    if (idx === 1) {
      return this.sqlDdl().trim().length > 0;
    }
    return this.archSpec().trim().length > 0;
  }

  submit(): void {
    if (!this.canSubmit()) {
      return;
    }

    const layout =
      this.layoutMode() === 'auto' ? null : (this.layoutMode() as DiagramLayoutModeName);
    const replaceExisting = this.replaceExisting();
    const idx = this.selectedTabIndex();

    this.isSubmitting.set(true);
    this.errorMessage.set(null);

    if (idx === 0) {
      this.boardService
        .importMermaid(this.data.boardId, {
          mermaidCode: this.mermaidCode().trim(),
          replaceExisting,
          layout,
        })
        .subscribe({
          next: (result) =>
            this.dialogRef.close({ result, source: 'mermaid' } satisfies ImportDiagramDialogResult),
          error: (err) => this.handleError(err, 'Failed to import Mermaid diagram.'),
        });
      return;
    }

    if (idx === 1) {
      this.boardService
        .importSqlErd(this.data.boardId, {
          sqlDdl: this.sqlDdl().trim(),
          replaceExisting,
          layout,
        })
        .subscribe({
          next: (result) =>
            this.dialogRef.close({ result, source: 'sql-erd' } satisfies ImportDiagramDialogResult),
          error: (err) => this.handleError(err, 'Failed to import SQL DDL diagram.'),
        });
      return;
    }

    this.boardService
      .importArchitecture(this.data.boardId, {
        specContent: this.archSpec().trim(),
        format: this.archFormat(),
        replaceExisting,
        layout,
      })
      .subscribe({
        next: (result) =>
          this.dialogRef.close({
            result,
            source: 'architecture',
          } satisfies ImportDiagramDialogResult),
        error: (err) => this.handleError(err, 'Failed to import architecture specification.'),
      });
  }

  private handleError(err: unknown, fallback: string): void {
    this.isSubmitting.set(false);
    const httpErr = err as { error?: { detail?: string; title?: string } };
    this.errorMessage.set(httpErr?.error?.detail || httpErr?.error?.title || fallback);
  }
}

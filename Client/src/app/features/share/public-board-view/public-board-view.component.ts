import { Component, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DestroyRef } from '@angular/core';
import { APP_NAME } from '../../../app.branding';
import { BoardBackgroundType, PublicSharedBoardDto } from '../../../core/models/board.models';
import { BoardService } from '../../../core/services/board/board.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { CanvasComponent } from '../../board/canvas/canvas.component';
import { apiUrl } from '../../../core/api/api-url';

@Component({
  selector: 'app-public-board-view',
  imports: [
    RouterLink,
    MatButtonModule,
    MatIconModule,
    MatProgressSpinnerModule,
    MatToolbarModule,
    MatTooltipModule,
    CanvasComponent,
  ],
  templateUrl: './public-board-view.component.html',
  styleUrl: './public-board-view.component.scss',
})
export class PublicBoardViewComponent implements OnInit {
  protected readonly appName = APP_NAME;
  private readonly route = inject(ActivatedRoute);
  private readonly boardService = inject(BoardService);
  protected readonly themeService = inject(ThemeService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly canvasComponent = viewChild(CanvasComponent);

  protected readonly BoardBackgroundType = BoardBackgroundType;

  readonly token = signal<string>('');
  readonly isEmbedMode = signal<boolean>(this.route.snapshot.data?.['embed'] === true);
  readonly isLoading = signal<boolean>(true);
  readonly errorMessage = signal<string | null>(null);
  readonly board = signal<PublicSharedBoardDto | null>(null);

  readonly svgDownloadUrl = computed(() => {
    const t = this.token();
    if (!t) {
      return '';
    }
    const isDark = this.themeService.isDark();
    return apiUrl(`/public/share/${encodeURIComponent(t)}/svg?theme=${isDark ? 'dark' : 'light'}`);
  });

  readonly sharePageUrl = computed(() => `/share/${encodeURIComponent(this.token())}`);

  ngOnInit(): void {
    if (this.route.paramMap) {
      this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((pm) => {
        const nextToken = pm.get('token') ?? '';
        this.loadToken(nextToken);
      });
      return;
    }

    this.loadToken(this.route.snapshot.paramMap.get('token') ?? '');
  }

  private loadToken(token: string): void {
    this.token.set(token);
    if (!token.trim()) {
      this.isLoading.set(false);
      this.errorMessage.set('This share link is invalid.');
      return;
    }

    this.isLoading.set(true);
    this.errorMessage.set(null);
    this.board.set(null);

    this.boardService.getPublicSharedBoard(token).subscribe({
      next: (shared) => {
        this.board.set(shared);
        this.isLoading.set(false);

        if (this.isEmbedMode() && !shared.allowEmbed) {
          return;
        }

        setTimeout(() => {
          const canvas = this.canvasComponent();
          if (!canvas) {
            return;
          }
          if (shared.frameId) {
            canvas.zoomToFrame(shared.frameId, false);
          } else {
            canvas.zoomToFitAll();
          }
        }, 60);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.errorMessage.set(
          err?.status === 404
            ? 'This share link is invalid, expired, or has been revoked.'
            : 'Unable to load this shared board right now.',
        );
      },
    });
  }

  toggleTheme(): void {
    this.themeService.setMode(this.themeService.isDark() ? 'light' : 'dark');
  }

  fitToView(): void {
    const shared = this.board();
    const canvas = this.canvasComponent();
    if (!canvas || !shared) {
      return;
    }
    if (shared.frameId) {
      canvas.zoomToFrame(shared.frameId, false);
    } else {
      canvas.zoomToFitAll();
    }
  }
}

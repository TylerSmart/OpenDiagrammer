import { Component, ElementRef, computed, input, output, viewChild } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { CanvasPoint } from '../canvas.models';
import { RenderedConnection } from '../connection.models';
import { CanvasShape } from '../shape.models';

@Component({
  selector: 'app-canvas-minimap',
  imports: [MatButtonModule, MatIconModule, MatTooltipModule],
  templateUrl: './canvas-minimap.component.html',
  styleUrl: './canvas-minimap.component.scss',
})
export class CanvasMinimapComponent {
  readonly shapes = input<CanvasShape[]>([]);
  readonly connections = input<RenderedConnection[]>([]);
  readonly zoom = input<number>(1);
  readonly panX = input<number>(0);
  readonly panY = input<number>(0);
  readonly viewportWidth = input<number>(800);
  readonly viewportHeight = input<number>(600);
  readonly selectedShapeIds = input<ReadonlySet<string>>(new Set<string>());

  readonly navigateWorld = output<CanvasPoint>();
  readonly closeMinimap = output<void>();

  private readonly svgRef = viewChild<ElementRef<SVGSVGElement>>('minimapSvg');
  private isDragging = false;

  readonly viewportWorldRect = computed(() => {
    const z = Math.max(0.05, this.zoom());
    const vw = Math.max(100, this.viewportWidth());
    const vh = Math.max(100, this.viewportHeight());
    return {
      x: -this.panX() / z,
      y: -this.panY() / z,
      width: vw / z,
      height: vh / z,
    };
  });

  readonly worldBounds = computed(() => {
    const vp = this.viewportWorldRect();
    let minX = vp.x;
    let minY = vp.y;
    let maxX = vp.x + vp.width;
    let maxY = vp.y + vp.height;

    for (const s of this.shapes()) {
      minX = Math.min(minX, s.x);
      minY = Math.min(minY, s.y);
      maxX = Math.max(maxX, s.x + s.width);
      maxY = Math.max(maxY, s.y + s.height);
    }

    const padding = 120;
    minX -= padding;
    minY -= padding;
    maxX += padding;
    maxY += padding;

    let width = Math.max(1, maxX - minX);
    let height = Math.max(1, maxY - minY);
    if (width < 400) {
      const diff = (400 - width) / 2;
      minX -= diff;
      width = 400;
    }
    if (height < 300) {
      const diff = (300 - height) / 2;
      minY -= diff;
      height = 300;
    }

    return { minX, minY, width, height };
  });

  readonly viewBoxStr = computed(() => {
    const b = this.worldBounds();
    return `${b.minX} ${b.minY} ${b.width} ${b.height}`;
  });

  readonly strokeScale = computed(() => Math.max(1, this.worldBounds().width / 196));

  readonly frameShapes = computed(() => this.shapes().filter((s) => s.type === 'frame'));
  readonly contentShapes = computed(() => this.shapes().filter((s) => s.type !== 'frame'));

  handlePointerDown(event: PointerEvent): void {
    if (event.button !== 0) {
      return;
    }
    event.stopPropagation();
    this.isDragging = true;
    try {
      this.svgRef()?.nativeElement?.setPointerCapture(event.pointerId);
    } catch {
      // Ignored in tests
    }
    this.emitWorldPoint(event);
  }

  handlePointerMove(event: PointerEvent): void {
    if (!this.isDragging) {
      return;
    }
    event.stopPropagation();
    this.emitWorldPoint(event);
  }

  handlePointerUp(event: PointerEvent): void {
    if (!this.isDragging) {
      return;
    }
    event.stopPropagation();
    this.isDragging = false;
    try {
      this.svgRef()?.nativeElement?.releasePointerCapture(event.pointerId);
    } catch {
      // Ignored in tests
    }
  }

  private emitWorldPoint(event: PointerEvent): void {
    const svgEl = this.svgRef()?.nativeElement;
    if (!svgEl) {
      return;
    }
    const rect = svgEl.getBoundingClientRect();
    if (rect.width <= 0 || rect.height <= 0) {
      return;
    }
    const b = this.worldBounds();
    const scale = Math.min(rect.width / b.width, rect.height / b.height);
    if (scale <= 0) {
      return;
    }
    const padX = (rect.width - b.width * scale) / 2;
    const padY = (rect.height - b.height * scale) / 2;
    const worldX = b.minX + (event.clientX - rect.left - padX) / scale;
    const worldY = b.minY + (event.clientY - rect.top - padY) / scale;
    this.navigateWorld.emit({ x: worldX, y: worldY });
  }
}

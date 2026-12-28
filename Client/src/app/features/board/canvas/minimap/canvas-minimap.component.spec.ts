import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CanvasMinimapComponent } from './canvas-minimap.component';
import { CanvasShape } from '../shape.models';
import { RenderedConnection } from '../connection.models';

describe('CanvasMinimapComponent', () => {
  let fixture: ComponentFixture<CanvasMinimapComponent>;
  let component: CanvasMinimapComponent;

  const mockShapes: CanvasShape[] = [
    {
      id: 'f1',
      type: 'frame',
      x: 0,
      y: 0,
      width: 800,
      height: 600,
      fillColor: 'transparent',
      strokeColor: '#888888',
      strokeWidth: 1.5,
      text: 'Slide 1',
      zIndex: 1,
    },
    {
      id: 's1',
      type: 'rectangle',
      x: 100,
      y: 120,
      width: 140,
      height: 80,
      fillColor: '#ffffff',
      strokeColor: '#2563eb',
      strokeWidth: 2,
      zIndex: 2,
    },
    {
      id: 's2',
      type: 'ellipse',
      x: 340,
      y: 140,
      width: 100,
      height: 100,
      fillColor: '#ffffff',
      strokeColor: '#16a34a',
      strokeWidth: 2,
      zIndex: 3,
    },
  ];

  const mockConnections: RenderedConnection[] = [
    {
      id: 'c1',
      path: 'M 240 160 L 340 190',
      strokeColor: '#2563eb',
      strokeWidth: 2,
      pattern: 'solid',
      routing: 'straight',
      endMarker: 'arrow',
      startPoint: { x: 240, y: 160 },
      endPoint: { x: 340, y: 190 },
      midpoint: { x: 290, y: 175 },
      waypoints: [],
      points: [
        { x: 240, y: 160 },
        { x: 340, y: 190 },
      ],
      segments: [],
    },
  ];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CanvasMinimapComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(CanvasMinimapComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('shapes', mockShapes);
    fixture.componentRef.setInput('connections', mockConnections);
    fixture.componentRef.setInput('zoom', 2);
    fixture.componentRef.setInput('panX', -200);
    fixture.componentRef.setInput('panY', -100);
    fixture.componentRef.setInput('viewportWidth', 1000);
    fixture.componentRef.setInput('viewportHeight', 600);
    fixture.componentRef.setInput('selectedShapeIds', new Set(['s1']));
    fixture.detectChanges();
  });

  it('computes viewport world rectangle and renders frame/shapes/connections in SVG', () => {
    const vp = component.viewportWorldRect();
    expect(vp.x).toBe(100);
    expect(vp.y).toBe(50);
    expect(vp.width).toBe(500);
    expect(vp.height).toBe(300);

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelectorAll('.minimap-frame').length).toBe(1);
    expect(el.querySelectorAll('.minimap-conn').length).toBe(1);
    expect(el.querySelectorAll('.minimap-shape').length).toBe(2);
    expect(el.querySelectorAll('.minimap-shape.selected').length).toBe(1);
    expect(el.querySelector('.minimap-viewport-rect')).toBeTruthy();
  });

  it('emits mapped world coordinates on pointer click and drag', () => {
    const svgEl = fixture.nativeElement.querySelector('svg.minimap-svg') as SVGSVGElement;
    vi.spyOn(svgEl, 'getBoundingClientRect').mockReturnValue({
      left: 0,
      top: 0,
      right: 196,
      bottom: 124,
      width: 196,
      height: 124,
      x: 0,
      y: 0,
      toJSON: () => ({}),
    } as DOMRect);

    const emitted: { x: number; y: number }[] = [];
    component.navigateWorld.subscribe((pt) => emitted.push(pt));

    svgEl.dispatchEvent(
      new PointerEvent('pointerdown', { button: 0, clientX: 98, clientY: 62, bubbles: true }),
    );
    svgEl.dispatchEvent(
      new PointerEvent('pointermove', { button: 0, clientX: 140, clientY: 90, bubbles: true }),
    );
    svgEl.dispatchEvent(
      new PointerEvent('pointerup', { button: 0, clientX: 140, clientY: 90, bubbles: true }),
    );

    expect(emitted.length).toBe(2);
    const bounds = component.worldBounds();
    expect(emitted[0].x).toBeCloseTo(bounds.minX + bounds.width / 2, 1);
    expect(emitted[0].y).toBeCloseTo(bounds.minY + bounds.height / 2, 1);
    expect(emitted[1].x).toBeGreaterThan(emitted[0].x);
    expect(emitted[1].y).toBeGreaterThan(emitted[0].y);
  });

  it('emits closeMinimap when close button is clicked', () => {
    const closeSpy = vi.fn();
    component.closeMinimap.subscribe(closeSpy);
    const btn = fixture.nativeElement.querySelector(
      'button[aria-label="Close minimap"]',
    ) as HTMLButtonElement;
    btn.click();
    expect(closeSpy).toHaveBeenCalledTimes(1);
  });
});

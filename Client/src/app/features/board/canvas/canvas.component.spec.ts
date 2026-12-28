import { ComponentFixture, TestBed } from '@angular/core/testing';
import { BoardBackgroundType } from '../../../core/models/board.models';
import { CanvasComponent } from './canvas.component';
import { CANVAS_CONSTANTS, CanvasDiagramData, CanvasPoint } from './canvas.models';
import { getShapeAnchorPoint } from './connection.models';
import { CanvasShape, FRAME_PRESETS, ResizeHandlePosition } from './shape.models';

interface CanvasResizeTestAccessor {
  isResizing: boolean;
  resizeInitialShape: CanvasShape | null;
  resizeStartPoint: CanvasPoint;
  activeResizeHandle: ResizeHandlePosition | null;
  applyResize: (point: CanvasPoint, snapToGrid?: boolean) => void;
}

describe('CanvasComponent', () => {
  let component: CanvasComponent;
  let fixture: ComponentFixture<CanvasComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CanvasComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(CanvasComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create canvas component', () => {
    expect(component).toBeTruthy();
    expect(component.zoom()).toBe(CANVAS_CONSTANTS.DEFAULT_ZOOM);
    expect(component.panX()).toBe(0);
    expect(component.panY()).toBe(0);
    expect(component.zoomPercentage()).toBe('100%');
  });

  it('should clamp zoom within MIN_ZOOM and MAX_ZOOM bounds', () => {
    component.zoomTo(10.0);
    expect(component.zoom()).toBe(CANVAS_CONSTANTS.MAX_ZOOM);

    component.zoomTo(0.01);
    expect(component.zoom()).toBe(CANVAS_CONSTANTS.MIN_ZOOM);
  });

  it('should zoom in and zoom out via buttons', () => {
    const initialZoom = component.zoom();
    component.zoomIn();
    expect(component.zoom()).toBeGreaterThan(initialZoom);

    component.zoomOut();
    expect(component.zoom()).toBeCloseTo(initialZoom, 2);
  });

  it('should reset zoom and reset view correctly', () => {
    component.zoomTo(2.5);
    component.panBy(150, -80);
    expect(component.zoom()).toBe(2.5);
    expect(component.panX()).toBe(150);
    expect(component.panY()).toBe(-80);

    component.resetView();
    expect(component.zoom()).toBe(CANVAS_CONSTANTS.DEFAULT_ZOOM);
    expect(component.panX()).toBe(0);
    expect(component.panY()).toBe(0);
  });

  it('should toggle fullscreen from controls dock using FullscreenService', async () => {
    const toggleSpy = vi
      .spyOn(component.fullscreenService, 'toggleFullscreen')
      .mockResolvedValue(undefined);
    const fullscreenBtn: HTMLButtonElement | null = fixture.nativeElement.querySelector(
      '.canvas-controls-dock button[aria-label="Fullscreen"]',
    );
    expect(fullscreenBtn).toBeTruthy();

    fullscreenBtn?.click();
    expect(toggleSpy).toHaveBeenCalled();
  });

  it('should pan canvas when panBy is invoked', () => {
    component.panBy(50, 100);
    expect(component.panX()).toBe(50);
    expect(component.panY()).toBe(100);

    component.panBy(-20, -40);
    expect(component.panX()).toBe(30);
    expect(component.panY()).toBe(60);
  });

  it('should convert screen coordinates to world and back accurately', () => {
    // With zoom = 2, panX = 100, panY = 50
    component.zoom.set(2);
    component.panX.set(100);
    component.panY.set(50);

    const rect = fixture.nativeElement.getBoundingClientRect();
    const screenPoint = { x: rect.left + 200, y: rect.top + 150 };

    const world = component.screenToWorld(screenPoint);
    // relativeX = 200, relativeY = 150
    // worldX = (200 - 100) / 2 = 50
    // worldY = (150 - 50) / 2 = 50
    expect(world.x).toBeCloseTo(50, 2);
    expect(world.y).toBeCloseTo(50, 2);

    const backToScreen = component.worldToScreen(world);
    expect(backToScreen.x).toBeCloseTo(screenPoint.x, 2);
    expect(backToScreen.y).toBeCloseTo(screenPoint.y, 2);
  });

  it('should handle wheel event for panning and zooming with ctrlKey', () => {
    const initialPanX = component.panX();
    const initialPanY = component.panY();

    const normalWheelEvent = new WheelEvent('wheel', {
      deltaX: 40,
      deltaY: 60,
      cancelable: true,
    });
    component.handleWheel(normalWheelEvent);

    expect(component.panX()).toBe(initialPanX - 40);
    expect(component.panY()).toBe(initialPanY - 60);

    const initialZoom = component.zoom();
    const zoomWheelEvent = new WheelEvent('wheel', {
      deltaY: -100,
      ctrlKey: true,
      cancelable: true,
    });
    component.handleWheel(zoomWheelEvent);
    expect(component.zoom()).toBeGreaterThan(initialZoom);

    // Shift + wheel converts vertical scroll to horizontal panning
    const curPanX = component.panX();
    const curPanY = component.panY();
    const shiftWheelEvent = new WheelEvent('wheel', {
      deltaY: 50,
      shiftKey: true,
      cancelable: true,
    });
    component.handleWheel(shiftWheelEvent);
    expect(component.panX()).toBe(curPanX - 50);
    expect(component.panY()).toBe(curPanY);
  });

  it('should zoom with physical mouse wheel instead of scrolling', () => {
    // Reset trackpad history
    component['lastTrackpadGestureTime'] = 0;

    const initialZoom = component.zoom();

    // Mouse wheel down (positive deltaY >= 20, deltaX = 0, deltaMode = 0)
    const wheelDown = new WheelEvent('wheel', {
      deltaX: 0,
      deltaY: 100,
      deltaMode: 0,
      clientX: 200,
      clientY: 200,
      cancelable: true,
    });
    component.handleWheel(wheelDown);

    // Zoom should decrease (zoom out)
    expect(component.zoom()).toBeLessThan(initialZoom);

    // Mouse wheel up (negative deltaY, deltaX = 0)
    const zoomAfterDown = component.zoom();
    const wheelUp = new WheelEvent('wheel', {
      deltaX: 0,
      deltaY: -100,
      deltaMode: 0,
      clientX: 200,
      clientY: 200,
      cancelable: true,
    });
    component.handleWheel(wheelUp);

    // Zoom should increase (zoom in)
    expect(component.zoom()).toBeGreaterThan(zoomAfterDown);

    // Line mode mouse wheel (deltaMode = 1, e.g. Firefox)
    const prevZoom = component.zoom();
    const lineWheel = new WheelEvent('wheel', {
      deltaX: 0,
      deltaY: 3,
      deltaMode: 1,
      clientX: 200,
      clientY: 200,
      cancelable: true,
    });
    component.handleWheel(lineWheel);
    expect(component.zoom()).toBeLessThan(prevZoom);
  });

  it('should pan board when scrolling with trackpad gestures (fractional or 2D gestures)', () => {
    const initialZoom = component.zoom();
    const initialPanX = component.panX();
    const initialPanY = component.panY();

    // Fractional delta trackpad scroll
    const trackpadScroll = new WheelEvent('wheel', {
      deltaX: 5.5,
      deltaY: 12.5,
      deltaMode: 0,
      cancelable: true,
    });
    component.handleWheel(trackpadScroll);

    expect(component.panX()).toBeCloseTo(initialPanX - 5.5);
    expect(component.panY()).toBeCloseTo(initialPanY - 12.5);
    expect(component.zoom()).toBe(initialZoom);
  });

  it('should handle pointer drag panning with middle click, right click, or space+left click', () => {
    // Left-click without space should NOT pan
    const leftClickEvent = new PointerEvent('pointerdown', {
      pointerId: 1,
      button: 0,
      clientX: 100,
      clientY: 100,
    });
    component.handlePointerDown(leftClickEvent);
    expect(component.isPanning()).toBe(false);

    // Left-click with space pressed SHOULD pan
    component.isSpacePressed = true;
    component.handlePointerDown(leftClickEvent);
    expect(component.isPanning()).toBe(true);

    const moveEvent = new PointerEvent('pointermove', {
      pointerId: 1,
      clientX: 140,
      clientY: 170,
    });
    component.handlePointerMove(moveEvent);
    expect(component.panX()).toBe(40);
    expect(component.panY()).toBe(70);

    const upEvent = new PointerEvent('pointerup', {
      pointerId: 1,
      clientX: 140,
      clientY: 170,
    });
    component.handlePointerUp(upEvent);
    expect(component.isPanning()).toBe(false);

    // Right-click drag pans
    const rightClickEvent = new PointerEvent('pointerdown', {
      pointerId: 2,
      button: 2,
      clientX: 200,
      clientY: 200,
    });
    component.handlePointerDown(rightClickEvent);
    expect(component.isPanning()).toBe(true);

    const rightMoveEvent = new PointerEvent('pointermove', {
      pointerId: 2,
      clientX: 230,
      clientY: 240,
    });
    component.handlePointerMove(rightMoveEvent);

    component.handlePointerUp(
      new PointerEvent('pointerup', { pointerId: 2, button: 2, clientX: 230, clientY: 240 }),
    );
    expect(component.isPanning()).toBe(false);

    // Verify context menu is prevented right after dragging
    const contextMenuEvent = new MouseEvent('contextmenu', { cancelable: true });
    const spy = vi.spyOn(contextMenuEvent, 'preventDefault');
    component.handleContextMenu(contextMenuEvent);
    expect(spy).toHaveBeenCalled();
  });

  it('should handle keyboard navigation shortcuts', () => {
    // Arrow keys
    component.handleKeyDown(new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    expect(component.panX()).toBe(-20);

    component.handleKeyDown(new KeyboardEvent('keydown', { key: 'ArrowLeft' }));
    expect(component.panX()).toBe(0);

    component.handleKeyDown(new KeyboardEvent('keydown', { key: 'ArrowUp' }));
    expect(component.panY()).toBe(20);

    component.handleKeyDown(new KeyboardEvent('keydown', { key: 'ArrowDown' }));
    expect(component.panY()).toBe(0);

    // Ctrl + '+' zoom in
    const prevZoom = component.zoom();
    component.handleKeyDown(new KeyboardEvent('keydown', { key: '+', ctrlKey: true }));
    expect(component.zoom()).toBeGreaterThan(prevZoom);

    // Ctrl + '0' reset zoom
    component.handleKeyDown(new KeyboardEvent('keydown', { key: '0', ctrlKey: true }));
    expect(component.zoom()).toBe(CANVAS_CONSTANTS.DEFAULT_ZOOM);
  });

  it('should compute background styles based on input properties', () => {
    fixture.componentRef.setInput('backgroundType', BoardBackgroundType.GridLines);
    fixture.detectChanges();

    const styles = component.backgroundStyles();
    expect(styles.backgroundSize).toBe('32px 32px');
    expect(component.isGridLines()).toBe(true);
    expect(component.isGridDots()).toBe(false);

    fixture.componentRef.setInput('backgroundType', BoardBackgroundType.GridDots);
    fixture.detectChanges();
    expect(component.isGridDots()).toBe(true);
    expect(component.isGridLines()).toBe(false);

    // Test adaptive grid scaling at different zoom levels
    // At zoom 1.0, base size is 24px (24px is within [18, 72])
    expect(component.backgroundStyles().backgroundSize).toBe('24px 24px');

    // At extreme zoom out 0.1: baseSize * 0.1 = 2.4px -> multiplier becomes 8 -> 19.2px
    component.zoom.set(0.1);
    const zoomedOutSize = parseFloat(component.backgroundStyles().backgroundSize || '0');
    expect(zoomedOutSize).toBeGreaterThanOrEqual(18);
    expect(zoomedOutSize).toBeLessThanOrEqual(72);

    // At extreme zoom in 4.0: baseSize * 4.0 = 96px -> multiplier becomes 0.5 -> 48px
    component.zoom.set(4.0);
    const zoomedInSize = parseFloat(component.backgroundStyles().backgroundSize || '0');
    expect(zoomedInSize).toBeGreaterThanOrEqual(18);
    expect(zoomedInSize).toBeLessThanOrEqual(72);
  });

  it('should create and select shapes using tools and return to select tool after placing a single shape', () => {
    component.setActiveTool('rectangle');
    expect(component.activeTool()).toBe('rectangle');

    const shape = component.createShape('rectangle', { x: 200, y: 150 });
    expect(component.shapes().length).toBe(1);
    expect(shape.type).toBe('rectangle');
    expect(component.isShapeSelected(shape.id)).toBe(true);
    // Tool returns to select after placing a single shape!
    expect(component.activeTool()).toBe('select');

    // Selection bounding box should match shape bounds
    const box = component.selectionBox();
    expect(box).not.toBeNull();
    expect(box?.minX).toBe(shape.x);
    expect(box?.minY).toBe(shape.y);

    // Clicking canvas with a shape tool creates shape and resets tool to select
    component.setActiveTool('ellipse');
    expect(component.activeTool()).toBe('ellipse');
    component.handlePointerDown(
      new PointerEvent('pointerdown', { button: 0, clientX: 300, clientY: 300 }),
    );
    expect(component.shapes().length).toBe(2);
    expect(component.shapes()[1].type).toBe('ellipse');
    expect(component.activeTool()).toBe('select');

    // Placing a catalog shape also resets tool to select and clears catalog highlight
    component.setActiveTool('uml-class');
    expect(component.activeTool()).toBe('uml-class');
    expect(component.isCatalogToolActive()).toBe(true);
    component.handlePointerDown(
      new PointerEvent('pointerdown', { button: 0, clientX: 400, clientY: 400 }),
    );
    expect(component.shapes().length).toBe(3);
    expect(component.shapes()[2].type).toBe('uml-class');
    expect(component.activeTool()).toBe('select');
    expect(component.isCatalogToolActive()).toBe(false);

    // Clicking on an existing shape selects that shape without creating duplicate
    component.handleShapePointerDown(
      new PointerEvent('pointerdown', { button: 0, clientX: 200, clientY: 150 }),
      shape,
    );
    expect(component.shapes().length).toBe(3);
    expect(component.isShapeSelected(shape.id)).toBe(true);
    expect(component.activeTool()).toBe('select');
  });

  it('should insert shape at viewport center and return to select tool when clicking an already-active shape tool', () => {
    component.setActiveTool('rectangle');
    expect(component.activeTool()).toBe('rectangle');
    const countBefore = component.shapes().length;

    // Clicking again should insert shape at center and return to select
    component.setActiveTool('rectangle');
    expect(component.shapes().length).toBe(countBefore + 1);
    expect(component.shapes()[component.shapes().length - 1].type).toBe('rectangle');
    expect(component.activeTool()).toBe('select');
  });

  it('should create a rectangle when double-clicking on empty canvas area', () => {
    const countBefore = component.shapes().length;
    const canvasViewport = fixture.nativeElement.querySelector('.canvas-viewport-area');
    canvasViewport?.dispatchEvent(
      new MouseEvent('dblclick', { bubbles: true, clientX: 300, clientY: 250 }),
    );
    fixture.detectChanges();

    expect(component.shapes().length).toBe(countBefore + 1);
    expect(component.shapes()[component.shapes().length - 1].type).toBe('rectangle');
  });

  it('should create a shape when dragging from the shape dock and dropping onto canvas', () => {
    const countBefore = component.shapes().length;
    const button = fixture.nativeElement.querySelector(
      '.canvas-tools-dock button[aria-label="Add Diamond"]',
    );
    expect(button).not.toBeNull();

    // Start drag on diamond button
    component.handleToolPointerDown(
      new PointerEvent('pointerdown', { clientX: 500, clientY: 20 }),
      'diamond',
    );
    // Drag down to canvas (> 6px)
    component.handleToolPointerMove(
      new PointerEvent('pointermove', { clientX: 500, clientY: 200 }),
    );
    // Drop onto canvas
    component.handleToolPointerUp(new PointerEvent('pointerup', { clientX: 500, clientY: 200 }));
    fixture.detectChanges();

    expect(component.shapes().length).toBe(countBefore + 1);
    const lastShape = component.shapes()[component.shapes().length - 1];
    expect(lastShape.type).toBe('diamond');
    expect(component.activeTool()).toBe('select');

    // Emulating the browser's subsequent synthetic click event on the dragged tool button
    component.handleToolButtonClick('diamond');
    expect(component.activeTool()).toBe('select');
  });

  it('should switch active tool when tool button is clicked without dragging', () => {
    component.setActiveTool('select');
    component.handleToolButtonClick('rectangle');
    expect(component.activeTool()).toBe('rectangle');
  });

  it('should select multiple shapes and clear selection', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('ellipse', { x: 300, y: 200 });

    component.selectShape(s1.id, false);
    expect(component.selectedShapeIds().size).toBe(1);
    expect(component.isShapeSelected(s1.id)).toBe(true);

    // Multi-select s2
    component.selectShape(s2.id, true);
    expect(component.selectedShapeIds().size).toBe(2);
    expect(component.isShapeSelected(s1.id)).toBe(true);
    expect(component.isShapeSelected(s2.id)).toBe(true);

    // Clear selection
    component.clearSelection();
    expect(component.selectedShapeIds().size).toBe(0);
    expect(component.selectionBox()).toBeNull();
  });

  it('should delete selected shapes and emit diagramChange', () => {
    const emitSpy = vi.spyOn(component.diagramChange, 'emit');
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    component.selectShape(s1.id);
    component.deleteSelectedShapes();

    expect(component.shapes().length).toBe(0);
    expect(component.selectedShapeIds().size).toBe(0);
    expect(emitSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        shapes: [],
      }),
    );
  });

  it('should select all shapes and delete them all via Delete key', () => {
    component.createShape('rectangle', { x: 100, y: 100 });
    component.createShape('ellipse', { x: 200, y: 200 });
    expect(component.shapes().length).toBe(2);

    component.selectAll();
    expect(component.selectedShapeIds().size).toBe(2);

    component.handleKeyDown(new KeyboardEvent('keydown', { key: 'Delete' }));
    expect(component.shapes().length).toBe(0);
  });

  it('should select all shapes and connections via Ctrl+A shortcut', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('ellipse', { x: 300, y: 300 });
    component.createConnection(s1.id, 'right', s2.id, 'left');
    component.clearSelection();

    expect(component.shapes().length).toBe(2);
    expect(component.connections().length).toBe(1);
    expect(component.selectedShapeIds().size).toBe(0);
    expect(component.selectedConnectionIds().size).toBe(0);

    const event = new KeyboardEvent('keydown', { key: 'a', ctrlKey: true, cancelable: true });
    component.handleKeyDown(event);

    expect(component.selectedShapeIds().size).toBe(2);
    expect(component.selectedShapeIds().has(s1.id)).toBe(true);
    expect(component.selectedShapeIds().has(s2.id)).toBe(true);
    expect(component.selectedConnectionIds().size).toBe(1);
    expect(event.defaultPrevented).toBe(true);
  });

  it('should select all items via Cmd+A on macOS and delete them all via Delete', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('ellipse', { x: 300, y: 300 });
    component.createConnection(s1.id, 'right', s2.id, 'left');
    component.clearSelection();

    const metaA = new KeyboardEvent('keydown', { key: 'a', metaKey: true, cancelable: true });
    component.handleKeyDown(metaA);

    expect(component.selectedShapeIds().size).toBe(2);
    expect(component.selectedConnectionIds().size).toBe(1);
    expect(metaA.defaultPrevented).toBe(true);

    component.handleKeyDown(new KeyboardEvent('keydown', { key: 'Delete' }));
    expect(component.shapes().length).toBe(0);
    expect(component.connections().length).toBe(0);
  });

  it('should not trigger canvas selectAll when typing inside an input or contenteditable element', () => {
    component.createShape('rectangle', { x: 100, y: 100 });
    component.clearSelection();

    const input = document.createElement('input');
    document.body.appendChild(input);
    input.focus();

    const event = new KeyboardEvent('keydown', { key: 'a', ctrlKey: true, bubbles: true });
    Object.defineProperty(event, 'target', { value: input, writable: false });

    component.handleKeyDown(event);
    expect(component.selectedShapeIds().size).toBe(0);
    expect(event.defaultPrevented).toBe(false);

    document.body.removeChild(input);
  });

  it('should commit active text editing when selectAll() is invoked', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    component.startEditingShapeText(s1.id);
    component.handleShapeTextInput(s1.id, 'Committed Content');

    component.selectAll();

    expect(component.shapes().find((s) => s.id === s1.id)?.text).toBe('Committed Content');
    expect(component.selectedShapeIds().has(s1.id)).toBe(true);
  });

  it('should delete selected shapes via Cmd+Backspace on macOS', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    component.selectShape(s1.id);

    component.handleKeyDown(new KeyboardEvent('keydown', { key: 'Backspace', metaKey: true }));
    expect(component.shapes().length).toBe(0);
  });

  it('should move shapes with pointer drag and nudge with arrow keys', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    component.selectShape(s1.id);

    // Pointer down on shape
    const downEvent = new PointerEvent('pointerdown', {
      button: 0,
      clientX: 100,
      clientY: 100,
    });
    component.handleShapePointerDown(downEvent, s1);

    // Pointer move
    const moveEvent = new PointerEvent('pointermove', {
      clientX: 140,
      clientY: 130,
    });
    component.handlePointerMove(moveEvent);

    const upEvent = new PointerEvent('pointerup', { button: 0 });
    component.handlePointerUp(upEvent);

    const movedShape = component.shapes().find((s) => s.id === s1.id);
    expect(movedShape?.x).toBe(s1.x + 40);
    expect(movedShape?.y).toBe(s1.y + 30);

    // Nudge with Arrow keys
    component.handleKeyDown(new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    const nudgedShape = component.shapes().find((s) => s.id === s1.id);
    expect(nudgedShape?.x).toBe((movedShape?.x ?? 0) + 1);
  });

  it('should resize shape via OS-window style edge strips and corner handles', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    component.selectShape(s1.id);

    // Test East edge resize (horizontal only)
    const downEast = new PointerEvent('pointerdown', {
      button: 0,
      clientX: s1.x + s1.width,
      clientY: s1.y + s1.height / 2,
    });
    component.handleResizePointerDown(downEast, 'e');

    const moveEast = new PointerEvent('pointermove', {
      clientX: s1.x + s1.width + 30,
      clientY: s1.y + s1.height / 2 + 25, // vertical movement should be ignored for pure horizontal edge
    });
    component.handlePointerMove(moveEast);
    component.handlePointerUp(new PointerEvent('pointerup', { button: 0 }));

    const shapeAfterEast = component.shapes().find((s) => s.id === s1.id);
    expect(shapeAfterEast?.width).toBe(s1.width + 30);
    expect(shapeAfterEast?.height).toBe(s1.height);

    // Test South edge resize (vertical only)
    const downSouth = new PointerEvent('pointerdown', {
      button: 0,
      clientX: shapeAfterEast!.x + shapeAfterEast!.width / 2,
      clientY: shapeAfterEast!.y + shapeAfterEast!.height,
    });
    component.handleResizePointerDown(downSouth, 's');

    const moveSouth = new PointerEvent('pointermove', {
      clientX: shapeAfterEast!.x + shapeAfterEast!.width / 2 + 15, // horizontal movement ignored
      clientY: shapeAfterEast!.y + shapeAfterEast!.height + 40,
    });
    component.handlePointerMove(moveSouth);
    component.handlePointerUp(new PointerEvent('pointerup', { button: 0 }));

    const shapeAfterSouth = component.shapes().find((s) => s.id === s1.id);
    expect(shapeAfterSouth?.width).toBe(s1.width + 30);
    expect(shapeAfterSouth?.height).toBe(s1.height + 40);

    // Test Corner SE resize (both horizontal and vertical)
    const downSE = new PointerEvent('pointerdown', {
      button: 0,
      clientX: shapeAfterSouth!.x + shapeAfterSouth!.width,
      clientY: shapeAfterSouth!.y + shapeAfterSouth!.height,
    });
    component.handleResizePointerDown(downSE, 'se');

    const moveSE = new PointerEvent('pointermove', {
      clientX: shapeAfterSouth!.x + shapeAfterSouth!.width + 20,
      clientY: shapeAfterSouth!.y + shapeAfterSouth!.height + 20,
    });
    component.handlePointerMove(moveSE);
    component.handlePointerUp(new PointerEvent('pointerup', { button: 0 }));

    const finalShape = component.shapes().find((s) => s.id === s1.id);
    expect(finalShape?.width).toBe(s1.width + 50);
    expect(finalShape?.height).toBe(s1.height + 60);
  });

  it('should snap shape resizing to another shape within threshold and emit alignment guides', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    component.updateShape(s1.id, { x: 100, y: 100, width: 120, height: 80 });
    const s2 = component.createShape('rectangle', { x: 300, y: 100 });
    component.updateShape(s2.id, { x: 300, y: 100, width: 120, height: 80 });

    component.selectShape(s1.id);

    // Resize s1 via East handle towards s2 at x: 300
    // s1 is at x: 100 with width 120 -> right edge is at 220
    const downEast = new PointerEvent('pointerdown', {
      button: 0,
      clientX: 220,
      clientY: 140,
    });
    component.handleResizePointerDown(downEast, 'e');

    // Drag by +77px (cursor at 297, right edge at 297), which is within 8px of s2's left edge at 300
    const moveEast = new PointerEvent('pointermove', {
      clientX: 297,
      clientY: 140,
    });
    component.handlePointerMove(moveEast);

    // It should snap s1's right edge to 300, so newWidth = 200
    const resizedS1 = component.shapes().find((s) => s.id === s1.id);
    expect(resizedS1?.width).toBe(200);

    // Alignment guides should be emitted with vertical guide at coordinate 300
    const guides = component.alignmentGuides();
    expect(guides.length).toBeGreaterThanOrEqual(1);
    expect(guides.some((g) => g.type === 'vertical' && g.coordinate === 300)).toBe(true);

    // Pointer up clears alignment guides
    component.handlePointerUp(new PointerEvent('pointerup', { button: 0 }));
    expect(component.alignmentGuides().length).toBe(0);
  });

  it('should bypass resize snapping when Alt key is held', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    component.updateShape(s1.id, { x: 100, y: 100, width: 120, height: 80 });
    const s2 = component.createShape('rectangle', { x: 300, y: 100 });
    component.updateShape(s2.id, { x: 300, y: 100, width: 120, height: 80 });

    component.selectShape(s1.id);

    const downEast = new PointerEvent('pointerdown', {
      button: 0,
      clientX: 220,
      clientY: 140,
    });
    component.handleResizePointerDown(downEast, 'e');

    // Drag by +77px with altKey: true
    const moveEast = new PointerEvent('pointermove', {
      clientX: 297,
      clientY: 140,
      altKey: true,
    });
    component.handlePointerMove(moveEast);

    // It should NOT snap; width should be raw 120 + 77 = 197
    const resizedS1 = component.shapes().find((s) => s.id === s1.id);
    expect(resizedS1?.width).toBe(197);
    expect(component.alignmentGuides().length).toBe(0);

    component.handlePointerUp(new PointerEvent('pointerup', { button: 0 }));
  });

  it('should clear alignment guides and restore shape when resize is cancelled via Escape', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    component.updateShape(s1.id, { x: 100, y: 100, width: 120, height: 80 });
    const s2 = component.createShape('rectangle', { x: 300, y: 100 });
    component.updateShape(s2.id, { x: 300, y: 100, width: 120, height: 80 });

    component.selectShape(s1.id);

    const downEast = new PointerEvent('pointerdown', {
      button: 0,
      clientX: 220,
      clientY: 140,
    });
    component.handleResizePointerDown(downEast, 'e');

    const moveEast = new PointerEvent('pointermove', {
      clientX: 297,
      clientY: 140,
    });
    component.handlePointerMove(moveEast);
    expect(component.alignmentGuides().length).toBeGreaterThanOrEqual(1);

    // Cancel via Escape key
    component.handleKeyDown(new KeyboardEvent('keydown', { key: 'Escape' }));

    expect(component.alignmentGuides().length).toBe(0);
    const restoredS1 = component.shapes().find((s) => s.id === s1.id);
    expect(restoredS1?.width).toBe(120);
  });

  it('should select shapes via marquee drag selection', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('diamond', { x: 400, y: 400 });
    component.clearSelection();

    // Drag marquee covering s1 but not s2
    const downEvent = new PointerEvent('pointerdown', {
      button: 0,
      clientX: 0,
      clientY: 0,
    });
    component.handlePointerDown(downEvent);

    const moveEvent = new PointerEvent('pointermove', {
      clientX: 250,
      clientY: 250,
    });
    component.handlePointerMove(moveEvent);
    expect(component.marqueeBox()).not.toBeNull();

    const upEvent = new PointerEvent('pointerup', { button: 0 });
    component.handlePointerUp(upEvent);

    expect(component.marqueeBox()).toBeNull();
    expect(component.isShapeSelected(s1.id)).toBe(true);
    expect(component.isShapeSelected(s2.id)).toBe(false);
  });

  it('should create and render connections between shapes', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('ellipse', { x: 400, y: 100 });

    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');
    expect(component.connections().length).toBe(1);
    expect(conn.sourceShapeId).toBe(s1.id);
    expect(conn.targetShapeId).toBe(s2.id);

    const rendered = component.renderedConnections();
    expect(rendered.length).toBe(1);
    expect(rendered[0].id).toBe(conn.id);
    expect(rendered[0].path).toContain('M');

    // Selection
    expect(component.isConnectionSelected(conn.id)).toBe(true);
    component.clearSelection();
    expect(component.isConnectionSelected(conn.id)).toBe(false);

    component.selectConnection(conn.id);
    expect(component.isConnectionSelected(conn.id)).toBe(true);
  });

  it('should dynamically update connection paths when connected shapes move', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });

    const _conn = component.createConnection(s1.id, 'right', s2.id, 'left');
    const initialPath = component.renderedConnections()[0].path;

    // Move s1
    component.selectShape(s1.id);
    component.handleKeyDown(new KeyboardEvent('keydown', { key: 'ArrowRight' }));

    const updatedPath = component.renderedConnections()[0].path;
    expect(updatedPath).not.toBe(initialPath);
  });

  it('should delete connections when either connected shape is deleted', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });
    component.createConnection(s1.id, 'right', s2.id, 'left');
    expect(component.connections().length).toBe(1);

    component.selectShape(s1.id);
    component.deleteSelectedShapes();

    expect(component.shapes().length).toBe(1);
    expect(component.connections().length).toBe(0);
  });

  it('should create connection via dragging from an anchor point', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });

    // Anchor down on s1 right anchor
    const anchorEvent = new PointerEvent('pointerdown', {
      button: 0,
      clientX: s1.x + s1.width,
      clientY: s1.y + s1.height / 2,
    });
    component.handleAnchorPointerDown({
      event: anchorEvent,
      shape: s1,
      anchor: 'right',
    });

    expect(component.inProgressConnection()).not.toBeNull();

    // Hover over s2 left anchor
    component.handleAnchorHover({ shape: s2, anchor: 'left' });

    // Pointer move
    const moveEvent = new PointerEvent('pointermove', {
      clientX: s2.x,
      clientY: s2.y + s2.height / 2,
    });
    component.handlePointerMove(moveEvent);

    // Pointer up to complete connection
    const upEvent = new PointerEvent('pointerup', {
      button: 0,
      clientX: s2.x,
      clientY: s2.y + s2.height / 2,
    });
    component.handlePointerUp(upEvent);

    expect(component.inProgressConnection()).toBeNull();
    expect(component.connections().length).toBe(1);
    const newConn = component.connections()[0];
    expect(newConn.sourceShapeId).toBe(s1.id);
    expect(newConn.targetShapeId).toBe(s2.id);
    expect(newConn.targetAnchor).toBe('left');
  });

  it('should create connection via two consecutive clicks (click-to-connect)', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });

    component.setActiveTool('connection');

    // Click 1: Click s1 right anchor (without dragging)
    const anchor1Event = new PointerEvent('pointerdown', {
      button: 0,
      clientX: s1.x + s1.width,
      clientY: s1.y + s1.height / 2,
    });
    component.handleAnchorPointerDown({
      event: anchor1Event,
      shape: s1,
      anchor: 'right',
    });

    const up1Event = new PointerEvent('pointerup', {
      button: 0,
      clientX: s1.x + s1.width,
      clientY: s1.y + s1.height / 2,
    });
    component.handlePointerUp(up1Event);

    // Connection remains in progress waiting for next target!
    expect(component.inProgressConnection()).not.toBeNull();
    expect(component.inProgressConnection()?.sourceShapeId).toBe(s1.id);

    // Click 2: Click s2 left anchor
    const anchor2Event = new PointerEvent('pointerdown', {
      button: 0,
      clientX: s2.x,
      clientY: s2.y + s2.height / 2,
    });
    component.handleAnchorPointerDown({
      event: anchor2Event,
      shape: s2,
      anchor: 'left',
    });

    expect(component.inProgressConnection()).toBeNull();
    expect(component.connections().length).toBe(1);
    expect(component.activeTool()).toBe('connection');

    // User can manually return to select tool
    component.setActiveTool('select');
    expect(component.activeTool()).toBe('select');
  });

  it('should magnetically snap to nearest target anchor during drag', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });

    const anchorEvent = new PointerEvent('pointerdown', {
      button: 0,
      clientX: s1.x + s1.width,
      clientY: s1.y + s1.height / 2,
    });
    component.handleAnchorPointerDown({
      event: anchorEvent,
      shape: s1,
      anchor: 'right',
    });

    const s2LeftAnchor = { x: s2.x, y: s2.y + s2.height / 2 };
    const nearScreenPoint = component.worldToScreen({
      x: s2LeftAnchor.x - 10,
      y: s2LeftAnchor.y,
    });

    const nearEvent = new PointerEvent('pointermove', {
      clientX: nearScreenPoint.x,
      clientY: nearScreenPoint.y,
    });
    component.handlePointerMove(nearEvent);

    const inProg = component.inProgressConnection();
    expect(inProg).not.toBeNull();
    expect(inProg?.targetShapeId).toBe(s2.id);
    expect(inProg?.targetAnchor).toBe('left');
  });

  it('should cancel in-progress connection on Escape key', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    component.setActiveTool('connection');
    component.handleAnchorPointerDown({
      event: new PointerEvent('pointerdown', { button: 0 }),
      shape: s1,
      anchor: 'top',
    });

    expect(component.inProgressConnection()).not.toBeNull();

    component.handleKeyDown(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(component.inProgressConnection()).toBeNull();
    expect(component.activeTool()).toBe('select');
  });

  it('should customize connection routing, pattern, markers, color, and stroke width', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });
    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');

    expect(component.singleSelectedConnection()?.id).toBe(conn.id);

    // Change routing
    component.setConnectionRouting('curved');
    expect(component.connections()[0].routing).toBe('curved');

    component.setConnectionRouting('straight');
    expect(component.connections()[0].routing).toBe('straight');

    // Change pattern
    component.setConnectionPattern('dashed');
    expect(component.connections()[0].pattern).toBe('dashed');

    // Change markers
    component.setConnectionMarkers('both');
    expect(component.connections()[0].startMarker).toBe('arrow');
    expect(component.connections()[0].endMarker).toBe('arrow');

    component.setConnectionMarkers('none');
    expect(component.connections()[0].startMarker).toBe('none');
    expect(component.connections()[0].endMarker).toBe('none');

    // Change color and width
    component.setConnectionColor('#1976d2');
    component.setConnectionWidth(4);
    expect(component.connections()[0].strokeColor).toBe('#1976d2');
    expect(component.connections()[0].strokeWidth).toBe(4);
  });

  it('should support connection text labels and editing and automatically focus the input', async () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });
    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');

    component.startEditingConnectionText(conn.id);
    expect(component.editingConnectionId()).toBe(conn.id);
    fixture.detectChanges();
    await fixture.whenStable();

    const inputEl = fixture.nativeElement.querySelector(
      '.connection-text-editor input',
    ) as HTMLInputElement;
    expect(inputEl).not.toBeNull();
    expect(document.activeElement).toBe(inputEl);

    component.finishEditingConnectionText(conn.id, 'Connects Service A to B');
    expect(component.editingConnectionId()).toBeNull();
    expect(component.connections()[0].text).toBe('Connects Service A to B');
  });

  it('should focus the text input when connector is double clicked', async () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });
    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');
    fixture.detectChanges();

    const pathEl = fixture.nativeElement.querySelector('.connection-path') as SVGPathElement;
    pathEl?.dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));
    fixture.detectChanges();
    await fixture.whenStable();

    expect(component.editingConnectionId()).toBe(conn.id);
    const inputEl = fixture.nativeElement.querySelector(
      '.connection-text-editor input',
    ) as HTMLInputElement;
    expect(inputEl).not.toBeNull();
    expect(document.activeElement).toBe(inputEl);
  });

  it('should insert, drag, and remove waypoints on selected connection', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });
    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');

    // Drag midpoint handle to insert waypoint
    const screenPt = component.worldToScreen({ x: 250, y: 100 });
    component.handleMidpointPointerDown(
      new PointerEvent('pointerdown', { button: 0, clientX: screenPt.x, clientY: screenPt.y }),
      conn.id,
      0,
    );

    expect(component.connections()[0].waypoints?.length).toBe(1);

    // Drag the waypoint down
    const newScreenPt = component.worldToScreen({ x: 250, y: 220 });
    component.handlePointerMove(
      new PointerEvent('pointermove', { clientX: newScreenPt.x, clientY: newScreenPt.y }),
    );
    component.handlePointerUp(new PointerEvent('pointerup', { button: 0 }));

    const updatedConn = component.connections()[0];
    expect(updatedConn.waypoints?.[0].y).toBeCloseTo(220, 0);

    // Remove waypoint via dblclick
    component.handleWaypointDblClick(new MouseEvent('dblclick'), conn.id, 0);
    expect(component.connections()[0].waypoints?.length).toBe(0);
  });

  it('should reconnect connection target to another shape via endpoint handle drag', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });
    const s3 = component.createShape('rectangle', { x: 400, y: 300 });

    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');
    component.selectConnection(conn.id);

    expect(component.connections()[0].targetShapeId).toBe(s2.id);

    // Pointer down on target endpoint handle
    const s2LeftAnchor = { x: s2.x, y: s2.y + s2.height / 2 };
    const s2ScreenPt = component.worldToScreen(s2LeftAnchor);
    component.handleEndpointPointerDown(
      new PointerEvent('pointerdown', { button: 0, clientX: s2ScreenPt.x, clientY: s2ScreenPt.y }),
      conn.id,
      'target',
    );

    expect(component.draggingEndpoint()).toEqual({ connId: conn.id, endpoint: 'target' });
    expect(component.reconnectingPreview()).not.toBeNull();

    // Drag to s3 top anchor
    const s3TopAnchor = { x: s3.x + s3.width / 2, y: s3.y };
    const s3ScreenPt = component.worldToScreen(s3TopAnchor);
    component.handlePointerMove(
      new PointerEvent('pointermove', { clientX: s3ScreenPt.x, clientY: s3ScreenPt.y }),
    );
    fixture.detectChanges();

    // Live reconnecting preview line should be rendered in the DOM
    const previewEl = fixture.nativeElement.querySelector(
      '.connection-path.in-progress.reconnecting',
    );
    expect(previewEl).not.toBeNull();
    expect(component.reconnectingPreview()?.targetShapeId).toBe(s3.id);
    expect(component.reconnectingPreview()?.targetAnchor).toBe('top');

    component.handlePointerUp(new PointerEvent('pointerup', { button: 0 }));

    expect(component.draggingEndpoint()).toBeNull();
    expect(component.reconnectingPreview()).toBeNull();
    const updated = component.connections()[0];
    expect(updated.targetShapeId).toBe(s3.id);
    expect(updated.targetAnchor).toBe('top');
  });

  it('should show preview line when reconnecting source endpoint and cancel on Escape', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });
    const s3 = component.createShape('rectangle', { x: 100, y: 300 });

    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');
    component.selectConnection(conn.id);

    // Pointer down on source endpoint
    const s1RightAnchor = { x: s1.x + s1.width, y: s1.y + s1.height / 2 };
    const s1ScreenPt = component.worldToScreen(s1RightAnchor);
    component.handleEndpointPointerDown(
      new PointerEvent('pointerdown', { button: 0, clientX: s1ScreenPt.x, clientY: s1ScreenPt.y }),
      conn.id,
      'source',
    );

    expect(component.draggingEndpoint()).toEqual({ connId: conn.id, endpoint: 'source' });
    expect(component.reconnectingPreview()).not.toBeNull();

    // Move towards s3 top anchor
    const s3TopAnchor = { x: s3.x + s3.width / 2, y: s3.y };
    const s3ScreenPt = component.worldToScreen(s3TopAnchor);
    component.handlePointerMove(
      new PointerEvent('pointermove', { clientX: s3ScreenPt.x, clientY: s3ScreenPt.y }),
    );

    expect(component.reconnectingPreview()?.sourceShapeId).toBe(s3.id);
    expect(component.reconnectingPreview()?.sourceAnchor).toBe('top');

    // Press Escape to cancel reconnect
    component.handleKeyDown(new KeyboardEvent('keydown', { key: 'Escape' }));

    expect(component.draggingEndpoint()).toBeNull();
    expect(component.reconnectingPreview()).toBeNull();
    // Connection source remains original s1
    expect(component.connections()[0].sourceShapeId).toBe(s1.id);
    expect(component.connections()[0].sourceAnchor).toBe('right');
  });

  it('should render endpoint reconnect handles and reshape handles only when connection is selected', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });
    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');

    component.clearSelection();
    component.hoveredConnectionId.set(conn.id);
    fixture.detectChanges();

    // When connection is only hovered (not selected), handles are not rendered so shape anchors are unobstructed
    const hoveredEndpoints = fixture.nativeElement.querySelectorAll('.connection-endpoint-handle');
    expect(hoveredEndpoints.length).toBe(0);

    const hoveredMidpoints = fixture.nativeElement.querySelectorAll(
      '.connection-segment-handle, .connection-midpoint-handle',
    );
    expect(hoveredMidpoints.length).toBe(0);

    // When connection is selected, handles ARE rendered
    component.selectConnection(conn.id);
    fixture.detectChanges();

    const selectedEndpoints = fixture.nativeElement.querySelectorAll('.connection-endpoint-handle');
    expect(selectedEndpoints.length).toBe(2);

    const selectedMidpoints = fixture.nativeElement.querySelectorAll(
      '.connection-segment-handle, .connection-midpoint-handle',
    );
    expect(selectedMidpoints.length).toBeGreaterThan(0);
  });

  it('should route orthogonal connections with outward clearance when sharing bottom-to-bottom anchors', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });
    const conn = component.createConnection(s1.id, 'bottom', s2.id, 'bottom');

    const rendered = component.renderedConnections().find((c) => c.id === conn.id);
    expect(rendered).toBeDefined();

    // Shape center is y = 100, height = 80 -> top y = 60, bottom y = 140.
    // Clearance stub steps down below both shapes (140 + 20 = 160)
    expect(rendered!.points.length).toBe(4);
    expect(rendered!.points[0].y).toBe(140);
    expect(rendered!.points[1].y).toBe(160);
    expect(rendered!.points[2].y).toBe(160);
    expect(rendered!.points[3].y).toBe(140);
    expect(rendered!.path).toContain('L 100 160 L 400 160');
  });

  it('should smoothly interpolate curved connections through multiple waypoints using cubic Bezier spline', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 500, y: 100 });
    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');

    component.updateConnection(conn.id, {
      routing: 'curved',
      waypoints: [{ x: 300, y: 250 }],
    });

    const rendered = component.renderedConnections().find((c) => c.id === conn.id);
    expect(rendered).toBeDefined();
    expect(rendered!.routing).toBe('curved');
    expect(rendered!.waypoints.length).toBe(1);
    // Path is a smooth continuous cubic Bezier curve (C) exiting perpendicular to anchors without hard linear joints (L)
    expect(rendered!.path).toContain('C');
    expect(rendered!.path).not.toContain('L');
  });

  it('should extract segments on orthogonal connections and support 1D segment dragging', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });
    const conn = component.createConnection(s1.id, 'bottom', s2.id, 'bottom');

    const rendered = component.renderedConnections().find((c) => c.id === conn.id);
    expect(rendered).toBeDefined();
    // Segment 1 is the bottom horizontal line connecting the two legs (length = 300 >= 30)
    expect(rendered!.segments.length).toBeGreaterThan(0);
    const horizSeg = rendered!.segments.find((s) => s.orientation === 'horizontal');
    expect(horizSeg).toBeDefined();

    // Start dragging horizontal segment down (delta y to y = 220)
    const segScreenPt = component.worldToScreen(horizSeg!.midpoint);
    component.handleSegmentPointerDown(
      new PointerEvent('pointerdown', {
        button: 0,
        clientX: segScreenPt.x,
        clientY: segScreenPt.y,
      }),
      conn.id,
      horizSeg!,
    );

    const movedScreenPt = component.worldToScreen({ x: horizSeg!.midpoint.x, y: 220 });
    component.handlePointerMove(
      new PointerEvent('pointermove', { clientX: movedScreenPt.x, clientY: movedScreenPt.y }),
    );
    component.handlePointerUp(new PointerEvent('pointerup', { button: 0 }));

    // Recomputed connection should have stepped down to y = 220
    const updated = component.renderedConnections().find((c) => c.id === conn.id);
    expect(updated).toBeDefined();
    const updatedPoints = updated!.points;
    expect(updatedPoints.some((p) => p.y === 220)).toBe(true);
  });

  it('should enforce minimum outward clearance length before turning on orthogonal connections', () => {
    // s1 at (100, 100), s2 placed below and to the right at (200, 300)
    // Connect from s1 right anchor to s2 top anchor
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 200, y: 300 });
    const conn = component.createConnection(s1.id, 'right', s2.id, 'top');

    const rendered = component.renderedConnections().find((c) => c.id === conn.id);
    expect(rendered).toBeDefined();

    // s1 center (100, 100), width 120 -> right anchor x = 160, y = 100
    // Line must travel rightwards by at least 20px stub before making any vertical turn
    const pts = rendered!.points;
    expect(pts[0].x).toBe(160);
    expect(pts[0].y).toBe(100);
    // Next point must be at x >= 180 (160 + 20) with y = 100, coming straight out of the right side
    expect(pts[1].x).toBeGreaterThanOrEqual(180);
    expect(pts[1].y).toBe(100);
  });

  it('should magnetically snap to align with neighboring points when dragging within threshold', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 400, y: 100 });
    const conn = component.createConnection(s1.id, 'bottom', s2.id, 'bottom');

    const rendered = component.renderedConnections().find((c) => c.id === conn.id);
    const horizSeg = rendered!.segments.find((s) => s.orientation === 'horizontal');
    expect(horizSeg).toBeDefined();

    // Bottom anchor y is 140. Start dragging horizontal segment near 140 (e.g. y = 145, which is within 12px)
    const segScreenPt = component.worldToScreen(horizSeg!.midpoint);
    component.handleSegmentPointerDown(
      new PointerEvent('pointerdown', {
        button: 0,
        clientX: segScreenPt.x,
        clientY: segScreenPt.y,
      }),
      conn.id,
      horizSeg!,
    );

    const nearScreenPt = component.worldToScreen({ x: horizSeg!.midpoint.x, y: 145 });
    component.handlePointerMove(
      new PointerEvent('pointermove', { clientX: nearScreenPt.x, clientY: nearScreenPt.y }),
    );
    component.handlePointerUp(new PointerEvent('pointerup', { button: 0 }));

    // The segment should snap directly to y = 140, collapsing corners into a straight alignment
    const updated = component.renderedConnections().find((c) => c.id === conn.id);
    expect(updated).toBeDefined();
    // After collapsing, points will align at y = 140
    expect(updated!.points.every((p) => p.y === 140)).toBe(true);
  });

  it('should reset connection waypoints when resetConnectionWaypoints is called', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 300, y: 100 });
    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');

    component.updateConnection(conn.id, {
      waypoints: [
        { x: 200, y: 50 },
        { x: 250, y: 150 },
      ],
    });

    const connWithWaypoints = component.connections().find((c) => c.id === conn.id);
    expect(connWithWaypoints?.waypoints?.length).toBe(2);

    component.resetConnectionWaypoints(conn.id);

    const resetConn = component.connections().find((c) => c.id === conn.id);
    expect(resetConn?.waypoints?.length).toBe(0);
  });

  it('should reset connection waypoints when handleSegmentDblClick is called', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 300, y: 100 });
    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');

    component.updateConnection(conn.id, {
      waypoints: [{ x: 200, y: 200 }],
    });

    const dblClickEvent = new MouseEvent('dblclick', { bubbles: true, cancelable: true });
    const stopSpy = vi.spyOn(dblClickEvent, 'stopPropagation');

    component.handleSegmentDblClick(dblClickEvent, conn.id);

    expect(stopSpy).toHaveBeenCalled();
    const resetConn = component.connections().find((c) => c.id === conn.id);
    expect(resetConn?.waypoints?.length).toBe(0);
  });

  it('should reset connection waypoints when double-clicking segment handle via consecutive pointerdowns', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 300, y: 100 });
    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');

    component.updateConnection(conn.id, {
      waypoints: [{ x: 200, y: 200 }],
    });

    const rendered = component.renderedConnections().find((c) => c.id === conn.id);
    expect(rendered?.segments?.length).toBeGreaterThan(0);
    const targetSegment = rendered!.segments![0];

    // First click
    const evt1 = new PointerEvent('pointerdown', {
      button: 0,
      clientX: 200,
      clientY: 150,
      bubbles: true,
      cancelable: true,
    });
    component.handleSegmentPointerDown(evt1, conn.id, targetSegment);

    // Second click rapidly at same position
    const evt2 = new PointerEvent('pointerdown', {
      button: 0,
      clientX: 201,
      clientY: 151,
      bubbles: true,
      cancelable: true,
    });
    component.handleSegmentPointerDown(evt2, conn.id, targetSegment);

    const resetConn = component.connections().find((c) => c.id === conn.id);
    expect(resetConn?.waypoints?.length).toBe(0);
  });

  it('should remove specific waypoint when double-clicking waypoint handle via consecutive pointerdowns', () => {
    const s1 = component.createShape('rectangle', { x: 100, y: 100 });
    const s2 = component.createShape('rectangle', { x: 300, y: 100 });
    const conn = component.createConnection(s1.id, 'right', s2.id, 'left');

    component.updateConnection(conn.id, {
      routing: 'straight',
      waypoints: [
        { x: 150, y: 120 },
        { x: 250, y: 180 },
      ],
    });

    // First click on waypoint 0
    const evt1 = new PointerEvent('pointerdown', {
      button: 0,
      clientX: 150,
      clientY: 120,
      bubbles: true,
      cancelable: true,
    });
    component.handleWaypointPointerDown(evt1, conn.id, 0);

    // Second click rapidly on waypoint 0
    const evt2 = new PointerEvent('pointerdown', {
      button: 0,
      clientX: 151,
      clientY: 121,
      bubbles: true,
      cancelable: true,
    });
    component.handleWaypointPointerDown(evt2, conn.id, 0);

    const updatedConn = component.connections().find((c) => c.id === conn.id);
    expect(updatedConn?.waypoints?.length).toBe(1);
    expect(updatedConn?.waypoints?.[0]).toEqual({ x: 250, y: 180 });
  });

  describe('Self-Loop Connections', () => {
    it('should create a self-loop connection when source and target are the same shape with different handles', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });
      const bottomPt = getShapeAnchorPoint(s1, 'bottom');
      const leftPt = getShapeAnchorPoint(s1, 'left');

      const conn = component.createConnection(s1.id, 'bottom', s1.id, 'left');

      expect(conn).toBeDefined();
      expect(conn.sourceShapeId).toBe(s1.id);
      expect(conn.targetShapeId).toBe(s1.id);
      expect(conn.sourceAnchor).toBe('bottom');
      expect(conn.targetAnchor).toBe('left');

      const rendered = component.renderedConnections().find((c) => c.id === conn.id);
      expect(rendered).toBeDefined();

      // Points should exit bottom, loop around outside the bottom-left corner, and enter left
      const pts = rendered!.points;
      expect(pts.length).toBeGreaterThanOrEqual(4);
      expect(pts[0]).toEqual(bottomPt);
      expect(pts[pts.length - 1]).toEqual(leftPt);

      // All intermediate points must stay strictly outside the shape interior
      for (let i = 1; i < pts.length - 1; i++) {
        const pt = pts[i];
        const insideInterior =
          pt.x > s1.x && pt.x < s1.x + s1.width && pt.y > s1.y && pt.y < s1.y + s1.height;
        expect(insideInterior).toBe(false);
      }
    });

    it('should reject creating a connection on the exact same connector handle', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });

      expect(() => {
        component.createConnection(s1.id, 'bottom', s1.id, 'bottom');
      }).toThrow('A connector cannot loop on the same connector handle');
    });

    it('should reject updating a connection to loop on the same handle', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });
      const conn = component.createConnection(s1.id, 'bottom', s1.id, 'left');

      component.updateConnection(conn.id, { targetAnchor: 'bottom' });

      const updated = component.connections().find((c) => c.id === conn.id);
      // Target anchor should remain 'left', update rejected
      expect(updated?.targetAnchor).toBe('left');
    });

    it('should complete a self-loop when user clicks a different anchor on the same shape', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });
      const bottomPt = getShapeAnchorPoint(s1, 'bottom');
      const leftPt = getShapeAnchorPoint(s1, 'left');

      // Start connection on bottom anchor
      component.handleAnchorPointerDown({
        event: new PointerEvent('pointerdown', {
          button: 0,
          clientX: bottomPt.x,
          clientY: bottomPt.y,
        }),
        shape: s1,
        anchor: 'bottom',
      });

      expect(component.inProgressConnection()).toBeTruthy();
      expect(component.inProgressConnection()?.sourceShapeId).toBe(s1.id);
      expect(component.inProgressConnection()?.sourceAnchor).toBe('bottom');

      // Click left anchor on the same shape
      component.handleAnchorPointerDown({
        event: new PointerEvent('pointerdown', { button: 0, clientX: leftPt.x, clientY: leftPt.y }),
        shape: s1,
        anchor: 'left',
      });

      // In-progress connection should be finalized
      expect(component.inProgressConnection()).toBeNull();

      const conns = component.connections();
      const selfConn = conns.find((c) => c.sourceShapeId === s1.id && c.targetShapeId === s1.id);
      expect(selfConn).toBeDefined();
      expect(selfConn?.sourceAnchor).toBe('bottom');
      expect(selfConn?.targetAnchor).toBe('left');
    });

    it('should NOT complete a connection when user clicks the exact same anchor', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });
      const bottomPt = getShapeAnchorPoint(s1, 'bottom');

      // Start connection on bottom anchor
      component.handleAnchorPointerDown({
        event: new PointerEvent('pointerdown', {
          button: 0,
          clientX: bottomPt.x,
          clientY: bottomPt.y,
        }),
        shape: s1,
        anchor: 'bottom',
      });

      expect(component.inProgressConnection()).toBeTruthy();

      // Click same bottom anchor again
      component.handleAnchorPointerDown({
        event: new PointerEvent('pointerdown', {
          button: 0,
          clientX: bottomPt.x,
          clientY: bottomPt.y,
        }),
        shape: s1,
        anchor: 'bottom',
      });

      // No connection should be created on the same handle
      expect(component.connections().length).toBe(0);
    });

    it('should snap to different anchors on the same shape during dragging, but not the same handle', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });
      const bottomPt = getShapeAnchorPoint(s1, 'bottom');
      const leftPt = getShapeAnchorPoint(s1, 'left');

      // Start connection at bottom anchor
      component.handleAnchorPointerDown({
        event: new PointerEvent('pointerdown', {
          button: 0,
          clientX: bottomPt.x,
          clientY: bottomPt.y,
        }),
        shape: s1,
        anchor: 'bottom',
      });

      // Move near the starting bottom anchor - should NOT snap to bottom anchor
      component.handlePointerMove(
        new PointerEvent('pointermove', { clientX: bottomPt.x, clientY: bottomPt.y - 2 }),
      );
      const inProgNearSame = component.inProgressConnection();
      expect(inProgNearSame?.targetAnchor).toBeUndefined();

      // Move near the left anchor - should snap to left anchor
      component.handlePointerMove(
        new PointerEvent('pointermove', { clientX: leftPt.x + 2, clientY: leftPt.y }),
      );
      const inProgNearLeft = component.inProgressConnection();
      expect(inProgNearLeft?.targetShapeId).toBe(s1.id);
      expect(inProgNearLeft?.targetAnchor).toBe('left');
    });

    it('should render a curved self-loop outside the shape boundaries', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });
      const conn = component.createConnection(s1.id, 'bottom', s1.id, 'left');
      component.updateConnection(conn.id, { routing: 'curved' });

      const rendered = component.renderedConnections().find((c) => c.id === conn.id);
      expect(rendered).toBeDefined();
      expect(rendered?.routing).toBe('curved');
      expect(rendered?.path).toContain('C');
      // Midpoint should be outside below the shape
      expect(rendered?.midpoint.x).toBeLessThan(s1.x + s1.width / 2);
      expect(rendered?.midpoint.y).toBeGreaterThan(s1.y + s1.height);
    });

    it('should move self-loop waypoints when the parent shape is moved', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });
      const conn = component.createConnection(s1.id, 'bottom', s1.id, 'left');
      component.updateConnection(conn.id, {
        waypoints: [{ x: 50, y: 220 }],
      });

      // Select s1 and drag it by delta (+50, +50)
      component.selectShape(s1.id);

      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 150, clientY: 150 }),
        s1,
      );

      component.handlePointerMove(new PointerEvent('pointermove', { clientX: 200, clientY: 200 }));

      const updatedConn = component.connections().find((c) => c.id === conn.id);
      expect(updatedConn?.waypoints?.[0]).toEqual({ x: 100, y: 270 });
    });

    it('should allow initiating a new connection from an anchor that already has an existing connection emerging from it', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 400, y: 100 });
      component.createConnection(s1.id, 'right', s2.id, 'left');

      expect(component.connections().length).toBe(1);

      // Deselect connection so user is interacting with shapes
      component.clearSelection();
      fixture.detectChanges();

      // Shape anchor for right side should be accessible
      const rightPt = getShapeAnchorPoint(s1, 'right');
      const anchorEvent = new PointerEvent('pointerdown', {
        button: 0,
        clientX: rightPt.x,
        clientY: rightPt.y,
      });

      // Pointer down on the right anchor of s1
      component.handleAnchorPointerDown({
        event: anchorEvent,
        shape: s1,
        anchor: 'right',
      });

      // A new connection must be in progress from s1 right anchor
      const inProg = component.inProgressConnection();
      expect(inProg).not.toBeNull();
      expect(inProg?.sourceShapeId).toBe(s1.id);
      expect(inProg?.sourceAnchor).toBe('right');

      // Now click on a different anchor on s1 to create a self-loop
      const bottomPt = getShapeAnchorPoint(s1, 'bottom');
      component.handleAnchorPointerDown({
        event: new PointerEvent('pointerdown', {
          button: 0,
          clientX: bottomPt.x,
          clientY: bottomPt.y,
        }),
        shape: s1,
        anchor: 'bottom',
      });

      // Now 2 connections exist: the original one and the new self loop!
      expect(component.connections().length).toBe(2);
      const newConn = component.connections()[1];
      expect(newConn.sourceShapeId).toBe(s1.id);
      expect(newConn.sourceAnchor).toBe('right');
      expect(newConn.targetShapeId).toBe(s1.id);
      expect(newConn.targetAnchor).toBe('bottom');
    });

    it('should route orthogonal line entering top anchor from above when source is lower on the left', () => {
      // Shape 1 on the left and lower
      const s1 = component.createShape('rectangle', { x: 100, y: 300 });
      // Shape 2 on the right and higher
      const s2 = component.createShape('rectangle', { x: 400, y: 100 });

      const conn = component.createConnection(s1.id, 'right', s2.id, 'top');
      const rendered = component.renderedConnections().find((c) => c.id === conn.id);

      expect(rendered).toBeDefined();
      const pts = rendered!.points;
      expect(pts.length).toBeGreaterThanOrEqual(4);

      const s2TopAnchor = getShapeAnchorPoint(s2, 'top');
      // The last point must be the top anchor of s2
      const lastPt = pts[pts.length - 1];
      expect(lastPt).toEqual(s2TopAnchor);

      // The second to last point must be directly above the top anchor (pEndStub: y < s2TopAnchor.y)
      const secondToLastPt = pts[pts.length - 2];
      expect(secondToLastPt.x).toBe(s2TopAnchor.x);
      expect(secondToLastPt.y).toBe(s2TopAnchor.y - 20);

      // Verify the final segment enters the top anchor from above (moving downward)
      expect(secondToLastPt.y).toBeLessThan(lastPt.y);
    });

    it('should position connection toolbar below shape when connection midpoint sits below the shape', () => {
      // Shape at (100, 100), width 120, height 80 (bottom at y=180)
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      // Create self-loop connection from left to right (looping below the shape)
      const conn = component.createConnection(s1.id, 'left', s1.id, 'right');
      component.selectConnection(conn.id);

      const pos = component.connectionToolbarPos();
      expect(pos).not.toBeNull();
      // Midpoint of self loop left-to-right runs below the shape (y >= 180)
      expect(pos!.placement).toBe('bottom');
      expect(pos!.y).toBeGreaterThan(s1.y + s1.height);
    });

    it('should not show shape anchors simply when a connection is selected, even on hover', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });
      const conn = component.createConnection(s1.id, 'right', s2.id, 'left');

      // Clear shape selection and select the connection
      component.clearSelection();
      component.selectConnection(conn.id);
      expect(component.selectedConnectionIds().size).toBe(1);
      expect(component.selectedShapeIds().size).toBe(0);

      fixture.detectChanges();

      // Check canvas-shape component instances in fixture
      const shapeElements = fixture.nativeElement.querySelectorAll('app-canvas-shape');
      expect(shapeElements.length).toBe(2);

      // Verify showAnchors input and allowHoverAnchors on child components
      const shapeDebugEls = fixture.debugElement.queryAll((de) => de.name === 'app-canvas-shape');
      for (const de of shapeDebugEls) {
        expect(de.componentInstance.showAnchors()).toBe(false);
        expect(de.componentInstance.allowHoverAnchors()).toBe(false);
      }

      // Hovering over a shape should NOT show shape anchors when a connection is selected
      shapeDebugEls[0].componentInstance.isHovered.set(true);
      fixture.detectChanges();
      const anchorsOnHover = fixture.nativeElement.querySelectorAll('.shape-anchor');
      expect(anchorsOnHover.length).toBe(0);
    });
  });

  describe('Node Snapping, Alignment, and Fine Adjustment', () => {
    it('should snap moving shape to another shape left and top edges within threshold and show guide lines', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });
      component.updateShape(s1.id, { x: 100, y: 100, width: 120, height: 80 });
      const s2 = component.createShape('rectangle', { x: 360, y: 340 });
      component.updateShape(s2.id, { x: 300, y: 300, width: 120, height: 80 });

      component.clearSelection();
      component.selectShape(s2.id);

      // Start dragging s2 from (300, 300)
      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 300, clientY: 300 }),
        s2,
      );

      // Move to (104, 103), which would place s2 at (104, 103) (within 8px of s1 at (100, 100))
      component.handlePointerMove(new PointerEvent('pointermove', { clientX: 104, clientY: 103 }));

      const movedS2 = component.shapes().find((s) => s.id === s2.id);
      expect(movedS2?.x).toBe(100);
      expect(movedS2?.y).toBe(100);

      // Alignment guides should be emitted
      const guides = component.alignmentGuides();
      expect(guides.length).toBeGreaterThanOrEqual(2);
      expect(guides.some((g) => g.type === 'vertical' && g.coordinate === 100)).toBe(true);
      expect(guides.some((g) => g.type === 'horizontal' && g.coordinate === 100)).toBe(true);

      // Pointer up clears guides
      component.handlePointerUp(new PointerEvent('pointerup'));
      expect(component.alignmentGuides().length).toBe(0);
    });

    it('should bypass snapping when Alt key is held during drag', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });
      component.updateShape(s1.id, { x: 100, y: 100, width: 120, height: 80 });
      const s2 = component.createShape('rectangle', { x: 360, y: 340 });
      component.updateShape(s2.id, { x: 300, y: 300, width: 120, height: 80 });

      component.clearSelection();
      component.selectShape(s2.id);

      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 300, clientY: 300 }),
        s2,
      );

      // Move to (104, 103) with altKey: true
      component.handlePointerMove(
        new PointerEvent('pointermove', { clientX: 104, clientY: 103, altKey: true }),
      );

      const movedS2 = component.shapes().find((s) => s.id === s2.id);
      expect(movedS2?.x).toBe(104);
      expect(movedS2?.y).toBe(103);
      expect(component.alignmentGuides().length).toBe(0);
    });

    it('should perform fine adjustments using arrow keys (1px and 10px with Shift)', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });
      component.updateShape(s1.id, { x: 100, y: 100 });
      component.clearSelection();
      component.selectShape(s1.id);

      // 1px right
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'ArrowRight' }));
      expect(component.shapes().find((s) => s.id === s1.id)?.x).toBe(101);

      // 10px down with Shift
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'ArrowDown', shiftKey: true }));
      expect(component.shapes().find((s) => s.id === s1.id)?.y).toBe(110);

      // 1px left
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'ArrowLeft' }));
      expect(component.shapes().find((s) => s.id === s1.id)?.x).toBe(100);

      // 10px up with Shift
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'ArrowUp', shiftKey: true }));
      expect(component.shapes().find((s) => s.id === s1.id)?.y).toBe(100);
    });

    it('should nudge connection waypoints along with shapes when nudging with arrow keys', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });
      component.updateShape(s1.id, { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 360, y: 140 });
      component.updateShape(s2.id, { x: 300, y: 100 });
      const conn = component.createConnection(s1.id, 'right', s2.id, 'left');
      component.updateConnection(conn.id, { waypoints: [{ x: 200, y: 150 }] });

      component.clearSelection();
      component.selectShape(s1.id);
      component.selectShape(s2.id, true);

      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'ArrowRight', shiftKey: true }));

      expect(component.shapes().find((s) => s.id === s1.id)?.x).toBe(110);
      expect(component.shapes().find((s) => s.id === s2.id)?.x).toBe(310);
      const updatedConn = component.connections().find((c) => c.id === conn.id);
      expect(updatedConn?.waypoints?.[0]).toEqual({ x: 210, y: 150 });
    });

    it('should align multiple selected shapes to left, center, right, top, middle, and bottom', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 140 });
      const s2 = component.createShape('rectangle', { x: 260, y: 190 });
      const s3 = component.createShape('rectangle', { x: 360, y: 240 });

      const resetShapes = () => {
        component.updateShape(s1.id, { x: 100, y: 100, width: 100, height: 50 });
        component.updateShape(s2.id, { x: 200, y: 150, width: 100, height: 50 });
        component.updateShape(s3.id, { x: 300, y: 200, width: 100, height: 50 });
      };

      component.clearSelection();
      component.selectShape(s1.id);
      component.selectShape(s2.id, true);
      component.selectShape(s3.id, true);

      // Align Left -> all at x = 100
      resetShapes();
      component.alignSelectedShapes('left');
      expect(component.shapes().map((s) => s.x)).toEqual([100, 100, 100]);

      // Align Right -> all right edges at 400 (maxX), so x = 300
      resetShapes();
      component.alignSelectedShapes('right');
      expect(component.shapes().map((s) => s.x)).toEqual([300, 300, 300]);

      // Align Center -> centerX = (100 + 400) / 2 = 250, so x = 250 - 50 = 200
      resetShapes();
      component.alignSelectedShapes('center');
      expect(component.shapes().map((s) => s.x)).toEqual([200, 200, 200]);

      // Align Top -> all at y = 100
      resetShapes();
      component.alignSelectedShapes('top');
      expect(component.shapes().map((s) => s.y)).toEqual([100, 100, 100]);

      // Align Bottom -> maxY = 250, so y = 250 - 50 = 200
      resetShapes();
      component.alignSelectedShapes('bottom');
      expect(component.shapes().map((s) => s.y)).toEqual([200, 200, 200]);

      // Align Middle -> centerY = (100 + 250) / 2 = 175, so y = 175 - 25 = 150
      resetShapes();
      component.alignSelectedShapes('middle');
      expect(component.shapes().map((s) => s.y)).toEqual([150, 150, 150]);
    });

    it('should evenly distribute shapes horizontally and vertically', () => {
      const s1 = component.createShape('rectangle', { x: 60, y: 40 });
      component.updateShape(s1.id, { x: 0, y: 0, width: 50, height: 40 });
      const s2 = component.createShape('rectangle', { x: 140, y: 90 });
      component.updateShape(s2.id, { x: 80, y: 50, width: 50, height: 40 });
      const s3 = component.createShape('rectangle', { x: 360, y: 240 });
      component.updateShape(s3.id, { x: 300, y: 200, width: 50, height: 40 });

      component.clearSelection();
      component.selectShape(s1.id);
      component.selectShape(s2.id, true);
      component.selectShape(s3.id, true);

      // Horizontal distribute: span = 350 - 0 = 350, widths = 150, totalGap = 200, gap = 100.
      // s1 at 0, s2 at 0 + 50 + 100 = 150, s3 at 300
      component.distributeSelectedShapes('horizontal');
      const xs = component.shapes().map((s) => s.x);
      expect(xs).toEqual([0, 150, 300]);

      // Vertical distribute: span = 240 - 0 = 240, heights = 120, totalGap = 120, gap = 60.
      // s1 at 0, s2 at 0 + 40 + 60 = 100, s3 at 200
      component.distributeSelectedShapes('vertical');
      const ys = component.shapes().map((s) => s.y);
      expect(ys).toEqual([0, 100, 200]);
    });
  });

  describe('Basic Grouping and Layer Management', () => {
    it('should group selected shapes with a common groupId and select them as a cohesive unit', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });
      const s3 = component.createShape('rectangle', { x: 500, y: 100 });

      component.clearSelection();
      component.selectShape(s1.id);
      component.selectShape(s2.id, true);

      // Group s1 and s2
      const groupId = component.groupSelectedShapes();
      expect(groupId).not.toBeNull();
      expect(component.shapes().find((s) => s.id === s1.id)?.groupId).toBe(groupId!);
      expect(component.shapes().find((s) => s.id === s2.id)?.groupId).toBe(groupId!);
      expect(component.shapes().find((s) => s.id === s3.id)?.groupId).toBeUndefined();

      // Deselect all
      component.clearSelection();
      expect(component.selectedShapeIds().size).toBe(0);

      // Selecting s1 alone should automatically select s2 as well because they are in the same group
      component.selectShape(s1.id);
      expect(component.selectedShapeIds().size).toBe(2);
      expect(component.isShapeSelected(s1.id)).toBe(true);
      expect(component.isShapeSelected(s2.id)).toBe(true);
      expect(component.isShapeSelected(s3.id)).toBe(false);

      // Ungroup s1 and s2
      component.ungroupSelectedShapes();
      expect(component.shapes().find((s) => s.id === s1.id)?.groupId).toBeUndefined();
      expect(component.shapes().find((s) => s.id === s2.id)?.groupId).toBeUndefined();
    });

    it('should handle grouping and ungrouping via keyboard shortcuts Ctrl+G and Ctrl+Shift+G', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });

      component.clearSelection();
      component.selectShape(s1.id);
      component.selectShape(s2.id, true);

      // Ctrl + G -> Group
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'g', ctrlKey: true }));
      const gId = component.shapes().find((s) => s.id === s1.id)?.groupId;
      expect(gId).toBeDefined();
      expect(component.shapes().find((s) => s.id === s2.id)?.groupId).toBe(gId);

      // Ctrl + Shift + G -> Ungroup
      component.handleKeyDown(
        new KeyboardEvent('keydown', { key: 'G', ctrlKey: true, shiftKey: true }),
      );
      expect(component.shapes().find((s) => s.id === s1.id)?.groupId).toBeUndefined();
      expect(component.shapes().find((s) => s.id === s2.id)?.groupId).toBeUndefined();
    });

    it('should manage layers using bringToFront, sendToBack, bringForward, and sendBackward', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 200, y: 100 });
      const s3 = component.createShape('rectangle', { x: 300, y: 100 });
      const s4 = component.createShape('rectangle', { x: 400, y: 100 });

      // Initially zIndex order: s1=1, s2=2, s3=3, s4=4
      expect(component.shapes().find((s) => s.id === s1.id)?.zIndex).toBe(1);
      expect(component.shapes().find((s) => s.id === s2.id)?.zIndex).toBe(2);
      expect(component.shapes().find((s) => s.id === s3.id)?.zIndex).toBe(3);
      expect(component.shapes().find((s) => s.id === s4.id)?.zIndex).toBe(4);

      // Bring s1 to front -> order becomes s2(1), s3(2), s4(3), s1(4)
      component.clearSelection();
      component.selectShape(s1.id);
      component.bringToFront();
      expect(component.shapes().find((s) => s.id === s1.id)?.zIndex).toBe(4);
      expect(component.shapes().find((s) => s.id === s4.id)?.zIndex).toBe(3);

      // Send s1 to back -> order becomes s1(1), s2(2), s3(3), s4(4)
      component.sendToBack();
      expect(component.shapes().find((s) => s.id === s1.id)?.zIndex).toBe(1);
      expect(component.shapes().find((s) => s.id === s2.id)?.zIndex).toBe(2);

      // Bring s1 forward by one -> swaps with s2: s2(1), s1(2), s3(3), s4(4)
      component.bringForward();
      expect(component.shapes().find((s) => s.id === s1.id)?.zIndex).toBe(2);
      expect(component.shapes().find((s) => s.id === s2.id)?.zIndex).toBe(1);

      // Send s1 backward by one -> swaps with s2: s1(1), s2(2), s3(3), s4(4)
      component.sendBackward();
      expect(component.shapes().find((s) => s.id === s1.id)?.zIndex).toBe(1);
      expect(component.shapes().find((s) => s.id === s2.id)?.zIndex).toBe(2);
    });

    it('should manage layers using keyboard shortcuts Ctrl+], Ctrl+[, Ctrl+Shift+], and Ctrl+Shift+[', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 200, y: 100 });
      const s3 = component.createShape('rectangle', { x: 300, y: 100 });

      // Order: s1=1, s2=2, s3=3
      expect(component.shapes().find((s) => s.id === s2.id)?.zIndex).toBe(2);
      expect(component.shapes().find((s) => s.id === s3.id)?.zIndex).toBe(3);
      component.clearSelection();
      component.selectShape(s1.id);

      // Ctrl + ] -> Bring Forward: s2=1, s1=2, s3=3
      component.handleKeyDown(new KeyboardEvent('keydown', { key: ']', ctrlKey: true }));
      expect(component.shapes().find((s) => s.id === s1.id)?.zIndex).toBe(2);

      // Ctrl + Shift + ] -> Bring To Front: s2=1, s3=2, s1=3
      component.handleKeyDown(
        new KeyboardEvent('keydown', { key: ']', ctrlKey: true, shiftKey: true }),
      );
      expect(component.shapes().find((s) => s.id === s1.id)?.zIndex).toBe(3);

      // Ctrl + [ -> Send Backward: s2=1, s1=2, s3=3
      component.handleKeyDown(new KeyboardEvent('keydown', { key: '[', ctrlKey: true }));
      expect(component.shapes().find((s) => s.id === s1.id)?.zIndex).toBe(2);

      // Ctrl + Shift + [ -> Send To Back: s1=1, s2=2, s3=3
      component.handleKeyDown(
        new KeyboardEvent('keydown', { key: '[', ctrlKey: true, shiftKey: true }),
      );
      expect(component.shapes().find((s) => s.id === s1.id)?.zIndex).toBe(1);
    });
  });

  describe('Copy and Paste within the board', () => {
    it('should copy and paste a shape with an offset and new ID', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      component.clearSelection();
      component.selectShape(s1.id);

      expect(component.copy()).toBe(true);
      expect(component.hasClipboard()).toBe(true);

      const pasteSuccess = component.paste();
      expect(pasteSuccess).toBe(true);
      expect(component.shapes().length).toBe(2);

      const pastedShape = component.shapes().find((s) => s.id !== s1.id);
      expect(pastedShape).toBeDefined();
      expect(pastedShape?.x).toBe(s1.x + 24);
      expect(pastedShape?.y).toBe(s1.y + 24);
      expect(component.selectedShapeIds().has(pastedShape!.id)).toBe(true);
      expect(component.selectedShapeIds().has(s1.id)).toBe(false);
    });

    it('should cut and paste a shape removing the original from board', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      component.clearSelection();
      component.selectShape(s1.id);

      expect(component.cut()).toBe(true);
      expect(component.shapes().length).toBe(0);

      expect(component.paste()).toBe(true);
      expect(component.shapes().length).toBe(1);
      const pasted = component.shapes()[0];
      expect(pasted.id).not.toBe(s1.id);
      expect(component.selectedShapeIds().has(pasted.id)).toBe(true);
    });

    it('should copy and paste connected shapes along with their connections and offset waypoints', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });
      const conn = component.createConnection(s1.id, 'right', s2.id, 'left');
      component.updateConnection(conn.id, { waypoints: [{ x: 200, y: 150 }] });

      component.clearSelection();
      component.selectShape(s1.id);
      component.selectShape(s2.id, true);

      expect(component.copy()).toBe(true);
      expect(component.paste()).toBe(true);

      expect(component.shapes().length).toBe(4);
      expect(component.connections().length).toBe(2);

      const newShapes = component.shapes().filter((s) => s.id !== s1.id && s.id !== s2.id);
      expect(newShapes.length).toBe(2);

      const newConn = component.connections().find((c) => c.id !== conn.id);
      expect(newConn).toBeDefined();
      expect(newShapes.some((s) => s.id === newConn?.sourceShapeId)).toBe(true);
      expect(newShapes.some((s) => s.id === newConn?.targetShapeId)).toBe(true);
      expect(newConn?.waypoints?.[0]).toEqual({ x: 200 + 24, y: 150 + 24 });
    });

    it('should copy and paste grouped shapes preserving grouping with a new groupId', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });

      component.clearSelection();
      component.selectShape(s1.id);
      component.selectShape(s2.id, true);
      const originalGroupId = component.groupSelectedShapes();
      expect(originalGroupId).toBeDefined();

      component.copy();
      component.paste();

      const pastedShapes = component.shapes().filter((s) => s.id !== s1.id && s.id !== s2.id);
      expect(pastedShapes.length).toBe(2);
      expect(pastedShapes[0].groupId).toBeDefined();
      expect(pastedShapes[0].groupId).not.toBe(originalGroupId);
      expect(pastedShapes[0].groupId).toBe(pastedShapes[1].groupId);
    });

    it('should duplicate selected shapes immediately via duplicate() or Ctrl+D', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      component.clearSelection();
      component.selectShape(s1.id);

      component.duplicate();
      expect(component.shapes().length).toBe(2);

      // Ctrl + D
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'd', ctrlKey: true }));
      expect(component.shapes().length).toBe(3);
    });

    it('should handle keyboard shortcuts Ctrl+C, Ctrl+X, Ctrl+V', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      component.clearSelection();
      component.selectShape(s1.id);

      // Ctrl + C
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'c', ctrlKey: true }));
      expect(component.hasClipboard()).toBe(true);

      // Ctrl + V
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'v', ctrlKey: true }));
      expect(component.shapes().length).toBe(2);

      // Ctrl + X on newly selected shape
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'x', ctrlKey: true }));
      expect(component.shapes().length).toBe(1);
    });

    it('should persist copied data to localStorage for cross-board copy and paste', () => {
      localStorage.clear();
      const s1 = component.createShape('rectangle', { x: 150, y: 150 });
      component.clearSelection();
      component.selectShape(s1.id);

      expect(component.copy()).toBe(true);
      const stored = localStorage.getItem('opendiagrammer_clipboard');
      expect(stored).toBeTruthy();
      const parsed = JSON.parse(stored!);
      expect(parsed.shapes.length).toBe(1);
      expect(parsed.shapes[0].id).toBe(s1.id);

      // Clear in-memory clipboard and simulate fresh component on another board
      component.clearClipboard();
      expect(component.hasClipboard()).toBe(true);
      expect(component.paste()).toBe(true);
      expect(component.shapes().length).toBe(2);
    });

    it('should center elements in viewport when pasted from a different board', () => {
      localStorage.clear();
      // Simulate clipboard saved from a different board
      const externalClipboard = {
        sourceBoardId: 'different-board-id',
        copiedAt: Date.now(),
        shapes: [
          {
            id: 'remote-1',
            type: 'rectangle',
            x: 2000,
            y: 3000,
            width: 100,
            height: 80,
            zIndex: 1,
          },
        ],
        connections: [],
      };
      localStorage.setItem('opendiagrammer_clipboard', JSON.stringify(externalClipboard));
      component.clearClipboard();

      expect(component.hasClipboard()).toBe(true);
      expect(component.paste()).toBe(true);

      const pasted = component.shapes().find((s) => s.id !== 'remote-1');
      expect(pasted).toBeDefined();
      // Should not be placed at 2000 + 24, but centered in viewport
      expect(pasted!.x).not.toBe(2024);
    });

    it('should handle native clipboard paste event with serialized opendiagrammer data', () => {
      const s1 = component.createShape('rectangle', { x: 50, y: 50 });
      const clipboardJson = JSON.stringify({
        type: 'opendiagrammer/clipboard',
        version: 1,
        data: {
          shapes: [s1],
          connections: [],
        },
      });

      const fakeClipboardData = {
        getData: (format: string) => (format === 'text/plain' ? clipboardJson : ''),
      };
      const fakePasteEvent = {
        clipboardData: fakeClipboardData,
        preventDefault: vi.fn(),
      } as unknown as ClipboardEvent;

      component.handlePaste(fakePasteEvent);
      expect(fakePasteEvent.preventDefault).toHaveBeenCalled();
      expect(component.shapes().length).toBe(2);
    });
  });

  describe('Undo and Redo', () => {
    it('should undo and redo shape creation', () => {
      expect(component.canUndo()).toBe(false);
      expect(component.canRedo()).toBe(false);

      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      expect(component.shapes().length).toBe(1);
      expect(component.canUndo()).toBe(true);

      expect(component.undo()).toBe(true);
      expect(component.shapes().length).toBe(0);
      expect(component.canRedo()).toBe(true);

      expect(component.redo()).toBe(true);
      expect(component.shapes().length).toBe(1);
      expect(component.shapes()[0].id).toBe(s1.id);
    });

    it('should undo shape deletion', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      component.clearSelection();
      component.selectShape(s1.id);

      component.deleteSelectedShapes();
      expect(component.shapes().length).toBe(0);

      expect(component.undo()).toBe(true);
      expect(component.shapes().length).toBe(1);
      expect(component.shapes()[0].id).toBe(s1.id);
    });

    it('should trigger undo and redo via keyboard shortcuts Ctrl+Z and Ctrl+Y / Ctrl+Shift+Z', () => {
      component.createShape('rectangle', { x: 100, y: 100 });
      expect(component.shapes().length).toBe(1);

      // Ctrl + Z (Undo)
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'z', ctrlKey: true }));
      expect(component.shapes().length).toBe(0);

      // Ctrl + Shift + Z (Redo)
      component.handleKeyDown(
        new KeyboardEvent('keydown', { key: 'z', ctrlKey: true, shiftKey: true }),
      );
      expect(component.shapes().length).toBe(1);

      // Ctrl + Z (Undo)
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'z', ctrlKey: true }));
      expect(component.shapes().length).toBe(0);

      // Ctrl + Y (Redo)
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'y', ctrlKey: true }));
      expect(component.shapes().length).toBe(1);
    });

    it('should undo and redo shape moves, style changes, and connection edits in standalone mode', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const origX = s1.x;
      component.nudgeSelectedShapes(30, 0);
      expect(component.shapes()[0].x).toBe(origX + 30);

      expect(component.undo()).toBe(true);
      expect(component.shapes()[0].x).toBe(origX);

      expect(component.redo()).toBe(true);
      expect(component.shapes()[0].x).toBe(origX + 30);
    });

    it('should commit Frame title as plain text when Enter is pressed without leaking div tags', () => {
      const frame = component.createFrame(undefined, { x: 300, y: 300 });
      component.startEditingShapeText(frame.id);
      fixture.detectChanges();

      const editorEl = fixture.nativeElement.querySelector('.frame-title-editor') as HTMLElement;
      expect(editorEl).toBeTruthy();
      editorEl.innerHTML = '<div>Auth Architecture</div>';
      editorEl.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
      fixture.detectChanges();

      const updated = component.shapes().find((s) => s.id === frame.id)!;
      expect(updated.text).toBe('Auth Architecture');
      expect(updated.text).not.toContain('<div>');
    });
  });

  describe('Alt+Click+Drag to duplicate (Miro-style)', () => {
    it('should duplicate a single shape when Alt key is held during drag and move the clone', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      component.updateShape(s1.id, { x: 100, y: 100 });
      component.clearSelection();

      // Pointer down on s1 with altKey: true
      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 100, clientY: 100, altKey: true }),
        s1,
      );

      // Drag to (250, 300) (distance > 3px threshold)
      component.handlePointerMove(
        new PointerEvent('pointermove', { clientX: 250, clientY: 300, altKey: true }),
      );

      // Should have created a clone; total shapes is 2
      expect(component.shapes().length).toBe(2);

      const original = component.shapes().find((s) => s.id === s1.id);
      const clone = component.shapes().find((s) => s.id !== s1.id);

      expect(original).toBeDefined();
      expect(clone).toBeDefined();

      // Original shape position remains undisturbed at (100, 100)
      expect(original?.x).toBe(100);
      expect(original?.y).toBe(100);

      // Cloned shape has moved to the dragged position
      expect(clone?.x).toBe(250);
      expect(clone?.y).toBe(300);

      // Selection is now on the clone
      expect(component.selectedShapeIds().has(clone!.id)).toBe(true);
      expect(component.selectedShapeIds().has(s1.id)).toBe(false);

      // Finish drag
      component.handlePointerUp(new PointerEvent('pointerup'));
    });

    it('should not duplicate a shape if drag distance does not exceed threshold', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      component.clearSelection();

      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 100, clientY: 100, altKey: true }),
        s1,
      );

      // Move only 1px (below 3px threshold)
      component.handlePointerMove(
        new PointerEvent('pointermove', { clientX: 101, clientY: 100, altKey: true }),
      );

      // Total shapes should still be 1 (no duplicate spawned)
      expect(component.shapes().length).toBe(1);

      component.handlePointerUp(new PointerEvent('pointerup'));
      expect(component.shapes().length).toBe(1);
    });

    it('should duplicate a multi-selection of shapes along with inter-shape connections', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      component.updateShape(s1.id, { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });
      component.updateShape(s2.id, { x: 300, y: 100 });
      const conn = component.createConnection(s1.id, 'right', s2.id, 'left');

      component.clearSelection();
      component.selectShape(s1.id);
      component.selectShape(s2.id, true);

      // Alt-drag starting on s1 from (100, 100) to (200, 250) (deltaX = 100, deltaY = 150)
      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 100, clientY: 100, altKey: true }),
        s1,
      );

      component.handlePointerMove(
        new PointerEvent('pointermove', { clientX: 200, clientY: 250, altKey: true }),
      );

      expect(component.shapes().length).toBe(4);
      expect(component.connections().length).toBe(2);

      const originalS1 = component.shapes().find((s) => s.id === s1.id);
      const originalS2 = component.shapes().find((s) => s.id === s2.id);
      expect(originalS1?.x).toBe(100);
      expect(originalS1?.y).toBe(100);
      expect(originalS2?.x).toBe(300);
      expect(originalS2?.y).toBe(100);

      const clonedShapes = component.shapes().filter((s) => s.id !== s1.id && s.id !== s2.id);
      expect(clonedShapes.length).toBe(2);

      // Delta is +100, +150
      const clone1 = clonedShapes.find((s) => s.x === 200 && s.y === 250);
      const clone2 = clonedShapes.find((s) => s.x === 400 && s.y === 250);
      expect(clone1).toBeDefined();
      expect(clone2).toBeDefined();

      // Cloned connection connects the cloned shapes
      const clonedConn = component.connections().find((c) => c.id !== conn.id);
      expect(clonedConn).toBeDefined();
      expect(clonedConn?.sourceShapeId).toBe(clone1?.id);
      expect(clonedConn?.targetShapeId).toBe(clone2?.id);

      // Selection has moved to the clones
      expect(component.selectedShapeIds().has(clone1!.id)).toBe(true);
      expect(component.selectedShapeIds().has(clone2!.id)).toBe(true);

      component.handlePointerUp(new PointerEvent('pointerup'));
    });

    it('should assign a new groupId when duplicating grouped shapes via Alt+Drag', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });

      component.clearSelection();
      component.selectShape(s1.id);
      component.selectShape(s2.id, true);
      const originalGroupId = component.groupSelectedShapes();
      expect(originalGroupId).toBeDefined();

      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 100, clientY: 100, altKey: true }),
        s1,
      );

      component.handlePointerMove(
        new PointerEvent('pointermove', { clientX: 150, clientY: 150, altKey: true }),
      );

      const clonedShapes = component.shapes().filter((s) => s.id !== s1.id && s.id !== s2.id);
      expect(clonedShapes.length).toBe(2);
      expect(clonedShapes[0].groupId).toBeDefined();
      expect(clonedShapes[0].groupId).not.toBe(originalGroupId);
      expect(clonedShapes[0].groupId).toBe(clonedShapes[1].groupId);

      component.handlePointerUp(new PointerEvent('pointerup'));
    });
  });

  describe('Theme-Aware Prescribed Color Palette', () => {
    it('should create new shapes using theme-aware default fill and stroke tokens', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      expect(shape.fillColor).toBe('var(--canvas-color-default-fill)');
      expect(shape.strokeColor).toBe('var(--canvas-color-default-stroke)');
    });

    it('should create new connections using theme-aware default stroke token', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });

      const conn = component.createConnection(s1.id, 'right', s2.id, 'left');
      expect(conn.strokeColor).toBe('var(--canvas-color-default-stroke)');
    });

    it('should allow customizing selected shapes with prescribed color presets', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('ellipse', { x: 300, y: 100 });

      component.clearSelection();
      component.selectShape(s1.id);
      component.selectShape(s2.id, true);

      const bluePreset = component.canvasColorPresets.find((p) => p.id === 'blue')!;
      expect(bluePreset).toBeDefined();

      component.setSelectedShapesColor(bluePreset);

      const updatedS1 = component.shapes().find((s) => s.id === s1.id)!;
      const updatedS2 = component.shapes().find((s) => s.id === s2.id)!;
      expect(updatedS1.fillColor).toBe('var(--canvas-color-blue-fill)');
      expect(updatedS1.strokeColor).toBe('var(--canvas-color-blue-stroke)');
      expect(updatedS2.fillColor).toBe('var(--canvas-color-blue-fill)');
      expect(updatedS2.strokeColor).toBe('var(--canvas-color-blue-stroke)');

      expect(component.isShapeColorActive(bluePreset)).toBe(true);

      const redPreset = component.canvasColorPresets.find((p) => p.id === 'red')!;
      expect(component.isShapeColorActive(redPreset)).toBe(false);
    });

    it('should allow customizing connection color with prescribed color preset strokes', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });

      const conn = component.createConnection(s1.id, 'right', s2.id, 'left');
      component.selectConnection(conn.id);

      const greenPreset = component.canvasColorPresets.find((p) => p.id === 'green')!;
      component.setConnectionColor(greenPreset.stroke);

      expect(component.connections()[0].strokeColor).toBe('var(--canvas-color-green-stroke)');
    });

    it('should mesh connector text editor and label badge colors with the connector stroke color', async () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });
      const conn = component.createConnection(s1.id, 'right', s2.id, 'left');

      const bluePreset = component.canvasColorPresets.find((p) => p.id === 'blue')!;
      component.setConnectionColor(bluePreset.stroke);

      expect(component.getConnectionFillColor(bluePreset.stroke)).toBe(bluePreset.fill);

      component.startEditingConnectionText(conn.id);
      fixture.detectChanges();
      await fixture.whenStable();

      const inputEl = fixture.nativeElement.querySelector(
        '.connection-text-editor input',
      ) as HTMLInputElement;
      expect(inputEl).not.toBeNull();
      expect(inputEl.style.borderColor).toBe('var(--canvas-color-blue-stroke)');
      expect(inputEl.style.backgroundColor).toBe('var(--canvas-color-blue-fill)');
      expect(inputEl.style.color).toBe('var(--canvas-color-blue-stroke)');

      component.finishEditingConnectionText(conn.id, 'API Gateway');
      fixture.detectChanges();

      const labelRect = fixture.nativeElement.querySelector(
        '.connection-label-bg',
      ) as SVGRectElement;
      const labelText = fixture.nativeElement.querySelector(
        '.connection-label-text',
      ) as SVGTextElement;

      expect(labelRect).not.toBeNull();
      expect(labelRect.getAttribute('fill')).toBe('var(--canvas-color-blue-fill)');
      expect(labelRect.getAttribute('stroke')).toBe('var(--canvas-color-blue-stroke)');
      expect(labelText.getAttribute('fill')).toBe('var(--canvas-color-blue-stroke)');

      // Changing connection color should also update the label
      const purplePreset = component.canvasColorPresets.find((p) => p.id === 'purple')!;
      component.setConnectionColor(purplePreset.stroke);
      fixture.detectChanges();

      expect(labelRect.getAttribute('fill')).toBe('var(--canvas-color-purple-fill)');
      expect(labelRect.getAttribute('stroke')).toBe('var(--canvas-color-purple-stroke)');
      expect(labelText.getAttribute('fill')).toBe('var(--canvas-color-purple-stroke)');
    });

    it('should provide all 12 expanded theme-aware color presets', () => {
      expect(component.canvasColorPresets.length).toBe(12);
      const expectedIds = [
        'default',
        'inverse',
        'blue',
        'teal',
        'green',
        'lime',
        'yellow',
        'amber',
        'orange',
        'red',
        'pink',
        'purple',
      ];
      expect(component.canvasColorPresets.map((p) => p.id)).toEqual(expectedIds);
      for (const preset of component.canvasColorPresets) {
        expect(preset.fill).toContain(`--canvas-color-${preset.id}-fill`);
        expect(preset.stroke).toContain(`--canvas-color-${preset.id}-stroke`);
      }
    });

    it('should return inverse text color for inverse connections and stroke color otherwise', () => {
      const inversePreset = component.canvasColorPresets.find((p) => p.id === 'inverse')!;
      const bluePreset = component.canvasColorPresets.find((p) => p.id === 'blue')!;
      expect(component.getConnectionTextColor(inversePreset.stroke)).toBe(
        'var(--canvas-color-inverse-text)',
      );
      expect(component.getConnectionTextColor(bluePreset.stroke)).toBe(bluePreset.stroke);
    });

    it('should compute current selected shape fill and stroke colors correctly', () => {
      expect(component.currentSelectedShapeStrokeColor()).toBe(
        'var(--canvas-color-default-stroke)',
      );
      expect(component.currentSelectedShapeFillColor()).toBe('var(--canvas-color-default-fill)');

      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      component.selectShape(s1.id);

      const tealPreset = component.canvasColorPresets.find((p) => p.id === 'teal')!;
      component.setSelectedShapesColor(tealPreset);

      expect(component.currentSelectedShapeStrokeColor()).toBe('var(--canvas-color-teal-stroke)');
      expect(component.currentSelectedShapeFillColor()).toBe('var(--canvas-color-teal-fill)');
    });

    it('should render color picker trigger in selection toolbar dock and connection dock', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });
      component.selectShape(s1.id);
      fixture.detectChanges();

      const shapeTrigger = fixture.nativeElement.querySelector(
        '.selection-tools-dock .color-picker-trigger',
      );
      expect(shapeTrigger).not.toBeNull();
      const shapeIndicator = shapeTrigger.querySelector('.color-circle-indicator');
      expect(shapeIndicator).not.toBeNull();

      // Test connection dock trigger
      const conn = component.createConnection(s1.id, 'right', s2.id, 'left');
      component.clearSelection();
      component.selectConnection(conn.id);
      fixture.detectChanges();

      const connTrigger = fixture.nativeElement.querySelector(
        '.connection-tools-dock .color-picker-trigger',
      );
      expect(connTrigger).not.toBeNull();
      const connIndicator = connTrigger.querySelector('.color-circle-indicator');
      expect(connIndicator).not.toBeNull();
    });
  });

  describe('Control / Command Key Multi-Selection', () => {
    it('should select multiple shapes when clicking with ctrlKey held', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });
      const s3 = component.createShape('ellipse', { x: 500, y: 100 });

      // Click s1 normally
      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 100, clientY: 100 }),
        s1,
      );
      expect(component.selectedShapeIds().size).toBe(1);
      expect(component.isShapeSelected(s1.id)).toBe(true);

      // Ctrl + Click s2
      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 300, clientY: 100, ctrlKey: true }),
        s2,
      );
      expect(component.selectedShapeIds().size).toBe(2);
      expect(component.isShapeSelected(s1.id)).toBe(true);
      expect(component.isShapeSelected(s2.id)).toBe(true);

      // Ctrl + Click s3
      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 500, clientY: 100, ctrlKey: true }),
        s3,
      );
      expect(component.selectedShapeIds().size).toBe(3);
      expect(component.isShapeSelected(s1.id)).toBe(true);
      expect(component.isShapeSelected(s2.id)).toBe(true);
      expect(component.isShapeSelected(s3.id)).toBe(true);

      // Ctrl + Click s2 again to toggle/deselect it
      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 300, clientY: 100, ctrlKey: true }),
        s2,
      );
      expect(component.selectedShapeIds().size).toBe(2);
      expect(component.isShapeSelected(s1.id)).toBe(true);
      expect(component.isShapeSelected(s2.id)).toBe(false);
      expect(component.isShapeSelected(s3.id)).toBe(true);
    });

    it('should select multiple shapes when clicking with metaKey (Command on Mac) held', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });

      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 100, clientY: 100 }),
        s1,
      );
      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 300, clientY: 100, metaKey: true }),
        s2,
      );

      expect(component.selectedShapeIds().size).toBe(2);
      expect(component.isShapeSelected(s1.id)).toBe(true);
      expect(component.isShapeSelected(s2.id)).toBe(true);
    });

    it('should select multiple connections when clicking with ctrlKey held', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });
      const s3 = component.createShape('rectangle', { x: 500, y: 100 });

      const c1 = component.createConnection(s1.id, 'right', s2.id, 'left');
      const c2 = component.createConnection(s2.id, 'right', s3.id, 'left');

      component.handleConnectionPointerDown(new PointerEvent('pointerdown', { button: 0 }), c1.id);
      expect(component.selectedConnectionIds().size).toBe(1);
      expect(component.isConnectionSelected(c1.id)).toBe(true);

      component.handleConnectionPointerDown(
        new PointerEvent('pointerdown', { button: 0, ctrlKey: true }),
        c2.id,
      );
      expect(component.selectedConnectionIds().size).toBe(2);
      expect(component.isConnectionSelected(c1.id)).toBe(true);
      expect(component.isConnectionSelected(c2.id)).toBe(true);

      // Ctrl + Click c1 again to toggle/deselect it
      component.handleConnectionPointerDown(
        new PointerEvent('pointerdown', { button: 0, ctrlKey: true }),
        c1.id,
      );
      expect(component.selectedConnectionIds().size).toBe(1);
      expect(component.isConnectionSelected(c1.id)).toBe(false);
      expect(component.isConnectionSelected(c2.id)).toBe(true);
    });

    it('should preserve shape and connection selections when multi-selecting with Ctrl', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 300, y: 100 });
      const c1 = component.createConnection(s1.id, 'right', s2.id, 'left');

      // Click shape s1
      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 100, clientY: 100 }),
        s1,
      );
      expect(component.isShapeSelected(s1.id)).toBe(true);

      // Ctrl + Click connector c1
      component.handleConnectionPointerDown(
        new PointerEvent('pointerdown', { button: 0, ctrlKey: true }),
        c1.id,
      );
      expect(component.isShapeSelected(s1.id)).toBe(true);
      expect(component.isConnectionSelected(c1.id)).toBe(true);

      // Delete should delete both selected shape and connection
      component.deleteSelectedShapes();
      expect(component.shapes().find((s) => s.id === s1.id)).toBeUndefined();
      expect(component.connections().find((c) => c.id === c1.id)).toBeUndefined();
    });

    it('should preserve existing selection during marquee drag when ctrlKey is held', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 100 });
      const s2 = component.createShape('rectangle', { x: 500, y: 500 });

      // Select s1 first
      component.selectShape(s1.id);
      expect(component.isShapeSelected(s1.id)).toBe(true);

      // Marquee drag over s2 with ctrlKey held
      const startPt = component.worldToScreen({ x: 450, y: 450 });
      component.handlePointerDown(
        new PointerEvent('pointerdown', {
          button: 0,
          clientX: startPt.x,
          clientY: startPt.y,
          ctrlKey: true,
        }),
      );

      const movePt = component.worldToScreen({ x: 650, y: 650 });
      component.handlePointerMove(
        new PointerEvent('pointermove', { clientX: movePt.x, clientY: movePt.y, ctrlKey: true }),
      );

      component.handlePointerUp(
        new PointerEvent('pointerup', { clientX: movePt.x, clientY: movePt.y, ctrlKey: true }),
      );

      // Both s1 (previously selected) and s2 (enclosed by marquee) should be selected
      expect(component.isShapeSelected(s1.id)).toBe(true);
      expect(component.isShapeSelected(s2.id)).toBe(true);
    });
  });

  describe('Canvas persistence and read-only mode', () => {
    it('should load initial canvas diagram state via loadCanvasData', () => {
      const initialData = {
        shapes: [
          {
            id: 's-persisted',
            type: 'rectangle',
            x: 200,
            y: 150,
            width: 140,
            height: 90,
            strokeColor: '#333333',
            fillColor: '#fafafa',
            strokeWidth: 2,
            zIndex: 1,
            text: 'Persisted Shape',
          },
        ],
        connections: [
          {
            id: 'c-persisted',
            sourceShapeId: 's-persisted',
            sourceAnchor: 'right',
            targetPoint: { x: 400, y: 200 },
            strokeColor: '#333333',
            strokeWidth: 2,
            pattern: 'solid',
            routing: 'straight',
            startMarker: 'none',
            endMarker: 'arrow',
          },
        ],
        zoom: 1.5,
        panX: 120,
        panY: -40,
      };

      component.loadCanvasData(JSON.stringify(initialData));

      expect(component.shapes().length).toBe(1);
      expect(component.shapes()[0].id).toBe('s-persisted');
      expect(component.shapes()[0].text).toBe('Persisted Shape');
      expect(component.connections().length).toBe(1);
      expect(component.connections()[0].id).toBe('c-persisted');
      expect(component.zoom()).toBe(1.5);
      expect(component.panX()).toBe(120);
      expect(component.panY()).toBe(-40);
    });

    it('should handle corrupt or null canvas data gracefully', () => {
      component.loadCanvasData('invalid-json{{{');
      expect(component.shapes()).toEqual([]);
      expect(component.connections()).toEqual([]);

      component.loadCanvasData(null);
      expect(component.shapes()).toEqual([]);
      expect(component.connections()).toEqual([]);
    });

    it('should emit diagramChange when shapes are modified after initial load', () => {
      const emitSpy = vi.spyOn(component.diagramChange, 'emit');

      // First load initial empty state
      component.loadCanvasData(null);
      fixture.detectChanges();

      // Add a shape
      component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      expect(emitSpy).toHaveBeenCalled();
      const emitted = emitSpy.mock.calls[emitSpy.mock.calls.length - 1][0];
      expect(emitted.shapes.length).toBe(1);
      expect(emitted.shapes[0].type).toBe('rectangle');
    });

    it('should initialize with null initialCanvasData and still emit diagramChange when shape is added', () => {
      const emitSpy = vi.spyOn(component.diagramChange, 'emit');

      // Rely on reactive effect with default null initialCanvasData
      fixture.detectChanges();

      // Add a shape
      component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      expect(emitSpy).toHaveBeenCalled();
      const emitted = emitSpy.mock.calls[emitSpy.mock.calls.length - 1][0];
      expect(emitted.shapes.length).toBe(1);
      expect(emitted.shapes[0].type).toBe('rectangle');
    });

    it('should hide docks and disable modifications when in readOnly mode', () => {
      fixture.componentRef.setInput('readOnly', true);
      fixture.detectChanges();

      // Creation dock should not be rendered in readOnly mode
      const dock = fixture.nativeElement.querySelector('.canvas-dock');
      expect(dock).toBeNull();

      // Shape creation tool selection should be disabled
      component.setActiveTool('rectangle');
      expect(component.activeTool()).toBe('select');

      // Diagram changes should not be emitted
      const emitSpy = vi.spyOn(component.diagramChange, 'emit');
      component.createShape('rectangle', { x: 50, y: 50 });
      fixture.detectChanges();
      expect(emitSpy).not.toHaveBeenCalled();
    });

    it('should not echo diagramChange when applyExternalDiagramData is called', () => {
      component.loadCanvasData(null);
      fixture.detectChanges();

      const emitSpy = vi.spyOn(component.diagramChange, 'emit');
      component.applyExternalDiagramData({
        shapes: [
          {
            id: 'remote_s1',
            type: 'rectangle',
            x: 200,
            y: 200,
            width: 100,
            height: 100,
            strokeColor: '#000',
            fillColor: '#fff',
            strokeWidth: 2,
            zIndex: 1,
          },
        ],
        connections: [],
      });
      fixture.detectChanges();

      expect(component.shapes().length).toBe(1);
      expect(component.shapes()[0].id).toBe('remote_s1');
      expect(emitSpy).not.toHaveBeenCalled();
    });

    it('should flush diagramChange on pointerup after dragging shapes', () => {
      component.loadCanvasData(null);
      fixture.detectChanges();

      const shape = component.createShape('rectangle', { x: 50, y: 50 });
      fixture.detectChanges();

      const emitSpy = vi.spyOn(component.diagramChange, 'emit');

      // Simulate pointer down on shape
      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 60, clientY: 60 }),
        shape,
      );

      // Simulate pointer move
      component.handlePointerMove(new PointerEvent('pointermove', { clientX: 100, clientY: 100 }));

      // Simulate pointer up
      component.handlePointerUp(new PointerEvent('pointerup', { clientX: 100, clientY: 100 }));

      expect(emitSpy).toHaveBeenCalled();
      const lastCall = emitSpy.mock.calls[emitSpy.mock.calls.length - 1][0];
      expect(lastCall.shapes.find((s) => s.id === shape.id)?.x).not.toBe(50);
    });
  });

  describe('Rich Text Editing Within Nodes', () => {
    it('should start editing shape text on double click or Enter key and finish on blur', async () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      // Start editing via double-click method
      component.startEditingShapeText(shape.id);
      expect(component.editingShapeId()).toBe(shape.id);
      expect(component.editingShape()?.id).toBe(shape.id);

      // Finish editing
      const emitSpy = vi.spyOn(component.diagramChange, 'emit');
      component.finishEditingShapeText(shape.id, '<b>Bold Node Text</b>');
      expect(component.editingShapeId()).toBeNull();

      const updated = component.shapes().find((s) => s.id === shape.id);
      expect(updated?.text).toBe('<b>Bold Node Text</b>');
      expect(emitSpy).toHaveBeenCalled();
    });

    it('should commit typed text when clicking canvas / clearing selection', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      component.startEditingShapeText(shape.id);
      fixture.detectChanges();
      expect(component.editingShapeId()).toBe(shape.id);

      const editorEl = component.shapeRichTextEditor()?.nativeElement;
      expect(editorEl).toBeTruthy();
      editorEl!.innerHTML = 'Persisted Text On Click Out';

      // User clicks canvas which calls clearSelection
      component.clearSelection();
      fixture.detectChanges();

      expect(component.editingShapeId()).toBeNull();
      const updated = component.shapes().find((s) => s.id === shape.id);
      expect(updated?.text).toBe('Persisted Text On Click Out');
    });

    it('should update shape text in real time with handleShapeTextInput', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      component.startEditingShapeText(shape.id);
      component.handleShapeTextInput(shape.id, 'Real-time text typing');

      const updated = component.shapes().find((s) => s.id === shape.id);
      expect(updated?.text).toBe('Real-time text typing');
    });

    it('should commit text of previous shape when clicking another shape', () => {
      const shape1 = component.createShape('rectangle', { x: 100, y: 100 });
      const shape2 = component.createShape('ellipse', { x: 300, y: 300 });
      fixture.detectChanges();

      component.startEditingShapeText(shape1.id);
      fixture.detectChanges();

      const editorEl = component.shapeRichTextEditor()?.nativeElement;
      expect(editorEl).toBeTruthy();
      editorEl!.innerHTML = 'First shape text';

      // User clicks shape2
      const pointerEvent = new PointerEvent('pointerdown', {
        button: 0,
        clientX: 300,
        clientY: 300,
      });
      component.handleShapePointerDown(pointerEvent, shape2);
      fixture.detectChanges();

      const updatedShape1 = component.shapes().find((s) => s.id === shape1.id);
      expect(updatedShape1?.text).toBe('First shape text');
      expect(component.selectedShapeIds().has(shape2.id)).toBe(true);
    });

    it('should commit text when Escape is pressed during inline editing', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      component.startEditingShapeText(shape.id);
      fixture.detectChanges();

      const editorEl = component.shapeRichTextEditor()?.nativeElement;
      expect(editorEl).toBeTruthy();
      editorEl!.innerHTML = 'Text saved on Escape';

      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'Escape' }));
      fixture.detectChanges();

      expect(component.editingShapeId()).toBeNull();
      const updated = component.shapes().find((s) => s.id === shape.id);
      expect(updated?.text).toBe('Text saved on Escape');
    });

    it('should start editing on Enter key when single shape is selected', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      component.selectShape(shape.id);
      fixture.detectChanges();

      expect(component.singleSelectedShape()?.id).toBe(shape.id);
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'Enter' }));
      expect(component.editingShapeId()).toBe(shape.id);
    });

    it('should toggle rich text formats: bold, italic, and underline', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      component.toggleShapeFormat(shape.id, 'bold');
      let current = component.shapes().find((s) => s.id === shape.id);
      expect(current?.isBold).toBe(true);
      expect(component.isFormatActive(current!, 'bold')).toBe(true);

      component.toggleShapeFormat(shape.id, 'italic');
      current = component.shapes().find((s) => s.id === shape.id);
      expect(current?.isItalic).toBe(true);
      expect(component.isFormatActive(current!, 'italic')).toBe(true);

      component.toggleShapeFormat(shape.id, 'underline');
      current = component.shapes().find((s) => s.id === shape.id);
      expect(current?.isUnderline).toBe(true);
      expect(component.isFormatActive(current!, 'underline')).toBe(true);
    });

    it('should toggle format on shape while actively editing text without selection', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      component.startEditingShapeText(shape.id);
      fixture.detectChanges();

      expect(component.editingShapeId()).toBe(shape.id);
      const editorEl = component.shapeRichTextEditor()?.nativeElement;
      expect(editorEl).toBeTruthy();

      // Active editing with collapsed caret (no selection)
      component.toggleShapeFormat(shape.id, 'bold');
      let current = component.shapes().find((s) => s.id === shape.id);
      expect(current?.isBold).toBe(true);
      expect(component.isFormatActive(current!, 'bold')).toBe(true);

      component.toggleShapeFormat(shape.id, 'bold');
      current = component.shapes().find((s) => s.id === shape.id);
      expect(current?.isBold).toBe(false);
      expect(component.isFormatActive(current!, 'bold')).toBe(false);
    });

    it('should apply rich text command and persist innerHTML when text is selected in editor', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      component.startEditingShapeText(shape.id);
      fixture.detectChanges();

      const editorEl = component.shapeRichTextEditor()?.nativeElement;
      expect(editorEl).toBeTruthy();
      if (editorEl) {
        editorEl.innerHTML = 'Hello World';
        const range = document.createRange();
        range.selectNodeContents(editorEl);
        component.savedEditorRange = range;

        const originalExecCommand = (document as unknown as { execCommand?: unknown }).execCommand;
        const execSpy = vi.fn((cmd: string) => {
          if (cmd === 'bold') {
            editorEl.innerHTML = '<b>Hello World</b>';
            return true;
          }
          return false;
        });
        (document as unknown as { execCommand: unknown }).execCommand = execSpy;

        component.toggleShapeFormat(shape.id, 'bold');
        expect(execSpy).toHaveBeenCalledWith('bold', false);

        const current = component.shapes().find((s) => s.id === shape.id);
        expect(current?.text).toBe('<b>Hello World</b>');

        if (originalExecCommand !== undefined) {
          (document as unknown as { execCommand: unknown }).execCommand = originalExecCommand;
        } else {
          delete (document as unknown as { execCommand?: unknown }).execCommand;
        }
      }
    });

    it('should handle Ctrl+B, Ctrl+I, Ctrl+U shortcuts in handleRichTextKeydown', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      component.startEditingShapeText(shape.id);
      fixture.detectChanges();

      const editorEl = component.shapeRichTextEditor()?.nativeElement;
      expect(editorEl).toBeTruthy();
      if (editorEl) {
        const toggleSpy = vi.spyOn(component, 'toggleShapeFormat');

        const ctrlB = new KeyboardEvent('keydown', { key: 'b', ctrlKey: true });
        component.handleRichTextKeydown(ctrlB, shape.id, editorEl);
        expect(toggleSpy).toHaveBeenCalledWith(shape.id, 'bold');

        const ctrlI = new KeyboardEvent('keydown', { key: 'i', ctrlKey: true });
        component.handleRichTextKeydown(ctrlI, shape.id, editorEl);
        expect(toggleSpy).toHaveBeenCalledWith(shape.id, 'italic');

        const ctrlU = new KeyboardEvent('keydown', { key: 'u', ctrlKey: true });
        component.handleRichTextKeydown(ctrlU, shape.id, editorEl);
        expect(toggleSpy).toHaveBeenCalledWith(shape.id, 'underline');
      }
    });

    it('should change text alignment for shape', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      component.setShapeTextAlign(shape.id, 'right');
      let current = component.shapes().find((s) => s.id === shape.id);
      expect(current?.textAlign).toBe('right');

      component.setShapeTextAlign(shape.id, 'left');
      current = component.shapes().find((s) => s.id === shape.id);
      expect(current?.textAlign).toBe('left');
    });

    it('should change vertical alignment for shape and default new shapes to middle', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      // Default should be middle
      expect(shape.verticalAlign).toBe('middle');

      // Change to top
      component.setShapeVerticalAlign(shape.id, 'top');
      let current = component.shapes().find((s) => s.id === shape.id);
      expect(current?.verticalAlign).toBe('top');

      // Change to bottom
      component.setShapeVerticalAlign(shape.id, 'bottom');
      current = component.shapes().find((s) => s.id === shape.id);
      expect(current?.verticalAlign).toBe('bottom');

      // Change to middle
      component.setShapeVerticalAlign(shape.id, 'middle');
      current = component.shapes().find((s) => s.id === shape.id);
      expect(current?.verticalAlign).toBe('middle');
    });

    it('should reflect vertical alignment classes on shape text editor while editing', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      fixture.detectChanges();

      component.startEditingShapeText(shape.id);
      fixture.detectChanges();

      let editorEl = component.shapeRichTextEditor()?.nativeElement;
      expect(editorEl?.classList.contains('valign-middle')).toBe(true);
      expect(editorEl?.classList.contains('valign-top')).toBe(false);

      component.setShapeVerticalAlign(shape.id, 'top');
      fixture.detectChanges();

      editorEl = component.shapeRichTextEditor()?.nativeElement;
      expect(editorEl?.classList.contains('valign-top')).toBe(true);
      expect(editorEl?.classList.contains('valign-middle')).toBe(false);

      component.setShapeVerticalAlign(shape.id, 'bottom');
      fixture.detectChanges();

      editorEl = component.shapeRichTextEditor()?.nativeElement;
      expect(editorEl?.classList.contains('valign-bottom')).toBe(true);
      expect(editorEl?.classList.contains('valign-middle')).toBe(false);
    });

    it('should compute fitting font size down to minimum', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      // Short text
      const smallTextSize = component.getShapeFittingFontSize({
        ...shape,
        width: 100,
        height: 60,
        text: 'Short',
      });
      expect(smallTextSize).toBe(14);

      // Long multi-line text should scale down towards minimum
      const longTextSize = component.getShapeFittingFontSize({
        ...shape,
        width: 80,
        height: 40,
        text: 'Very long text that spans multiple lines and needs to fit tightly inside the small rectangle',
      });
      expect(longTextSize).toBeLessThan(14);
      expect(longTextSize).toBeGreaterThanOrEqual(10);
    });

    it('should cancel editing on Escape key', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      component.startEditingShapeText(shape.id);
      expect(component.editingShapeId()).toBe(shape.id);

      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'Escape' }));
      expect(component.editingShapeId()).toBeNull();
    });
  });

  describe('Node Catalogs (UML, Flowcharts, Basic Shapes)', () => {
    it('should expose categorized shape catalog items', () => {
      expect(component.basicCatalogItems.length).toBeGreaterThan(0);
      expect(component.flowchartCatalogItems.length).toBeGreaterThan(0);
      expect(component.umlCatalogItems.length).toBeGreaterThan(0);
      expect(component.basicCatalogItems.some((i) => i.type === 'rectangle')).toBe(true);
      expect(component.flowchartCatalogItems.some((i) => i.type === 'flowchart-decision')).toBe(
        true,
      );
      expect(component.umlCatalogItems.some((i) => i.type === 'uml-class')).toBe(true);
    });

    it('should create UML class shape with catalog dimensions and default text', () => {
      const shape = component.createShape('uml-class', { x: 200, y: 150 });
      expect(shape.type).toBe('uml-class');
      expect(shape.width).toBe(160);
      expect(shape.height).toBe(92);
      expect(shape.text).toContain('ClassName');
    });

    it('should create Flowchart terminal shape with catalog dimensions and default text', () => {
      const shape = component.createShape('flowchart-terminal', { x: 300, y: 200 });
      expect(shape.type).toBe('flowchart-terminal');
      expect(shape.width).toBe(130);
      expect(shape.height).toBe(60);
      expect(shape.text).toBe('Start');
    });

    it('should create Text Block with transparent stroke and fill', () => {
      const shape = component.createShape('text-block', { x: 100, y: 100 });
      expect(shape.type).toBe('text-block');
      expect(shape.fillColor).toBe('transparent');
      expect(shape.strokeColor).toBe('transparent');
      expect(shape.strokeWidth).toBe(0);
    });

    it('should indicate catalog tool is active and highlight catalog trigger when a catalog shape is selected', () => {
      expect(component.isCatalogToolActive()).toBe(false);
      expect(component.activeCatalogItem()).toBeUndefined();

      component.setActiveTool('uml-class');
      fixture.detectChanges();
      expect(component.isCatalogToolActive()).toBe(true);
      expect(component.activeCatalogItem()?.type).toBe('uml-class');

      const catalogBtn: HTMLButtonElement | null = fixture.nativeElement.querySelector(
        '.canvas-tools-dock button[aria-label="Shapes Catalog"]',
      );
      expect(catalogBtn?.classList.contains('active')).toBe(true);

      component.setActiveTool('select');
      fixture.detectChanges();
      expect(component.isCatalogToolActive()).toBe(false);
      expect(catalogBtn?.classList.contains('active')).toBe(false);
    });
  });

  describe('Sticky Notes', () => {
    it('should create sticky note with default author when currentUsername is set', () => {
      fixture.componentRef.setInput('currentUsername', 'TestUser');
      fixture.detectChanges();
      const shape = component.createShape('sticky-note', { x: 100, y: 100 });
      expect(shape.type).toBe('sticky-note');
      expect(shape.authorName).toBe('TestUser');
      expect(shape.fillColor).toBe('var(--canvas-color-amber-fill)');
      expect(shape.showAuthor).toBe(true);
    });

    it('should toggle sticky note author visibility', () => {
      fixture.componentRef.setInput('currentUsername', 'TestUser');
      fixture.detectChanges();
      const shape = component.createShape('sticky-note', { x: 100, y: 100 });
      component.selectedShapeIds.set(new Set([shape.id]));
      expect(shape.showAuthor).toBe(true);

      component.toggleStickyAuthorVisibility(shape.id);
      const updatedShape = component.shapes().find((s) => s.id === shape.id);
      expect(updatedShape?.showAuthor).toBe(false);

      component.toggleStickyAuthorVisibility(shape.id);
      const reUpdatedShape = component.shapes().find((s) => s.id === shape.id);
      expect(reUpdatedShape?.showAuthor).toBe(true);
    });

    it('should support switching tool to sticky-note via key shortcut N', () => {
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'n' }));
      expect(component.activeTool()).toBe('sticky-note');
    });
  });

  describe('Think Mode and Viewer Participation', () => {
    it('should not mask shapes when Think Mode is false', () => {
      fixture.componentRef.setInput('thinkMode', false);
      fixture.componentRef.setInput('currentUsername', 'Alice');
      fixture.detectChanges();

      const shape = component.createShape('sticky-note', { x: 100, y: 100 });
      shape.authorName = 'Bob';

      expect(component.isShapeMasked(shape)).toBe(false);
    });

    it('should mask another user sticky note when Think Mode has hideOthersWriting', () => {
      fixture.componentRef.setInput('thinkMode', true);
      fixture.componentRef.setInput('thinkModeConfig', { hideOthersWriting: true });
      fixture.componentRef.setInput('currentUsername', 'Alice');
      fixture.detectChanges();

      const bobShape = component.createShape('sticky-note', { x: 100, y: 100 });
      bobShape.authorName = 'Bob';

      expect(component.isShapeMasked(bobShape)).toBe(true);

      const aliceShape = component.createShape('sticky-note', { x: 200, y: 100 });
      aliceShape.authorName = 'Alice';

      expect(component.isShapeMasked(aliceShape)).toBe(false);
    });

    it('should not mask notes when facilitatorReveal is true', () => {
      fixture.componentRef.setInput('thinkMode', true);
      fixture.componentRef.setInput('thinkModeConfig', { hideOthersWriting: true });
      fixture.componentRef.setInput('currentUsername', 'Facilitator');
      fixture.componentRef.setInput('facilitatorReveal', true);
      fixture.detectChanges();

      const bobShape = component.createShape('sticky-note', { x: 100, y: 100 });
      bobShape.authorName = 'Bob';

      expect(component.isShapeMasked(bobShape)).toBe(false);
    });

    it('should not mask notes when users belong to the same group', () => {
      fixture.componentRef.setInput('thinkMode', true);
      fixture.componentRef.setInput('thinkModeConfig', {
        hideOthersWriting: true,
        groups: [
          {
            id: 'g1',
            name: 'Designers',
            memberUsernames: ['Alice', 'Bob'],
          },
        ],
      });
      fixture.componentRef.setInput('currentUsername', 'Alice');
      fixture.detectChanges();

      const bobShape = component.createShape('sticky-note', { x: 100, y: 100 });
      bobShape.authorName = 'Bob';

      expect(component.isShapeMasked(bobShape)).toBe(false);

      const charlieShape = component.createShape('sticky-note', { x: 200, y: 100 });
      charlieShape.authorName = 'Charlie';

      expect(component.isShapeMasked(charlieShape)).toBe(true);
    });

    it('should allow viewers to create sticky notes in Think Mode with viewer participation', () => {
      fixture.componentRef.setInput('readOnly', true);
      fixture.componentRef.setInput('thinkMode', true);
      fixture.componentRef.setInput('canViewerParticipate', true);
      fixture.componentRef.setInput('currentUsername', 'ViewerUser');
      fixture.detectChanges();

      component.setActiveTool('sticky-note');
      component.handlePointerDown(
        new PointerEvent('pointerdown', {
          bubbles: true,
          clientX: 200,
          clientY: 200,
          button: 0,
        }),
      );

      const stickyNotes = component.shapes().filter((s) => s.type === 'sticky-note');
      expect(stickyNotes.length).toBe(1);
      expect(stickyNotes[0].authorName).toBe('ViewerUser');
    });

    it('should NOT allow viewers to create non-sticky shapes in Think Mode', () => {
      fixture.componentRef.setInput('readOnly', true);
      fixture.componentRef.setInput('thinkMode', true);
      fixture.componentRef.setInput('canViewerParticipate', true);
      fixture.detectChanges();

      component.setActiveTool('rectangle');
      component.handlePointerDown(
        new PointerEvent('pointerdown', {
          bubbles: true,
          clientX: 200,
          clientY: 200,
          button: 0,
        }),
      );

      const rects = component.shapes().filter((s) => s.type === 'rectangle');
      expect(rects.length).toBe(0);
    });

    it('should pull a sticky note from a sticky pad dispenser', () => {
      fixture.componentRef.setInput('currentUsername', 'Alice');
      fixture.detectChanges();

      const pad = component.createShape('sticky-pad', { x: 100, y: 100 });
      expect(pad.type).toBe('sticky-pad');

      const initialCount = component.shapes().length;
      component.pullStickyNoteFromPad(pad);

      expect(component.shapes().length).toBe(initialCount + 1);
      const newNote = component.shapes()[component.shapes().length - 1];
      expect(newNote.type).toBe('sticky-note');
      expect(newNote.authorName).toBe('Alice');
      expect(newNote.x).toBeGreaterThan(pad.x);
    });
  });

  describe('Frames and Pages', () => {
    it('should create a frame with default preset dimensions and text', () => {
      const frame = component.createFrame();
      expect(frame.type).toBe('frame');
      expect(frame.width).toBe(800);
      expect(frame.height).toBe(600);
      expect(frame.text).toContain('Frame');
      expect(component.frames().length).toBe(1);
    });

    it('should create a frame with specific preset (e.g. Presentation 16:9)', () => {
      const preset = FRAME_PRESETS.find((p) => p.id === 'presentation-16-9')!;
      const frame = component.createFrame(preset);
      expect(frame.type).toBe('frame');
      expect(frame.width).toBe(1920);
      expect(frame.height).toBe(1080);
      expect(frame.text).toContain('Presentation (16:9)');
    });

    it('should switch active tool to frame when pressing F key', () => {
      expect(component.activeTool()).toBe('select');
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'f' }));
      expect(component.activeTool()).toBe('frame');
    });

    it('should correctly detect if shapes are inside frame bounds with isShapeInsideFrame', () => {
      const frame = component.createFrame(undefined, { x: 500, y: 500 }); // 800x600 centered at 500,500 -> [100, 900], [200, 800]
      const insideShape = component.createShape('rectangle', { x: 500, y: 500 });
      const outsideShape = component.createShape('rectangle', { x: 1500, y: 1500 });

      expect(component.isShapeInsideFrame(insideShape, frame)).toBe(true);
      expect(component.isShapeInsideFrame(outsideShape, frame)).toBe(false);
      expect(component.isShapeInsideFrame(frame, frame)).toBe(false);

      const contained = component.getShapesInFrame(frame);
      expect(contained.some((s) => s.id === insideShape.id)).toBe(true);
      expect(contained.some((s) => s.id === outsideShape.id)).toBe(false);
    });

    it('should move contained child shapes when the parent frame is moved', () => {
      const frame = component.createFrame(undefined, { x: 500, y: 500 });
      const child = component.createShape('rectangle', { x: 500, y: 500 });
      const outside = component.createShape('rectangle', { x: 1500, y: 1500 });

      const initialChildX = child.x;
      const initialChildY = child.y;
      const initialOutsideX = outside.x;
      const initialOutsideY = outside.y;

      // Select and drag the frame
      component.selectShape(frame.id);
      component.handleShapePointerDown(
        new PointerEvent('pointerdown', {
          bubbles: true,
          clientX: 500,
          clientY: 500,
          button: 0,
        }),
        frame,
      );

      // Move 50px horizontally and 30px vertically
      component.handlePointerMove(
        new PointerEvent('pointermove', {
          bubbles: true,
          clientX: 550,
          clientY: 530,
        }),
      );

      component.handlePointerUp(
        new PointerEvent('pointerup', {
          bubbles: true,
          clientX: 550,
          clientY: 530,
        }),
      );

      const movedChild = component.shapes().find((s) => s.id === child.id)!;
      const movedOutside = component.shapes().find((s) => s.id === outside.id)!;

      expect(movedChild.x).toBe(initialChildX + 50);
      expect(movedChild.y).toBe(initialChildY + 30);
      expect(movedOutside.x).toBe(initialOutsideX);
      expect(movedOutside.y).toBe(initialOutsideY);
    });

    it('should zoom and pan to fit frame with zoomToFrame and zoomToFitBounds', () => {
      const frame = component.createFrame(undefined, { x: 1000, y: 800 });
      component.zoomToFrame(frame.id);

      expect(component.selectedShapeIds().has(frame.id)).toBe(true);
      expect(component.zoom()).toBeGreaterThan(0);
    });

    it('should rename, reorder, and delete frames correctly', () => {
      const frame1 = component.createFrame(undefined, { x: 200, y: 200 });
      const frame2 = component.createFrame(undefined, { x: 1200, y: 200 });

      expect(component.frames().length).toBe(2);

      component.renameFrame(frame1.id, 'Renamed Screen A');
      const updated = component.shapes().find((s) => s.id === frame1.id);
      expect(updated?.text).toBe('Renamed Screen A');

      component.reorderFrames(frame2.id, 'up');
      const reorderedFrames = component.frames();
      expect(reorderedFrames[0].id).toBe(frame2.id);

      component.deleteFrame(frame1.id);
      expect(component.frames().length).toBe(1);
      expect(component.shapes().some((s) => s.id === frame1.id)).toBe(false);
    });

    it('should emit openFramesNavigator when toggleFramesNavigator is called', () => {
      let openCalled = false;
      component.openFramesNavigator.subscribe(() => (openCalled = true));

      component.toggleFramesNavigator();
      expect(openCalled).toBe(true);
    });
  });

  describe('Collaboration, Inline Text Editing & Structured Shapes', () => {
    it('should initiate inline text editing when double-clicking over an existing shape', () => {
      const shape = component.createShape('rectangle', { x: 200, y: 150 });
      fixture.detectChanges();

      const screenPt = component.worldToScreen({ x: 200, y: 150 });
      const dblClickEvent = new MouseEvent('dblclick', {
        clientX: screenPt.x,
        clientY: screenPt.y,
        bubbles: true,
      });

      component.handleDoubleClick(dblClickEvent);
      expect(component.editingShapeId()).toBe(shape.id);
      expect(component.selectedShapeIds().has(shape.id)).toBe(true);
    });

    it('should initiate inline text editing on quick successive pointerdown taps on the same shape', () => {
      const shape = component.createShape('rectangle', { x: 200, y: 150 });
      fixture.detectChanges();

      const screenPt = component.worldToScreen({ x: 200, y: 150 });
      const event1 = new PointerEvent('pointerdown', {
        button: 0,
        clientX: screenPt.x,
        clientY: screenPt.y,
        bubbles: true,
      });
      component.handleShapePointerDown(event1, shape);
      expect(component.selectedShapeIds().has(shape.id)).toBe(true);
      expect(component.editingShapeId()).toBeNull();

      const event2 = new PointerEvent('pointerdown', {
        button: 0,
        clientX: screenPt.x,
        clientY: screenPt.y,
        bubbles: true,
      });
      component.handleShapePointerDown(event2, shape);
      expect(component.editingShapeId()).toBe(shape.id);
    });

    it('should adjust shape font size and clamp within bounds', () => {
      const shape = component.createShape('rectangle', { x: 100, y: 100 });
      expect(shape.fontSize ?? 14).toBe(14);

      component.adjustShapeFontSize(shape.id, 2);
      let updated = component.shapes().find((s) => s.id === shape.id);
      expect(updated?.fontSize).toBe(16);

      component.adjustShapeFontSize(shape.id, -4);
      updated = component.shapes().find((s) => s.id === shape.id);
      expect(updated?.fontSize).toBe(12);

      component.setShapeFontSize(shape.id, 80);
      updated = component.shapes().find((s) => s.id === shape.id);
      expect(updated?.fontSize).toBe(72);

      component.setShapeFontSize(shape.id, 4);
      updated = component.shapes().find((s) => s.id === shape.id);
      expect(updated?.fontSize).toBe(8);
    });

    it('should dynamically expand UML class height when attributes and methods are added', () => {
      const umlShape = component.createShape('uml-class', { x: 100, y: 100 });
      const initialHeight = umlShape.height;

      const headerEl = document.createElement('div');
      headerEl.innerHTML = 'CustomerService';

      const attrEl = document.createElement('div');
      attrEl.innerHTML =
        '+ id: string<br>+ name: string<br>+ email: string<br>+ active: boolean<br>+ role: string';

      const methodEl = document.createElement('div');
      methodEl.innerHTML =
        '+ getCustomer(): Customer<br>+ updateEmail(email: string): void<br>+ deactivate(): void<br>+ getRole(): string';

      component.handleUmlClassSectionInput(umlShape.id, 'attributes', headerEl, attrEl, methodEl);

      const updated = component.shapes().find((s) => s.id === umlShape.id);
      expect(updated).toBeDefined();
      expect(updated!.height).toBeGreaterThan(initialHeight);
      expect(updated!.text).toContain('CustomerService');
      expect(updated!.text).toContain('+ email: string');
      expect(updated!.text).toContain('+ deactivate(): void');
    });

    it('should not grow UML class height when typing or deleting characters within the same line in attributes', () => {
      const umlShape = component.createShape('uml-class', { x: 100, y: 100 });
      const initialHeight = umlShape.height;
      expect(initialHeight).toBe(92);

      const headerEl = document.createElement('div');
      headerEl.innerHTML = 'ClassName';

      const attrEl = document.createElement('div');
      attrEl.innerHTML = '+ attribute: type';

      const methodEl = document.createElement('div');
      methodEl.innerHTML = '+ method(): void';

      // Type a character within the line
      attrEl.innerHTML = '+ attribute: typed';
      component.handleUmlClassSectionInput(umlShape.id, 'attributes', headerEl, attrEl, methodEl);
      let updated = component.shapes().find((s) => s.id === umlShape.id)!;
      expect(updated.height).toBe(initialHeight);

      // Delete characters within the line
      attrEl.innerHTML = '+ attr';
      component.handleUmlClassSectionInput(umlShape.id, 'attributes', headerEl, attrEl, methodEl);
      updated = component.shapes().find((s) => s.id === umlShape.id)!;
      expect(updated.height).toBe(initialHeight);

      // Add a second line - height should grow
      attrEl.innerHTML = '+ attr: string<br>+ count: number';
      component.handleUmlClassSectionInput(umlShape.id, 'attributes', headerEl, attrEl, methodEl);
      updated = component.shapes().find((s) => s.id === umlShape.id)!;
      expect(updated.height).toBeGreaterThan(initialHeight);
      const multiLineHeight = updated.height;

      // Remove the second line - height should shrink back to initialHeight
      attrEl.innerHTML = '+ attr: string';
      component.handleUmlClassSectionInput(umlShape.id, 'attributes', headerEl, attrEl, methodEl);
      updated = component.shapes().find((s) => s.id === umlShape.id)!;
      expect(updated.height).toBe(initialHeight);
      expect(updated.height).toBeLessThan(multiLineHeight);
    });

    it('should dynamically expand UML class height when Enter is pressed in header to add a newline', () => {
      const umlShape = component.createShape('uml-class', { x: 100, y: 100 });
      const initialHeight = umlShape.height;
      expect(initialHeight).toBe(92);

      const headerEl = document.createElement('div');
      // Contenteditable creates <div><br></div> when Enter is pressed at the end of a line
      headerEl.innerHTML = 'ClassName<div><br></div>';

      const attrEl = document.createElement('div');
      attrEl.innerHTML = '+ attribute: type';

      const methodEl = document.createElement('div');
      methodEl.innerHTML = '+ method(): void';

      component.handleUmlClassSectionInput(umlShape.id, 'className', headerEl, attrEl, methodEl);

      const updated = component.shapes().find((s) => s.id === umlShape.id)!;
      expect(updated.height).toBeGreaterThan(initialHeight);
      expect(updated.height).toBe(110);
    });

    it('should dynamically expand UML interface height when methods are added', () => {
      const ifaceShape = component.createShape('uml-interface', { x: 100, y: 100 });
      const initialHeight = ifaceShape.height;

      const headerEl = document.createElement('div');
      headerEl.innerHTML = '«interface»<br>IRepository';

      const methodEl = document.createElement('div');
      methodEl.innerHTML =
        '+ findById(id: string): T<br>+ findAll(): T[]<br>+ save(entity: T): void<br>+ delete(id: string): void';

      component.handleUmlInterfaceSectionInput(ifaceShape.id, 'methods', headerEl, methodEl);

      const updated = component.shapes().find((s) => s.id === ifaceShape.id);
      expect(updated).toBeDefined();
      expect(updated!.height).toBeGreaterThan(initialHeight);
      expect(updated!.text).toContain('IRepository');
      expect(updated!.text).toContain('+ delete(id: string): void');
    });

    it('should disallow manual vertical resizing on UML class and interface shapes', () => {
      const resizeAccessor = component as unknown as CanvasResizeTestAccessor;
      const umlShape = component.createShape('uml-class', { x: 100, y: 100 });
      component.selectShape(umlShape.id);
      const initialHeight = umlShape.height;
      const initialWidth = umlShape.width;

      // Pointer down on South ('s') handle should be rejected
      const downSouth = new PointerEvent('pointerdown', { button: 0, clientX: 180, clientY: 220 });
      component.handleResizePointerDown(downSouth, 's');

      // isResizing should not be activated for 's' handle on UML shapes
      expect(resizeAccessor.isResizing).toBe(false);

      // Programmatic applyResize should preserve height and Y position
      resizeAccessor.isResizing = true;
      resizeAccessor.resizeInitialShape = { ...umlShape };
      resizeAccessor.resizeStartPoint = { x: 180, y: 220 };
      resizeAccessor.activeResizeHandle = 's';

      resizeAccessor.applyResize({ x: 180, y: 350 }, false);

      const shapeAfterS = component.shapes().find((s) => s.id === umlShape.id)!;
      expect(shapeAfterS.height).toBe(initialHeight);
      expect(shapeAfterS.y).toBe(umlShape.y);

      // Horizontal resizing with 'e' handle should be allowed
      resizeAccessor.activeResizeHandle = 'e';
      resizeAccessor.applyResize({ x: 280, y: 220 }, false);

      const shapeAfterE = component.shapes().find((s) => s.id === umlShape.id)!;
      expect(shapeAfterE.width).toBeGreaterThan(initialWidth);
      expect(shapeAfterE.height).toBe(initialHeight);
    });

    it('should allow normal shapes like rectangle to be resized in both axes freely', () => {
      const resizeAccessor = component as unknown as CanvasResizeTestAccessor;
      const rect = component.createShape('rectangle', { x: 100, y: 100 });
      component.selectShape(rect.id);

      const downSouth = new PointerEvent('pointerdown', { button: 0, clientX: 150, clientY: 180 });
      component.handleResizePointerDown(downSouth, 's');
      expect(resizeAccessor.isResizing).toBe(true);

      resizeAccessor.applyResize({ x: 150, y: 250 }, false);

      const updated = component.shapes().find((s) => s.id === rect.id)!;
      expect(updated.height).toBeGreaterThan(rect.height);
    });

    it('should focus the requested UML compartment and retain focus during section input', async () => {
      const umlShape = component.createShape('uml-class', { x: 100, y: 100 });
      component.startEditingShapeText(umlShape.id, 'attributes');
      fixture.detectChanges();
      await fixture.whenStable();

      const attrEditor = fixture.nativeElement.querySelector(
        '.uml-editor-attributes',
      ) as HTMLElement;
      const headerEditor = fixture.nativeElement.querySelector('.uml-editor-header') as HTMLElement;
      expect(attrEditor).not.toBeNull();
      expect(headerEditor).not.toBeNull();

      // Attr editor has focus
      expect(document.activeElement).toBe(attrEditor);

      // Typing one character into attrEditor
      attrEditor.innerHTML = '+ newAttribute: number';
      attrEditor.dispatchEvent(new Event('input', { bubbles: true }));
      fixture.detectChanges();
      await fixture.whenStable();

      // Focus must remain in attrEditor and NOT revert to headerEditor
      expect(document.activeElement).toBe(attrEditor);
    });

    it('should preserve locally dragged shape when external diagram data arrives', () => {
      const s1 = component.createShape('rectangle', { x: 50, y: 50 });
      const s2 = component.createShape('rectangle', { x: 200, y: 200 });

      // Simulate local drag of s1
      (component as unknown as { isMovingShapes: boolean }).isMovingShapes = true;
      (
        component as unknown as { shapeInitialPositions: Map<string, { x: number; y: number }> }
      ).shapeInitialPositions.set(s1.id, { x: 50, y: 50 });

      // Move s1 locally to (90, 90)
      component.updateShape(s1.id, { x: 90, y: 90 });

      // External diagram data arrives moving s2 to (300, 300) while remote still has s1 at (50, 50)
      const remoteData: CanvasDiagramData = {
        shapes: [
          { ...s1, x: 50, y: 50 },
          { ...s2, x: 300, y: 300 },
        ],
        connections: [],
      };

      component.applyExternalDiagramData(remoteData);

      const localS1 = component.shapes().find((s) => s.id === s1.id);
      const localS2 = component.shapes().find((s) => s.id === s2.id);

      // Local dragged s1 remains at (90, 90)
      expect(localS1?.x).toBe(90);
      expect(localS1?.y).toBe(90);
      // Non-dragged s2 cleanly receives external update at (300, 300)
      expect(localS2?.x).toBe(300);
      expect(localS2?.y).toBe(300);
    });

    it('should NOT create any shape when double-clicking on selection toolbar buttons', () => {
      const shape = component.createShape('rectangle', { x: 200, y: 150 });
      component.selectShape(shape.id);
      fixture.detectChanges();

      const initialCount = component.shapes().length;
      const dock = fixture.nativeElement.querySelector('.selection-tools-dock') as HTMLElement;
      expect(dock).not.toBeNull();

      const fontIncreaseBtn = dock.querySelector(
        'button[aria-label="Increase font size"]',
      ) as HTMLElement;
      expect(fontIncreaseBtn).not.toBeNull();

      // Dispatch double click event on the font button
      const dblClickEvent = new MouseEvent('dblclick', { bubbles: true, cancelable: true });
      fontIncreaseBtn.dispatchEvent(dblClickEvent);
      fixture.detectChanges();

      // Ensure no new shape was created
      expect(component.shapes().length).toBe(initialCount);

      // Also test directly invoking handleDoubleClick with event targeting dock button
      const dblClickDirect = new MouseEvent('dblclick', {
        bubbles: true,
        cancelable: true,
        clientX: 200,
        clientY: 100,
      });
      Object.defineProperty(dblClickDirect, 'target', { value: fontIncreaseBtn });
      component.handleDoubleClick(dblClickDirect);
      expect(component.shapes().length).toBe(initialCount);
    });

    it('should NOT create any shape when double-clicking canvas-tools-dock buttons', () => {
      const initialCount = component.shapes().length;
      const toolBtn = fixture.nativeElement.querySelector(
        '.canvas-tools-dock button',
      ) as HTMLElement;
      expect(toolBtn).not.toBeNull();

      const dblClickEvent = new MouseEvent('dblclick', { bubbles: true, cancelable: true });
      toolBtn.dispatchEvent(dblClickEvent);
      fixture.detectChanges();

      expect(component.shapes().length).toBe(initialCount);

      const dblClickDirect = new MouseEvent('dblclick', {
        bubbles: true,
        cancelable: true,
        clientX: 400,
        clientY: 20,
      });
      Object.defineProperty(dblClickDirect, 'target', { value: toolBtn });
      component.handleDoubleClick(dblClickDirect);
      expect(component.shapes().length).toBe(initialCount);
    });

    it('should emit diagramChange and enter inline text editing when double-clicking empty canvas', () => {
      const emitSpy = vi.spyOn(component.diagramChange, 'emit');
      const countBefore = component.shapes().length;

      const dblClickEvent = new MouseEvent('dblclick', {
        bubbles: true,
        clientX: 450,
        clientY: 350,
      });
      component.handleDoubleClick(dblClickEvent);

      expect(component.shapes().length).toBe(countBefore + 1);
      const newShape = component.shapes()[component.shapes().length - 1];
      expect(newShape.type).toBe('rectangle');
      expect(emitSpy).toHaveBeenCalled();
      expect(component.editingShapeId()).toBe(newShape.id);
    });

    it('should create a rectangle when double-tapping empty canvas within 450ms', () => {
      const countBefore = component.shapes().length;

      const pt1 = new PointerEvent('pointerdown', {
        button: 0,
        clientX: 500,
        clientY: 400,
        bubbles: true,
      });
      component.handlePointerDown(pt1);

      const pt2 = new PointerEvent('pointerdown', {
        button: 0,
        clientX: 502,
        clientY: 401,
        bubbles: true,
      });
      component.handlePointerDown(pt2);

      expect(component.shapes().length).toBe(countBefore + 1);
      const newShape = component.shapes()[component.shapes().length - 1];
      expect(newShape.type).toBe('rectangle');
      expect(component.editingShapeId()).toBe(newShape.id);
    });

    it('should flip selectionToolbarPos placement to bottom when selected shape is near top dock', () => {
      const topShape = component.createShape('rectangle', { x: 200, y: 60 });
      component.panY.set(0);
      component.zoom.set(1);
      component.selectShape(topShape.id);

      const posNearTop = component.selectionToolbarPos();
      expect(posNearTop?.placement).toBe('bottom');
      expect(posNearTop?.y).toBe(topShape.y + topShape.height);

      const lowerShape = component.createShape('rectangle', { x: 200, y: 300 });
      component.selectShape(lowerShape.id);

      const posLower = component.selectionToolbarPos();
      expect(posLower?.placement).toBe('top');
      expect(posLower?.y).toBe(lowerShape.y);
    });
  });

  describe('Mobile Touch Gestures & Pan Tool', () => {
    it('should pan with 1-finger touch swipe on empty canvas without creating marquee, preserve selection on drag, and clear selection on tap', () => {
      const shape = component.createShape('rectangle', { x: 200, y: 200 });
      component.selectShape(shape.id);
      expect(component.isShapeSelected(shape.id)).toBe(true);
      expect(component.activeTool()).toBe('select');

      const startPanX = component.panX();
      const startPanY = component.panY();

      // 1-finger touch swipe on empty canvas
      component.handlePointerDown(
        new PointerEvent('pointerdown', {
          pointerId: 1,
          pointerType: 'touch',
          button: 0,
          clientX: 400,
          clientY: 400,
          bubbles: true,
        }),
      );
      expect(component.isPanning()).toBe(true);
      expect(component.marqueeBox()).toBeNull();

      component.handlePointerMove(
        new PointerEvent('pointermove', {
          pointerId: 1,
          pointerType: 'touch',
          clientX: 460,
          clientY: 445,
          bubbles: true,
        }),
      );
      expect(component.panX()).toBe(startPanX + 60);
      expect(component.panY()).toBe(startPanY + 45);
      expect(component.marqueeBox()).toBeNull();

      component.handlePointerUp(
        new PointerEvent('pointerup', {
          pointerId: 1,
          pointerType: 'touch',
          button: 0,
          clientX: 460,
          clientY: 445,
          bubbles: true,
        }),
      );
      expect(component.isPanning()).toBe(false);
      // Selection should be preserved after panning swipe
      expect(component.isShapeSelected(shape.id)).toBe(true);

      // Clean 1-finger touch tap on empty canvas should clear selection
      component.handlePointerDown(
        new PointerEvent('pointerdown', {
          pointerId: 2,
          pointerType: 'touch',
          button: 0,
          clientX: 460,
          clientY: 445,
          bubbles: true,
        }),
      );
      component.handlePointerUp(
        new PointerEvent('pointerup', {
          pointerId: 2,
          pointerType: 'touch',
          button: 0,
          clientX: 460,
          clientY: 445,
          bubbles: true,
        }),
      );
      expect(component.selectedShapeIds().size).toBe(0);
    });

    it('should not create a rectangle on consecutive 1-finger touch pan swipes, while stationary double-tap still creates one', () => {
      const countBefore = component.shapes().length;

      // Swipe 1
      component.handlePointerDown(
        new PointerEvent('pointerdown', {
          pointerId: 1,
          pointerType: 'touch',
          button: 0,
          clientX: 300,
          clientY: 300,
          bubbles: true,
        }),
      );
      component.handlePointerMove(
        new PointerEvent('pointermove', {
          pointerId: 1,
          pointerType: 'touch',
          clientX: 340,
          clientY: 320,
          bubbles: true,
        }),
      );
      component.handlePointerUp(
        new PointerEvent('pointerup', {
          pointerId: 1,
          pointerType: 'touch',
          button: 0,
          clientX: 340,
          clientY: 320,
          bubbles: true,
        }),
      );

      // Swipe 2 immediately at same spot should NOT trigger double-tap creation
      component.handlePointerDown(
        new PointerEvent('pointerdown', {
          pointerId: 2,
          pointerType: 'touch',
          button: 0,
          clientX: 302,
          clientY: 302,
          bubbles: true,
        }),
      );
      component.handlePointerUp(
        new PointerEvent('pointerup', {
          pointerId: 2,
          pointerType: 'touch',
          button: 0,
          clientX: 302,
          clientY: 302,
          bubbles: true,
        }),
      );
      expect(component.shapes().length).toBe(countBefore);

      // Stationary double-tap at empty spot creates rectangle
      component.handlePointerDown(
        new PointerEvent('pointerdown', {
          pointerId: 3,
          pointerType: 'touch',
          button: 0,
          clientX: 500,
          clientY: 420,
          bubbles: true,
        }),
      );
      component.handlePointerUp(
        new PointerEvent('pointerup', {
          pointerId: 3,
          pointerType: 'touch',
          button: 0,
          clientX: 500,
          clientY: 420,
          bubbles: true,
        }),
      );
      component.handlePointerDown(
        new PointerEvent('pointerdown', {
          pointerId: 4,
          pointerType: 'touch',
          button: 0,
          clientX: 502,
          clientY: 421,
          bubbles: true,
        }),
      );
      component.handlePointerUp(
        new PointerEvent('pointerup', {
          pointerId: 4,
          pointerType: 'touch',
          button: 0,
          clientX: 502,
          clientY: 421,
          bubbles: true,
        }),
      );

      expect(component.shapes().length).toBe(countBefore + 1);
      expect(component.shapes()[component.shapes().length - 1].type).toBe('rectangle');
    });

    it('should allow 1-finger touch swipe inside an unselected frame interior to pan the board instead of dragging the frame', () => {
      const frame = component.createFrame(undefined, { x: 500, y: 500 });
      const initialFrameX = frame.x;
      const initialFrameY = frame.y;
      component.clearSelection();
      fixture.detectChanges();

      const centerScreen = component.worldToScreen({
        x: frame.x + frame.width / 2,
        y: frame.y + frame.height / 2,
      });

      const hostEl = fixture.nativeElement as HTMLElement;
      const frameShapeEl = hostEl.querySelector(
        `app-canvas-shape[data-shape-id="${frame.id}"] .shape-container`,
      ) as HTMLElement | null;

      if (frameShapeEl) {
        frameShapeEl.dispatchEvent(
          new PointerEvent('pointerdown', {
            pointerId: 1,
            pointerType: 'touch',
            button: 0,
            clientX: centerScreen.x,
            clientY: centerScreen.y,
            bubbles: true,
          }),
        );
      } else {
        component.handleShapePointerDown(
          new PointerEvent('pointerdown', {
            pointerId: 1,
            pointerType: 'touch',
            button: 0,
            clientX: centerScreen.x,
            clientY: centerScreen.y,
            bubbles: true,
          }),
          frame,
        );
        component.handlePointerDown(
          new PointerEvent('pointerdown', {
            pointerId: 1,
            pointerType: 'touch',
            button: 0,
            clientX: centerScreen.x,
            clientY: centerScreen.y,
            bubbles: true,
          }),
        );
      }

      expect(component.isPanning()).toBe(true);

      component.handlePointerMove(
        new PointerEvent('pointermove', {
          pointerId: 1,
          pointerType: 'touch',
          clientX: centerScreen.x + 80,
          clientY: centerScreen.y + 40,
          bubbles: true,
        }),
      );
      component.handlePointerUp(
        new PointerEvent('pointerup', {
          pointerId: 1,
          pointerType: 'touch',
          button: 0,
          clientX: centerScreen.x + 80,
          clientY: centerScreen.y + 40,
          bubbles: true,
        }),
      );

      expect(component.panX()).toBeCloseTo(80, 1);
      expect(component.panY()).toBeCloseTo(40, 1);
      const updatedFrame = component.shapes().find((s) => s.id === frame.id)!;
      expect(updatedFrame.x).toBe(initialFrameX);
      expect(updatedFrame.y).toBe(initialFrameY);
    });

    it('should perform simultaneous 2-finger pinch-zoom and 2-finger pan, cancel 1-finger shape drag, and transition smoothly when lifting one finger', () => {
      const shape = component.createShape('rectangle', { x: 200, y: 200 });
      const initialShapeX = shape.x;
      const initialShapeY = shape.y;
      component.clearSelection();
      component.zoom.set(1);
      component.panX.set(0);
      component.panY.set(0);

      // Start pointer 1 on the shape and begin dragging it slightly
      component.handleShapePointerDown(
        new PointerEvent('pointerdown', {
          pointerId: 1,
          pointerType: 'touch',
          button: 0,
          clientX: 200,
          clientY: 200,
          bubbles: true,
        }),
        shape,
      );
      component.handlePointerMove(
        new PointerEvent('pointermove', {
          pointerId: 1,
          pointerType: 'touch',
          clientX: 210,
          clientY: 200,
          bubbles: true,
        }),
      );

      // Second finger touches down -> cancels shape drag and restores shape position
      component.handlePointerDown(
        new PointerEvent('pointerdown', {
          pointerId: 2,
          pointerType: 'touch',
          button: 0,
          clientX: 310,
          clientY: 200,
          bubbles: true,
        }),
      );

      const restoredShape = component.shapes().find((s) => s.id === shape.id)!;
      expect(restoredShape.x).toBe(initialShapeX);
      expect(restoredShape.y).toBe(initialShapeY);
      expect(component.isPanning()).toBe(true);

      // Pure 2-finger pan at constant finger separation (distance = 100) shifted by (+50, +30)
      component.handlePointerMove(
        new PointerEvent('pointermove', {
          pointerId: 1,
          pointerType: 'touch',
          clientX: 260,
          clientY: 230,
          bubbles: true,
        }),
      );
      component.handlePointerMove(
        new PointerEvent('pointermove', {
          pointerId: 2,
          pointerType: 'touch',
          clientX: 360,
          clientY: 230,
          bubbles: true,
        }),
      );
      expect(component.zoom()).toBeCloseTo(1, 3);
      expect(component.panX()).toBeCloseTo(50, 1);
      expect(component.panY()).toBeCloseTo(30, 1);

      // Now spread fingers to 2x distance (200px) while keeping midpoint -> zoom becomes 2.0
      component.handlePointerMove(
        new PointerEvent('pointermove', {
          pointerId: 1,
          pointerType: 'touch',
          clientX: 210,
          clientY: 230,
          bubbles: true,
        }),
      );
      component.handlePointerMove(
        new PointerEvent('pointermove', {
          pointerId: 2,
          pointerType: 'touch',
          clientX: 410,
          clientY: 230,
          bubbles: true,
        }),
      );
      expect(component.zoom()).toBeCloseTo(2, 2);

      // Lift finger 2 -> should stay in panning mode anchored on finger 1 without jump
      component.handlePointerUp(
        new PointerEvent('pointerup', {
          pointerId: 2,
          pointerType: 'touch',
          button: 0,
          clientX: 410,
          clientY: 230,
          bubbles: true,
        }),
      );
      expect(component.isPanning()).toBe(true);

      const panXBeforeSingleMove = component.panX();
      const panYBeforeSingleMove = component.panY();
      component.handlePointerMove(
        new PointerEvent('pointermove', {
          pointerId: 1,
          pointerType: 'touch',
          clientX: 235,
          clientY: 250,
          bubbles: true,
        }),
      );
      expect(component.panX()).toBeCloseTo(panXBeforeSingleMove + 25, 1);
      expect(component.panY()).toBeCloseTo(panYBeforeSingleMove + 20, 1);

      // Blur clears remaining pointer state
      component.handleBlur();
      expect(component.isPanning()).toBe(false);
    });

    it('should pan over shapes when Pan Tool is active via H key or setActiveTool, and return to select on V or Escape', () => {
      const shape = component.createShape('rectangle', { x: 200, y: 200 });
      const initialX = shape.x;
      const initialY = shape.y;

      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'h' }));
      expect(component.activeTool()).toBe('pan');

      const hostEl = fixture.nativeElement as HTMLElement;
      const shapeEl = hostEl.querySelector(
        `app-canvas-shape[data-shape-id="${shape.id}"] .shape-container`,
      ) as HTMLElement | null;

      if (shapeEl) {
        shapeEl.dispatchEvent(
          new PointerEvent('pointerdown', {
            pointerId: 1,
            button: 0,
            clientX: 200,
            clientY: 200,
            bubbles: true,
          }),
        );
      } else {
        component.handleShapePointerDown(
          new PointerEvent('pointerdown', {
            pointerId: 1,
            button: 0,
            clientX: 200,
            clientY: 200,
            bubbles: true,
          }),
          shape,
        );
        component.handlePointerDown(
          new PointerEvent('pointerdown', {
            pointerId: 1,
            button: 0,
            clientX: 200,
            clientY: 200,
            bubbles: true,
          }),
        );
      }

      expect(component.isPanning()).toBe(true);
      component.handlePointerMove(
        new PointerEvent('pointermove', {
          pointerId: 1,
          clientX: 270,
          clientY: 250,
          bubbles: true,
        }),
      );
      component.handlePointerUp(
        new PointerEvent('pointerup', {
          pointerId: 1,
          button: 0,
          clientX: 270,
          clientY: 250,
          bubbles: true,
        }),
      );

      expect(component.panX()).toBe(70);
      expect(component.panY()).toBe(50);
      const updatedShape = component.shapes().find((s) => s.id === shape.id)!;
      expect(updatedShape.x).toBe(initialX);
      expect(updatedShape.y).toBe(initialY);

      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'Escape' }));
      expect(component.activeTool()).toBe('select');
    });

    it('should apply external diagram data when readOnly and reset external flag for later edits', () => {
      const emitted: CanvasDiagramData[] = [];
      component.diagramChange.subscribe((d) => emitted.push(d));

      fixture.componentRef.setInput('readOnly', true);
      fixture.detectChanges();

      component.applyExternalDiagramData({
        shapes: [
          {
            id: 'ext-1',
            type: 'rectangle',
            x: 50,
            y: 60,
            width: 120,
            height: 80,
            fillColor: '#ffffff',
            strokeColor: '#374151',
            strokeWidth: 2,
            text: 'External',
            zIndex: 1,
          },
        ],
        connections: [],
      });
      fixture.detectChanges();

      expect(component.shapes().length).toBe(1);
      expect(component.shapes()[0].id).toBe('ext-1');
      expect(emitted.length).toBe(0);

      fixture.componentRef.setInput('readOnly', false);
      fixture.detectChanges();

      component.createShape('rectangle', { x: 250, y: 250 });
      fixture.detectChanges();

      expect(component.shapes().length).toBe(2);
      expect(emitted.length).toBeGreaterThan(0);
    });

    it('allows single-clicking inside an existing frame to create a child shape instead of only selecting the frame', () => {
      const frame = component.createShape('frame', { x: 400, y: 300 });
      component.clearSelection();
      component.setActiveTool('rectangle');
      fixture.detectChanges();

      component.handleShapePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 400, clientY: 300 }),
        frame,
      );
      component.handlePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 400, clientY: 300 }),
      );
      component.handlePointerUp(
        new PointerEvent('pointerup', { button: 0, clientX: 400, clientY: 300 }),
      );

      expect(component.shapes().length).toBe(2);
      expect(component.shapes()[1].type).toBe('rectangle');
      expect(component.isShapeInsideFrame(component.shapes()[1], frame)).toBe(true);
    });

    it('supports drag-to-size creation for custom dimensions on new frames and shapes', () => {
      component.setActiveTool('frame');
      component.handlePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 100, clientY: 120 }),
      );
      component.handlePointerMove(
        new PointerEvent('pointermove', { button: 0, clientX: 520, clientY: 420 }),
      );
      component.handlePointerUp(
        new PointerEvent('pointerup', { button: 0, clientX: 520, clientY: 420 }),
      );

      expect(component.shapes().length).toBe(1);
      const frame = component.shapes()[0];
      expect(frame.type).toBe('frame');
      expect(frame.width).toBeGreaterThanOrEqual(380);
      expect(frame.height).toBeGreaterThanOrEqual(280);
    });

    it('hides Bold/Italic/Underline buttons when a frame is selected and exposes connector Delete + Stroke Width controls', () => {
      const frame = component.createShape('frame', { x: 350, y: 300 });
      component.selectShape(frame.id);
      fixture.detectChanges();

      const el = fixture.nativeElement as HTMLElement;
      expect(el.querySelector('button[aria-label="Bold text"]')).toBeNull();
      expect(el.querySelector('button[aria-label="Italic text"]')).toBeNull();
      expect(el.querySelector('button[aria-label="Underline text"]')).toBeNull();
      expect(el.querySelector('button[aria-label="Edit node text"]')).not.toBeNull();

      const s1 = component.createShape('rectangle', { x: 150, y: 200 });
      const s2 = component.createShape('rectangle', { x: 450, y: 200 });
      const conn = component.createConnection(s1.id, 'right', s2.id, 'left');
      component.selectConnection(conn.id);
      fixture.detectChanges();

      expect(el.querySelector('button[aria-label="Line thickness"]')).not.toBeNull();
      expect(el.querySelector('button[aria-label="Delete connection"]')).not.toBeNull();

      component.setConnectionWidth(4);
      expect(component.connections().find((c) => c.id === conn.id)?.strokeWidth).toBe(4);
    });

    it('auto-grows text-block height on multi-line input and supports T tool on main dock', () => {
      const el = fixture.nativeElement as HTMLElement;
      expect(el.querySelector('.canvas-tools-dock button[aria-label="Add Text"]')).not.toBeNull();

      component.handleKeyDown(new KeyboardEvent('keydown', { key: 't' }));
      expect(component.activeTool()).toBe('text-block');
      expect(component.isCatalogToolActive()).toBe(false);

      const textShape = component.createShape('text-block', { x: 250, y: 250 });
      const initialH = textShape.height;
      component.handleShapeTextInput(
        textShape.id,
        'Line one<br>Line two<br>Line three<br>Line four<br>Line five',
      );
      const updated = component.shapes().find((s) => s.id === textShape.id)!;
      expect(updated.height).toBeGreaterThan(initialH);
    });

    it('snaps Connection Tool near non-frame anchors and applies viewport culling when > 40 shapes exist', () => {
      const s1 = component.createShape('rectangle', { x: 200, y: 200 });
      const s2 = component.createShape('rectangle', { x: 500, y: 200 });

      component.setActiveTool('connection');
      // Click 12px away from s1 right anchor
      component.handlePointerDown(
        new PointerEvent('pointerdown', {
          button: 0,
          clientX: s1.x + s1.width + 12,
          clientY: s1.y + s1.height / 2,
        }),
      );
      expect(component.inProgressConnection()?.sourceShapeId).toBe(s1.id);
      expect(component.inProgressConnection()?.sourceAnchor).toBe('right');

      // Complete 12px away from s2 left anchor
      component.handlePointerDown(
        new PointerEvent('pointerdown', {
          button: 0,
          clientX: s2.x - 12,
          clientY: s2.y + s2.height / 2,
        }),
      );
      expect(component.connections().length).toBe(1);
      expect(component.connections()[0].targetShapeId).toBe(s2.id);
      expect(component.connections()[0].targetAnchor).toBe('left');

      // Viewport culling with > 40 shapes
      component.viewportSize.set({ width: 1000, height: 800 });
      for (let i = 0; i < 45; i++) {
        component.createShape('rectangle', { x: 5000 + i * 200, y: 5000 });
      }
      expect(component.shapes().length).toBeGreaterThan(40);
      expect(component.visibleShapes().length).toBeLessThan(component.shapes().length);
      expect(component.visibleShapes().some((s) => s.id === s1.id)).toBe(true);
    });
  });

  describe('Milestone 3A Power-User Styling, UML/ERD, Locking, Multi-Resize, Context Menu & SVG Paste', () => {
    it('supports granular fill, transparent fill, border width/dash/color, and textColor controls', () => {
      const rect = component.createShape('rectangle', { x: 300, y: 260 });
      component.selectShape(rect.id);
      fixture.detectChanges();

      component.setSelectedShapesFillColor('transparent');
      component.setSelectedShapesStrokeColor('#dc2626');
      component.setSelectedShapesStrokeWidth(4);
      component.setSelectedShapesStrokePattern('dashed');
      component.setSelectedShapesTextColor('#7c3aed');

      const updated = component.shapes().find((s) => s.id === rect.id)!;
      expect(updated.fillColor).toBe('transparent');
      expect(updated.strokeColor).toBe('#dc2626');
      expect(updated.strokeWidth).toBe(4);
      expect(updated.strokePattern).toBe('dashed');
      expect(updated.textColor).toBe('#7c3aed');
    });

    it('creates ER table shapes and swaps custom UML/ERD connector markers', () => {
      const er = component.createShape('er-table', { x: 240, y: 240 });
      expect(er.type).toBe('er-table');
      expect(er.text).toContain('EntityName');

      const box = component.createShape('rectangle', { x: 560, y: 240 });
      const conn = component.createConnection(er.id, 'right', box.id, 'left');
      component.selectConnection(conn.id);
      component.setConnectionStartMarker('hollow-diamond');
      component.setConnectionEndMarker('crow-many');

      let updatedConn = component.connections().find((c) => c.id === conn.id)!;
      expect(updatedConn.startMarker).toBe('hollow-diamond');
      expect(updatedConn.endMarker).toBe('crow-many');

      component.swapConnectionMarkers();
      updatedConn = component.connections().find((c) => c.id === conn.id)!;
      expect(updatedConn.startMarker).toBe('crow-many');
      expect(updatedConn.endMarker).toBe('hollow-diamond');
    });

    it('locks shapes against move/nudge/delete/style edits with Ctrl+Shift+L and supports match size + multi-resize', () => {
      const s1 = component.createShape('rectangle', { x: 160, y: 180 });
      const s2 = component.createShape('rectangle', { x: 400, y: 220 });
      component.updateShape(s2.id, { width: 200, height: 140 });

      // Lock s2 via Ctrl+Shift+L
      component.selectShape(s2.id);
      component.handleKeyDown(
        new KeyboardEvent('keydown', { key: 'L', ctrlKey: true, shiftKey: true }),
      );
      expect(component.shapes().find((s) => s.id === s2.id)?.locked).toBe(true);

      // Nudge, fill edit, and delete do not mutate locked shape
      const lockedX = component.shapes().find((s) => s.id === s2.id)!.x;
      component.nudgeSelectedShapes(20, 0);
      component.setSelectedShapesFillColor('#ff0000');
      component.deleteSelectedShapes();
      const stillLocked = component.shapes().find((s) => s.id === s2.id);
      expect(stillLocked).toBeDefined();
      expect(stillLocked!.x).toBe(lockedX);
      expect(stillLocked!.fillColor).not.toBe('#ff0000');

      // Unlock s2, select both, match width, and multi-resize
      component.toggleLockSelectedShapes();
      expect(component.shapes().find((s) => s.id === s2.id)?.locked).toBeUndefined();

      component.selectAll();
      component.matchSelectedShapesSize('width');
      expect(component.shapes().find((s) => s.id === s1.id)!.width).toBe(200);

      component.handleResizePointerDown(
        new PointerEvent('pointerdown', { button: 0, clientX: 500, clientY: 290 }),
        'se',
      );
      component.handlePointerMove(
        new PointerEvent('pointermove', { button: 0, clientX: 600, clientY: 350 }),
      );
      component.handlePointerUp(
        new PointerEvent('pointerup', { button: 0, clientX: 600, clientY: 350 }),
      );
      expect(component.shapes().find((s) => s.id === s1.id)!.width).toBeGreaterThan(200);
    });

    it('opens right-click context menu when not panning and sanitizes pasted SVG markup', () => {
      component.handleContextMenu(
        new MouseEvent('contextmenu', { clientX: 300, clientY: 300, cancelable: true }),
      );
      expect(component.contextMenuState()).not.toBeNull();
      expect(component.contextMenuState()!.target).toBe('canvas');

      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'Escape' }));
      expect(component.contextMenuState()).toBeNull();

      const dirtySvg =
        '<svg width="160" height="90" xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script><rect width="160" height="90" fill="#2563eb" /></svg>';
      const clipboardData = {
        getData: (type: string) => (type === 'text/plain' ? dirtySvg : ''),
        files: [] as unknown as FileList,
        items: [] as unknown as DataTransferItemList,
      } as unknown as DataTransfer;
      const pasteEvent = new Event('paste', { cancelable: true }) as ClipboardEvent;
      Object.defineProperty(pasteEvent, 'clipboardData', { value: clipboardData });

      component.handlePaste(pasteEvent);

      const imgShape = component.shapes().find((s) => s.type === 'image');
      expect(imgShape).toBeDefined();
      expect(imgShape!.imageUrl!.startsWith('data:image/svg+xml;base64,')).toBe(true);
      const decodedSvg = atob(imgShape!.imageUrl!.split(',')[1]);
      expect(decodedSvg).not.toContain('<script');
      expect(decodedSvg).toContain('<rect');
    });

    it('supports zoom presets, Shift+1 fit all, Shift+2 fit selection, minimap toggle (M), find on canvas, and JSON snapshot import', () => {
      const s1 = component.createShape('rectangle', { x: 100, y: 120 });
      component.updateShape(s1.id, { text: 'Alpha Gateway' });
      const s2 = component.createShape('rectangle', { x: 900, y: 700 });
      component.updateShape(s2.id, { text: 'Beta Storage' });

      // Zoom preset
      component.setZoomPreset(0.5);
      expect(component.zoom()).toBe(0.5);
      expect(component.isZoomPresetActive(0.5)).toBe(true);

      // Shift+1 zoom to fit all
      component.handleKeyDown(
        new KeyboardEvent('keydown', { key: '!', code: 'Digit1', shiftKey: true }),
      );
      const fitAllZoom = component.zoom();
      expect(fitAllZoom).not.toBe(0.5);

      // Select s2 and Shift+2 zoom to fit selection
      component.selectShape(s2.id);
      component.handleKeyDown(
        new KeyboardEvent('keydown', { key: '@', code: 'Digit2', shiftKey: true }),
      );
      expect(component.zoom()).toBeGreaterThan(fitAllZoom);

      // Minimap toggle via 'M'
      expect(component.showMinimap()).toBe(false);
      component.handleKeyDown(new KeyboardEvent('keydown', { key: 'm' }));
      expect(component.showMinimap()).toBe(true);

      // Find bar matching & navigation
      component.openFindBar();
      expect(component.isFindBarOpen()).toBe(true);
      component.setFindQuery('Alpha');
      expect(component.findMatches().length).toBe(1);
      expect(component.selectedShapeIds().has(s1.id)).toBe(true);
      component.closeFindBar();
      expect(component.isFindBarOpen()).toBe(false);

      // Import JSON snapshot appends non-destructively when board already has shapes
      const summary = component.importDiagramSnapshot({
        shapes: [
          {
            id: 'imp-1',
            type: 'ellipse',
            x: 0,
            y: 0,
            width: 120,
            height: 80,
            fillColor: '#ffffff',
            strokeColor: '#2563eb',
            strokeWidth: 2,
            text: 'Imported Node',
            zIndex: 1,
          },
        ],
        connections: [],
      });
      expect(summary.shapesImported).toBe(1);
      expect(component.shapes().length).toBe(3);
      expect(component.shapes().some((s) => s.text === 'Imported Node')).toBe(true);
    });
  });
});

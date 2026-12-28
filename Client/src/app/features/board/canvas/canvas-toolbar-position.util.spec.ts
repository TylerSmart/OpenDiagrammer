import { describe, expect, it } from 'vitest';
import {
  computeConnectionToolbarScreenPosition,
  computeSelectionToolbarScreenPosition,
} from './canvas-toolbar-position.util';

describe('canvas-toolbar-position.util', () => {
  it('clamps selection toolbar inside horizontal and vertical viewport bounds', () => {
    const leftClamped = computeSelectionToolbarScreenPosition({
      worldBounds: { minX: 10, minY: 260, maxX: 60, maxY: 320, width: 50, height: 60 },
      zoom: 1,
      panX: 0,
      panY: 0,
      viewportWidth: 1000,
      viewportHeight: 800,
      measuredWidth: 360,
      hasSelectedFrame: false,
      isMultiSelect: false,
    });
    expect(leftClamped.x).toBeGreaterThanOrEqual(8 + 180);

    const rightClamped = computeSelectionToolbarScreenPosition({
      worldBounds: { minX: 960, minY: 260, maxX: 1000, maxY: 320, width: 40, height: 60 },
      zoom: 1,
      panX: 0,
      panY: 0,
      viewportWidth: 1000,
      viewportHeight: 800,
      measuredWidth: 360,
      hasSelectedFrame: false,
      isMultiSelect: false,
    });
    expect(rightClamped.x).toBeLessThanOrEqual(1000 - 8 - 180);
  });

  it('adds extra top clearance above selected frames so the frame header tab stays unobstructed', () => {
    const framePos = computeSelectionToolbarScreenPosition({
      worldBounds: { minX: 200, minY: 220, maxX: 600, maxY: 500, width: 400, height: 280 },
      zoom: 1,
      panX: 0,
      panY: 0,
      viewportWidth: 1200,
      viewportHeight: 900,
      measuredWidth: 300,
      hasSelectedFrame: true,
      isMultiSelect: false,
    });
    expect(framePos.placement).toBe('top');
    expect(framePos.y).toBe(188);

    const flippedToBottom = computeSelectionToolbarScreenPosition({
      worldBounds: { minX: 200, minY: 120, maxX: 600, maxY: 400, width: 400, height: 280 },
      zoom: 1,
      panX: 0,
      panY: 0,
      viewportWidth: 1200,
      viewportHeight: 900,
      measuredWidth: 300,
      hasSelectedFrame: true,
      isMultiSelect: false,
    });
    expect(flippedToBottom.placement).toBe('bottom');
    expect(flippedToBottom.y).toBe(400);
  });

  it('clamps connection toolbar near top edges cleanly to bottom placement', () => {
    const topEdge = computeConnectionToolbarScreenPosition({
      anchorWorld: { x: 500, y: 80 },
      zoom: 1,
      panX: 0,
      panY: 0,
      viewportWidth: 1000,
      viewportHeight: 800,
      measuredWidth: 360,
    });
    expect(topEdge.placement).toBe('bottom');
    expect(topEdge.y).toBe(80);
  });
});

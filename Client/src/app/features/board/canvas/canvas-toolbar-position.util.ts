import { CanvasPoint } from './canvas.models';
import { BoundingBox } from './shape.models';

export interface FloatingToolbarScreenPos {
  x: number;
  y: number;
  placement: 'top' | 'bottom';
}

export interface SelectionToolbarPosParams {
  worldBounds: BoundingBox;
  zoom: number;
  panX: number;
  panY: number;
  viewportWidth: number;
  viewportHeight: number;
  measuredWidth?: number;
  hasSelectedFrame: boolean;
  isMultiSelect: boolean;
}

export interface ConnectionToolbarPosParams {
  anchorWorld: CanvasPoint;
  zoom: number;
  panX: number;
  panY: number;
  viewportWidth: number;
  viewportHeight: number;
  measuredWidth?: number;
}

const TOOLBAR_VIEWPORT_MARGIN_PX = 8;
const TOP_FLIP_THRESHOLD_PX = 116;
const TOP_MIN_Y_PX = 112;
const TOP_MAX_BOTTOM_INSET_PX = 64;
const BOTTOM_MIN_Y_PX = 72;
const BOTTOM_MAX_BOTTOM_INSET_PX = 112;
const FRAME_HEADER_WORLD_CLEARANCE_PX = 32;

function clampHorizontalScreenX(
  rawX: number,
  viewportWidth: number,
  estimatedWidth: number,
): number {
  const usableWidth = viewportWidth - TOOLBAR_VIEWPORT_MARGIN_PX * 2;
  if (usableWidth <= 0 || estimatedWidth >= usableWidth) {
    return Math.round(viewportWidth / 2);
  }
  const halfW = estimatedWidth / 2;
  return Math.round(
    Math.max(
      TOOLBAR_VIEWPORT_MARGIN_PX + halfW,
      Math.min(viewportWidth - TOOLBAR_VIEWPORT_MARGIN_PX - halfW, rawX),
    ),
  );
}

function clampVerticalScreenY(
  rawY: number,
  placement: 'top' | 'bottom',
  viewportHeight: number,
): number {
  if (placement === 'top') {
    const maxY = Math.max(TOP_MIN_Y_PX, viewportHeight - TOP_MAX_BOTTOM_INSET_PX);
    return Math.round(Math.max(TOP_MIN_Y_PX, Math.min(maxY, rawY)));
  }
  const maxY = Math.max(BOTTOM_MIN_Y_PX, viewportHeight - BOTTOM_MAX_BOTTOM_INSET_PX);
  return Math.round(Math.max(BOTTOM_MIN_Y_PX, Math.min(maxY, rawY)));
}

export function computeSelectionToolbarScreenPosition(
  params: SelectionToolbarPosParams,
): FloatingToolbarScreenPos {
  const safeZoom = Math.max(0.05, params.zoom);
  const frameTitleClearanceWorld = params.hasSelectedFrame
    ? FRAME_HEADER_WORLD_CLEARANCE_PX / safeZoom
    : 0;

  const worldTopAnchorY = params.worldBounds.minY - frameTitleClearanceWorld;
  const screenTopY = worldTopAnchorY * safeZoom + params.panY;

  const placement: 'top' | 'bottom' = screenTopY < TOP_FLIP_THRESHOLD_PX ? 'bottom' : 'top';
  const anchorWorldY = placement === 'top' ? worldTopAnchorY : params.worldBounds.maxY;
  const anchorWorldX = params.worldBounds.minX + params.worldBounds.width / 2;

  const rawX = anchorWorldX * safeZoom + params.panX;
  const rawY = anchorWorldY * safeZoom + params.panY;

  const defaultW = params.isMultiSelect ? 480 : 440;
  const estimatedWidth =
    params.measuredWidth && params.measuredWidth > 0 ? params.measuredWidth : defaultW;

  return {
    x: clampHorizontalScreenX(rawX, params.viewportWidth, estimatedWidth),
    y: clampVerticalScreenY(rawY, placement, params.viewportHeight),
    placement,
  };
}

export function computeConnectionToolbarScreenPosition(
  params: ConnectionToolbarPosParams,
): FloatingToolbarScreenPos {
  const safeZoom = Math.max(0.05, params.zoom);
  const rawX = params.anchorWorld.x * safeZoom + params.panX;
  const rawScreenY = params.anchorWorld.y * safeZoom + params.panY;

  const placement: 'top' | 'bottom' = rawScreenY < TOP_FLIP_THRESHOLD_PX ? 'bottom' : 'top';
  const estimatedWidth =
    params.measuredWidth && params.measuredWidth > 0 ? params.measuredWidth : 380;

  return {
    x: clampHorizontalScreenX(rawX, params.viewportWidth, estimatedWidth),
    y: clampVerticalScreenY(rawScreenY, placement, params.viewportHeight),
    placement,
  };
}

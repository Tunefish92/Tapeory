import { DEFAULT_ZOOM, MAX_ZOOM, MIN_ZOOM, PIXELS_PER_MM, ZOOM_STEP } from "./constants";

export const clampZoom = (zoom: number) => Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, zoom));

/** Wider than this, the editor has room to scroll a long label at the usual zoom. */
const NARROW_PX = 640;

/** The zoom to open a label with: the usual one, or on a narrow screen the largest step at which
 * the label's whole width shows. */
export function openingZoom(widthMm: number, availablePx: number): number {
  if (availablePx <= 0 || availablePx > NARROW_PX || widthMm <= 0) return DEFAULT_ZOOM;
  const fitting = Math.floor(availablePx / (widthMm * PIXELS_PER_MM) / ZOOM_STEP) * ZOOM_STEP;
  return clampZoom(Math.min(DEFAULT_ZOOM, fitting));
}

/** Calls `onZoom` with the new zoom while two fingers pinch over `area`. The touches are kept from
 * the canvas below, or the first finger would drag the object it landed on. */
export function listenForPinch(area: HTMLElement, currentZoom: () => number, onZoom: (zoom: number) => void): () => void {
  let start: { distance: number; zoom: number } | null = null;

  const distance = ([a, b]: TouchList | Touch[]) => Math.hypot(a.clientX - b.clientX, a.clientY - b.clientY);

  function onTouchMove(event: TouchEvent) {
    if (event.touches.length !== 2) return;
    event.preventDefault();
    event.stopPropagation();
    start ??= { distance: Math.max(1, distance(event.touches)), zoom: currentZoom() };
    onZoom(clampZoom(Math.round(start.zoom * (distance(event.touches) / start.distance) * 20) / 20));
  }

  function onTouchEnd(event: TouchEvent) {
    if (event.touches.length < 2) start = null;
  }

  area.addEventListener("touchmove", onTouchMove, { passive: false, capture: true });
  area.addEventListener("touchend", onTouchEnd);
  area.addEventListener("touchcancel", onTouchEnd);
  return () => {
    area.removeEventListener("touchmove", onTouchMove, { capture: true });
    area.removeEventListener("touchend", onTouchEnd);
    area.removeEventListener("touchcancel", onTouchEnd);
  };
}

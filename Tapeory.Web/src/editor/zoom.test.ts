import { fireEvent } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { listenForPinch, openingZoom } from "./zoom";

describe("openingZoom", () => {
  it("keeps the usual zoom when the label fits, or the width isn't known", () => {
    expect(openingZoom(62, 900)).toBe(2);
    expect(openingZoom(10, 300)).toBe(2);
    expect(openingZoom(62, 0)).toBe(2);
  });

  it("leaves a long label alone on a wide screen", () => {
    expect(openingZoom(400, 900)).toBe(2);
  });

  it("shows the whole label on a phone, down to the smallest zoom", () => {
    expect(openingZoom(62, 311)).toBe(1.25);
    expect(openingZoom(400, 311)).toBe(0.5);
  });
});

describe("listenForPinch", () => {
  const fingers = (gap: number) => ({ touches: [{ clientX: 0, clientY: 0 }, { clientX: gap, clientY: 0 }] });

  it("zooms with the distance of two fingers, and keeps those touches from the canvas", () => {
    const area = document.createElement("div");
    const canvas = area.appendChild(document.createElement("canvas"));
    const onZoom = vi.fn();
    const onCanvas = vi.fn();
    canvas.addEventListener("touchmove", onCanvas);
    const stop = listenForPinch(area, () => 2, onZoom);

    fireEvent.touchMove(canvas, fingers(100));
    fireEvent.touchMove(canvas, fingers(150));
    expect(onZoom).toHaveBeenLastCalledWith(3);
    fireEvent.touchMove(canvas, fingers(1000));
    expect(onZoom).toHaveBeenLastCalledWith(4);
    expect(onCanvas).not.toHaveBeenCalled();

    // The next pinch starts anew.
    fireEvent.touchEnd(canvas, { touches: [] });
    fireEvent.touchMove(canvas, fingers(300));
    expect(onZoom).toHaveBeenLastCalledWith(2);

    onZoom.mockClear();
    fireEvent.touchMove(canvas, { touches: [{ clientX: 0, clientY: 0 }] });
    expect(onZoom).not.toHaveBeenCalled();
    expect(onCanvas).toHaveBeenCalledTimes(1);
    stop();
  });
});

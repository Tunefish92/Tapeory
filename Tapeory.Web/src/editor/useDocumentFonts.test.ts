import { describe, expect, it } from "vitest";
import type { LabelObject } from "./types";
import { usedFonts } from "./useDocumentFonts";

const text = (id: string, value: string, fontWeight: "normal" | "bold" = "normal") =>
  ({ id, type: "text", text: value, fontFamily: "Roboto", fontWeight }) as unknown as LabelObject;

describe("usedFonts", () => {
  it("collects each font once, with the characters drawn in it", () => {
    expect(usedFonts([text("a", "abba"), text("b", "bc"), text("c", "x", "bold")])).toEqual([
      { family: "Roboto", bold: true, characters: "x" },
      { family: "Roboto", bold: false, characters: "abc" },
    ]);
  });

  it("includes a field's name and sample value, which the editor shows in turn", () => {
    const field = { id: "f", type: "dynamicField", fieldName: "é", defaultValue: "測", fontFamily: "Roboto", fontWeight: "normal" };
    expect(usedFonts([field as unknown as LabelObject])[0].characters).toBe("[]{}é測");
  });
});

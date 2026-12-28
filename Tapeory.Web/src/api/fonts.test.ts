import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cssFontFamily, ensureFontLoaded, ensureSubstitutesLoaded, resetFontCache, textAsPrinted } from "./fonts";

class FakeFontFace {
  unicodeRange: string;
  weight: string;
  constructor(
    public family: string,
    public source: string | ArrayBuffer,
    descriptors: { weight: string; unicodeRange?: string },
  ) {
    this.weight = descriptors.weight;
    this.unicodeRange = descriptors.unicodeRange ?? "U+0-10FFFF";
  }
  load() {
    return Promise.resolve(this);
  }
}

describe("fonts", () => {
  const pageFonts = new Set<FakeFontFace>();
  /** Answers POST /fonts/substitutes. */
  const substitutesMock = vi.fn<(body: { family: string; weight: string; text: string }) => unknown>();

  const answer = (fonts: { id: string; characters: string; bold?: boolean }[], missing = "") =>
    substitutesMock.mockReturnValueOnce({
      ok: true,
      json: () => Promise.resolve({ fonts: fonts.map((font) => ({ bold: false, ...font })), missing }),
    });
  const substituteFonts = () => [...pageFonts].filter((font) => typeof font.source === "string");

  beforeEach(() => {
    resetFontCache();
    pageFonts.clear();
    substitutesMock.mockReset();
    vi.stubGlobal("FontFace", FakeFontFace);
    vi.stubGlobal("fetch", (url: string, init?: { body: string }) => {
      if (init) return Promise.resolve(substitutesMock(JSON.parse(init.body) as { family: string; weight: string; text: string }));
      const weight = url.includes("Regular+Only") || !url.includes("weight=bold") ? "400" : "700";
      return Promise.resolve({
        ok: !url.includes("Uninstalled"),
        status: 404,
        headers: new Headers({ "X-Font-Weight": weight }),
        arrayBuffer: () => Promise.resolve(new ArrayBuffer(1)),
      });
    });
    Object.defineProperty(document, "fonts", { value: pageFonts, configurable: true });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    Reflect.deleteProperty(document, "fonts");
  });

  it("declares a font by the weight of its letters, so the browser thickens a regular one for bold text", async () => {
    await ensureFontLoaded("Roboto", true);
    await ensureFontLoaded("Regular Only", true);

    expect([...pageFonts]).toMatchObject([
      { family: "Roboto", weight: "700" },
      { family: "Regular Only", weight: "400" },
    ]);
  });

  it("adds the server's font for the characters it stands in for", async () => {
    answer([{ id: "abc", characters: "測試" }]);

    expect(cssFontFamily("Roboto", true)).toBe('"Roboto"');
    expect(await ensureSubstitutesLoaded("Roboto", true, "Rack 1: 測試")).toBe(true);

    expect(substitutesMock).toHaveBeenCalledWith({ family: "Roboto", weight: "bold", text: ":測試" });
    expect(substituteFonts()).toMatchObject([
      { weight: "400", unicodeRange: "U+6e2c, U+8a66", source: 'url("/api/fonts/substitutes/abc")' },
    ]);
    expect(cssFontFamily("Roboto", true)).toBe(`"${substituteFonts()[0].family}", "Roboto"`);
    expect(cssFontFamily("Roboto", false)).toBe('"Roboto"');
  });

  it("asks for each character once, and widens the font already loaded", async () => {
    answer([{ id: "abc", characters: "測" }]);
    await ensureSubstitutesLoaded("Roboto", false, "測");
    answer([{ id: "abc", characters: "試" }]);
    await ensureSubstitutesLoaded("Roboto", false, "測試");

    expect(await ensureSubstitutesLoaded("Roboto", false, "試測")).toBe(false);
    expect(substitutesMock).toHaveBeenCalledTimes(2);
    expect(substitutesMock).toHaveBeenLastCalledWith({ family: "Roboto", weight: "normal", text: "試" });
    expect(substituteFonts()).toHaveLength(1);
    expect(substituteFonts()[0].unicodeRange).toBe("U+6e2c, U+8a66");
  });

  it("sends nothing for basic letters and digits", async () => {
    expect(await ensureSubstitutesLoaded("Roboto", false, "Port 12")).toBe(false);
    expect(substitutesMock).not.toHaveBeenCalled();
  });

  it("shows a box for a character no font on the server has", async () => {
    answer([], "😀");
    expect(await ensureSubstitutesLoaded("Roboto", false, "a😀b")).toBe(true);

    expect(textAsPrinted("a😀b", "Roboto", false)).toBe("a□b");
    expect(textAsPrinted("a😀b", "Lato", false)).toBe("a😀b");
  });

  it("drops the selector that asks for a colour emoji", () => {
    expect(textAsPrinted("❤\uFE0F 1", "Roboto", false)).toBe("❤ 1");
  });

  it("takes every character from the server's stand-in for a family it doesn't have", async () => {
    answer([{ id: "abc", characters: " ab" }]);

    expect(await ensureSubstitutesLoaded("Uninstalled", false, "ab")).toBe(true);

    expect(substitutesMock).toHaveBeenCalledWith({ family: "Uninstalled", weight: "normal", text: " ab" });
    expect(cssFontFamily("Uninstalled", false)).toBe(`"${substituteFonts()[0].family}", "Uninstalled"`);
  });

  it("asks again after a failed request", async () => {
    substitutesMock.mockReturnValueOnce({ ok: false, status: 500 });
    expect(await ensureSubstitutesLoaded("Roboto", false, "測")).toBe(false);
    answer([{ id: "abc", characters: "測" }]);
    expect(await ensureSubstitutesLoaded("Roboto", false, "測")).toBe(true);
  });
});

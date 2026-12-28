import { useEffect, useMemo, useState } from "react";
import { ensureFontLoaded, ensureSubstitutesLoaded } from "../api/fonts";
import type { LabelDocument } from "./types";

interface UsedFont {
  family: string;
  bold: boolean;
  /** Every character drawn with it, once. */
  characters: string;
}

/** The fonts of the text objects, each with the characters the editor shows in it. */
export function usedFonts(objects: LabelDocument["objects"]): UsedFont[] {
  const fonts = new Map<string, { family: string; bold: boolean; characters: Set<string> }>();

  for (const object of objects) {
    if ((object.type !== "text" && object.type !== "dynamicField") || !object.fontFamily) continue;

    const bold = object.fontWeight === "bold";
    const key = `${bold ? "bold" : "normal"}|${object.fontFamily}`;
    const font = fonts.get(key) ?? { family: object.fontFamily, bold, characters: new Set<string>() };
    const text = object.type === "text" ? object.text : `{[${object.fieldName}]}${object.defaultValue ?? ""}`;
    for (const character of text) font.characters.add(character);
    fonts.set(key, font);
  }

  return [...fonts.keys()].sort().map((key) => {
    const { family, bold, characters } = fonts.get(key)!;
    return { family, bold, characters: [...characters].sort().join("") };
  });
}

/**
 * Loads every font the document's text uses from the server, with the substitutes for characters
 * a font lacks, and returns a counter that increases whenever one finishes loading, so text can be
 * re-measured with the real font.
 */
export function useDocumentFonts(document: LabelDocument): number {
  const [version, setVersion] = useState(0);
  const used = useMemo(() => usedFonts(document.objects), [document.objects]);
  // As text, so that only a new font or character sets off an effect, not every edit.
  const families = JSON.stringify(used.map(({ family, bold }) => ({ family, bold })));
  const characters = JSON.stringify(used);

  // Loaded fonts stay in the page, so whichever request finishes, the current text may need them:
  // nothing is cancelled when the document changes in the meantime.
  useEffect(() => {
    for (const { family, bold } of JSON.parse(families) as UsedFont[]) {
      void ensureFontLoaded(family, bold).then((ok) => {
        if (ok) setVersion((v) => v + 1);
      });
    }
  }, [families]);

  useEffect(() => {
    for (const font of JSON.parse(characters) as UsedFont[]) {
      void ensureSubstitutesLoaded(font.family, font.bold, font.characters).then((changed) => {
        if (changed) setVersion((v) => v + 1);
      });
    }
  }, [characters]);

  return version;
}

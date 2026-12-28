const API_BASE_URL = import.meta.env.VITE_API_BASE_URL ?? "/api";

let familiesPromise: Promise<string[]> | null = null;

/** Font families installed on the server, i.e. the ones labels can be printed with. Cached. */
export function listFonts(): Promise<string[]> {
  familiesPromise ??= fetch(`${API_BASE_URL}/fonts`)
    .then(async (response) => {
      if (!response.ok) throw new Error(`Font list request failed with status ${response.status}`);
      const body = (await response.json()) as unknown;
      return Array.isArray(body) ? body.filter((item): item is string => typeof item === "string") : [];
    })
    .catch((err: unknown) => {
      familiesPromise = null; // Let the next caller retry.
      throw err;
    });

  return familiesPromise;
}

/** Test hook: forget the cached list. */
export function resetFontCache() {
  familiesPromise = null;
  loaded.clear();
  substitutes.clear();
}

export function fontFileUrl(family: string, bold: boolean): string {
  const params = new URLSearchParams({ family });
  if (bold) params.set("weight", "bold");
  return `${API_BASE_URL}/fonts/file?${params.toString()}`;
}

function fontKey(family: string, bold: boolean): string {
  return `${family}|${bold ? "bold" : "normal"}`;
}

const loaded = new Map<string, Promise<boolean>>();

/**
 * Loads the server's own font file into the page under the same family name, so the editor
 * previews (and measures fitted text) with exactly the font the printed label uses — even when
 * this computer doesn't have it installed. Resolves false if it couldn't be loaded; the browser
 * then falls back to a local font of that name, if any.
 */
export function ensureFontLoaded(family: string, bold: boolean): Promise<boolean> {
  if (!family || typeof FontFace === "undefined" || typeof document === "undefined" || !document.fonts) {
    return Promise.resolve(false);
  }

  const key = fontKey(family, bold);
  let promise = loaded.get(key);

  if (!promise) {
    promise = fetch(fontFileUrl(family, bold))
      .then(async (response) => {
        if (!response.ok) throw new Error(`Font request failed with status ${response.status}`);
        // A family without bold letters answers with its regular ones. Declared as such, the
        // browser thickens them for bold text, like the renderer.
        const weight = response.headers.get("X-Font-Weight") ?? (bold ? "700" : "400");
        document.fonts.add(await new FontFace(family, await response.arrayBuffer(), { weight }).load());
        return true;
      })
      .catch(() => false);
    loaded.set(key, promise);
  }

  return promise;
}

interface Substitutes {
  /** Characters the server has been asked about. */
  asked: Set<string>;
  /** Those no font on the server has. */
  missing: Set<string>;
  /** The fonts standing in for characters the family lacks, by their id on the server. */
  faces: Map<string, { face: FontFace; characters: Set<string> }>;
}

const substitutes = new Map<string, Substitutes>();
let substituteCount = 0;

function unicodeRange(characters: Iterable<string>): string {
  return [...characters].map((character) => `U+${character.codePointAt(0)!.toString(16)}`).join(", ");
}

/**
 * Loads the fonts the server prints characters with that the family lacks, which are all of them
 * if the family isn't installed on the server. Left alone, the
 * browser would take such characters from whatever fonts this computer has, and the editor would
 * show something else than what prints. Each font is limited to the characters the server uses it
 * for, and {@link cssFontFamily} names them all.
 * Resolves true if that changes how the text looks.
 */
export async function ensureSubstitutesLoaded(family: string, bold: boolean, text: string): Promise<boolean> {
  if (!family || typeof FontFace === "undefined" || typeof document === "undefined" || !document.fonts) {
    return false;
  }

  const key = fontKey(family, bold);
  let known = substitutes.get(key);

  if (!known) {
    known = { asked: new Set(), missing: new Set(), faces: new Map() };
    substitutes.set(key, known);
  }

  const { asked, missing, faces } = known;
  // The server only offers fonts that have the basic letters and digits. For a family it doesn't
  // have, even those come from another font.
  const installed = await ensureFontLoaded(family, bold);
  const basic = installed ? /[A-Za-z0-9\s]/ : /[\r\n]/;
  // Browsers take the height of a line from the font that has the space.
  const characters = [...new Set(installed ? text : ` ${text}`)].filter((character) => !basic.test(character) && !asked.has(character));

  if (characters.length === 0) return false;

  characters.forEach((character) => asked.add(character));

  try {
    const response = await fetch(`${API_BASE_URL}/fonts/substitutes`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ family, weight: bold ? "bold" : "normal", text: characters.join("") }),
    });
    if (!response.ok) throw new Error(`Substitute font request failed with status ${response.status}`);
    const body = (await response.json()) as { fonts: { id: string; characters: string; bold: boolean }[]; missing: string };

    for (const character of body.missing) missing.add(character);

    await Promise.all(
      body.fonts.map(async (font) => {
        const existing = faces.get(font.id);

        if (existing) {
          // Changing the range of a font in use doesn't redraw text everywhere; adding it does.
          document.fonts.delete(existing.face);
          for (const character of font.characters) existing.characters.add(character);
          existing.face.unicodeRange = unicodeRange(existing.characters);
          await existing.face.load();
          document.fonts.add(existing.face);
          return;
        }

        const own = new Set(font.characters);
        // A name of its own: under the family's, the browser would leave out a font whose weight
        // differs from the family's.
        const face = new FontFace(`substitute-${++substituteCount}`, `url("${API_BASE_URL}/fonts/substitutes/${encodeURIComponent(font.id)}")`, {
          weight: font.bold ? "700" : "400",
          unicodeRange: unicodeRange(own),
        });
        faces.set(font.id, { face, characters: own });
        try {
          document.fonts.add(await face.load());
        } catch (err) {
          faces.delete(font.id);
          throw err;
        }
      }),
    );

    return body.fonts.length > 0 || body.missing.length > 0;
  } catch {
    characters.forEach((character) => asked.delete(character)); // Let the next change retry.
    return false;
  }
}

/** The family for CSS and canvas, followed by the fonts for the characters it lacks. */
export function cssFontFamily(family: string, bold: boolean): string {
  const own = `"${family.replace(/"/g, "")}"`;
  const faces = [...(substitutes.get(fontKey(family, bold))?.faces.values() ?? [])].map(({ face }) => `"${face.family.replace(/"/g, "")}"`);
  // First, because this computer may have a family of that name that the server doesn't.
  return [...faces, own].join(", ");
}

/**
 * The text as the server draws it: with a box for every character none of its fonts has, and
 * without the invisible selector that asks for a colour emoji, which would make the browser switch
 * to an emoji font of this computer.
 */
export function textAsPrinted(text: string, family: string, bold: boolean): string {
  const missing = substitutes.get(fontKey(family, bold))?.missing;
  const plain = text.replaceAll("\uFE0F", "");
  return missing?.size ? [...plain].map((character) => (missing.has(character) ? "\u25A1" : character)).join("") : plain;
}

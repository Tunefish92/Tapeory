import { existsSync, readFileSync } from "node:fs";
import { fileURLToPath, URL } from "node:url";

/** Every released version's section of CHANGELOG.md, newest first, for the "what's new" dialog
 * after an update. Empty when the changelog isn't there. */
export function releaseNotes(): { version: string; date: string; notes: string }[] {
  const path = fileURLToPath(new URL("../CHANGELOG.md", import.meta.url));
  if (!existsSync(path)) return [];

  const changelog = readFileSync(path, "utf-8").replace(/\r\n/g, "\n");
  const sections = [];
  for (const part of changelog.split(/^## /m).slice(1)) {
    const heading = /^\[([^\]]+)\](?: - (\S+))?/.exec(part);
    if (!heading || heading[1] === "Unreleased") continue;

    // The section ends at the next heading, or at the link list after the last one.
    const body = part.slice(part.indexOf("\n") + 1).split(/^\[Unreleased\]:/m)[0];
    sections.push({ version: heading[1], date: heading[2] ?? "", notes: body.trim() });
  }
  return sections;
}

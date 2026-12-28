// Builds the web app into dist/ with the esbuild program on the PATH instead of Vite, for Linux
// distribution packages: it needs only the runtime dependencies (`npm ci --omit=dev`), none of which
// carry prebuilt native code. Doesn't type-check; `npm run build` does. Needs Node.js 23.6 or newer.
//
//   node build-esbuild.ts
import { execFileSync } from "node:child_process";
import { cpSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { basename } from "node:path";
import { releaseNotes } from "./releaseNotes.ts";

process.chdir(import.meta.dirname);

const { version } = JSON.parse(readFileSync("package.json", "utf-8")) as { version: string };
const env = { VITE_API_BASE_URL: process.env.VITE_API_BASE_URL };

rmSync("dist", { recursive: true, force: true });
cpSync("public", "dist", { recursive: true });

execFileSync(
  "esbuild",
  [
    "src/main.tsx",
    "--bundle",
    "--minify",
    "--format=esm",
    "--target=es2022",
    "--jsx=automatic",
    "--outdir=dist/assets",
    "--entry-names=index-[hash]",
    "--metafile=dist/meta.json",
    `--define:import.meta.env=${JSON.stringify(env)}`,
    '--define:process.env.NODE_ENV="production"',
    `--define:__APP_VERSION__=${JSON.stringify(version)}`,
    `--define:__RELEASE_NOTES__=${JSON.stringify(releaseNotes())}`,
  ],
  { stdio: "inherit" },
);

const outputs = Object.keys((JSON.parse(readFileSync("dist/meta.json", "utf-8")) as { outputs: object }).outputs);
const asset = (extension: string) => `/assets/${basename(outputs.find((path) => path.endsWith(extension))!)}`;

const html = readFileSync("index.html", "utf-8")
  .replace(/\s*<script type="module" src="\/src\/main\.tsx"><\/script>/, "")
  .replace(
    "</head>",
    `  <script type="module" src="${asset(".js")}"></script>\n    <link rel="stylesheet" href="${asset(".css")}" />\n  </head>`,
  );
writeFileSync("dist/index.html", html);
rmSync("dist/meta.json");

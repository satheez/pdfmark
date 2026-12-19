// Checks the files both apps share (shared/) against each other and against the engine: every
// string in English is in Tamil with the same {placeholders}, every tool has a name, and every error
// the engine can report has a sentence.
// Run: node scripts/check-shared.mjs
import { readFileSync, readdirSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("..", import.meta.url));
const read = (p) => JSON.parse(readFileSync(join(root, p), "utf8"));
let failures = 0;
const fail = (msg) => { console.error("✗ " + msg); failures++; };

// Strings
const en = read("shared/strings/en.json");
for (const file of readdirSync(join(root, "shared/strings"))) {
  if (file === "en.json") continue;
  const other = read(`shared/strings/${file}`);
  for (const key of Object.keys(en)) {
    if (!(key in other)) { fail(`${file} is missing "${key}"`); continue; }
    const want = new Set(en[key].match(/\{\w+\}/g) ?? []);
    const got = new Set(other[key].match(/\{\w+\}/g) ?? []);
    if ([...want].some((p) => !got.has(p)) || [...got].some((p) => !want.has(p))) fail(`${file} "${key}" has other {placeholders}`);
    if (!other[key].trim()) fail(`${file} "${key}" is empty`);
  }
  for (const key of Object.keys(other)) if (!(key in en)) fail(`${file} has "${key}", which English doesn't`);
}

// Every tool has a title and a line about it.
const tools = read("shared/tools.json");
for (const t of tools.tools) {
  for (const k of ["title", "about"]) if (!(`tool.${t.id}.${k}` in en)) fail(`tool "${t.id}" has no tool.${t.id}.${k} string`);
}

// Every error code in the engine has a sentence.
const src = readdirSync(join(root, "core/src")).map((f) => readFileSync(join(root, "core/src", f), "utf8")).join("\n");
const errors = new Set([...src.matchAll(/Self::new\("(\w+)"/g), ...src.matchAll(/Error::new\("(\w+)"/g)].map((m) => m[1]));
for (const m of src.matchAll(/pub fn \w+\(d: impl Into<String>\) -> Self \{\s*Self::new\("(\w+)"/g)) errors.add(m[1]);
for (const e of errors) if (!(`error.${e}` in en)) fail(`engine error "${e}" has no error.${e} string`);
if (errors.size < 10) fail(`found only ${errors.size} errors in the engine; the patterns may be out of date`);

// Test cases parse and are not empty.
const naming = read("shared/tests/naming.json");
if (!naming.cases.length) fail("shared/tests/naming.json has no cases");
const formatting = read("shared/tests/formatting.json");
if (!formatting.bytes.length || !formatting.percent.length) fail("shared/tests/formatting.json has no cases");

// The apps call the engine through these functions.
const header = readFileSync(join(root, "core/include/pdfmark.h"), "utf8");
for (const fn of ["pdfmark_version", "pdfmark_run", "pdfmark_free"]) {
  if (!header.includes(fn + "(")) fail(`pdfmark.h has no ${fn}`);
  if (!src.includes(`fn ${fn}(`)) fail(`the engine has no ${fn}`);
}

if (failures) { console.error(`\n${failures} problem(s).`); process.exit(1); }
console.log(`✓ ${Object.keys(en).length} strings in every language, ${tools.tools.length} tools, ${errors.size} errors covered, ${naming.cases.length} naming and ${formatting.bytes.length + formatting.percent.length} formatting cases`);

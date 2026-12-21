import fs from "node:fs";
const EMOJI = /\p{Extended_Pictographic}/gu;
const clean = (s) => s.replace(EMOJI, "").replace(/[ \t]{2,}/g, " ");
for (const file of process.argv.slice(2)) {
  const raw = fs.readFileSync(file, "utf8").replace(/^\uFEFF/, "");
  const json = JSON.parse(raw);
  let changed = 0, emptied = 0;
  for (const key of ["main", "main_dev", "renderer", "renderer_dev"]) {
    if (!Array.isArray(json[key])) continue;
    for (const rule of json[key]) {
      if (!Array.isArray(rule) || rule.length !== 2) continue;
      const before = rule[1];
      const after = clean(before);
      if (after !== before) { rule[1] = after; changed++; }
      if (!after) emptied++;
    }
  }
  fs.writeFileSync(file, JSON.stringify(json, null, 1) + "\n", "utf8");
  console.log(file, "清理替换串", changed, "条，被清空", emptied, "条");
}

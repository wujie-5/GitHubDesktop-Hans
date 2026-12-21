#!/usr/bin/env node
/**
 * GitHub Desktop 汉化规则应用器（自研引擎，基础规则数据来自 cngege/GitHubDesktop2Chinese, Apache-2.0）
 *
 * 用法:
 *   node apply-rules.mjs --app-dir <原始资源目录> --out-dir <输出目录>
 *        [--json <基础规则>] [--extra <补充规则>] [--report <报告 json>]
 *        [--only main|renderer] [--keep-emoji] [--no-normalize]
 *
 * 行为:
 *   - 读取 --app-dir 下的 main.js / renderer.js，按规则表做正则替换后写到 --out-dir（可就地覆盖）
 *   - 先把 4.x 产物里的 \u2026 之类排版字符转义反解成字面字符，否则带省略号的规则全部落空
 *   - 统计每条规则命中次数，未命中规则写入报告（用于评估新版本覆盖率、指导补充规则）
 *   - 默认剥掉译文里的表情符号（基础规则作者加的装饰字符）
 */
import fs from 'node:fs';
import path from 'node:path';

function parseArgs(argv) {
  const out = { keepEmoji: false, only: null, normalize: true };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === '--app-dir') out.appDir = argv[++i];
    else if (a === '--out-dir') out.outDir = argv[++i];
    else if (a === '--json') out.json = argv[++i];
    else if (a === '--extra') out.extra = argv[++i];
    else if (a === '--report') out.report = argv[++i];
    else if (a === '--only') out.only = argv[++i];
    else if (a === '--keep-emoji') out.keepEmoji = true;
    else if (a === '--no-normalize') out.normalize = false;
    else if (a === '--help' || a === '-h') out.help = true;
    else throw new Error(`未知参数: ${a}`);
  }
  return out;
}

const EMOJI_RE = /\p{Extended_Pictographic}/gu;
const stripEmoji = (s) => s.replace(EMOJI_RE, '').replace(/[ \t]{2,}/g, ' ');

/**
 * 4.x 打包产物把排版字符写成 \uXXXX 转义（如 \u2026 表示 …），
 * 而规则表用的是字面字符，直接匹配会全部落空。
 * 只反解「绝不会是字符串定界符」的排版字符，保证语法安全。
 */
const TYPOGRAPHIC_ESCAPES = /\\u(2026|2018|2019|201c|201d|2014|2013|2022|00b7|00a0)/g;
const decodeTypographicEscapes = (text) =>
  text.replace(TYPOGRAPHIC_ESCAPES, (_, hex) => String.fromCharCode(parseInt(hex, 16)));

const SECTIONS = ['main', 'main_dev', 'renderer', 'renderer_dev'];
const TARGETS = {
  'main.js': ['main', 'main_dev'],
  'renderer.js': ['renderer', 'renderer_dev'],
};

function main() {
  const args = parseArgs(process.argv.slice(2));
  if (args.help || !args.appDir) {
    console.log('用法: node apply-rules.mjs --app-dir <原始资源目录> --out-dir <输出目录> [--json 规则] [--extra 补充规则] [--report 报告] [--only main|renderer] [--keep-emoji] [--no-normalize]');
    return args.help ? 0 : 1;
  }
  const jsonPath = args.json ?? path.join(process.cwd(), 'localization.json');
  const rules = JSON.parse(fs.readFileSync(jsonPath, 'utf8').replace(/^\uFEFF/, ''));

  if (args.extra && fs.existsSync(args.extra)) {
    const extra = JSON.parse(fs.readFileSync(args.extra, 'utf8').replace(/^\uFEFF/, ''));
    for (const key of SECTIONS) {
      if (Array.isArray(extra[key]) && extra[key].length > 0) {
        rules[key] = [...(rules[key] ?? []), ...extra[key]];
      }
    }
    console.log(`[extra] 补充规则: ${SECTIONS.map((k) => `${k}+${extra[k]?.length ?? 0}`).join(', ')}`);
  }

  const outDir = args.outDir ?? args.appDir;
  fs.mkdirSync(outDir, { recursive: true });

  const report = {
    ruleVersion: rules.version,
    source: jsonPath,
    extra: args.extra ?? null,
    appDir: args.appDir,
    outDir,
    generatedAt: new Date().toISOString(),
    files: {},
    totalReplacements: 0,
  };

  for (const [file, sections] of Object.entries(TARGETS)) {
    if (args.only === 'main' && file !== 'main.js') continue;
    if (args.only === 'renderer' && file !== 'renderer.js') continue;
    const srcPath = path.join(args.appDir, file);
    if (!fs.existsSync(srcPath)) {
      console.warn(`[skip] 找不到 ${srcPath}`);
      continue;
    }

    let text = fs.readFileSync(srcPath, 'utf8');
    const beforeNormalize = text.length;
    if (args.normalize) text = decodeTypographicEscapes(text);
    const decoded = beforeNormalize - text.length;

    const hits = [];
    const misses = [];
    const invalid = [];

    for (const section of sections) {
      for (const rule of rules[section] ?? []) {
        if (!Array.isArray(rule) || rule.length !== 2) continue;
        const [search, replacement] = rule;
        if (!search || !replacement) continue;
        let re;
        try {
          re = new RegExp(search, 'g');
        } catch (e) {
          invalid.push({ section, search, error: String(e.message) });
          continue;
        }
        const count = (text.match(re) ?? []).length;
        if (count > 0) {
          const repl = args.keepEmoji ? replacement : stripEmoji(replacement);
          text = text.replace(re, repl);
          hits.push({ section, search, replacement: repl, count });
          report.totalReplacements += count;
        } else {
          misses.push({ section, search, replacement });
        }
      }
    }

    fs.writeFileSync(path.join(outDir, file), text, 'utf8');
    report.files[file] = {
      decodedEscapes: decoded,
      originalLength: beforeNormalize,
      patchedLength: text.length,
      hitRules: hits.length,
      missRules: misses.length,
      invalidRules: invalid.length,
      replacements: hits.reduce((s, h) => s + h.count, 0),
      misses,
      invalid,
    };

    const total = hits.length + misses.length;
    console.log(
      `[${file}] 命中 ${hits.length}/${total} 条规则（${((hits.length / total) * 100).toFixed(1)}%），` +
        `替换 ${report.files[file].replacements} 处，反解转义 ${decoded} 处，输出 ${text.length - beforeNormalize >= 0 ? '+' : ''}${text.length - beforeNormalize} 字符`
    );
  }

  if (args.report) {
    fs.mkdirSync(path.dirname(args.report), { recursive: true });
    fs.writeFileSync(args.report, JSON.stringify(report, null, 2), 'utf8');
    console.log(`报告: ${args.report}`);
  }
  return 0;
}

process.exitCode = main();
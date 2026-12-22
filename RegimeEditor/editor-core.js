// 编辑器的文件读写逻辑(纯 Node，不依赖 Electron，方便单独测试)
const fs = require("node:fs/promises");
const path = require("node:path");
const syncFs = require("node:fs");
const crypto = require("node:crypto");

// ---------- 文化 / 通用文件 ----------

function culturesRoot(modRoot) {
  return path.join(modRoot, "Locales", "Cultures");
}

// 只允许读写模组目录里面的文件
function inModRoot(modRoot, relPath) {
  const target = path.resolve(modRoot, String(relPath || "."));
  const rel = path.relative(modRoot, target);
  if (rel.startsWith("..") || path.isAbsolute(rel)) throw new Error(`路径不在模组目录内：${relPath}`);
  return target;
}

function parseJsonLoose(text) {
  return JSON.parse(stripJsonCommentsSafe(text));
}

// 去注释时跳过字符串，避免把 "http://" 之类当成注释
function stripJsonCommentsSafe(text) {
  let out = "";
  let i = 0;
  const s = String(text || "").replace(/^﻿/, "");
  while (i < s.length) {
    const c = s[i];
    if (c === '"') {
      let j = i + 1;
      while (j < s.length && s[j] !== '"') j += s[j] === "\\" ? 2 : 1;
      out += s.slice(i, j + 1);
      i = j + 1;
    } else if (s.startsWith("//", i)) {
      const end = s.indexOf("\n", i);
      i = end < 0 ? s.length : end;
    } else if (s.startsWith("/*", i)) {
      const end = s.indexOf("*/", i + 2);
      i = end < 0 ? s.length : end + 2;
    } else {
      out += c;
      i++;
    }
  }
  return out.replace(/,(\s*[}\]])/g, "$1");
}

async function listCultures(modRoot) {
  const root = culturesRoot(modRoot);
  if (!syncFs.existsSync(root)) return [];
  const dirs = (await fs.readdir(root, { withFileTypes: true }))
    .filter(e => e.isDirectory() && e.name.startsWith("Culture_"))
    .map(e => e.name)
    .sort();
  const result = [];
  for (const folder of dirs) {
    const name = folder.slice("Culture_".length);
    const dir = path.join(root, folder);
    const file = path.join(dir, "CultureRule.jsonc");
    let text = "";
    let data = null;
    let error = null;
    if (syncFs.existsSync(file)) {
      text = (await fs.readFile(file, "utf8")).replace(/^﻿/, "");
      try { data = parseJsonLoose(text); } catch (e) { error = e.message; }
    }
    const csvs = (await fs.readdir(dir)).filter(f => f.toLowerCase().endsWith(".csv")).sort();
    result.push({
      name,
      folder,
      rel: path.relative(modRoot, dir).replace(/\\/g, "/"),
      file,
      text,
      data,
      error,
      csvs
    });
  }
  return result;
}

// 把 "regime": "xxx" 改成新值；没有就插到 "setting": { 后面
function setRegimeInRuleText(text, regime) {
  const re = /("regime"\s*:\s*)"[^"]*"/;
  if (re.test(text)) return text.replace(re, `$1${JSON.stringify(regime)}`);
  return text.replace(/("setting"\s*:\s*\{)/, `$1\n        "regime": ${JSON.stringify(regime)},`);
}

// 空白文化的最小规则：只写和代码默认不同的项；五类起名都要有(游戏起名时直接读，缺一类会出错)。
// regime 写 Feudalism(写空串整个文化读不进去，不写默认律令制)
function blankCultureRule(safe) {
  const naming = (groups, rule) => ({ groups, rule });
  return {
    name: safe, color: "#888888", translate_cz: safe,
    setting: {
      regime: "Feudalism", traits: ["patriarchy"],
      City: naming({ group_1: "CityNames1" }, ["group_1"]),
      Kingdom: naming({ group_1: "CountryNames" }, ["group_1"]),
      Clan: naming({ group_1: "ClanNames" }, ["group_1"]),
      Family: naming({ group_1: "FamilyNames" }, ["group_1"]),
      Unit: naming({ group_1: "UnitNamesMale1", group_2: "UnitNamesFemale1" }, ["group_1", "sex_male", "group_2", "sex_female"])
    }
  };
}

// 新建文化：从已有文化复制规则，可选连同词库 CSV 一起复制(文件名前缀、key 前缀替换成新文化)。
//   ruleText：编辑器已经改好的 CultureRule.jsonc 原文(保留模板的注释)，name 必须是新文化 id；不给就按旧办法生成。
//   csvFiles：只复制这些词库文件(模板文件夹里的文件名)；不给就全部复制。
async function createCulture(modRoot, { name, copyFrom, copyCsv, csvFiles, ruleText, translate_cz, translate_en, translate_ch }) {
  const safe = String(name || "").trim();
  if (!/^[A-Za-z][A-Za-z0-9]*$/.test(safe)) throw new Error("文化名只能用英文字母和数字，并以字母开头，比如 Korea。");
  const src = String(copyFrom || "").trim();
  if (src && !/^[A-Za-z][A-Za-z0-9]*$/.test(src)) throw new Error(`模板文化名不对：${src}`);
  const root = culturesRoot(modRoot);
  const dir = path.join(root, `Culture_${safe}`);
  if (syncFs.existsSync(dir)) throw new Error(`文化 ${safe} 已存在。`);
  let text = null;
  if (ruleText !== undefined && ruleText !== null) {
    let parsed;
    try { parsed = parseJsonLoose(ruleText); } catch (e) { throw new Error(`新文化的规则格式有误：${e.message}`); }
    if (!parsed || parsed.name !== safe) throw new Error(`新文化规则里的 name 应该是 ${safe}。`);
    text = String(ruleText);
  }
  await fs.mkdir(dir, { recursive: true });
  try {
    let rule = blankCultureRule(safe);
    if (src) {
      const srcDir = path.join(root, `Culture_${src}`);
      const srcFile = path.join(srcDir, "CultureRule.jsonc");
      if (text === null && syncFs.existsSync(srcFile)) {
        rule = parseJsonLoose(await fs.readFile(srcFile, "utf8"));
        rule.name = safe;
        delete rule.species; // 物种只能属于一个文化，不跟着模板走
      }
      if (copyCsv && syncFs.existsSync(srcDir)) {
        const only = Array.isArray(csvFiles) ? new Set(csvFiles) : null;
        const lowerSrc = src.toLowerCase();
        const lowerNew = safe.toLowerCase();
        for (const file of await fs.readdir(srcDir)) {
          if (!file.toLowerCase().endsWith(".csv") || (only && !only.has(file))) continue;
          const csv = await fs.readFile(path.join(srcDir, file), "utf8");
          const newFile = file.startsWith(src) ? safe + file.slice(src.length) : file;
          const nl = csv.includes("\r\n") ? "\r\n" : "\n";
          // key 列里的文化名换成新文化，避免和原文化的本地化 key 撞车；换行符照原文件
          const lines = csv.split(/\r?\n/).map((line, index) => {
            if (index === 0 || !line) return line;
            const comma = line.indexOf(",");
            if (comma < 0) return line;
            const key = line.slice(0, comma)
              .split(lowerSrc).join(lowerNew)
              .split(src).join(safe);
            return key + line.slice(comma);
          });
          await fs.writeFile(path.join(dir, newFile), lines.join(nl), "utf8");
        }
      }
    }
    if (text === null) {
      if (translate_cz) rule.translate_cz = translate_cz;
      if (translate_en) rule.translate_en = translate_en; else delete rule.translate_en;
      if (translate_ch) rule.translate_ch = translate_ch; else delete rule.translate_ch;
      text = JSON.stringify(rule, null, 4) + "\n";
    }
    const file = path.join(dir, "CultureRule.jsonc");
    await fs.writeFile(file, text, "utf8");
    return { name: safe, file };
  } catch (e) {
    await fs.rm(dir, { recursive: true, force: true }).catch(() => {});
    throw e;
  }
}

// ---------- 本地化 ----------
// Locales/{cz,en,ch,es,ko}.json 是扁平的 "key": "value"。简繁英三份按行改，保持原来的排版；
// 西语、韩语两份是 Tools/LocaleSync/locale_sync.py 照原文顺序生成的，整份读出再按同样格式(两格缩进)写回

const LOCALE_LANGS = ["cz", "en", "ch", "es", "ko"];
// 西语照英文、韩语照简体翻：写进新译文时把原文摘要记进 Tools/LocaleSync/<语言>.source.json(同 locale_sync.py stamp)；
// 译文没改、原文改了的不记，locale_sync check 照样报"原文改过"。译文写空字符串 = 删掉这条，游戏里退回英文
const TRANSLATED_LANGS = { es: "en", ko: "cz" };

function localeDigest(text) {
  return crypto.createHash("sha1").update(String(text), "utf8").digest("hex").slice(0, 12);
}

async function readJsonFile(file) {
  try { return parseJsonLoose(await fs.readFile(file, "utf8")); } catch { return null; }
}

// 照 locale_sync.py 的 save：两格缩进、不转义非 ASCII、结尾换行；原文件是 CRLF 的照旧用 CRLF
async function writeJsonFile(file, data) {
  let nl = "\n";
  try { if ((await fs.readFile(file, "utf8")).includes("\r\n")) nl = "\r\n"; } catch { /* 新文件 */ }
  const text = JSON.stringify(data, null, 2) + "\n";
  await fs.writeFile(file, nl === "\n" ? text : text.replace(/\n/g, "\r\n"), "utf8");
}

async function readLocales(modRoot, keys) {
  const result = {};
  for (const lang of LOCALE_LANGS) {
    const file = path.join(modRoot, "Locales", `${lang}.json`);
    let data = {};
    try { data = parseJsonLoose(await fs.readFile(file, "utf8")); } catch { data = {}; }
    for (const key of keys) {
      result[key] = result[key] || {};
      result[key][lang] = typeof data[key] === "string" ? data[key] : "";
    }
  }
  return result;
}

// entries: { key: { cz, en, ch, es, ko } }；值为 undefined 的语言不动
async function writeLocales(modRoot, entries) {
  await writeTranslatedLocales(modRoot, entries);
  for (const lang of LOCALE_LANGS) {
    if (TRANSLATED_LANGS[lang]) continue;
    const file = path.join(modRoot, "Locales", `${lang}.json`);
    let text = (await fs.readFile(file, "utf8")).replace(/^﻿/, "");
    const nl = text.includes("\r\n") ? "\r\n" : "\n";
    const appended = [];
    for (const [key, values] of Object.entries(entries)) {
      const value = values?.[lang];
      if (value === undefined || value === null) continue;
      const escapedKey = key.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
      const re = new RegExp(`("${escapedKey}"\\s*:\\s*)"(?:[^"\\\\]|\\\\.)*"`);
      const encoded = JSON.stringify(String(value));
      if (re.test(text)) text = text.replace(re, (_m, head) => head + encoded);
      else appended.push(`  ${JSON.stringify(key)}: ${encoded}`);
    }
    if (appended.length) {
      const end = text.lastIndexOf("}");
      let head = text.slice(0, end).replace(/\s*$/, "");
      if (!head.endsWith("{")) head += ",";
      text = head + nl + appended.join("," + nl) + nl + text.slice(end);
    }
    JSON.parse(text); // 写坏了就别写
    await fs.writeFile(file, text, "utf8");
  }
  return { ok: true };
}

// 西语、韩语：先按这次写入后的原文(没传的取文件里现有的)算摘要，再改译文和原文记录
async function writeTranslatedLocales(modRoot, entries) {
  for (const [lang, sourceLang] of Object.entries(TRANSLATED_LANGS)) {
    const keys = Object.keys(entries).filter(key => typeof entries[key]?.[lang] === "string");
    if (!keys.length) continue;
    const file = path.join(modRoot, "Locales", `${lang}.json`);
    const sourceFile = path.join(modRoot, "Tools", "LocaleSync", `${lang}.source.json`);
    const data = (await readJsonFile(file)) || {};
    const original = (await readJsonFile(path.join(modRoot, "Locales", `${sourceLang}.json`))) || {};
    const stamps = await readJsonFile(sourceFile);
    let stamped = false, changed = false;
    for (const key of keys) {
      const value = entries[key][lang];
      const given = entries[key]?.[sourceLang];
      const sourceText = typeof given === "string" ? given : typeof original[key] === "string" ? original[key] : "";
      if (!value) {
        if (key in data) { delete data[key]; changed = true; }
        if (stamps && key in stamps) { delete stamps[key]; stamped = true; }
        continue;
      }
      if (data[key] === value) continue;
      data[key] = value;
      changed = true;
      if (stamps) { stamps[key] = localeDigest(sourceText); stamped = true; }
    }
    if (changed) await writeJsonFile(file, data);
    if (stamped) await writeJsonFile(sourceFile, stamps);
  }
}


module.exports = {
  culturesRoot, inModRoot, parseJsonLoose, stripJsonCommentsSafe, listCultures,
  setRegimeInRuleText, createCulture, readLocales, writeLocales, localeDigest
};

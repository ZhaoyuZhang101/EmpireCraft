const { app, BrowserWindow, ipcMain, shell, dialog } = require("electron");
const fs = require("node:fs/promises");
const path = require("node:path");
const syncFs = require("node:fs");
const {
  culturesRoot, inModRoot, listCultures, setRegimeInRuleText, createCulture, readLocales, writeLocales
} = require("./editor-core");
const { syncEnums } = require("./regime-enum-sync");
const scenarioCore = require("./scenario-core");
const coreLauncher = require("./core-launcher");
const updater = require("./updater");

// 剧本编辑器：自定剧本文件夹(默认同游戏，mods_config/EmpireCraft/scenarios；另选过的记在单独一份设置里)
function scenarioSettingsPath() {
  return path.join(app.getPath("userData"), "scenario-editor-settings.json");
}

function savedScenarioDir() {
  try {
    const data = JSON.parse(syncFs.readFileSync(scenarioSettingsPath(), "utf8"));
    return typeof data.scenarioDir === "string" ? data.scenarioDir : "";
  } catch {
    return "";
  }
}

function stripJsonComments(text) {
  return text
    .replace(/^\uFEFF/, "")
    .replace(/\/\/.*$/gm, "")
    .replace(/,\s*([}\]])/g, "$1");
}

function hasRegimeSystem(dir) {
  return dir && syncFs.existsSync(path.join(dir, "Scripts", "Regimes", "RegimeSystem.cs"));
}

// 只有数据、没有源码的目录也能当模组目录用(用户 2026-11-28 "目前已经有的我希望都能和我的政体编辑器兼容"
// "毕竟是直接从核心移植过来的")：独立游戏的 Assets/EmpireCraft/Data 与模组同样的布局(Scripts/Regimes/Configs、
// Locales、ClaimRules.json…)，选它就直接改独立游戏读的那份。要动代码的(同步代码枚举)在这种目录里用不了，同编辑器自带数据
function isDataRoot(dir) {
  return dir && syncFs.existsSync(path.join(dir, "Scripts", "Regimes", "Configs"));
}

function isUsableRoot(dir) {
  return hasRegimeSystem(dir) || isDataRoot(dir);
}

function climbToModRoot(startDir) {
  if (!startDir) return null;
  let current = path.resolve(startDir);
  while (true) {
    if (hasRegimeSystem(current)) return current;
    const parent = path.dirname(current);
    if (parent === current) return null;
    current = parent;
  }
}

function resolveModRoot() {
  const saved = getSavedModRoot();
  if (saved && isUsableRoot(saved)) return saved;
  const candidates = [
    process.cwd(),
    __dirname,
    path.join(__dirname, ".."),
    path.dirname(app.getPath("exe")),
    path.join(path.dirname(app.getPath("exe")), ".."),
    path.join(path.dirname(app.getPath("exe")), "..", "..")
  ];
  for (const candidate of candidates) {
    const found = climbToModRoot(candidate);
    if (found) return found;
  }
  // 没装游戏、没有模组的电脑(用户 2026-11-16 "如果我没安装游戏政体编辑器怎么办")：打包好的编辑器自带一份模组数据
  // (就是核心读的那份，见 core-launcher.js 的 packagedData)，拿它当模组目录——在这里改的政体、文化、剧本，核心开局直接用。
  // 里头只有配置和数据、没有源码：「同步代码枚举」这类要动代码的用不了
  const own = ownDataRoot();
  if (own) return own;
  throw new Error("未找到模组根目录，请把 RegimeEditor 放在 EmpireCraft 模组根目录下运行。");
}

let cachedOwnData;
function ownDataRoot() {
  if (cachedOwnData === undefined) {
    const dir = coreLauncher.ownData();
    cachedOwnData = dir && syncFs.existsSync(path.join(dir, "mod.json")) &&
      syncFs.existsSync(path.join(dir, "Scripts", "Regimes", "Configs")) ? dir : null;
  }
  return cachedOwnData;
}

function getSettingsPath() {
  return path.join(app.getPath("userData"), "regime-editor-settings.json");
}

function getSavedModRoot() {
  try {
    const raw = syncFs.readFileSync(getSettingsPath(), "utf8");
    const data = JSON.parse(raw);
    return typeof data.modRoot === "string" ? data.modRoot : null;
  } catch {
    return null;
  }
}

async function saveModRoot(modRoot) {
  await fs.mkdir(path.dirname(getSettingsPath()), { recursive: true });
  await fs.writeFile(getSettingsPath(), JSON.stringify({ modRoot }, null, 2), "utf8");
}

async function chooseModRoot() {
  const result = await dialog.showOpenDialog({
    title: "选择 EmpireCraft 模组根目录或独立游戏数据目录",
    properties: ["openDirectory"]
  });
  if (result.canceled || !result.filePaths?.[0]) {
    return { canceled: true };
  }

  const modRoot = result.filePaths[0];
  if (!isUsableRoot(modRoot)) {
    throw new Error("所选目录既不是 EmpireCraft 模组根目录(缺少 Scripts/Regimes/RegimeSystem.cs)，也不是数据目录(缺少 Scripts/Regimes/Configs)。独立游戏请选 Assets/EmpireCraft/Data。");
  }

  await saveModRoot(modRoot);
  return { canceled: false, path: modRoot };
}

// 源码(.cs)换了子目录：在 Scripts 下的同一个顶层目录里按文件名找，找不到返回 null
function findMovedSource(modRoot, relPath) {
  const parts = String(relPath || "").split(/[\\/]+/);
  const name = parts[parts.length - 1];
  if (parts.length < 3 || parts[0] !== "Scripts" || !name.endsWith(".cs")) return null;
  const pending = [inModRoot(modRoot, `${parts[0]}/${parts[1]}`)];
  while (pending.length) {
    const dir = pending.pop();
    if (!syncFs.existsSync(dir)) continue;
    for (const entry of syncFs.readdirSync(dir, { withFileTypes: true })) {
      if (entry.isDirectory()) pending.push(path.join(dir, entry.name));
      else if (entry.name === name) return path.join(dir, entry.name);
    }
  }
  return null;
}

function sanitizeFolderName(name) {
  const safe = String(name || "").trim().replace(/[<>:"/\\|?*]/g, "_");
  if (!safe) throw new Error("政体文件夹名不能为空。");
  return safe;
}

function createWindow() {
  const win = new BrowserWindow({
    width: 1560,
    height: 980,
    minWidth: 1180,
    minHeight: 760,
    autoHideMenuBar: true,
    icon: path.join(__dirname, "assets", "app-icon.png"),
    webPreferences: {
      contextIsolation: true,
      nodeIntegration: false,
      preload: path.join(__dirname, "preload.js")
    }
  });

  win.loadFile(path.join(__dirname, "index.html"));
}

app.whenReady().then(() => {
  ipcMain.handle("get-mod-root", async () => {
    try {
      const modRoot = resolveModRoot();
      // 用的是编辑器自带的那份数据(这台电脑没有模组)：不记成"上回的模组目录"，界面上另有说明
      const own = !!cachedOwnData && modRoot === cachedOwnData;
      if (!own && getSavedModRoot() !== modRoot) {
        await saveModRoot(modRoot);
      }
      return { path: modRoot, own };
    } catch (error) {
      return { path: null, error: error.message };
    }
  });

  ipcMain.handle("choose-mod-root", async () => {
    return chooseModRoot();
  });

  // 文化规则现在是每个文化一个文件：Locales/Cultures/Culture_<文化>/CultureRule.jsonc
  ipcMain.handle("load-culture-rules", async () => {
    const modRoot = resolveModRoot();
    const cultures = await listCultures(modRoot);
    return {
      path: culturesRoot(modRoot),
      data: cultures.filter(c => c.data).map(c => ({ ...c.data, __file: c.file }))
    };
  });

  ipcMain.handle("list-cultures", async () => listCultures(resolveModRoot()));

  ipcMain.handle("create-culture", async (_event, payload) => createCulture(resolveModRoot(), payload || {}));

  ipcMain.handle("read-text", async (_event, relPath) => {
    let file = inModRoot(resolveModRoot(), relPath);
    // 模组 2026-12-12 把源码按功能分了子目录：选的模组是另一种布局时，按文件名在同一个系统目录里找
    if (!syncFs.existsSync(file)) file = findMovedSource(resolveModRoot(), relPath) || file;
    if (!syncFs.existsSync(file)) return { path: file, exists: false, text: "" };
    // 去掉 BOM 再给页面，另报 bom 让页面写回时照原样带上(帝国律法等文件带 BOM)
    const raw = await fs.readFile(file, "utf8");
    const bom = raw.startsWith("\ufeff");
    return { path: file, exists: true, text: bom ? raw.slice(1) : raw, bom };
  });

  ipcMain.handle("write-text", async (_event, relPath, text) => {
    const file = inModRoot(resolveModRoot(), relPath);
    await fs.mkdir(path.dirname(file), { recursive: true });
    let out = String(text ?? "");
    // 原文件带 BOM、页面给的文本没带(读的时候去掉了)，写回时补上，免得改一次就丢
    if (!out.startsWith("\ufeff") && syncFs.existsSync(file)) {
      const head = Buffer.alloc(3);
      const fd = syncFs.openSync(file, "r");
      try { syncFs.readSync(fd, head, 0, 3, 0); } finally { syncFs.closeSync(fd); }
      if (head[0] === 0xef && head[1] === 0xbb && head[2] === 0xbf) out = "\ufeff" + out;
    }
    await fs.writeFile(file, out, "utf8");
    return { path: file };
  });

  ipcMain.handle("list-dir", async (_event, relPath) => {
    const dir = inModRoot(resolveModRoot(), relPath);
    if (!syncFs.existsSync(dir)) return [];
    const entries = await fs.readdir(dir, { withFileTypes: true });
    return entries.map(e => ({ name: e.name, dir: e.isDirectory() }));
  });

  ipcMain.handle("open-path", async (_event, relPath) => {
    const target = inModRoot(resolveModRoot(), relPath || ".");
    const error = await shell.openPath(target);
    if (error) throw new Error(error);
    return { path: target };
  });

  ipcMain.handle("read-locales", async (_event, keys) => readLocales(resolveModRoot(), keys || []));
  ipcMain.handle("write-locales", async (_event, entries) => writeLocales(resolveModRoot(), entries || {}));

  ipcMain.handle("open-configs-dir", async () => {
    const modRoot = resolveModRoot();
    const configsDir = path.join(modRoot, "Scripts", "Regimes", "Configs");
    await fs.mkdir(configsDir, { recursive: true });
    const error = await shell.openPath(configsDir);
    if (error) throw new Error(error);
    return { path: configsDir };
  });

  // 政体编辑器写回一个政体目录：只写页面给出的文件(内容没变的不写)，目录里的其他文件(如 Naturalization.json、
  // Senators.csv)不动，也不会凭空建出 SystemConfig.json(八旗目录只有 OfficialType.csv)
  ipcMain.handle("write-configs", async (_event, payload) => {
    const modRoot = resolveModRoot();
    const configsDir = path.join(modRoot, "Scripts", "Regimes", "Configs");
    const folderName = sanitizeFolderName(payload?.folderName);
    const outputDir = path.join(configsDir, folderName);
    const outputs = payload?.outputs || {};
    const allowed = ["SystemConfig.json", "OfficialType.csv", "RegimeEditorState.json"];

    const written = [];
    for (const fileName of allowed) {
      if (typeof outputs[fileName] !== "string") continue;
      const file = path.join(outputDir, fileName);
      if (syncFs.existsSync(file) && (await fs.readFile(file, "utf8")).replace(/^\uFEFF/, "") === outputs[fileName]) continue;
      await fs.mkdir(outputDir, { recursive: true });
      await fs.writeFile(file, outputs[fileName], "utf8");
      written.push(fileName);
    }
    // 文化绑定：只改各文化 CultureRule.jsonc 里的 setting.regime，原文(含注释)其余部分不动
    const changed = [];
    for (const binding of outputs.cultureRegimes || []) {
      if (!binding?.file) continue;
      const file = inModRoot(modRoot, path.relative(modRoot, binding.file));
      const text = await fs.readFile(file, "utf8");
      const next = setRegimeInRuleText(text, String(binding.regime || ""));
      if (next !== text) {
        await fs.writeFile(file, next, "utf8");
        changed.push(file);
      }
    }

    return {
      directory: outputDir,
      files: written,
      culturePath: changed.length ? `${changed.length} 个文化` : "无改动"
    };
  });

  // 政体编辑器的“常用原型”：编辑器自带的 RegimeTemplates/*.json(打包后在程序里，不在模组目录)
  ipcMain.handle("list-regime-templates", async () => {
    const dir = path.join(__dirname, "RegimeTemplates");
    if (!syncFs.existsSync(dir)) return [];
    const result = [];
    for (const name of (await fs.readdir(dir)).filter(n => n.toLowerCase().endsWith(".json")).sort()) {
      result.push({ file: name, text: (await fs.readFile(path.join(dir, name), "utf8")).replace(/^\uFEFF/, "") });
    }
    return result;
  });

  // ---------- 剧本编辑器(scenario.html；读写见 scenario-core.js，浏览器版 scenario-server.js 走同一套) ----------
  const scenarioDir = () => scenarioCore.resolveScenarioDir(resolveModRoot(), savedScenarioDir());
  ipcMain.handle("scenario-info", async () => {
    const dir = scenarioDir();
    return { modRoot: resolveModRoot(), scenarioDir: dir, exists: syncFs.existsSync(dir), mode: "desktop" };
  });
  ipcMain.handle("scenario-list", async () => scenarioCore.listScenarios(resolveModRoot(), scenarioDir()));
  ipcMain.handle("scenario-read", async (_event, folder) => scenarioCore.readScenario(scenarioDir(), folder));
  ipcMain.handle("scenario-preset", async (_event, id) => scenarioCore.readPreset(resolveModRoot(), id));
  ipcMain.handle("scenario-reserve", async (_event, base) => scenarioCore.reserveFolder(scenarioDir(), base));
  ipcMain.handle("scenario-write", async (_event, folder, text) => scenarioCore.writeScenario(scenarioDir(), folder, text));
  ipcMain.handle("scenario-preview", async (_event, folder, bytes) => scenarioCore.writePreview(scenarioDir(), folder, bytes));
  ipcMain.handle("scenario-world", async (_event, name) => scenarioCore.readWorldFile(resolveModRoot(), name));
  ipcMain.handle("scenario-files", async (_event, folder) => scenarioCore.readFolderFiles(scenarioDir(), folder));
  ipcMain.handle("scenario-file", async (_event, folder, name) => scenarioCore.readFolderFile(scenarioDir(), folder, name));
  ipcMain.handle("scenario-put-file", async (_event, folder, name, bytes) => scenarioCore.writeFolderFile(scenarioDir(), folder, name, bytes));
  ipcMain.handle("scenario-delete", async (_event, folder) => scenarioCore.deleteScenario(scenarioDir(), folder));
  ipcMain.handle("scenario-naming", async () => scenarioCore.cityNaming(resolveModRoot()));
  ipcMain.handle("scenario-cultures", async () => scenarioCore.listCultureKeys(resolveModRoot()));
  ipcMain.handle("scenario-choose-dir", async () => {
    const result = await dialog.showOpenDialog({ title: "选择自定剧本文件夹(里面一个剧本一个文件夹)", properties: ["openDirectory", "createDirectory"] });
    if (result.canceled || !result.filePaths?.[0]) return { canceled: true };
    await fs.mkdir(path.dirname(scenarioSettingsPath()), { recursive: true });
    await fs.writeFile(scenarioSettingsPath(), JSON.stringify({ scenarioDir: result.filePaths[0] }, null, 2), "utf8");
    return { canceled: false, path: result.filePaths[0] };
  });
  ipcMain.handle("scenario-open-folder", async (_event, folder) => {
    const dir = scenarioDir();
    const target = folder ? scenarioCore.folderPath(dir, folder) : dir;
    await fs.mkdir(target, { recursive: true });
    const error = await shell.openPath(target);
    if (error) throw new Error(error);
    return { path: target };
  });

  // 同步代码枚举：编辑器自带(regime-enum-sync.js)，不用装 Python；出错时把真正的原因带回去
  // ---------- 服务器核心(顶栏「服务器核心」；见 core-launcher.js) ----------
  const modRootOrNull = () => {
    try {
      return resolveModRoot();
    } catch {
      return null;
    }
  };
  ipcMain.handle("core-status", async () => coreLauncher.status(modRootOrNull()));
  ipcMain.handle("core-launch", async () => coreLauncher.launch(modRootOrNull()));
  ipcMain.handle("core-open-state", async () => {
    const dir = coreLauncher.stateDir();
    await fs.mkdir(dir, { recursive: true });
    const failed = await shell.openPath(dir);
    return failed ? { ok: false, error: failed } : { ok: true };
  });
  ipcMain.handle("core-shortcut", async () => {
    const link = coreLauncher.shortcut(modRootOrNull());
    if (!link) return { ok: false, error: "没找到服务器核心或模组目录。" };
    const file = path.join(app.getPath("desktop"), "帝国盒子核心.lnk");
    // 快捷方式指着核心程序本身(装好的编辑器就是安装目录里的那个)，图标用程序自己带的那张。
    // 以前图标另存一份 .ico 到存放目录再指过去，桌面上显示成空白图标
    const options = { target: link.target, cwd: link.cwd, args: link.args, description: link.description, icon: link.target, iconIndex: 0 };
    const done = shell.writeShortcutLink(file, syncFs.existsSync(file) ? "replace" : "create", options);
    return done ? { ok: true, file } : { ok: false, error: "快捷方式没写成。" };
  });

  // ---------- 在线更新(见 updater.js) ----------
  // 只有装好的编辑器能自己更新；便携版、用源码跑的只告诉有没有新版
  const canSelfUpdate = () => process.platform === "win32" && app.isPackaged && !process.env.PORTABLE_EXECUTABLE_DIR;
  let updateFound = null, updateCheckedAt = 0, updateFile = null;
  ipcMain.handle("update-check", async (_event, force) => {
    // 每个页面一打开都来问：十分钟内不重复去查
    if (!updateFound || force || Date.now() - updateCheckedAt > 600000) {
      updateFound = await updater.check(app.getVersion());
      updateCheckedAt = Date.now();
    }
    const { manifest, base, ...shown } = updateFound;
    return { ...shown, canInstall: canSelfUpdate() };
  });
  ipcMain.handle("update-download", async event => {
    if (!updateFound || !updateFound.available) return { ok: false, error: "没有可下的新版。" };
    try {
      updateFile = await updater.download(updateFound, path.join(app.getPath("temp"), "EmpireCraftEditorUpdate"), (received, total) => {
        if (!event.sender.isDestroyed()) event.sender.send("update-progress", { received, total });
      });
      return { ok: true };
    } catch (error) {
      updateFile = null;
      return { ok: false, error: "更新没下成：" + error.message };
    }
  });
  ipcMain.handle("update-install", async () => {
    if (!canSelfUpdate()) return { ok: false, error: "这一份编辑器不能自己更新(便携版，或是用源码跑的)。" };
    if (!updateFile || !syncFs.existsSync(updateFile)) return { ok: false, error: "更新还没下好。" };
    // 核心用的是安装目录里的程序：它开着的时候安装程序换不掉它
    if (await coreLauncher.alive(modRootOrNull())) {
      return { ok: false, error: "服务器核心还开着(它用的是安装目录里的程序)：先在核心窗口里把它停下，再来装更新。" };
    }
    updater.install(updateFile);
    setTimeout(() => app.quit(), 300);
    return { ok: true };
  });

  ipcMain.handle("sync-enums", async () => {
    try {
      const result = syncEnums(resolveModRoot());
      return { stdout: result.text, changed: result.changed, problems: result.problems };
    } catch (error) {
      return { error: error.message };
    }
  });

  createWindow();

  app.on("activate", () => {
    if (BrowserWindow.getAllWindows().length === 0) createWindow();
  });
});

app.on("window-all-closed", () => {
  if (process.platform !== "darwin") app.quit();
});

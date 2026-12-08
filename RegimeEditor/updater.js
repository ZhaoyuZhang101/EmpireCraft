// 编辑器在线更新(用户 2026-11-16 "政体编辑器我希望能在线更新")。
// 更新包就是安装程序本身，和模组更新放在同一个更新服务上(发布见 publish-editor.ps1)：
//   <更新服务>/releases/<清单名>   清单 { version, fileName, saveAs, sha256, size, notes, parts? }，名字见 MANIFESTS
//   <更新服务>/releases/<fileName>  安装程序；太大、一回传不上去时切成几片(parts: [{ fileName, size }]，按顺序接起来)，
//                                  下到本机后存成 saveAs 那个名字
// 更新服务只收"EmpireCraft_Ver_某某.zip"这种名字的文件(模组包的名字；别的名字回 Invalid release name)，
// 所以清单和安装程序在服务上都起成这个样子，里头的内容并不是 zip。
// 这里做三件事：查有没有新版 → 下到临时目录(边下边算校验值，接好后大小和 sha256 都对上才算数) → 悄悄跑安装程序、
// 退出编辑器，安装程序装回原来的位置后再把编辑器开起来。
// 只有装好的编辑器能自己更新：便携版是一个每回解到临时目录的 exe，没处可装；用源码跑的也不更新。
const fs = require("node:fs");
const path = require("node:path");
const https = require("node:https");
const http = require("node:http");
const crypto = require("node:crypto");
const { spawn } = require("node:child_process");

// 清单在更新服务上可能叫的名字，挨个试(发布脚本照同一份次序挑服务肯收的头一个，见 publish-editor.ps1 的 $schemes)
const MANIFESTS = [
  "EmpireCraft_Ver_0.0.0-EditorManifest.zip",
  "EmpireCraft_Ver_0.0.0EditorManifest.zip",
  "EmpireCraft_Ver_EditorManifest.zip"
];
// 同模组更新用的两条线路(见 Scripts/Diagnostics/EmpireCraftUpdateService.cs)：workers.dev 是 Cloudflare，国内连不上；
// update.cmhai.tech 是阿里云服务器(Tools/TerminalLobby/update_service.py，接口相同)。两个同时查，从先回话的那个下，下不成换另一个
const BASES = [
  "https://empirecraft-update.zhangzhaoyu101.workers.dev/releases/",
  "https://update.cmhai.tech/releases/"
];

// 版本号按数字一段一段比("0.5.10" 比 "0.5.9" 新)；段里不是数字的部分不管
function compare(a, b) {
  const parts = text => String(text || "").split(".").map(part => parseInt(part, 10) || 0);
  const left = parts(a), right = parts(b);
  for (let i = 0; i < Math.max(left.length, right.length); i++) {
    const diff = (left[i] || 0) - (right[i] || 0);
    if (diff !== 0) return diff > 0 ? 1 : -1;
  }
  return 0;
}

function get(url, redirects = 3) {
  return new Promise((resolve, reject) => {
    const request = (url.startsWith("http:") ? http : https).get(url, { headers: { "User-Agent": "EmpireCraftEditor" } }, response => {
      const status = response.statusCode || 0;
      if (status >= 300 && status < 400 && response.headers.location && redirects > 0) {
        response.resume();
        resolve(get(new URL(response.headers.location, url).toString(), redirects - 1));
        return;
      }
      if (status !== 200) {
        response.resume();
        reject(new Error(`服务器回了 ${status}`));
        return;
      }
      resolve(response);
    });
    request.setTimeout(15000, () => request.destroy(new Error("连接超时")));
    request.on("error", reject);
  });
}

async function fetchJson(url) {
  const response = await get(url);
  const chunks = [];
  for await (const chunk of response) chunks.push(chunk);
  return JSON.parse(Buffer.concat(chunks).toString("utf8").replace(/^﻿/, ""));
}

// 一条线路上的清单：挨个名字试，读到就返回，读不到抛最后那个错
async function checkBase(base) {
  let last = "";
  for (const name of MANIFESTS) {
    try {
      const manifest = await fetchJson(base + name);
      if (!manifest || !manifest.version || !manifest.fileName) throw new Error("清单不完整");
      return manifest;
    } catch (error) {
      last = error.message;
      // 连都连不上的地址不用再试别的名字
      if (!/回了/.test(last) && !/清单/.test(last) && !/JSON/i.test(last)) break;
    }
  }
  throw new Error(last);
}

// 查新版。bases 可以换(测试用)。各条线路同时查，头一条回话后再等别的至多 waitMs。
// 返回 { current, version, available, notes, size, base, others, manifest } 或 { current, error }；
// base 是版本最新、回话最早的那条，others 是有同一个安装程序(版本、校验值都一样)的其余线路，下载时作退路
async function check(current, bases = BASES, waitMs = 3000) {
  const answered = [], errors = [];
  const settled = await new Promise(resolve => {
    let pending = bases.length, timer = null;
    const finish = () => { clearTimeout(timer); resolve(answered.slice()); };
    if (pending === 0) finish();
    for (const base of bases) {
      checkBase(base).then(manifest => {
        answered.push({ base, manifest });
        if (!timer) timer = setTimeout(finish, waitMs);
      }, error => errors.push(error.message)).finally(() => {
        if (--pending === 0) finish();
      });
    }
  });
  if (settled.length === 0) return { current, error: "查不到更新：" + (errors[errors.length - 1] || "") };
  let best = settled[0];
  for (const entry of settled) if (compare(entry.manifest.version, best.manifest.version) > 0) best = entry;
  const manifest = best.manifest;
  const sameFile = entry => entry !== best && compare(entry.manifest.version, manifest.version) === 0 &&
    String(entry.manifest.sha256 || "").toLowerCase() === String(manifest.sha256 || "").toLowerCase();
  return {
    current, version: String(manifest.version), available: compare(manifest.version, current) > 0,
    notes: String(manifest.notes || ""), size: Number(manifest.size) || 0, base: best.base,
    others: settled.filter(sameFile).map(entry => entry.base), manifest
  };
}

// 把安装程序下到 folder 里。onProgress(已收字节, 总字节)。先从 found.base 下，不通、大小或校验值对不上就换 found.others 里的下一条；
// 都不成就删掉、报最后那个错
async function download(found, folder, onProgress) {
  const bases = [found.base, ...(Array.isArray(found.others) ? found.others : [])];
  let last = null;
  for (const base of bases) {
    try {
      return await downloadFrom(base, found.manifest, folder, onProgress);
    } catch (error) {
      last = error;
    }
  }
  throw last || new Error("没有可下载的地址");
}

async function downloadFrom(base, manifest, folder, onProgress) {
  const pieces = Array.isArray(manifest.parts) && manifest.parts.length > 0 ? manifest.parts : [{ fileName: manifest.fileName }];
  const total = Number(manifest.size) || 0;
  const target = path.join(folder, path.basename(String(manifest.saveAs || manifest.fileName)));
  fs.mkdirSync(folder, { recursive: true });
  const hash = crypto.createHash("sha256");
  const out = fs.createWriteStream(target);
  let received = 0, lastTold = 0;
  try {
    for (const piece of pieces) {
      const response = await get(base + encodeURIComponent(String(piece.fileName)));
      for await (const chunk of response) {
        hash.update(chunk);
        received += chunk.length;
        if (!out.write(chunk)) await new Promise(resolve => out.once("drain", resolve));
        if (onProgress && Date.now() - lastTold > 150) {
          lastTold = Date.now();
          onProgress(received, total);
        }
      }
    }
    await new Promise((resolve, reject) => out.end(error => error ? reject(error) : resolve()));
    if (onProgress) onProgress(received, total || received);
    if (total > 0 && received !== total) throw new Error(`下下来的大小不对(${received}，该是 ${total})`);
    const digest = hash.digest("hex");
    if (manifest.sha256 && digest !== String(manifest.sha256).toLowerCase()) throw new Error("下下来的文件校验不过，可能没下全");
    return target;
  } catch (error) {
    out.destroy();
    try {
      fs.rmSync(target, { force: true });
    } catch {
      // 删不掉就留着，下回会覆盖
    }
    throw error;
  }
}

// 跑安装程序：/S 不出界面，装回原来的位置(安装程序自己记着)；--force-run 装完把编辑器再开起来。调用的人随后退出编辑器
function install(file) {
  const child = spawn(file, ["--updated", "/S", "--force-run"], { detached: true, stdio: "ignore", windowsHide: false });
  child.unref();
}

module.exports = { compare, check, download, install, MANIFESTS, BASES };

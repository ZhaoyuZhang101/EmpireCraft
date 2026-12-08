const LATEST_KEY = "releases/latest.json";
const RELEASE_PREFIX = "releases/";
const DEFAULT_SOFT_QUOTA = 8 * 1024 * 1024 * 1024;
const MAX_RELEASE_BYTES = 128 * 1024 * 1024;
// 分片上传(2026-12-08)：Cloudflare 单次请求体上限 100 MB，0.4.7Beta13 的包 101 MB 一次传不上去(413)。
// 大包改走 R2 的分片上传：开一个 → 逐片 PUT → 合并；每片至少 5 MiB(最后一片除外)，单片不超过 MAX_PART_BYTES
const MIN_PART_BYTES = 5 * 1024 * 1024;
const MAX_PART_BYTES = 95 * 1024 * 1024;
const MAX_PARTS = 64;

export default {
  async fetch(request, env) {
    const url = new URL(request.url);

    if (request.method === "GET" && url.pathname === "/releases/latest.json") {
      return serveObject(request, env.STORAGE, LATEST_KEY, "application/json; charset=utf-8");
    }

    if (request.method === "GET" && url.pathname.startsWith("/releases/")) {
      const name = decodeURIComponent(url.pathname.slice("/releases/".length));
      if (!isSafeReleaseName(name) || name === "latest.json") return text("Not found", 404);
      return serveObject(request, env.STORAGE, RELEASE_PREFIX + name, "application/zip");
    }

    if (request.method === "PUT" && url.pathname.startsWith("/admin/releases/")) {
      const unauthorized = await authorize(request, env);
      if (unauthorized) return unauthorized;
      const name = decodeURIComponent(url.pathname.slice("/admin/releases/".length));
      if (!isSafeReleaseName(name) || !name.toLowerCase().endsWith(".zip")) return text("Invalid release name", 400);

      const contentLength = Number(request.headers.get("content-length") || 0);
      if (contentLength <= 0 || contentLength > MAX_RELEASE_BYTES) return text("Invalid package size", 413);

      const keysToProtect = await protectedKeys(env.STORAGE);
      await enforceQuota(env.STORAGE, quota(env), contentLength, keysToProtect);
      await env.STORAGE.put(RELEASE_PREFIX + name, request.body, {
        httpMetadata: { contentType: "application/zip" },
        customMetadata: { uploadedBy: "EmpireCraft release automation" }
      });
      return json({ ok: true, key: RELEASE_PREFIX + name });
    }

    // 分片上传：POST /admin/uploads/<包名> {size} 开一个；PUT /admin/uploads/<包名>?uploadId=&part=N 传一片；
    // POST /admin/uploads/<包名>/complete?uploadId= {parts:[{partNumber,etag}]} 合并；POST …/abort?uploadId= 作废
    if (url.pathname.startsWith("/admin/uploads/")) {
      const unauthorized = await authorize(request, env);
      if (unauthorized) return unauthorized;
      return handleMultipart(request, env, url);
    }

    if (request.method === "POST" && url.pathname === "/admin/publish") {
      const unauthorized = await authorize(request, env);
      if (unauthorized) return unauthorized;
      const manifest = await request.json();
      const validation = validateManifest(manifest);
      if (validation) return text(validation, 400);

      const packageKey = RELEASE_PREFIX + manifest.fileName;
      const object = await env.STORAGE.head(packageKey);
      if (!object || object.size !== manifest.size) return text("Uploaded package is missing or has a different size", 409);
      // 服务器核心(2026-12-08 起不进模组包)：和模组同一版、另传一个包，清单里记成 core，游戏里用到时才下(EmpireCraftUpdateService.FetchCore)
      let coreKey = null;
      if (manifest.core) {
        coreKey = RELEASE_PREFIX + manifest.core.fileName;
        const coreObject = await env.STORAGE.head(coreKey);
        if (!coreObject || coreObject.size !== manifest.core.size) return text("Uploaded core package is missing or has a different size", 409);
      }
      // 增量包(2026-12-08)：从旧版升上来只含改过的文件，游戏里本地版本对得上才用，对不上下整包
      const deltas = Array.isArray(manifest.deltas) ? manifest.deltas : [];
      const deltaKeys = [];
      for (const delta of deltas) {
        const deltaKey = RELEASE_PREFIX + delta.fileName;
        const deltaObject = await env.STORAGE.head(deltaKey);
        if (!deltaObject || deltaObject.size !== delta.size) return text(`Uploaded delta package ${delta.fileName} is missing or has a different size`, 409);
        deltaKeys.push(deltaKey);
      }

      const publicManifest = {
        version: manifest.version,
        downloadUrl: `${url.origin}/releases/${encodeURIComponent(manifest.fileName)}`,
        sha256: manifest.sha256.toLowerCase(),
        size: manifest.size,
        publishedAt: new Date().toISOString(),
        releaseNotes: String(manifest.releaseNotes || "").slice(0, 8000)
      };
      if (manifest.core) {
        publicManifest.core = {
          version: manifest.core.version,
          url: `${url.origin}/releases/${encodeURIComponent(manifest.core.fileName)}`,
          sha256: manifest.core.sha256.toLowerCase(),
          size: manifest.core.size
        };
      }
      if (deltas.length) {
        publicManifest.deltas = deltas.map(delta => ({
          from: delta.from,
          url: `${url.origin}/releases/${encodeURIComponent(delta.fileName)}`,
          sha256: delta.sha256.toLowerCase(),
          size: delta.size
        }));
      }
      const metadata = { currentReleaseKey: packageKey };
      if (coreKey) metadata.currentCoreKey = coreKey;
      if (deltaKeys.length) metadata.currentDeltaKeys = deltaKeys.join("\n");
      await env.STORAGE.put(LATEST_KEY, JSON.stringify(publicManifest, null, 2), {
        httpMetadata: { contentType: "application/json; charset=utf-8" },
        customMetadata: metadata
      });
      await enforceQuota(env.STORAGE, quota(env), 0, new Set([LATEST_KEY, packageKey, coreKey, ...deltaKeys].filter(Boolean)));
      return json({ ok: true, manifest: publicManifest });
    }

    if (request.method === "GET" && url.pathname === "/health") {
      return json({ ok: true, service: "EmpireCraft Update" });
    }

    return text("Not found", 404);
  },

  async scheduled(_controller, env, ctx) {
    ctx.waitUntil(protectedKeys(env.STORAGE).then((keys) =>
      enforceQuota(env.STORAGE, quota(env), 0, keys)));
  }
};

async function handleMultipart(request, env, url) {
  let rest = url.pathname.slice("/admin/uploads/".length);
  let action = "";
  const slash = rest.indexOf("/");
  if (slash >= 0) {
    action = rest.slice(slash + 1);
    rest = rest.slice(0, slash);
  }
  const name = decodeURIComponent(rest);
  if (!isSafeReleaseName(name) || !name.toLowerCase().endsWith(".zip")) return text("Invalid release name", 400);
  const key = RELEASE_PREFIX + name;
  const uploadId = url.searchParams.get("uploadId") || "";

  if (request.method === "POST" && action === "") {
    const body = await request.json().catch(() => null);
    const size = Number(body?.size || 0);
    if (!Number.isSafeInteger(size) || size <= 0 || size > MAX_RELEASE_BYTES) return text("Invalid package size", 413);
    const keysToProtect = await protectedKeys(env.STORAGE);
    await enforceQuota(env.STORAGE, quota(env), size, keysToProtect);
    const upload = await env.STORAGE.createMultipartUpload(key, {
      httpMetadata: { contentType: "application/zip" },
      customMetadata: { uploadedBy: "EmpireCraft release automation" }
    });
    return json({ ok: true, key, uploadId: upload.uploadId, minPartBytes: MIN_PART_BYTES, maxPartBytes: MAX_PART_BYTES });
  }

  if (!uploadId) return text("uploadId is required", 400);
  const upload = env.STORAGE.resumeMultipartUpload(key, uploadId);

  if (request.method === "PUT" && action === "") {
    const part = Number(url.searchParams.get("part") || 0);
    if (!Number.isSafeInteger(part) || part < 1 || part > MAX_PARTS) return text("Invalid part number", 400);
    const length = Number(request.headers.get("content-length") || 0);
    if (length <= 0 || length > MAX_PART_BYTES) return text("Invalid part size", 413);
    const uploaded = await upload.uploadPart(part, request.body);
    return json({ ok: true, partNumber: uploaded.partNumber, etag: uploaded.etag });
  }

  if (request.method === "POST" && action === "complete") {
    const body = await request.json().catch(() => null);
    const parts = Array.isArray(body?.parts) ? body.parts : [];
    if (!parts.length || parts.length > MAX_PARTS) return text("Invalid parts", 400);
    const clean = parts.map((p) => ({ partNumber: Number(p.partNumber), etag: String(p.etag || "") }))
      .sort((a, b) => a.partNumber - b.partNumber);
    if (clean.some((p) => !Number.isSafeInteger(p.partNumber) || p.partNumber < 1 || !p.etag)) return text("Invalid parts", 400);
    const object = await upload.complete(clean);
    if (object.size > MAX_RELEASE_BYTES) {
      await env.STORAGE.delete(key);
      return text("Invalid package size", 413);
    }
    return json({ ok: true, key, size: object.size });
  }

  if (request.method === "POST" && action === "abort") {
    await upload.abort();
    return json({ ok: true });
  }

  return text("Not found", 404);
}

async function authorize(request, env) {
  if (!env.RELEASE_TOKEN) return text("Release token is not configured", 503);
  const expected = `Bearer ${env.RELEASE_TOKEN}`;
  const provided = request.headers.get("authorization") || "";
  const encoder = new TextEncoder();
  const [providedHash, expectedHash] = await Promise.all([
    crypto.subtle.digest("SHA-256", encoder.encode(provided)),
    crypto.subtle.digest("SHA-256", encoder.encode(expected))
  ]);

  let matches;
  if (typeof crypto.subtle.timingSafeEqual === "function") {
    matches = crypto.subtle.timingSafeEqual(providedHash, expectedHash);
  } else {
    const left = new Uint8Array(providedHash);
    const right = new Uint8Array(expectedHash);
    let difference = 0;
    for (let i = 0; i < left.length; i++) difference |= left[i] ^ right[i];
    matches = difference === 0;
  }
  return matches ? null : text("Unauthorized", 401);
}

async function serveObject(request, bucket, key, fallbackType) {
  const range = request.headers.get("range");
  const object = range
    ? await bucket.get(key, { range: request.headers })
    : await bucket.get(key);
  if (!object) return text("Not found", 404);

  const headers = new Headers();
  object.writeHttpMetadata(headers);
  headers.set("content-type", headers.get("content-type") || fallbackType);
  headers.set("etag", object.httpEtag);
  headers.set("accept-ranges", "bytes");
  headers.set("cache-control", key === LATEST_KEY
    ? "public, max-age=60, must-revalidate"
    : "public, max-age=31536000, immutable");

  if (range && object.range) {
    const offset = object.range.offset || 0;
    const length = object.range.length || object.size;
    headers.set("content-range", `bytes ${offset}-${offset + length - 1}/${object.size}`);
    return new Response(object.body, { status: 206, headers });
  }
  return new Response(object.body, { headers });
}

async function protectedKeys(bucket) {
  const keys = new Set([LATEST_KEY]);
  const latest = await bucket.head(LATEST_KEY);
  const current = latest?.customMetadata?.currentReleaseKey;
  if (current) keys.add(current);
  const core = latest?.customMetadata?.currentCoreKey;
  if (core) keys.add(core);
  for (const delta of String(latest?.customMetadata?.currentDeltaKeys || "").split("\n")) {
    if (delta) keys.add(delta);
  }
  return keys;
}

async function enforceQuota(bucket, softQuota, incomingBytes, protectedSet) {
  const objects = [];
  let cursor;
  let total = incomingBytes;
  do {
    const page = await bucket.list({ cursor, limit: 1000, include: ["customMetadata"] });
    for (const object of page.objects) {
      total += object.size;
      objects.push(object);
    }
    cursor = page.truncated ? page.cursor : undefined;
  } while (cursor);

  if (total <= softQuota) return { deleted: 0, bytes: 0 };
  objects.sort((a, b) => new Date(a.uploaded).getTime() - new Date(b.uploaded).getTime());

  let deleted = 0;
  let deletedBytes = 0;
  const batch = [];
  for (const object of objects) {
    if (total <= softQuota) break;
    if (protectedSet.has(object.key)) continue;
    batch.push(object.key);
    total -= object.size;
    deleted++;
    deletedBytes += object.size;
    if (batch.length === 1000) {
      await bucket.delete(batch.splice(0, batch.length));
    }
  }
  if (batch.length) await bucket.delete(batch);
  return { deleted, bytes: deletedBytes };
}

function validateManifest(manifest) {
  if (!manifest || typeof manifest !== "object") return "Manifest body is required";
  if (!/^[0-9A-Za-z][0-9A-Za-z._-]*$/.test(String(manifest.version || ""))) return "Invalid version";
  if (!isSafeReleaseName(manifest.fileName) || !String(manifest.fileName).toLowerCase().endsWith(".zip")) return "Invalid fileName";
  if (!/^[a-fA-F0-9]{64}$/.test(String(manifest.sha256 || ""))) return "Invalid sha256";
  if (!Number.isSafeInteger(manifest.size) || manifest.size <= 0 || manifest.size > MAX_RELEASE_BYTES) return "Invalid size";
  if (manifest.core !== undefined && manifest.core !== null) {
    const core = manifest.core;
    if (typeof core !== "object") return "Invalid core";
    if (String(core.version || "") !== String(manifest.version)) return "Core version must match the mod version";
    if (!isSafeReleaseName(core.fileName) || !String(core.fileName).toLowerCase().endsWith(".zip") || core.fileName === manifest.fileName) return "Invalid core fileName";
    if (!/^[a-fA-F0-9]{64}$/.test(String(core.sha256 || ""))) return "Invalid core sha256";
    if (!Number.isSafeInteger(core.size) || core.size <= 0 || core.size > MAX_RELEASE_BYTES) return "Invalid core size";
  }
  if (manifest.deltas !== undefined && manifest.deltas !== null) {
    if (!Array.isArray(manifest.deltas) || manifest.deltas.length > 8) return "Invalid deltas";
    const seen = new Set([manifest.fileName, manifest.core?.fileName]);
    for (const delta of manifest.deltas) {
      if (!delta || typeof delta !== "object") return "Invalid delta";
      if (!/^[0-9A-Za-z][0-9A-Za-z._-]*$/.test(String(delta.from || "")) || String(delta.from) === String(manifest.version)) return "Invalid delta from";
      if (!isSafeReleaseName(delta.fileName) || !String(delta.fileName).toLowerCase().endsWith(".zip") || seen.has(delta.fileName)) return "Invalid delta fileName";
      seen.add(delta.fileName);
      if (!/^[a-fA-F0-9]{64}$/.test(String(delta.sha256 || ""))) return "Invalid delta sha256";
      if (!Number.isSafeInteger(delta.size) || delta.size <= 0 || delta.size > MAX_RELEASE_BYTES) return "Invalid delta size";
    }
  }
  return null;
}

function isSafeReleaseName(name) {
  return typeof name === "string" && name.length > 0 && name.length <= 180 &&
    !name.includes("/") && !name.includes("\\") && !name.includes("..") &&
    /^[0-9A-Za-z._-]+$/.test(name);
}

function quota(env) {
  const configured = Number(env.SOFT_QUOTA_BYTES || DEFAULT_SOFT_QUOTA);
  return Number.isFinite(configured) && configured > 0 ? configured : DEFAULT_SOFT_QUOTA;
}

function text(body, status) {
  return new Response(body, { status, headers: { "content-type": "text/plain; charset=utf-8" } });
}

function json(value, status = 200) {
  return new Response(JSON.stringify(value), { status, headers: { "content-type": "application/json; charset=utf-8" } });
}
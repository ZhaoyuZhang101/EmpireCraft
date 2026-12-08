const LATEST_KEY = "releases/latest.json";
const RELEASE_PREFIX = "releases/";
const DEFAULT_SOFT_QUOTA = 8 * 1024 * 1024 * 1024;
const MAX_RELEASE_BYTES = 128 * 1024 * 1024;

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

    if (request.method === "POST" && url.pathname === "/admin/publish") {
      const unauthorized = await authorize(request, env);
      if (unauthorized) return unauthorized;
      const manifest = await request.json();
      const validation = validateManifest(manifest);
      if (validation) return text(validation, 400);

      const packageKey = RELEASE_PREFIX + manifest.fileName;
      const object = await env.STORAGE.head(packageKey);
      if (!object || object.size !== manifest.size) return text("Uploaded package is missing or has a different size", 409);

      const publicManifest = {
        version: manifest.version,
        downloadUrl: `${url.origin}/releases/${encodeURIComponent(manifest.fileName)}`,
        sha256: manifest.sha256.toLowerCase(),
        size: manifest.size,
        publishedAt: new Date().toISOString(),
        releaseNotes: String(manifest.releaseNotes || "").slice(0, 8000)
      };
      await env.STORAGE.put(LATEST_KEY, JSON.stringify(publicManifest, null, 2), {
        httpMetadata: { contentType: "application/json; charset=utf-8" },
        customMetadata: { currentReleaseKey: packageKey }
      });
      await enforceQuota(env.STORAGE, quota(env), 0, new Set([LATEST_KEY, packageKey]));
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
/**
 * Antigravity Auto-Compact — Cloudflare Worker Status & Multi-Device Usage Relay
 *
 * Bindings required:
 *   - KV Namespace: STATUS_KV
 *   - Secret:       SYNC_TOKEN (set via `npx wrangler secret put SYNC_TOKEN`)
 *
 * Optional env vars:
 *   - MIN_WRITE_INTERVAL_SEC: Minimum seconds between normal /push KV writes (default: 95).
 *   - MIN_USAGE_WRITE_INTERVAL_SEC: Minimum seconds between normal /usage KV writes per device (default: 300).
 *
 * Endpoints:
 *   - GET  /health
 *   - POST /push    (Header: Authorization: Bearer <SYNC_TOKEN>)
 *   - GET  /status  (Header: Authorization: Bearer <SYNC_TOKEN> OR ?token=<SYNC_TOKEN>)
 *   - POST /usage   (Header: Authorization: Bearer <SYNC_TOKEN>) — upsert device ledger & return all devices
 *   - GET  /usage   (Header: Authorization: Bearer <SYNC_TOKEN> OR ?token=<SYNC_TOKEN>) — read all devices
 */

const JSON_HEADERS = {
  "content-type": "application/json; charset=utf-8",
  "cache-control": "no-store",
};

const DEFAULT_MIN_WRITE_INTERVAL_SEC = 95;
const FORCE_MIN_WRITE_INTERVAL_MS = 5000;
const DEFAULT_USAGE_WRITE_INTERVAL_SEC = 300;
const FORCE_USAGE_MIN_WRITE_INTERVAL_MS = 10000;
const USAGE_TTL_SEC = 14 * 86400;
const USAGE_RETENTION_MS = 14 * 86400 * 1000;
const MAX_DEVICES = 12;

let lastWriteAt = 0;
let lastWrittenBody = null;
const lastUsageWriteAtByDev = new Map();
let lastUsageDoc = null;
let lastUsageReadAt = 0;

function getMinWriteIntervalMs(env) {
  if (env && env.MIN_WRITE_INTERVAL_SEC !== undefined && env.MIN_WRITE_INTERVAL_SEC !== "") {
    const parsed = Number(env.MIN_WRITE_INTERVAL_SEC);
    if (Number.isFinite(parsed) && parsed >= 0) {
      return parsed * 1000;
    }
  }
  return DEFAULT_MIN_WRITE_INTERVAL_SEC * 1000;
}

function getMinUsageWriteIntervalMs(env) {
  if (env && env.MIN_USAGE_WRITE_INTERVAL_SEC !== undefined && env.MIN_USAGE_WRITE_INTERVAL_SEC !== "") {
    const parsed = Number(env.MIN_USAGE_WRITE_INTERVAL_SEC);
    if (Number.isFinite(parsed) && parsed >= 0) {
      return parsed * 1000;
    }
  }
  return DEFAULT_USAGE_WRITE_INTERVAL_SEC * 1000;
}

function checkAuth(request, url, env) {
  const expected = env.SYNC_TOKEN;
  if (!expected) return false;
  const auth = request.headers.get("authorization") || "";
  const bearer = auth.startsWith("Bearer ") ? auth.slice(7).trim() : "";
  const queryToken = url.searchParams.get("token") || "";
  const supplied = bearer || queryToken;
  if (supplied.length !== expected.length) return false;
  let diff = 0;
  for (let i = 0; i < expected.length; i++) {
    diff |= supplied.charCodeAt(i) ^ expected.charCodeAt(i);
  }
  return diff === 0;
}

function parseUsageDoc(raw) {
  if (!raw) return { v: 1, devices: {} };
  try {
    const obj = JSON.parse(raw);
    if (obj && typeof obj === "object" && obj.devices && typeof obj.devices === "object") {
      return { v: 1, devices: obj.devices };
    }
  } catch {}
  return { v: 1, devices: {} };
}

function pruneDevices(devices, now) {
  const entries = [];
  for (const [devId, ledger] of Object.entries(devices)) {
    if (!ledger || typeof ledger !== "object") continue;
    let ts = typeof ledger.server_written_at === "number" ? ledger.server_written_at : 0;
    if (!ts && typeof ledger.updated_at === "string") {
      const parsed = Date.parse(ledger.updated_at);
      if (Number.isFinite(parsed)) ts = parsed;
    }
    if (ts > 0 && now - ts > USAGE_RETENTION_MS) continue;
    entries.push([devId, ledger, ts]);
  }
  entries.sort((a, b) => b[2] - a[2]);
  const out = {};
  for (let i = 0; i < Math.min(entries.length, MAX_DEVICES); i++) {
    out[entries[i][0]] = entries[i][1];
  }
  return out;
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    const minWriteIntervalMs = getMinWriteIntervalMs(env);
    const minUsageWriteIntervalMs = getMinUsageWriteIntervalMs(env);

    if (request.method === "GET" && url.pathname === "/health") {
      return new Response(
        JSON.stringify({
          ok: true,
          min_write_interval_sec: minWriteIntervalMs / 1000,
          min_usage_write_interval_sec: minUsageWriteIntervalMs / 1000,
          multi_device: true,
        }),
        { headers: JSON_HEADERS }
      );
    }

    if (!checkAuth(request, url, env)) {
      return new Response(JSON.stringify({ error: "unauthorized" }), {
        status: 401,
        headers: JSON_HEADERS,
      });
    }

    if (request.method === "POST" && (url.pathname === "/push" || url.pathname === "/")) {
      const body = await request.text();
      if (!body || body.length > 65536) {
        return new Response(JSON.stringify({ error: "invalid_payload" }), {
          status: 400,
          headers: JSON_HEADERS,
        });
      }
      let parsedBody;
      try {
        parsedBody = JSON.parse(body);
      } catch {
        return new Response(JSON.stringify({ error: "invalid_json" }), {
          status: 400,
          headers: JSON_HEADERS,
        });
      }

      const now = Date.now();
      const isForce = Boolean(parsedBody && parsedBody.force === true);
      const effectiveIntervalMs = isForce
        ? Math.min(minWriteIntervalMs, FORCE_MIN_WRITE_INTERVAL_MS)
        : minWriteIntervalMs;

      if (effectiveIntervalMs > 0) {
        if (lastWriteAt > 0 && now - lastWriteAt < effectiveIntervalMs) {
          return new Response(
            JSON.stringify({ ok: true, skipped: true, reason: "throttled" }),
            { headers: JSON_HEADERS }
          );
        }

        if (lastWriteAt === 0 && !isForce) {
          const prev = await env.STATUS_KV.getWithMetadata("latest", { cacheTtl: 30 });
          let prevAt =
            prev && prev.metadata && typeof prev.metadata.writtenAt === "number"
              ? prev.metadata.writtenAt
              : 0;
          if (!prevAt && prev && prev.value) {
            try {
              const parsedPrev = JSON.parse(prev.value);
              const ts = Date.parse(parsedPrev.updated_at);
              if (Number.isFinite(ts)) prevAt = ts;
            } catch {}
          }
          if (prevAt > 0 && now - prevAt < effectiveIntervalMs) {
            lastWriteAt = prevAt;
            return new Response(
              JSON.stringify({ ok: true, skipped: true, reason: "throttled_kv" }),
              { headers: JSON_HEADERS }
            );
          }
        }
      }

      await env.STATUS_KV.put("latest", body, {
        expirationTtl: 86400,
        metadata: { writtenAt: now },
      });
      lastWriteAt = now;
      lastWrittenBody = body;
      return new Response(JSON.stringify({ ok: true, written: true, forced: isForce }), { headers: JSON_HEADERS });
    }

    if (request.method === "GET" && (url.pathname === "/status" || url.pathname === "/")) {
      if (lastWrittenBody && Date.now() - lastWriteAt < 60000) {
        return new Response(lastWrittenBody, { headers: JSON_HEADERS });
      }
      const raw = await env.STATUS_KV.get("latest", { cacheTtl: 30 });
      if (!raw) {
        return new Response(JSON.stringify({ empty: true, threads: [] }), {
          headers: JSON_HEADERS,
        });
      }
      return new Response(raw, { headers: JSON_HEADERS });
    }

    if (request.method === "POST" && url.pathname === "/usage") {
      const body = await request.text();
      if (!body || body.length > 131072) {
        return new Response(JSON.stringify({ error: "invalid_payload" }), {
          status: 400,
          headers: JSON_HEADERS,
        });
      }
      let ledger;
      try {
        ledger = JSON.parse(body);
      } catch {
        return new Response(JSON.stringify({ error: "invalid_json" }), {
          status: 400,
          headers: JSON_HEADERS,
        });
      }

      const deviceId =
        ledger && typeof ledger.device_id === "string"
          ? ledger.device_id.trim().slice(0, 64)
          : "";
      if (!deviceId || !ledger.pools || typeof ledger.pools !== "object") {
        return new Response(JSON.stringify({ error: "missing_device_or_pools" }), {
          status: 400,
          headers: JSON_HEADERS,
        });
      }

      const now = Date.now();
      const isForce = Boolean(ledger.force === true);
      const effectiveIntervalMs = isForce
        ? Math.min(minUsageWriteIntervalMs, FORCE_USAGE_MIN_WRITE_INTERVAL_MS)
        : minUsageWriteIntervalMs;

      let lastDevWriteAt = lastUsageWriteAtByDev.get(deviceId) || 0;
      const rawExisting = await env.STATUS_KV.get("usage", { cacheTtl: 30 });
      const doc = parseUsageDoc(rawExisting);
      doc.devices = pruneDevices(doc.devices, now);

      if (effectiveIntervalMs > 0) {
        if (lastDevWriteAt === 0 && doc.devices[deviceId] && typeof doc.devices[deviceId].server_written_at === "number") {
          lastDevWriteAt = doc.devices[deviceId].server_written_at;
        }
        if (lastDevWriteAt > 0 && now - lastDevWriteAt < effectiveIntervalMs) {
          lastUsageWriteAtByDev.set(deviceId, lastDevWriteAt);
          lastUsageDoc = doc;
          lastUsageReadAt = now;
          return new Response(
            JSON.stringify({ ok: true, skipped: true, reason: "throttled", v: 1, devices: doc.devices }),
            { headers: JSON_HEADERS }
          );
        }
      }

      const cleanLedger = {
        v: 1,
        device_id: deviceId,
        device_name: typeof ledger.device_name === "string" ? ledger.device_name.trim().slice(0, 64) : deviceId,
        version: typeof ledger.version === "string" ? ledger.version.slice(0, 24) : "",
        updated_at: typeof ledger.updated_at === "string" ? ledger.updated_at : new Date(now).toISOString(),
        server_written_at: now,
        pools: ledger.pools,
      };
      doc.devices[deviceId] = cleanLedger;
      doc.devices = pruneDevices(doc.devices, now);

      await env.STATUS_KV.put("usage", JSON.stringify(doc), {
        expirationTtl: USAGE_TTL_SEC,
        metadata: { writtenAt: now },
      });
      lastUsageWriteAtByDev.set(deviceId, now);
      lastUsageDoc = doc;
      lastUsageReadAt = now;

      return new Response(
        JSON.stringify({ ok: true, written: true, forced: isForce, v: 1, devices: doc.devices }),
        { headers: JSON_HEADERS }
      );
    }

    if (request.method === "GET" && url.pathname === "/usage") {
      const now = Date.now();
      if (lastUsageDoc && now - lastUsageReadAt < 30000) {
        return new Response(
          JSON.stringify({ ok: true, v: 1, devices: lastUsageDoc.devices }),
          { headers: JSON_HEADERS }
        );
      }
      const raw = await env.STATUS_KV.get("usage", { cacheTtl: 30 });
      const doc = parseUsageDoc(raw);
      doc.devices = pruneDevices(doc.devices, now);
      lastUsageDoc = doc;
      lastUsageReadAt = now;
      return new Response(
        JSON.stringify({ ok: true, v: 1, devices: doc.devices }),
        { headers: JSON_HEADERS }
      );
    }

    return new Response(JSON.stringify({ error: "not_found" }), {
      status: 404,
      headers: JSON_HEADERS,
    });
  },
};

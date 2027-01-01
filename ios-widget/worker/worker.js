/**
 * Antigravity Auto-Compact — Cloudflare Worker Status Relay
 *
 * Bindings required:
 *   - KV Namespace: STATUS_KV
 *   - Secret:       SYNC_TOKEN (set via `npx wrangler secret put SYNC_TOKEN`)
 *
 * Optional env var:
 *   - MIN_WRITE_INTERVAL_SEC: Minimum seconds between normal KV writes (default: 95).
 *     With the desktop watcher's default 30s poll interval, a 95s floor writes
 *     on every 4th tick (~120s → ~720 writes/24h), leaving ~280 writes/day of
 *     headroom for instant post-compaction `force: true` pushes (which use a 5s
 *     anti-spam floor) while staying safely within Cloudflare Workers KV's
 *     1,000 writes/day Free plan limit. Set to "0" to disable throttling on paid plans.
 *
 * Endpoints:
 *   - GET  /health
 *   - POST /push    (Header: Authorization: Bearer <SYNC_TOKEN>)
 *   - GET  /status  (Header: Authorization: Bearer <SYNC_TOKEN> OR ?token=<SYNC_TOKEN>)
 */

const JSON_HEADERS = {
  "content-type": "application/json; charset=utf-8",
  "cache-control": "no-store",
};

const DEFAULT_MIN_WRITE_INTERVAL_SEC = 95;
const FORCE_MIN_WRITE_INTERVAL_MS = 5000;
let lastWriteAt = 0;
let lastWrittenBody = null;

function getMinWriteIntervalMs(env) {
  if (env && env.MIN_WRITE_INTERVAL_SEC !== undefined && env.MIN_WRITE_INTERVAL_SEC !== "") {
    const parsed = Number(env.MIN_WRITE_INTERVAL_SEC);
    if (Number.isFinite(parsed) && parsed >= 0) {
      return parsed * 1000;
    }
  }
  return DEFAULT_MIN_WRITE_INTERVAL_SEC * 1000;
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

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    const minWriteIntervalMs = getMinWriteIntervalMs(env);

    if (request.method === "GET" && url.pathname === "/health") {
      return new Response(
        JSON.stringify({ ok: true, min_write_interval_sec: minWriteIntervalMs / 1000 }),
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

    return new Response(JSON.stringify({ error: "not_found" }), {
      status: 404,
      headers: JSON_HEADERS,
    });
  },
};

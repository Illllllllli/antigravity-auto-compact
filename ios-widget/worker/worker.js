/**
 * Antigravity Auto-Compact — Cloudflare Worker Status Relay
 *
 * Bindings required:
 *   - KV Namespace: STATUS_KV
 *   - Secret:       SYNC_TOKEN (set via `npx wrangler secret put SYNC_TOKEN`)
 *
 * Endpoints:
 *   - POST /push    (Header: Authorization: Bearer <SYNC_TOKEN>)
 *   - GET  /status  (Header: Authorization: Bearer <SYNC_TOKEN> OR ?token=<SYNC_TOKEN>)
 */

const JSON_HEADERS = {
  "content-type": "application/json; charset=utf-8",
  "cache-control": "no-store",
};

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

    if (request.method === "GET" && url.pathname === "/health") {
      return new Response(JSON.stringify({ ok: true }), { headers: JSON_HEADERS });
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
      try {
        JSON.parse(body);
      } catch {
        return new Response(JSON.stringify({ error: "invalid_json" }), {
          status: 400,
          headers: JSON_HEADERS,
        });
      }
      await env.STATUS_KV.put("latest", body, { expirationTtl: 86400 });
      return new Response(JSON.stringify({ ok: true }), { headers: JSON_HEADERS });
    }

    if (request.method === "GET" && (url.pathname === "/status" || url.pathname === "/")) {
      const raw = await env.STATUS_KV.get("latest");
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

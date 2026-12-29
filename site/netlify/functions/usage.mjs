// Opt-in usage counter for ENOPTIMIZER.
//   POST   the app says "I was used today" (only after the user switched sharing on)
//   DELETE the user switched sharing off: everything stored about that install is removed
//   GET    statistics for the owner, needs the ADMIN_KEY environment variable as a bearer token
// Stored per install: random id, version, package type, language, Windows version, first and last day, and
// a name only when the user allowed it separately. IP addresses are never stored.
import { createHash, timingSafeEqual } from "node:crypto";

const ID = /^[0-9a-f]{32}$/, DAY = 86400000, KEEP_DAYS = 35, KEEP_USER = 365, MAX_USERS = 500;
const json = (o, status = 200) => new Response(JSON.stringify(o), { status, headers: { "content-type": "application/json", "cache-control": "no-store" } });
const day = t => new Date(t).toISOString().slice(0, 10);
const text = (v, max) => typeof v === "string" ? v.replace(/[\p{C}<>]/gu, "").trim().slice(0, max) : "";
const sha = s => createHash("sha256").update(s).digest();
const count = (list, key) => { const o = {}; for (const x of list) o[x[key] || "?"] = (o[x[key] || "?"] || 0) + 1; return o; };

export async function handle(req, store, adminKey, now = Date.now()) {
  if (req.method === "GET") {
    if (!adminKey || adminKey.length < 24) return json({ error: "ADMIN_KEY is not set" }, 503);
    const given = (req.headers.get("authorization") || "").replace(/^Bearer /, "");
    if (!timingSafeEqual(sha(given), sha(adminKey))) return json({ error: "wrong key" }, 401);
    return json(await stats(store, now));
  }
  if (req.method !== "POST" && req.method !== "DELETE") return json({ error: "method" }, 405);
  let b; const raw = await req.text(); if (raw.length > 1000) return json({ error: "too large" }, 413);
  try { b = JSON.parse(raw); } catch { return json({ error: "json" }, 400); }
  if (!b || typeof b.id !== "string" || !ID.test(b.id)) return json({ error: "id" }, 400);
  if (req.method === "DELETE") {
    await Promise.all([store.delete("u/" + b.id), ...Array.from({ length: KEEP_DAYS + 1 }, (_, i) => store.delete(`d/${day(now - i * DAY)}/${b.id}`))]);
    return json({ ok: true });
  }
  const v = text(b.v, 20); if (!/^\d+\.\d+\.\d+/.test(v)) return json({ error: "version" }, 400);
  const old = await store.get("u/" + b.id, { type: "json" });
  await store.setJSON("u/" + b.id, { name: text(b.name, 40), v, kind: b.kind === "portable" ? "portable" : "setup", lang: text(b.lang, 5), os: text(b.os, 40), first: old?.first || day(now), last: day(now) });
  await store.set(`d/${day(now)}/${b.id}`, "1");
  return json({ ok: true });
}

async function stats(store, now) {
  const days = new Map(), last = new Map(), stale = [];
  for (const { key } of (await store.list({ prefix: "d/" })).blobs) {
    const [, d, id] = key.split("/"); if (now - Date.parse(d) > KEEP_DAYS * DAY) { stale.push(key); continue; }
    if (!days.has(d)) days.set(d, new Set()); days.get(d).add(id); if (!last.has(id) || last.get(id) < d) last.set(id, d);
  }
  const uniq = n => { const s = new Set(); for (let i = 0; i < n; i++) for (const id of days.get(day(now - i * DAY)) || []) s.add(id); return s; };
  const all = (await store.list({ prefix: "u/" })).blobs.map(b => b.key.slice(2)), month = uniq(30);
  const recent = [...last].sort((a, b) => a[1] < b[1] ? 1 : -1).slice(0, MAX_USERS).map(x => x[0]);
  const users = (await Promise.all(recent.map(id => store.get("u/" + id, { type: "json" })))).filter(Boolean);
  // Installs that were not seen for a year are forgotten.
  const quiet = all.filter(id => !last.has(id)).slice(0, 100), seen = await Promise.all(quiet.map(id => store.get("u/" + id, { type: "json" })));
  quiet.forEach((id, i) => { if (!seen[i] || now - Date.parse(seen[i].last) > KEEP_USER * DAY) stale.push("u/" + id); });
  await Promise.all(stale.slice(0, 500).map(k => store.delete(k)));
  return {
    total: all.length - stale.filter(k => k.startsWith("u/")).length, today: uniq(1).size, week: uniq(7).size, month: month.size,
    days: Array.from({ length: 30 }, (_, i) => { const d = day(now - (29 - i) * DAY); return { d, n: days.get(d)?.size || 0 }; }),
    versions: count(users, "v"), os: count(users, "os"), lang: count(users, "lang"), kinds: count(users, "kind"), users, limit: MAX_USERS
  };
}

export default async req => {
  const { getStore } = await import("@netlify/blobs");
  return handle(req, getStore({ name: "usage", consistency: "strong" }), Netlify.env.get("ADMIN_KEY"));
};
export const config = { path: "/api/usage", rateLimit: { windowLimit: 30, windowSize: 60, aggregateBy: ["ip", "domain"] } };

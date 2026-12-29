// Reads the newest official release: version, date, sizes and SHA-256 come from GitHub, never from a hand-written copy.
// Uses the public download pages, not the API, so shared build machines do not hit the request limit.
export const names = v => ({ setup: `ENOPTIMIZER-Setup-${v}.exe`, portable: `ENOPTIMIZER-Portable-${v}.zip` });
export async function latest(repo, get = fetch) {
  const base = `https://github.com/${repo}/releases`;
  const r = await get(`${base}/latest`, { redirect: "manual" }), to = r.headers.get("location") || "";
  const m = to.match(new RegExp(`^https://github\\.com/${repo}/releases/tag/v(\\d+\\.\\d+\\.\\d+)$`, "i"));
  if (!m) return null;
  const v = m[1], dir = `${base}/download/v${v}/`, n = names(v), c = await get(dir + "checksum.txt");
  if (!c.ok) throw new Error(`checksum.txt is missing in v${v}`);
  const sums = Object.fromEntries((await c.text()).trim().split(/\r?\n/).map(l => l.trim().split(/\s+\*?/).reverse()));
  const file = async name => {
    const h = await get(dir + name, { method: "HEAD" }), size = +h.headers.get("content-length");
    if (!h.ok || !(size > 1e6)) throw new Error(`${name} cannot be downloaded`);
    if (!/^[0-9a-f]{64}$/.test(sums[name] || "")) throw new Error(`checksum.txt has no line for ${name}`);
    return { name, url: dir + name, size, sha: sums[name], date: new Date(h.headers.get("last-modified") || Date.now()).toISOString().slice(0, 10) };
  };
  const setup = await file(n.setup), portable = await file(n.portable);
  return { version: v, date: setup.date, setup, portable, notes: `${base}/tag/v${v}`, published: true };
}

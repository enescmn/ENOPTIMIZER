// Builds the static site into dist/. No packages needed: node build.mjs
// On Netlify the newest GitHub release must exist, otherwise the build stops and the old site stays online.
import { cpSync, mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path"; import { fileURLToPath } from "node:url";
import { text } from "./text.mjs"; import { latest, names } from "./release.mjs";

const root = dirname(fileURLToPath(import.meta.url)), dist = join(root, "dist"), cfg = JSON.parse(readFileSync(join(root, "release.json"), "utf8")), repo = cfg.repository, gh = `https://github.com/${repo}`;
const esc = s => String(s).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");

let rel = null; try { rel = await latest(repo); } catch (e) { if (process.env.NETLIFY) throw e; console.warn("release:", e.message); }
if (!rel) {
  if (process.env.NETLIFY) throw new Error(`No published release in ${repo}. Publish a release first.`);
  const { version, date } = cfg.preview, n = names(version), f = k => ({ name: n[k], url: `${gh}/releases/download/v${version}/${n[k]}`, size: 0, sha: "", date });
  rel = { version, date, setup: f("setup"), portable: f("portable"), notes: `${gh}/releases`, published: false }; console.warn("PREVIEW: no release found, sizes and checksums are left out");
}

const mark = `<svg class="mark" viewBox="0 0 64 64" role="img" aria-label="ENOPTIMIZER"><path class="ring" pathLength="100" d="M54 32A22 22 0 1 0 46.14 48.85"/><path class="bar" pathLength="100" d="M15.8 32H54"/></svg>`;
const mb = (n, l) => (n / 1048576).toLocaleString(l, { maximumFractionDigits: 1 }) + " MB";
const shot = (t, name, alt, eager) => `<img src="/img/${name}-${t.lang}-1800.webp" srcset="/img/${name}-${t.lang}-900.webp 900w, /img/${name}-${t.lang}-1800.webp 1800w" sizes="(max-width: 1240px) 94vw, 1160px" width="1800" height="1125" alt="${esc(alt)}"${eager ? ' fetchpriority="high"' : ' loading="lazy" decoding="async"'}>`;

// CHANGELOG.md is the only version history: "## 1.0.0 - 2026-12-29" and its bullet points.
const history = () => readFileSync(join(root, "..", "CHANGELOG.md"), "utf8").split(/^## /m).slice(1).map(s => { const [head, ...body] = s.split("\n"), [version, date] = head.trim().split(" - "); const part = (body.join("\n").split(/^### /m).slice(1)).map(p => { const [h, ...r] = p.split("\n"); return [h.trim().toLowerCase(), r.filter(x => x.startsWith("- ")).map(x => x.slice(2).trim())]; }); return { version, date, items: Object.fromEntries(part) }; });

const page = (t, path, title, description, body, scripts = true) => `<!doctype html>
<html lang="${t.lang}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>${esc(title)}</title>
<meta name="description" content="${esc(description)}">
<meta name="theme-color" content="#0e0f11">
<meta name="color-scheme" content="dark">
<link rel="canonical" href="https://enoptimizer.netlify.app${path}">
<link rel="alternate" hreflang="tr" href="https://enoptimizer.netlify.app${path.includes("riva") || path.includes("gizli") ? text.tr.privacy : "/"}">
<link rel="alternate" hreflang="en" href="https://enoptimizer.netlify.app${path.includes("riva") || path.includes("gizli") ? text.en.privacy : "/en/"}">
<meta property="og:title" content="${esc(title)}">
<meta property="og:description" content="${esc(description)}">
<meta property="og:image" content="https://enoptimizer.netlify.app/img/og.png">
<meta property="og:type" content="website">
<link rel="icon" href="/img/icon-48.png" type="image/png">
<link rel="apple-touch-icon" href="/img/icon-180.png">
<link rel="stylesheet" href="/style.css">
${scripts ? '<script src="/site.js" defer></script>' : ""}
</head>
<body>
${body}
<footer>
<p>© 2026 ENOPTIMIZER. Tüm hakları saklıdır.</p>
<p>Developed by Enes Çimen.</p>
</footer>
</body>
</html>
`;
const top = (t, other, links) => `<header class="top"><a class="brand" href="${t.home}">${mark}<span>ENOPTIMIZER</span></a><nav>${links ? t.nav.map(([id, n]) => `<a href="#${id}">${n}</a>`).join("") : ""}<a class="lang" href="${other}" hreflang="${t.lang === "tr" ? "en" : "tr"}" lang="${t.lang === "tr" ? "en" : "tr"}">${t.other.label}</a></nav></header>`;

function home(t) {
  const [fId, sId, qId, dId] = t.nav.map(n => n[0]), v = { ...rel, dateText: new Date(rel.date + "T12:00:00Z").toLocaleDateString(t.locale, { day: "numeric", month: "long", year: "numeric" }) };
  const file = (f, h, p, btn, main) => `<div class="file"><h3>${h}</h3><p>${p}</p><a class="btn${main ? " main" : ""}" href="${f.url}">${btn}</a><dl><div><dt>${t.size}</dt><dd>${f.size ? mb(f.size, t.locale) : "–"}</dd></div><div><dt>${t.date}</dt><dd>${v.dateText}</dd></div></dl>${f.sha ? `<div class="sha"><span>SHA-256</span><code>${f.sha}</code><button type="button" data-copy="${f.sha}" data-done="${t.copied}">${t.copy}</button></div>` : ""}</div>`;
  return page(t, t.home, t.title, t.description, `${top(t, t.other.home, true)}
<main>
<section class="hero">
${mark}
<h1>ENOPTIMIZER</h1>
<p class="slogan">Your PC. Your Control.</p>
<div class="after">
<p class="intro">${t.intro}</p>
<div class="get"><a class="btn main" href="${rel.setup.url}">${t.getSetup}</a><a class="btn" href="${rel.portable.url}">${t.getPortable}</a></div>
<p class="meta">${t.meta(v)}</p>
</div>
</section>
<figure class="lead">${shot(t, "home", t.homeAlt, true)}<figcaption>${t.shotNote}</figcaption></figure>
<div id="${fId}">
${t.features.map(f => `<section class="feature"><div class="say"><h2>${f.h}</h2><p>${f.p}</p></div>${shot(t, f.img, f.alt)}</section>`).join("\n")}
</div>
<section class="narrow"><h2>${t.listTitle}</h2><dl class="rows">${t.list.map(([a, b]) => `<div><dt>${a}</dt><dd>${b}</dd></div>`).join("")}</dl><p class="fine">${t.listNote}</p></section>
<section class="narrow" id="${dId}"><h2>${t.getTitle} <span>${rel.version}</span></h2><div class="files">${file(rel.setup, t.setupH, t.setupP, t.getSetupLong, true)}${file(rel.portable, t.portableH, t.portableP, t.getPortableLong)}</div><p class="fine">${t.unsigned}</p><pre><code>Get-FileHash .\\${rel.setup.name}</code></pre></section>
<section class="narrow"><h2>${t.needsTitle}</h2><dl class="rows">${t.needs.map(([a, b]) => `<div><dt>${a}</dt><dd>${b}</dd></div>`).join("")}</dl></section>
<section class="narrow"><h2>${t.historyTitle}</h2>${history().slice(0, 6).map((h, i) => `<details${i ? "" : " open"}><summary><b>${h.version}</b> <time datetime="${h.date}">${new Date(h.date + "T12:00:00Z").toLocaleDateString(t.locale, { day: "numeric", month: "long", year: "numeric" })}</time></summary><ul>${(h.items[t.lang] || []).map(x => `<li>${esc(x)}</li>`).join("")}</ul></details>`).join("")}<p><a href="${gh}/releases">${t.historyMore}</a></p></section>
<section class="narrow" id="${sId}"><h2>${t.safeTitle}</h2><dl class="rows">${t.safe.map(([a, b]) => `<div><dt>${a}</dt><dd>${b}</dd></div>`).join("")}</dl><p><a href="${t.privacy}">${t.safeMore}</a></p></section>
<section class="narrow" id="${qId}"><h2>${t.faqTitle}</h2>${t.faq.map(([q, a]) => `<details><summary>${q}</summary><p>${a}</p></details>`).join("")}</section>
<section class="narrow contact"><h2>${t.contactTitle}</h2><p>${t.contact}</p><a class="btn" href="${gh}/issues">${t.contactBtn}</a></section>
</main>`);
}
const privacy = t => page(t, t.privacy, `${t.privacyTitle} | ENOPTIMIZER`, t.privacyBody[2][1].slice(0, 150), `${top(t, t.other.privacy)}<main class="doc"><h1>${t.privacyTitle}</h1>${t.privacyBody.map(([h, p]) => `<h2>${h}</h2><p>${p}</p>`).join("")}<p><a href="${gh}">GitHub</a></p></main>`, false);
const lost = page(text.tr, "/404", "404 | ENOPTIMIZER", text.tr.notFound[0], `${top(text.tr, "/en/")}<main class="doc lost"><h1>404</h1><p>${text.tr.notFound[0]}. <span lang="en">${text.en.notFound[0]}.</span></p><a class="btn" href="/">${text.tr.notFound[1]}</a></main>`, false);

rmSync(dist, { recursive: true, force: true });
for (const [p, h] of [["index.html", home(text.tr)], ["en/index.html", home(text.en)], ["gizlilik/index.html", privacy(text.tr)], ["en/privacy/index.html", privacy(text.en)], ["404.html", lost], ["robots.txt", "User-agent: *\nAllow: /\nSitemap: https://enoptimizer.netlify.app/sitemap.xml\n"], ["sitemap.xml", `<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">${["/", "/en/", "/gizlilik/", "/en/privacy/"].map(u => `<url><loc>https://enoptimizer.netlify.app${u}</loc></url>`).join("")}</urlset>`]]) { const f = join(dist, p); mkdirSync(dirname(f), { recursive: true }); writeFileSync(f, h); }
cpSync(join(root, "src"), dist, { recursive: true });
console.log(`site: version ${rel.version}, ${rel.published ? "from GitHub" : "preview"}`);

// Opening animation once per visit, soft reveal of sections, copy buttons. The page works without it.
const calm = matchMedia("(prefers-reduced-motion: reduce)").matches;
let seen = true; try { seen = sessionStorage.getItem("seen") === "1"; sessionStorage.setItem("seen", "1"); } catch {}
if (!calm && !seen && scrollY < 40 && !location.hash) document.documentElement.classList.add("play");
if (!calm && "IntersectionObserver" in window) {
  const o = new IntersectionObserver(es => es.forEach(e => { if (e.isIntersecting) { e.target.classList.add("in"); e.target.classList.remove("wait"); o.unobserve(e.target); } }), { rootMargin: "0px 0px -8% 0px" });
  document.querySelectorAll(".feature, .narrow").forEach(e => { if (e.getBoundingClientRect().top > innerHeight) { e.classList.add("wait"); o.observe(e); } });
}
document.querySelectorAll("[data-copy]").forEach(b => b.addEventListener("click", async () => { try { await navigator.clipboard.writeText(b.dataset.copy); const t = b.textContent; b.textContent = b.dataset.done; setTimeout(() => b.textContent = t, 1600); } catch {} }));

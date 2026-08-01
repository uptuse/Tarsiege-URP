#!/usr/bin/env python3
"""Build the HDRP-vs-URP comparison page from the latest capture.

Usage:
    python3 Tools/compare_hdrp_urp.py      # first: produces compare_out/metrics.json
    python3 Tools/build_parity_page.py     # then: produces compare_out/parity.html

Then publish compare_out/parity.html with the Artifact tool. To keep the existing link,
pass the previous artifact URL as `url` (see NOTES at the bottom of this file).

The page is fully self-contained: every screenshot is downscaled and inlined as a data URI,
so it renders on a phone with no external requests. Bookmarks are grouped automatically by
how close they are, and the two known-invalid reference plates are called out rather than
silently scored.
"""
import base64, json, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("TARSIEGE_COMPARE_OUT", os.path.join(HERE, "compare_out"))
HDRP = os.path.expanduser("~/Tarsiege/Screenshots/HDRP_Reference")
URP = os.path.expanduser("~/Tarsiege-URP/Screenshots")

# Reference plates that are themselves broken in the HDRP project. If a future session
# re-shoots them (see the gap-closing prompt, task 5), remove them from this set.
INVALID_REFERENCE = {
    "night_sky": "The HDRP plate is solid black — broken in HDRP before the port. URP renders a real star field.",
    "dusk": "The HDRP plate is bright daylight with a repositioned sun, never a dusk. URP's is the more correct image.",
}

IMG_WIDTH = 760
JPEG_QUALITY = 70


def load_metrics():
    path = os.path.join(OUT, "metrics.json")
    if not os.path.exists(path):
        sys.exit(f"No metrics at {path}. Run Tools/compare_hdrp_urp.py first.")
    return json.load(open(path))


def prepare_images(names):
    """Downscale both plates per bookmark and return {name: (hdrp_b64, urp_b64)}."""
    try:
        from PIL import Image
    except ImportError:
        sys.exit("Pillow is required: pip3 install pillow")
    tmp = os.path.join(OUT, "_web")
    os.makedirs(tmp, exist_ok=True)
    out = {}
    for n in names:
        pair = []
        for tag, d in (("h", HDRP), ("u", URP)):
            src = os.path.join(d, n + ".png")
            if not os.path.exists(src):
                pair.append(None)
                continue
            im = Image.open(src).convert("RGB")
            im = im.resize((IMG_WIDTH, int(im.height * IMG_WIDTH / im.width)), Image.LANCZOS)
            p = os.path.join(tmp, f"{n}_{tag}.jpg")
            im.save(p, quality=JPEG_QUALITY, optimize=True)
            pair.append(base64.b64encode(open(p, "rb").read()).decode())
        out[n] = tuple(pair)
    return out


def classify(m):
    """Group a bookmark by how close it is, so the page leads with what matched."""
    if m["bookmark"] in INVALID_REFERENCE:
        return "ref"
    d = abs(m["lum_ratio_urp_over_hdrp"] - 1)
    if d <= 0.10:
        return "ok"
    if d <= 0.20:
        return "warn"
    return "gap"


CSS = """<style>
  :root {
    --ground:#EDF1F3; --panel:#FFFFFF; --ink:#111A20; --ink-soft:#53687A;
    --rule:#CFDAE1; --accent:#B4702A; --ok:#2F7F63; --warn:#B0603A; --gap:#8A5AA8;
    --mono: ui-monospace, "SF Mono", Menlo, Consolas, monospace;
    --sans: system-ui, -apple-system, "Segoe UI", sans-serif;
  }
  @media (prefers-color-scheme: dark) {
    :root { --ground:#0B1116; --panel:#121B22; --ink:#DFE9EF; --ink-soft:#8CA3B3;
            --rule:#233039; --accent:#E3A353; --ok:#5FBE97; --warn:#E08B62; --gap:#B98FD6; }
  }
  :root[data-theme="dark"] { --ground:#0B1116; --panel:#121B22; --ink:#DFE9EF; --ink-soft:#8CA3B3;
            --rule:#233039; --accent:#E3A353; --ok:#5FBE97; --warn:#E08B62; --gap:#B98FD6; }
  :root[data-theme="light"] { --ground:#EDF1F3; --panel:#FFFFFF; --ink:#111A20; --ink-soft:#53687A;
            --rule:#CFDAE1; --accent:#B4702A; --ok:#2F7F63; --warn:#B0603A; --gap:#8A5AA8; }
  * { box-sizing:border-box; }
  body { margin:0; background:var(--ground); color:var(--ink); font-family:var(--sans);
         line-height:1.55; -webkit-text-size-adjust:100%; }
  .wrap { max-width:820px; margin:0 auto; padding:28px 16px 64px; }
  .eyebrow { font-family:var(--mono); font-size:.72rem; letter-spacing:.14em;
             text-transform:uppercase; color:var(--accent); margin:0 0 10px; }
  h1 { font-size:clamp(1.6rem,6vw,2.3rem); line-height:1.12; margin:0 0 12px;
       letter-spacing:-.02em; text-wrap:balance; }
  .lede { margin:0 0 26px; color:var(--ink-soft); font-size:1.02rem; max-width:62ch; }
  .readouts { display:grid; grid-template-columns:repeat(3,1fr); gap:1px; background:var(--rule);
              border:1px solid var(--rule); border-radius:10px; overflow:hidden; margin-bottom:34px; }
  .readouts div { background:var(--panel); padding:14px 10px; text-align:center; }
  .readouts dt { font-family:var(--mono); font-size:.63rem; letter-spacing:.1em;
                 text-transform:uppercase; color:var(--ink-soft); margin-bottom:6px; }
  .readouts dd { margin:0; font-family:var(--mono); font-size:1.22rem;
                 font-variant-numeric:tabular-nums; color:var(--accent); }
  .readouts dd small { font-size:.7rem; color:var(--ink-soft); }
  .group { margin-bottom:44px; }
  .group-head { border-top:2px solid var(--ink); padding-top:12px; margin-bottom:20px; }
  .group-head h2 { font-size:1.12rem; margin:0 0 4px; letter-spacing:-.01em; }
  .group-head p { margin:0; color:var(--ink-soft); font-size:.92rem; max-width:58ch; }
  .plates { display:flex; flex-direction:column; gap:22px; }
  .plate { background:var(--panel); border:1px solid var(--rule); border-radius:12px; padding:14px; }
  .plate-head { display:flex; align-items:baseline; justify-content:space-between; gap:10px;
                flex-wrap:wrap; margin-bottom:10px; }
  .plate-head h3 { margin:0; font-family:var(--mono); font-size:.95rem; letter-spacing:.02em; }
  .chip { font-family:var(--mono); font-size:.62rem; letter-spacing:.08em; text-transform:uppercase;
          padding:3px 8px; border-radius:99px; border:1px solid currentColor; }
  .is-ok { color:var(--ok); } .is-warn { color:var(--warn); }
  .is-gap { color:var(--gap); } .is-ref { color:var(--ink-soft); }
  .readout { display:flex; gap:20px; margin:0 0 12px; padding-bottom:10px;
             border-bottom:1px solid var(--rule); }
  .readout dt { font-family:var(--mono); font-size:.6rem; letter-spacing:.09em;
                text-transform:uppercase; color:var(--ink-soft); }
  .readout dd { margin:2px 0 0; font-family:var(--mono); font-size:1rem;
                font-variant-numeric:tabular-nums; }
  figure { margin:0; display:flex; flex-direction:column; gap:6px; }
  .shot { position:relative; line-height:0; border-radius:7px; overflow:hidden; }
  .shot img { width:100%; height:auto; display:block; }
  .tag { position:absolute; left:8px; top:8px; font-family:var(--mono); font-size:.62rem;
         letter-spacing:.1em; padding:3px 7px; border-radius:4px; background:rgba(8,12,16,.72);
         color:#F2F7FA; line-height:1.4; }
  .tag-u { background:rgba(150,90,20,.82); }
  .note { margin:11px 0 0; font-size:.88rem; color:var(--ink-soft); }
  footer { border-top:1px solid var(--rule); padding-top:16px; color:var(--ink-soft); font-size:.84rem; }
  footer p { margin:0 0 8px; max-width:62ch; }
  @media (min-width:680px) { figure { flex-direction:row; } .shot { flex:1; } }
</style>"""


def main():
    metrics = load_metrics()
    by_name = {m["bookmark"]: m for m in metrics}
    images = prepare_images(list(by_name))

    valid = [m for m in metrics if m["bookmark"] not in INVALID_REFERENCE]
    br = sum(abs(m["lum_ratio_urp_over_hdrp"] - 1) for m in valid) / max(1, len(valid))
    px = sum(m["mean_abs_diff"] / 255 for m in valid) / max(1, len(valid))
    within10 = sum(1 for m in valid if abs(m["lum_ratio_urp_over_hdrp"] - 1) <= 0.10)

    # Frame cost is measured separately; override via env so the page never states a stale number.
    gpu = os.environ.get("TARSIEGE_SHOWCASE_GPU", "?")

    labels = {"ok": "within tolerance", "warn": "close", "gap": "outside tolerance",
              "ref": "no valid reference"}

    def plate(m):
        n = m["bookmark"]
        g = classify(m)
        h_b64, u_b64 = images.get(n, (None, None))
        if not h_b64 or not u_b64:
            return ""
        ratio = "n/a" if g == "ref" else f"{m['lum_ratio_urp_over_hdrp']:.3f}"
        note = INVALID_REFERENCE.get(n, "")
        note_html = f'<p class="note">{note}</p>' if note else ""
        return f"""
      <article class="plate">
        <header class="plate-head">
          <h3>{n.replace('_', ' ')}</h3>
          <span class="chip is-{g}">{labels[g]}</span>
        </header>
        <dl class="readout">
          <div><dt>luminance ratio</dt><dd>{ratio}</dd></div>
          <div><dt>mean &#916; / 255</dt><dd>{m['mean_abs_diff']:.1f}</dd></div>
        </dl>
        <figure>
          <div class="shot"><img src="data:image/jpeg;base64,{h_b64}" alt="{n} in HDRP" loading="lazy"><span class="tag">HDRP</span></div>
          <div class="shot"><img src="data:image/jpeg;base64,{u_b64}" alt="{n} in URP" loading="lazy"><span class="tag tag-u">URP</span></div>
        </figure>
        {note_html}
      </article>"""

    groups = [
        ("Matched", f"{within10} of {len(valid)} bookmarks sit within ten percent of the reference.", ["ok"]),
        ("Close", "Within twenty percent — visible side by side, not in motion.", ["warn"]),
        ("Outstanding", "What remains traces to what HDRP still does better, not to calibration.", ["gap"]),
        ("Invalid reference", "These HDRP plates were already broken before the port, so no ratio is meaningful.", ["ref"]),
    ]
    order = ["ok", "warn", "gap", "ref"]
    ranked = sorted(metrics, key=lambda m: (order.index(classify(m)), m["mean_abs_diff"]))

    sections = ""
    for title, blurb, keys in groups:
        items = "".join(plate(m) for m in ranked if classify(m) in keys)
        if not items:
            continue
        sections += f"""
    <section class="group">
      <div class="group-head"><h2>{title}</h2><p>{blurb}</p></div>
      <div class="plates">{items}</div>
    </section>"""

    html = f"""<title>Tarsiege &mdash; HDRP vs URP parity</title>
{CSS}

<div class="wrap">
  <p class="eyebrow">Tarsiege &middot; render parity</p>
  <h1>HDRP reference vs the URP port</h1>
  <p class="lede">Every bookmark shot from identical world coordinates in both projects, so the
  pairs are like&#8209;for&#8209;like. HDRP is the reference; URP is the port.</p>

  <dl class="readouts">
    <div><dt>pixel similarity</dt><dd>{100*(1-px):.1f}<small>%</small></dd></div>
    <div><dt>brightness match</dt><dd>{100*(1-br):.1f}<small>%</small></dd></div>
    <div><dt>Showcase GPU</dt><dd>{gpu}<small>ms</small></dd></div>
  </dl>
{sections}
  <footer>
    <p>Ratio is mean URP luminance over mean HDRP luminance; 1.000 is a perfect match.
    Mean &#916; is average absolute per&#8209;pixel difference on a 0&ndash;255 scale. Aggregates
    exclude bookmarks whose HDRP reference plate is known broken.</p>
    <p>Frame cost is measured from the in&#8209;game harness at 1920&#215;1080 with the editor
    closed, read from <span style="font-family:var(--mono)">gpu=</span> rather than wall&#8209;clock,
    which the 120&#160;Hz display quantises.</p>
  </footer>
</div>
"""
    dest = os.path.join(OUT, "parity.html")
    open(dest, "w").write(html)
    print(f"wrote {dest}  ({os.path.getsize(dest)//1024} KB)")
    print(f"pixel similarity {100*(1-px):.1f}%   brightness match {100*(1-br):.1f}%   "
          f"within10 {within10}/{len(valid)}")


if __name__ == "__main__":
    main()

# NOTES
# Publishing: use the Artifact tool on compare_out/parity.html.
#   - To UPDATE the existing page (keeps the same link), pass its URL as `url`:
#       https://claude.ai/code/artifact/189cb2e8-e02e-486d-a813-46f16596ed3f
#   - Omitting `url` from a session that did not publish it mints a NEW link instead.
# Set TARSIEGE_SHOWCASE_GPU to the measured gpu= figure before running, e.g.
#   TARSIEGE_SHOWCASE_GPU=7.5 python3 Tools/build_parity_page.py

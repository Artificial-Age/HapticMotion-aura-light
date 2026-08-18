#!/usr/bin/env node
/**
 * build.mjs — generate index.html (the HyperFrames composition) from script.json.
 *
 * Scene timing comes straight from script.json's start/duration. After you
 * synthesise the voiceover, run scripts/build-timeline.mjs first so those
 * numbers come from real WAV durations instead of the script's timecodes.
 *
 * Deterministic by design: no Date.now(), no Math.random(), no network.
 */

import { readFileSync, writeFileSync, existsSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";

const HERE = dirname(fileURLToPath(import.meta.url));
const script = JSON.parse(readFileSync(join(HERE, "script.json"), "utf8"));
const { width: W, height: H } = script.canvas;

/* ---------- CLI ----------
   node build.mjs                                  → index.html, the whole film
   node build.mjs --only the-frame,bresenham       → a subset, rebased to t=0
   node build.mjs --only saves --out preview.html  → subset to a named file
   Subsets keep every scene's own design and timing but restart the clock, so
   you can render 30 seconds instead of 18 minutes while iterating.           */
const argv = process.argv.slice(2);
const flag = (name) => {
  const i = argv.indexOf(name);
  return i === -1 ? null : argv[i + 1];
};
const only = flag("--only");
const outName = flag("--out") || (only ? "preview.html" : "index.html");

let scenes = script.scenes;

/* timeline.json, when present, is authoritative: it carries scene lengths
   measured from the real voiceover WAVs rather than the script's timecodes.
   Regenerate it with scripts/build-timeline.mjs after synthesising audio.   */
const timelinePath = join(HERE, "timeline.json");
if (existsSync(timelinePath)) {
  const timed = JSON.parse(readFileSync(timelinePath, "utf8"));
  const byId = new Map(timed.scenes.map((r) => [r.id, r]));
  scenes = scenes.map((s) => {
    const r = byId.get(s.id);
    return r ? { ...s, start: r.start, duration: r.duration } : s;
  });
  console.log(`using timeline.json (voiceover-derived timing, ${timed.gapSeconds}s gap)`);
}

if (only) {
  const want = only.split(",").map((x) => x.trim()).filter(Boolean);
  const missing = want.filter((id) => !scenes.some((s) => s.id === id));
  if (missing.length) throw new Error(`No such scene id(s): ${missing.join(", ")}`);
  let cursor = 0;
  scenes = want.map((id) => {
    const s = { ...scenes.find((x) => x.id === id) };
    s.start = cursor;
    cursor += s.duration;
    return s;
  });
}

const total = scenes[scenes.length - 1].start + scenes[scenes.length - 1].duration;

/* ---------- helpers ---------- */

const esc = (s = "") =>
  String(s).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");

const round = (n) => Math.round(n * 1000) / 1000;

/* ---------- shared scene furniture ---------- */

const TRACES = `
<div class="traces" data-anim="traces"><svg viewBox="0 0 780 2160" preserveAspectRatio="none">
  <path d="M780 210 H610 L560 260 H430"/><circle cx="424" cy="260" r="6"/>
  <path d="M780 400 H660 L620 440 H470"/><circle cx="464" cy="440" r="6"/>
  <path d="M780 660 H700 L650 610 H520 L480 650 H360"/><circle cx="354" cy="650" r="6"/>
  <path d="M780 900 H640 L600 940 H500"/><circle cx="494" cy="940" r="6"/>
  <path d="M780 1180 H690 L640 1130 H540"/><circle cx="534" cy="1130" r="6"/>
  <path d="M780 1440 H620 L580 1480 H420"/><circle cx="414" cy="1480" r="6"/>
  <path d="M780 1700 H700 L660 1660 H560 L520 1700 H430"/><circle cx="424" cy="1700" r="6"/>
  <path d="M780 1930 H650 L610 1890 H500"/><circle cx="494" cy="1890" r="6"/>
</svg></div>`;

/**
 * The paper, the dot fields, the corner marks and the circuit traces are
 * identical in every scene, so they are mounted ONCE as a persistent layer
 * underneath the whole film rather than rebuilt per scene. That keeps the
 * "heavy overlay" (radial-gradient / mask) count at 3 instead of 147 — the
 * count the renderer warns about — and it makes the cuts feel continuous,
 * because only the content changes across a cut.
 */
const backgroundLayer = (total) => `
    <div id="bg" class="bg clip" data-start="0" data-duration="${round(total)}" data-track-index="0">
      <div class="dots" data-anim="dots"></div>
      <div class="dots dots--bl" data-anim="dots"></div>
      ${TRACES}
      <div class="mark mark--tl" data-anim="mark">
        <div class="mark__slashes"><i></i><i></i><i></i><i></i><i></i></div>
        <div class="mark__bracket"></div>
      </div>
      <div class="mark mark--br" data-anim="mark">
        <div class="mark__slashes"><i></i><i></i><i></i><i></i><i></i></div>
        <div class="mark__bracket"></div>
      </div>
      <div class="tick tick--t" data-anim="tick"><i></i><b></b></div>
      <div class="tick tick--b" data-anim="tick"><i></i><b></b></div>
    </div>`;

const stamp = (scene) =>
  `<div class="stamp" data-anim="stamp">${esc(scene.stamp)} &nbsp;·&nbsp; ${esc(scene.tc)}</div>`;

/* ---------- block renderers ---------- */

const feature = (f) => `
  <div class="feature" data-anim="stagger">
    <div class="feature__icon">${f.icon}</div>
    <div class="feature__label">${esc(f.label)}</div>
  </div>`;

const blocks = {
  kicker: (b) => `<div class="kicker" data-anim="rise">${esc(b.text)}</div>`,
  h1: (b) => `<h1 class="h1" data-anim="rise">${esc(b.text)}</h1>`,
  h2: (b) => `<h2 class="h2" data-anim="rise">${esc(b.text)}</h2>`,
  h3: (b) => `<h3 class="h3" data-anim="rise">${esc(b.text)}</h3>`,
  "mono-h2": (b) => `<div class="mono-h2" data-anim="rise">${esc(b.text)}</div>`,
  lede: (b) => `<p class="lede" data-anim="rise">${esc(b.text)}</p>`,
  foot: (b) => `<p class="foot" data-anim="rise">${esc(b.text)}</p>`,
  rule: (b) => `<div class="rule" data-anim="rule" style="width:${b.width || "46rem"}"></div>`,

  chips: (b) => `
    <div class="chips">${b.items
      .map(
        (c) => `<div class="chip${b.mod === "ghost" ? " chip--ghost" : ""}" data-anim="stagger">
        <div class="chip__k">${esc(c.k)}</div><div class="chip__v">${esc(c.v)}</div></div>`
      )
      .join("")}</div>`,

  rows: (b) => `
    <div class="rows">${b.items
      .map(
        (r) => `<div class="row${r.mod ? " row--" + r.mod : ""}" data-anim="stagger">
        <div class="row__k">${esc(r.k)}</div><div class="row__v">${esc(r.v)}</div></div>`
      )
      .join("")}</div>`,

  steps: (b) => `
    <div class="steps${b.mono ? " steps--mono" : ""}">${b.items
      .map(
        (t, i) => `<div class="step" data-anim="stagger">
        <div class="step__n">${String(i + 1).padStart(2, "0")}</div>
        <div class="step__t">${esc(t)}</div></div>`
      )
      .join("")}</div>`,

  flow: (b) => `
    <div class="flow">${b.nodes
      .map(
        (n, i) => `${i ? '<div class="arrow" data-anim="arrow"></div>' : ""}
        <div class="node" data-anim="stagger">
          <div class="node__k">${esc(n.k)}</div>
          <div class="node__v">${esc(n.v)}</div>
          <div class="node__sub">${esc(n.sub || "")}</div>
        </div>`
      )
      .join("")}</div>`,

  bits: (b) => `
    <div class="bits">${b.items
      .map(
        (x) => `<div class="bit${x.on ? " bit--on" : ""}" data-anim="stagger">
        <div class="bit__n">${esc(x.n)}</div><div class="bit__l">${esc(x.l)}</div></div>`
      )
      .join("")}</div>`,

  packet: (b) => `
    <div class="packet">${b.segs
      .map(
        (s) => `<div class="seg${s.mod ? " seg--" + s.mod : ""}" style="flex:${s.flex}" data-anim="seg">
        <div class="seg__k">${esc(s.k)}</div><div class="seg__v">${esc(s.v)}</div></div>`
      )
      .join("")}</div>`,

  shades: (b) => `
    <div class="shades">${b.items
      .map((v, i) => `<div class="shade shade--${i}" data-anim="stagger">${esc(v)}</div>`)
      .join("")}</div>`,

  meter: (b) => `
    <div class="meter">
      <div class="meter__bar"><div class="meter__used" style="width:${b.used}%" data-anim="meter"></div></div>
      <div class="meter__legend" data-anim="rise">
        <span>${esc(b.usedLabel)}</span><span>${esc(b.freeLabel)}</span><span>${esc(b.totalLabel)}</span>
      </div>
    </div>`,

  stair: (b) => `
    <div class="stair">${b.items
      .map(
        (s) => `<div class="stair__col">
        <div class="stair__n">${esc(s.n)}</div>
        <div class="stair__bar${s.h > 70 ? " stair__bar--hi" : ""}" style="height:${round((s.h / 100) * 30)}rem" data-anim="stair"></div>
      </div>`
      )
      .join("")}</div>
    <div class="stair__avg" data-anim="rise">${esc(b.avg)}</div>`,

  duo: (b) => `
    <div class="duo">${b.cols
      .map(
        (c) => `<div class="duo__col${c.mod ? " duo__col--" + c.mod : ""}" data-anim="stagger">
        <div class="duo__tag">${esc(c.tag)}</div>
        <div class="duo__head">${esc(c.head)}</div>
        ${c.num ? `<div class="duo__num">${esc(c.num)}</div>` : ""}
        <div class="duo__list">${(c.items || []).map((i) => `<div class="duo__item">${esc(i)}</div>`).join("")}</div>
      </div>`
      )
      .join("")}</div>`,

  endRows: (b) => `
    <div class="end__rows">${b.items
      .map((r) => `<div class="end__row" data-anim="stagger"><b>${esc(r.k)}</b><span>${esc(r.v)}</span></div>`)
      .join("")}</div>`,

  features: (b) => `<div class="features">${b.items.map(feature).join("")}</div>`,

  math: (b) => `
    <div class="math">${b.rows
      .map((r) => {
        if (r.mod === "circled")
          return `<div class="math__row math__row--lg" data-anim="mathrow">
            <span class="circled">${esc(r.text)}<span class="circled__ring" data-anim="ring"></span></span>
            ${r.note ? `<span class="math__note">${esc(r.note)}</span>` : ""}
          </div>`;
        if (r.mod === "strike")
          return `<div class="math__row math__row--mute" data-anim="mathrow">
            <span class="strike">${esc(r.text)}<span class="strike__bar" data-anim="strikebar"></span></span>
          </div>`;
        const cls = r.mod === "lg" ? " math__row--lg" : r.mod === "mute" ? " math__row--mute" : "";
        return `<div class="math__row${cls}" data-anim="mathrow">${esc(r.text)}${
          r.note ? `<span class="math__note">${esc(r.note)}</span>` : ""
        }</div>`;
      })
      .join("")}</div>`,
};

/* ---------- scene renderers ---------- */

function renderGraphic(scene) {
  const body = (scene.blocks || [])
    .map((b) => {
      const fn = blocks[b.type];
      if (!fn) throw new Error(`Unknown block type "${b.type}" in scene "${scene.id}"`);
      return fn(b);
    })
    .join("\n");
  return `<div class="scene__body">\n${body}\n</div>`;
}

function renderSlate(scene) {
  return `
  <div class="slate">
    <div class="slate__box">
      <div class="slate__tag" data-anim="rise">Live footage &nbsp;·&nbsp; ${esc(scene.tc)} &nbsp;·&nbsp; ${scene.duration}s</div>
      <div class="slate__dir" data-anim="rise">${esc(scene.visual)}</div>
      <div class="slate__vo" data-anim="rise">${esc(scene.narration)}</div>
    </div>
  </div>`;
}

const sceneHtml = (s) => `
    <section class="clip scene" id="sc-${s.id}"
             data-start="${round(s.start)}" data-duration="${round(s.duration)}" data-track-index="1">
      ${stamp(s)}
      ${s.kind === "footage" ? renderSlate(s) : renderGraphic(s)}
    </section>`;

const rendered = scenes.map((s) => ({ scene: s, html: sceneHtml(s) }));

/* ---------- GSAP timeline ---------- */
/* Every tween is positioned at an absolute time on the root timeline:
   scene.start + offset. Only render-safe properties are animated.       */

function timelineFor(s, html) {
  const t = s.start;
  const q = (sel) => `#sc-${s.id} ${sel}`;
  const lines = [];
  // Only emit a tween when the scene actually contains that hook — GSAP warns
  // on every selector that matches nothing, and validate treats the noise as risk.
  const add = (sel, vars, at) => {
    const hook = sel.match(/data-anim="([a-z]+)"/);
    if (hook && !html.includes(`data-anim="${hook[1]}"`)) return;
    // single-quote the attribute selector so it nests inside the JS string literal
    lines.push(`  tl.from("${q(sel).replace(/"/g, "'")}", ${JSON.stringify(vars)}, ${round(at)});`);
  };

  add('[data-anim="stamp"]', { opacity: 0, x: -16, duration: 0.45 }, t + 0.15);
  // primary content
  add('[data-anim="rise"]', { opacity: 0, y: 34, duration: 0.62, stagger: 0.13 }, t + 0.18);
  add('[data-anim="rule"]', { scaleX: 0, duration: 0.6 }, t + 0.42);
  add('[data-anim="arrow"]', { scaleX: 0, duration: 0.5, stagger: 0.12 }, t + 0.6);
  add('[data-anim="seg"]', { scaleX: 0, duration: 0.55, stagger: 0.1 }, t + 0.45);
  add('[data-anim="meter"]', { scaleX: 0, duration: 0.9 }, t + 0.5);
  add('[data-anim="stair"]', { scaleY: 0, duration: 0.45, stagger: 0.07 }, t + 0.5);

  // staggered items spread across the front half of the scene so reveals
  // land under the narration instead of all at the cut
  const spread = Math.min(Math.max(s.duration * 0.28, 0.5), 3.2);
  const n = 6; // stagger budget is per-element inside GSAP
  add('[data-anim="stagger"]', { opacity: 0, y: 26, duration: 0.55, stagger: round(spread / n) }, t + 0.34);

  // the number beats reveal one line at a time, matched to the VO cadence
  const mathSpread = Math.min(Math.max(s.duration * 0.4, 0.8), 6);
  add('[data-anim="mathrow"]', { opacity: 0, y: 30, duration: 0.6, stagger: round(mathSpread / 3) }, t + 0.3);
  add('[data-anim="ring"]', { opacity: 0, scale: 0.55, duration: 0.7 }, t + Math.min(s.duration * 0.55, 5));
  add('[data-anim="strikebar"]', { scaleX: 0, duration: 0.45 }, t + Math.min(s.duration * 0.42, 4));

  return lines.join("\n");
}

/* ---------- emit ---------- */

const html = `<!doctype html>
<html lang="en">
  <head>
    <meta charset="UTF-8" />
    <meta name="viewport" content="width=${W}, height=${H}" />
    <title>GameBoy ESP — ${Math.floor(total / 60)}:${String(Math.round(total % 60)).padStart(2, "0")}</title>
    <link rel="stylesheet" href="./assets/theme.css" />
    <script src="./assets/vendor/gsap.min.js"></script>
  </head>
  <body>
    <!-- GENERATED BY build.mjs — edit script.json or theme.css, then re-run: node build.mjs -->
    <div
      id="root"
      data-composition-id="main"
      data-start="0"
      data-duration="${round(total)}"
      data-width="${W}"
      data-height="${H}"
    >
${backgroundLayer(total)}
${rendered.map((r) => r.html).join("\n")}
    </div>

    <script>
      window.__timelines = window.__timelines || {};
      const tl = gsap.timeline({ paused: true });
  tl.from(".bg [data-anim='dots']", {"opacity":0,"duration":0.8}, 0);
  tl.from(".bg [data-anim='traces']", {"opacity":0,"duration":1}, 0.1);
  tl.from(".bg [data-anim='mark']", {"opacity":0,"x":-24,"duration":0.6,"stagger":0.08}, 0);
  tl.from(".bg [data-anim='tick']", {"opacity":0,"scaleX":0,"duration":0.7,"stagger":0.1}, 0.15);
${rendered.map((r) => timelineFor(r.scene, r.html)).join("\n")}
      window.__timelines["main"] = tl;
    </script>
  </body>
</html>
`;

writeFileSync(join(HERE, outName), html, "utf8");

const graphic = scenes.filter((s) => s.kind === "graphic").length;
console.log(
  `${outName} written — ${scenes.length} scenes (${graphic} graphic, ${scenes.length - graphic} footage slates), ` +
    `${Math.floor(total / 60)}:${String(Math.round(total % 60)).padStart(2, "0")} at ${W}x${H}`
);

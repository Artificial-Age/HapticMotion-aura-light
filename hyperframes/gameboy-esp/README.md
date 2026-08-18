# GameBoy ESP — presentation composition

The graphics layer for the 17:52 GameBoy ESP video: a HyperFrames composition at
**3840 × 2160 (16:9 4K)** in the light technical style — near-white paper, dot-matrix
field, hairline rules and corner slash marks, heavy Archivo display type, JetBrains
Mono for every number.

Built to be cut against live footage, not to replace it. Of the 49 scenes, **36 are
designed graphic frames** (the maths beats, the core split, the packet anatomy, the
Bresenham staircase, the end card) and **13 are footage slates** — clearly marked
dashed placeholders carrying the shot direction and the VO line, so the timeline is a
complete edit spine you drop your shots into.

## Files

| Path | What it is |
|---|---|
| `script.json` | **Source of truth.** Every scene: timecode, narration, shot direction, and the on-screen blocks. Edit this, not the HTML. |
| `build.mjs` | Generates `index.html` from `script.json`. |
| `index.html` | Generated composition — the full 17:52 timeline. Do not hand-edit. |
| `compositions/title-card.html` | Standalone 6s hero card (the reference frame). Render or still it on its own. |
| `assets/theme.css` | The design system: palette, furniture, and every block layout. |
| `assets/fonts/` | Archivo + JetBrains Mono (variable, latin subset), vendored so renders never touch the network. |
| `assets/vendor/gsap.min.js` | GSAP 3.14.2, vendored. |
| `scripts/build-timeline.mjs` | Re-derives scene timing from the synthesised voiceover WAVs. |

## Build

```powershell
node build.mjs                                    # whole film -> index.html
node build.mjs --only the-frame,bresenham         # subset -> preview.html, rebased to t=0
node build.mjs --only saves --out one-scene.html
```

Subsets exist so you can iterate on 30 seconds instead of 18 minutes. Every scene keeps
its own design and length; only the clock restarts.

## Check and render

Use the shared CLI — do not `npm i hyperframes` in here:

```powershell
$HF = "P:\Skill\tools\hyperframes\node_modules\hyperframes\bin\hyperframes.mjs"

node $HF check .                                            # lint + runtime + layout + motion + contrast
node $HF snapshot . --at 192,310,730 -o snapshots           # stills + a contact sheet, for eyeballing
node $HF render . -o render_draft.mp4 -f 24 -q draft        # fast pass
node $HF render . -o render.mp4       -f 30 -q high         # delivery pass
node $HF render . -c ./compositions/title-card.html -o title.mp4 -f 30 -q high
```

Rendering 4K is not free: a 1:23 slice took ~2m10s on 4 cores at draft, so budget
roughly half an hour for the full 17:52 and more at `-q high`. Raise `-w` on a machine
with cores to spare.

### Current state

`node $HF check .` passes with **0 errors**. Two warnings remain and are expected:
`composition_file_too_large` and `timeline_track_too_dense` both say "split this into
sub-compositions." They are authoring-ergonomics advice, and this file is generated —
you edit `script.json`, never the 987 lines of HTML — so the advice does not apply.
The warning that *did* matter, `composition_heavy_overlay_count_high` (the documented
cause of all-black captures), is fixed: the paper, dot fields, traces and corner marks
are mounted **once** as a persistent `#bg` layer on track 0 instead of being rebuilt in
all 49 scenes, which took the heavy-overlay count from 147 to 3.

## Timing it to the voiceover

`script.json` ships with `start`/`duration` cut straight from the script's timecodes.
Those are estimates. Once F5 has produced one WAV per scene:

```powershell
# after synth, from this folder
node scripts\build-timeline.mjs --dir scenes --gap 0.4
node build.mjs
```

`build-timeline.mjs` probes each `scenes\NN_<scene-id>.wav` with ffprobe and writes
`timeline.json`; `build.mjs` prefers that file over the script timecodes whenever it
exists. Scenes with no WAV yet keep their timecode, so a partial synth still builds.

**The `--gap` you pass here must equal the silence you insert when concatenating
`vo.wav`.** A mismatch between the two is the classic scene/audio desync.

Scene ids for the WAV filenames are in `script.json` and are already in script order,
so `01_cold-open.wav`, `02_not-a-clone.wav`, and so on — the same naming the VoiceForge
synth loop produces.

## Mixing

```bash
ffmpeg -i render.mp4 -i vo.wav -c:v copy -c:a aac -b:a 192k -shortest final.mp4
```

## Editing the content

Everything on screen comes from `script.json`. A scene is a list of blocks, rendered in
order down the frame:

`kicker` · `h1` · `h2` · `h3` · `mono-h2` · `lede` · `foot` · `rule` · `chips` · `rows`
· `steps` · `flow` · `bits` · `packet` · `shades` · `meter` · `stair` · `duo` ·
`endRows` · `math` · `features`

`math` rows take a `mod`: `mute`, `lg`, `strike` (red rule drawn through it) or
`circled` (the hand-drawn ellipse, used for `16,743 µs` and `59.7275`). `chips` and
`duo` columns take `mod: "ghost"` and `mod: "bad"` respectively.

Setting a scene's `kind` to `footage` turns it into a slate; `graphic` renders its
blocks. Add a block type by adding a renderer to the `blocks` map in `build.mjs` and a
matching rule in `assets/theme.css`.

Re-run `node build.mjs` and `node $HF check .` after any change.

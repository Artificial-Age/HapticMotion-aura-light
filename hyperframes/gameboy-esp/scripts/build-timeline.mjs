#!/usr/bin/env node
/**
 * build-timeline.mjs — re-derive scene timing from the synthesised voiceover.
 *
 * script.json ships with start/duration cut from the VO script's timecodes.
 * Those are estimates. Once F5 has produced one WAV per scene, the real clock
 * is the audio: this probes each WAV with ffprobe and writes timeline.json,
 * which build.mjs prefers over the script's timecodes when present.
 *
 *   node scripts/build-timeline.mjs                  # scenes/ , 0s gap
 *   node scripts/build-timeline.mjs --dir scenes --gap 0.4
 *
 * WAV naming matches the VoiceForge synth loop: scenes/01_cold-open.wav
 * (index, zero-padded to 2, underscore, scene id).
 *
 * IMPORTANT: whatever gap you pass here must match the silence you insert
 * when concatenating vo.wav. A mismatch is the classic scene/audio desync.
 */

import { readFileSync, writeFileSync, existsSync } from "node:fs";
import { execFileSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import { dirname, join, resolve } from "node:path";

const HERE = dirname(fileURLToPath(import.meta.url));
const ROOT = resolve(HERE, "..");

const argv = process.argv.slice(2);
const flag = (n, d) => {
  const i = argv.indexOf(n);
  return i === -1 ? d : argv[i + 1];
};
const audioDir = resolve(ROOT, flag("--dir", "scenes"));
const gap = Number(flag("--gap", "0"));

const script = JSON.parse(readFileSync(join(ROOT, "script.json"), "utf8"));

function probe(file) {
  const out = execFileSync(
    "ffprobe",
    ["-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", file],
    { encoding: "utf8" }
  );
  const d = Number(String(out).trim());
  if (!Number.isFinite(d) || d <= 0) throw new Error(`ffprobe returned no duration for ${file}`);
  return d;
}

const round = (n) => Math.round(n * 1000) / 1000;

let cursor = 0;
let missing = 0;
const timeline = script.scenes.map((scene, i) => {
  const name = `${String(i + 1).padStart(2, "0")}_${scene.id}.wav`;
  const wav = join(audioDir, name);

  let duration;
  let source;
  if (existsSync(wav)) {
    duration = probe(wav);
    source = "wav";
  } else {
    // Keep the script's timecode so a partial synth still produces a usable
    // timeline instead of collapsing the scene to zero.
    duration = scene.duration;
    source = "timecode";
    missing++;
  }

  const row = {
    id: scene.id,
    start: round(cursor),
    end: round(cursor + duration),
    duration: round(duration),
    source,
    wav: name,
    kind: scene.kind,
    narration: scene.narration,
    visual: scene.visual,
  };
  cursor += duration + gap;
  return row;
});

writeFileSync(
  join(ROOT, "timeline.json"),
  JSON.stringify({ gapSeconds: gap, audioDir: flag("--dir", "scenes"), scenes: timeline }, null, 2) + "\n",
  "utf8"
);

const total = timeline[timeline.length - 1].end;
console.log(
  `timeline.json written — ${timeline.length} scenes, ` +
    `${Math.floor(total / 60)}:${String(Math.round(total % 60)).padStart(2, "0")} total` +
    (missing ? `\n  ${missing} scene(s) had no WAV and kept their script timecode` : "") +
    `\n  next: node build.mjs`
);

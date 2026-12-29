import { spawnSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const rootDir = path.resolve(__dirname, "..");
const bgmDir = path.join(rootDir, "public", "bgm");
const outPath = path.join(rootDir, "src", "generated", "bgmManifest.json");

const AUDIO_EXTS = [".mp3", ".wav", ".m4a", ".ogg", ".flac", ".aac"];

function findBundledFfmpeg() {
  const remotionDir = path.join(rootDir, "node_modules", "@remotion");
  if (!fs.existsSync(remotionDir)) return null;
  const stack = [remotionDir];
  while (stack.length > 0) {
    const dir = stack.pop();
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) {
        stack.push(full);
      } else if (entry.name.toLowerCase() === "ffmpeg.exe" || entry.name === "ffmpeg") {
        return full;
      }
    }
  }
  return null;
}

function probeDurationSec(ffmpegExe, fullPath) {
  if (!ffmpegExe) return undefined;
  const res = spawnSync(ffmpegExe, ["-i", fullPath], { encoding: "utf8" });
  const stderr = (res.stderr || "") + "\n" + (res.stdout || "");
  const m = stderr.match(/Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)/);
  if (!m) return undefined;
  return Number(
    (parseInt(m[1], 10) * 3600 + parseInt(m[2], 10) * 60 + parseFloat(m[3])).toFixed(3)
  );
}

const ffmpegExe = findBundledFfmpeg();
const manifest = {
  bgm: null,
  sfxTransition: null,
  sfxReveal: null,
};

if (fs.existsSync(bgmDir)) {
  const files = fs.readdirSync(bgmDir).sort();
  const isAudio = (f) => AUDIO_EXTS.includes(path.extname(f).toLowerCase());

  // Priority 1: Any user-supplied custom track (e.g. bgm.mp3 or custom_track.mp3)
  const customBgm =
    files.find((f) => /^bgm\.[a-z0-9]+$/i.test(f) && isAudio(f)) ||
    files.find(
      (f) =>
        isAudio(f) &&
        !f.toLowerCase().startsWith("sfx_") &&
        !f.toLowerCase().startsWith("_tmp") &&
        !f.toLowerCase().startsWith("zmdebugkit_bgm")
    );

  // Priority 2: Built-in generated soundtrack
  const builtinBgm = files.find(
    (f) => isAudio(f) && f.toLowerCase().startsWith("zmdebugkit_bgm")
  );

  const chosenBgm = customBgm || builtinBgm;
  if (chosenBgm) {
    const full = path.join(bgmDir, chosenBgm);
    manifest.bgm = {
      path: `bgm/${chosenBgm}`,
      isCustom: Boolean(customBgm),
      durationSec: probeDurationSec(ffmpegExe, full),
    };
  }

  const sfxTrans = files.find((f) => isAudio(f) && f.toLowerCase().startsWith("sfx_transition"));
  if (sfxTrans) {
    manifest.sfxTransition = `bgm/${sfxTrans}`;
  }

  const sfxRev = files.find((f) => isAudio(f) && f.toLowerCase().startsWith("sfx_reveal"));
  if (sfxRev) {
    manifest.sfxReveal = `bgm/${sfxRev}`;
  }
}

fs.mkdirSync(path.dirname(outPath), { recursive: true });
fs.writeFileSync(outPath, JSON.stringify(manifest, null, 2) + "\n", "utf8");

if (manifest.bgm) {
  const kind = manifest.bgm.isCustom ? "custom user BGM" : "built-in minimal-tech BGM";
  console.log(
    `[sync-bgm] Active BGM: ${manifest.bgm.path} (${kind}, ${manifest.bgm.durationSec ?? "?"}s) | SFX: transition=${Boolean(manifest.sfxTransition)}, reveal=${Boolean(manifest.sfxReveal)}`
  );
} else {
  console.log("[sync-bgm] No BGM file found in public/bgm/ (BGM track muted).");
}

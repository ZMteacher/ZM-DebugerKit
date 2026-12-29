import { spawnSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const rootDir = path.resolve(__dirname, "..");
const clipsDir = path.join(rootDir, "public", "clips");
const scriptPath = path.join(rootDir, "src", "scriptData.json");
const outPath = path.join(rootDir, "src", "generated", "clipManifest.json");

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

function probeClip(ffmpegExe, fullPath) {
  if (!ffmpegExe) return {};
  const res = spawnSync(ffmpegExe, ["-i", fullPath], { encoding: "utf8" });
  const stderr = (res.stderr || "") + "\n" + (res.stdout || "");
  const info = {};

  const durMatch = stderr.match(/Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)/);
  if (durMatch) {
    info.durationSec = Number(
      (
        parseInt(durMatch[1], 10) * 3600 +
        parseInt(durMatch[2], 10) * 60 +
        parseFloat(durMatch[3])
      ).toFixed(3)
    );
  }

  const dimMatch = stderr.match(/Video:.*?,\s*(\d{3,5})x(\d{3,5})/);
  if (dimMatch) {
    info.width = parseInt(dimMatch[1], 10);
    info.height = parseInt(dimMatch[2], 10);
  }

  return info;
}

const ffmpegExe = findBundledFfmpeg();
const scriptData = JSON.parse(fs.readFileSync(scriptPath, "utf8"));
const manifest = {};

if (fs.existsSync(clipsDir)) {
  const files = fs.readdirSync(clipsDir);
  for (const scene of scriptData.scenes) {
    if (!scene.clipId) continue;
    const expectedBase = scene.clipId.toLowerCase();
    const prefixMatch = expectedBase.match(/^(\d{2}_)/);
    const numPrefix = prefixMatch ? prefixMatch[1] : null;
    const videoExts = [".mp4", ".mov", ".webm", ".mkv"];
    const match =
      files.find((f) => {
        const lower = f.toLowerCase();
        return (
          lower === (scene.clipFile || "").toLowerCase() ||
          videoExts.some((ext) => lower === `${expectedBase}${ext}`)
        );
      }) ||
      (numPrefix
        ? files.find((f) => {
            const lower = f.toLowerCase();
            return lower.startsWith(numPrefix) && videoExts.some((ext) => lower.endsWith(ext));
          })
        : undefined);
    if (match) {
      const fullPath = path.join(clipsDir, match);
      const meta = probeClip(ffmpegExe, fullPath);
      manifest[scene.clipId] = {
        path: `clips/${match}`,
        ...meta,
      };
    }
  }
}

fs.mkdirSync(path.dirname(outPath), { recursive: true });
fs.writeFileSync(outPath, JSON.stringify(manifest, null, 2) + "\n", "utf8");

const foundKeys = Object.keys(manifest);
if (foundKeys.length === 0) {
  console.log("[sync-clips] Detected 0 real OBS clip(s): (using built-in commercial UI animations)");
} else {
  const summary = foundKeys
    .map((k) => {
      const m = manifest[k];
      const dur = m.durationSec ? `${m.durationSec}s` : "?s";
      const dim = m.width && m.height ? `${m.width}x${m.height}` : "";
      return `${k} (${dim} ${dur})`.trim();
    })
    .join(", ");
  console.log(`[sync-clips] Detected ${foundKeys.length} real OBS clip(s): ${summary}`);
}

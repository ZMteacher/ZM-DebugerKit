#!/usr/bin/env python3
"""
ZMDebugKit Human Voiceover Studio Mastering & Subtitle Alignment Pipeline.

Drop your recorded scene audio files into `promo-video/human-voice/`:
  01.mp3 (or 01.wav / 01.m4a / s01.mp3 / 01_hook.wav)  -> S01_Hook
  02.*                                                 -> S02_Compare
  ...
  09.*                                                 -> S09_Outro

What this script does automatically for every detected recording:
  1. Decodes any format (.wav/.mp3/.m4a/.flac/.ogg/.aac) via bundled FFmpeg -> 48kHz mono PCM.
  2. Applies gentle podcast-grade mastering:
     - 80 Hz high-pass filter (removes AC hum / desk thump / plosives)
     - Clean leading/trailing dead-silence trim (preserves 80ms breath lead-in + 150ms tail)
     - Gentle dynamic smoothing + soft peak safety
     - EBU R128 broadcast loudness normalization (-15 LUFS, TP -1.5 dB) via FFmpeg loudnorm
  3. Detects natural inter-sentence speech pauses and snaps every subtitle cue boundary
     to real pause valleys around its spoken-length expectation so captions stay locked
     to your real voice without manual timing edits.
  4. Writes mastered `public/audio/human_<scene>.wav` and updates `src/generated/voiceManifest.json`
     (scenes without a human recording gracefully preserve their existing audio track).
"""

import json
import math
import re
import subprocess
import sys
import wave
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent.parent
SCRIPT_PATH = ROOT / "src" / "scriptData.json"
HUMAN_DIR = ROOT / "human-voice"
AUDIO_DIR = ROOT / "public" / "audio"
MANIFEST_OUT = ROOT / "src" / "generated" / "voiceManifest.json"

AUDIO_EXTS = (".wav", ".mp3", ".m4a", ".flac", ".ogg", ".aac")


def locate_bundled_ffmpeg() -> Path:
    remotion_dir = ROOT / "node_modules" / "@remotion"
    if remotion_dir.exists():
        for exe in remotion_dir.rglob("ffmpeg.exe"):
            return exe
        for exe in remotion_dir.rglob("ffmpeg"):
            if exe.is_file():
                return exe
    raise FileNotFoundError("Bundled ffmpeg not found under node_modules/@remotion.")


def match_human_file(scene_index_1based: int, scene_id: str) -> Path | None:
    if not HUMAN_DIR.exists():
        return None
    files = sorted([p for p in HUMAN_DIR.iterdir() if p.is_file() and p.suffix.lower() in AUDIO_EXTS])
    num2 = f"{scene_index_1based:02d}"
    sid_low = scene_id.lower()

    # Exact stem match first: 01, s01, S01_Hook, 01_hook
    for p in files:
        stem = p.stem.lower()
        if stem in (num2, f"s{num2}", sid_low, str(scene_index_1based)):
            return p

    # Prefix match: 01_*, s01_*, 1_*
    for p in files:
        stem = p.stem.lower()
        if re.match(rf"^(?:s?0?{scene_index_1based})[_\-\.\s]", stem):
            return p

    return None


def decode_to_mono_48k_float(src: Path, ffmpeg_exe: Path) -> tuple[np.ndarray, int]:
    tmp_wav = HUMAN_DIR / f"_tmp_decode_{src.stem}.wav"
    cmd = [
        str(ffmpeg_exe), "-y", "-i", str(src),
        "-ac", "1", "-ar", "48000", "-c:a", "pcm_s16le",
        str(tmp_wav),
    ]
    res = subprocess.run(cmd, capture_output=True, text=True)
    if res.returncode != 0:
        raise RuntimeError(f"FFmpeg decode failed for {src.name}: {res.stderr.strip()}")
    try:
        with wave.open(str(tmp_wav), "rb") as wf:
            sr = wf.getframerate()
            raw = wf.readframes(wf.getnframes())
        samples = np.frombuffer(raw, dtype=np.int16).astype(np.float32) / 32768.0
        return samples, sr
    finally:
        tmp_wav.unlink(missing_ok=True)


def highpass_80hz(samples: np.ndarray, sr: int) -> np.ndarray:
    """Gentle 1st/2nd-order Butterworth 80Hz high-pass to clean mic rumble & plosives."""
    try:
        from scipy.signal import butter, filtfilt
        b, a = butter(2, 80.0 / (sr * 0.5), btype="highpass")
        return filtfilt(b, a, samples).astype(np.float32)
    except Exception:
        # Pure-numpy 1-pole high-pass fallback
        rc = 1.0 / (2.0 * math.pi * 80.0)
        dt = 1.0 / sr
        alpha = rc / (rc + dt)
        out = np.empty_like(samples)
        prev_y = 0.0
        prev_x = 0.0
        for i in range(len(samples)):
            x = float(samples[i])
            y = alpha * (prev_y + x - prev_x)
            out[i] = y
            prev_y = y
            prev_x = x
        return out


def trim_outer_silence(samples: np.ndarray, sr: int) -> np.ndarray:
    """Trim dead silence at head/tail while keeping crisp breath padding."""
    frame_len = int(sr * 0.02)  # 20ms windows
    n_frames = len(samples) // frame_len
    if n_frames < 5:
        return samples
    framed = samples[: n_frames * frame_len].reshape(n_frames, frame_len)
    rms = np.sqrt(np.mean(framed * framed, axis=1) + 1e-12)

    # Adaptive noise floor from quietest 15% of frames
    noise_floor = float(np.percentile(rms, 15))
    peak_rms = float(np.percentile(rms, 95))
    thresh = max(noise_floor * 2.8, peak_rms * 0.045, 0.004)

    voiced = np.where(rms > thresh)[0]
    if len(voiced) == 0:
        return samples

    start_f = max(0, int(voiced[0]) - 4)     # 80ms lead-in
    end_f = min(n_frames, int(voiced[-1]) + 8)  # 160ms tail
    trimmed = samples[start_f * frame_len : end_f * frame_len].copy()

    # Smooth 15ms micro-fades to prevent any DC click
    fade_n = min(int(sr * 0.015), len(trimmed) // 6)
    if fade_n > 1:
        ramp = np.linspace(0.0, 1.0, fade_n, dtype=np.float32)
        trimmed[:fade_n] *= ramp
        trimmed[-fade_n:] *= ramp[::-1]
    return trimmed


def write_pcm16_wav(path: Path, samples: np.ndarray, sr: int) -> None:
    clipped = np.clip(samples, -0.99, 0.99)
    pcm = (clipped * 32767.0).astype(np.int16)
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(pcm.tobytes())


def master_human_audio(src: Path, dest_wav: Path, ffmpeg_exe: Path) -> tuple[float, np.ndarray, int]:
    samples, sr = decode_to_mono_48k_float(src, ffmpeg_exe)
    samples = highpass_80hz(samples, sr)
    samples = trim_outer_silence(samples, sr)

    tmp_pre = HUMAN_DIR / f"_tmp_pre_{dest_wav.stem}.wav"
    write_pcm16_wav(tmp_pre, samples, sr)

    # Apply broadcast EBU R128 loudness normalization (-15 LUFS, TP -1.5 dB, LRA 9) via bundled FFmpeg
    dest_wav.parent.mkdir(parents=True, exist_ok=True)
    cmd = [
        str(ffmpeg_exe), "-y", "-i", str(tmp_pre),
        "-af", "loudnorm=I=-15:TP=-1.5:LRA=9",
        "-ac", "1", "-ar", "48000", "-c:a", "pcm_s16le",
        str(dest_wav),
    ]
    res = subprocess.run(cmd, capture_output=True, text=True)
    tmp_pre.unlink(missing_ok=True)
    if res.returncode != 0:
        raise RuntimeError(f"FFmpeg loudnorm failed for {src.name}: {res.stderr.strip()}")

    with wave.open(str(dest_wav), "rb") as wf:
        out_sr = wf.getframerate()
        nframes = wf.getnframes()
        raw = wf.readframes(nframes)
    mastered = np.frombuffer(raw, dtype=np.int16).astype(np.float32) / 32768.0
    dur_sec = round(max(0.4, nframes / float(out_sr)), 3)
    return dur_sec, mastered, out_sr


def estimate_spoken_weight(text: str) -> float:
    """Estimate natural spoken syllable weight for mixed Chinese + English code text."""
    # Strip punctuation for weight, add pause weight for commas/semicolons
    cn_chars = len(re.findall(r"[\u4e00-\u9fff]", text))
    en_words = re.findall(r"[A-Za-z0-9]+", text)
    en_syllables = sum(max(1.2, len(w) * 0.45) for w in en_words)
    pauses = len(re.findall(r"[，,；;：:、？?！!。]", text)) * 0.9
    return max(3.0, cn_chars * 1.0 + en_syllables + pauses)


def find_pause_valleys(samples: np.ndarray, sr: int) -> list[tuple[float, float]]:
    """Return list of (center_sec, duration_sec) for low-energy speech pauses >= 120ms."""
    hop = int(sr * 0.01)  # 10ms resolution
    n_frames = len(samples) // hop
    if n_frames < 20:
        return []
    framed = samples[: n_frames * hop].reshape(n_frames, hop)
    rms = np.sqrt(np.mean(framed * framed, axis=1) + 1e-12)

    noise_floor = float(np.percentile(rms, 12))
    speech_lvl = float(np.percentile(rms, 85))
    thresh = max(noise_floor * 2.2, speech_lvl * 0.14, 0.005)
    is_quiet = rms < thresh

    valleys: list[tuple[float, float]] = []
    i = 0
    while i < n_frames:
        if is_quiet[i]:
            j = i
            while j < n_frames and is_quiet[j]:
                j += 1
            run_sec = (j - i) * 0.01
            if run_sec >= 0.12 and i > 15 and j < n_frames - 15:
                center_sec = ((i + j) * 0.5) * 0.01
                valleys.append((center_sec, run_sec))
            i = j
        else:
            i += 1
    return valleys


def align_cues_to_human_audio(
    cue_texts: list[str],
    audio_dur: float,
    samples: np.ndarray,
    sr: int,
    lead_sec: float = 0.25,
) -> list[dict]:
    """Align subtitle cues across continuous human audio by snapping splits to real pause valleys."""
    n = len(cue_texts)
    if n == 0:
        return []
    if n == 1:
        return [{
            "text": cue_texts[0],
            "startSec": round(lead_sec, 3),
            "endSec": round(lead_sec + audio_dur, 3),
            "durationSec": round(audio_dur, 3),
        }]

    weights = [estimate_spoken_weight(t) for t in cue_texts]
    total_w = sum(weights)
    valleys = find_pause_valleys(samples, sr)

    # Ideal cumulative boundary times inside [0, audio_dur]
    cum = 0.0
    ideal_splits = []
    for idx in range(n - 1):
        cum += weights[idx]
        ideal_splits.append((cum / total_w) * audio_dur)

    # Snap each boundary to the strongest natural pause within a +/- 1.8s window
    splits: list[float] = []
    used_prev = 0.25
    for idx, ideal in enumerate(ideal_splits):
        max_bound = audio_dur - 0.35 * (n - 1 - idx)
        min_bound = used_prev + 0.45
        window = max(1.4, (audio_dur / n) * 0.48)

        best_t = max(min_bound, min(max_bound, ideal))
        best_score = -1e9
        for v_center, v_dur in valleys:
            if v_center < min_bound or v_center > max_bound:
                continue
            dist = abs(v_center - ideal)
            if dist > window:
                continue
            # Prefer closer pauses AND longer natural breath pauses
            score = min(v_dur, 0.8) * 2.2 - (dist / window) * 1.35
            if score > best_score:
                best_score = score
                best_t = v_center

        splits.append(round(best_t, 3))
        used_prev = best_t

    edges = [0.0] + splits + [audio_dur]
    cues_out = []
    for idx, text in enumerate(cue_texts):
        s_t = round(lead_sec + edges[idx], 3)
        e_t = round(lead_sec + edges[idx + 1], 3)
        dur = round(max(0.35, e_t - s_t), 3)
        cues_out.append({
            "text": text,
            "startSec": s_t,
            "endSec": e_t,
            "durationSec": dur,
        })
    return cues_out


def main() -> None:
    cfg = json.loads(SCRIPT_PATH.read_text(encoding="utf-8"))
    ffmpeg_exe = locate_bundled_ffmpeg()

    existing = {}
    if MANIFEST_OUT.exists():
        try:
            existing = json.loads(MANIFEST_OUT.read_text(encoding="utf-8"))
        except Exception:
            existing = {}

    existing_scenes = existing.get("scenes", {}) if isinstance(existing, dict) else {}
    scene_tail = float(cfg.get("sceneTailSec", 0.45))
    lead_sec = 0.25

    HUMAN_DIR.mkdir(parents=True, exist_ok=True)
    AUDIO_DIR.mkdir(parents=True, exist_ok=True)

    matched_count = 0
    scenes_out = {}
    total_sec = 0.0

    for idx, scene in enumerate(cfg["scenes"]):
        sid = scene["id"]
        num = idx + 1
        src = match_human_file(num, sid)

        if src is not None:
            matched_count += 1
            out_name = f"human_{sid.lower()}.wav"
            dest_wav = AUDIO_DIR / out_name
            print(f"[{num}/{len(cfg['scenes'])}] Mastering human voice {src.name} -> {out_name} ...")
            dur_sec, samples, sr = master_human_audio(src, dest_wav, ffmpeg_exe)
            cues = align_cues_to_human_audio(scene["cues"], dur_sec, samples, sr, lead_sec=lead_sec)
            tail = 1.2 if sid == "S09_Outro" else scene_tail
            scene_dur = round(lead_sec + dur_sec + tail, 3)
            scenes_out[sid] = {
                "durationSec": scene_dur,
                "sceneAudio": f"audio/{out_name}",
                "sceneAudioStartSec": lead_sec,
                "cues": cues,
            }
            total_sec += scene_dur
            print(f"    -> {sid}: {dur_sec:.2f}s voice (scene {scene_dur:.2f}s, {len(cues)} synced captions)")
        elif sid in existing_scenes:
            # Keep previous audio for unrecorded scenes so partial recording previews work seamlessly!
            scenes_out[sid] = existing_scenes[sid]
            total_sec += float(existing_scenes[sid].get("durationSec", scene["defaultDurationSec"]))
            print(f"[{num}/{len(cfg['scenes'])}] {sid}: 未放入真人录音，暂保留旧音轨")
        else:
            scene_dur = float(scene["defaultDurationSec"])
            scenes_out[sid] = {
                "durationSec": scene_dur,
                "cues": [],
            }
            total_sec += scene_dur

    if matched_count == 0:
        print(
            f"\n[WARN] 在 {HUMAN_DIR} 中尚未检测到真人录音文件！\n"
            "请按 VOICEOVER_PROMPTER.md 录制 01.mp3 ~ 09.mp3（也支持 .wav/.m4a），放入后重新运行 npm run tts:human。"
        )
        sys.exit(2)

    manifest = {
        "generated": True,
        "engine": "human-voice" if matched_count == len(cfg["scenes"]) else "human+mixed",
        "voice": f"human-recording ({matched_count}/{len(cfg['scenes'])} scenes)",
        "rate": "1.0x",
        "scenes": scenes_out,
        "totalDurationSec": round(total_sec, 3),
    }
    MANIFEST_OUT.parent.mkdir(parents=True, exist_ok=True)
    MANIFEST_OUT.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"\n[DONE] 已完成 {matched_count}/{len(cfg['scenes'])} 幕真人人声母带处理与字幕对齐！全片总时长 {total_sec:.2f}s。")


if __name__ == "__main__":
    main()

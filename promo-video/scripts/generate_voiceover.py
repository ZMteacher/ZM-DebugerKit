#!/usr/bin/env python3
"""
ZMDebugKit Bilibili Launch Video — Dual-Engine AI Voiceover & Subtitle Timeline Generator.

Supported engines:
  1) fish-audio : Cloud Fish Audio API (3-minute cloned voice setup, ultra-natural CN+EN,
                  reads FISH_API_KEY & FISH_VOICE_ID from env or promo-video/.env.local)
  2) f5-tts     : Local NVIDIA GPU zero-shot voice cloning (F5TTS_v1_Base)
  3) edge-tts   : Cloud free Microsoft Neural TTS (outputs MP3)

Both engines measure exact audio duration per subtitle cue and write
`src/generated/voiceManifest.json` so Remotion subtitles and scene animations align
to the millisecond with zero manual tweaking.
"""

import argparse
import asyncio
import json
import os
import re
import subprocess
import sys
import time
import urllib.error
import urllib.request
import wave
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SCRIPT_PATH = ROOT / "src" / "scriptData.json"
AUDIO_DIR = ROOT / "public" / "audio"
VOICE_SAMPLES_DIR = ROOT / "voice-samples"
MANIFEST_OUT = ROOT / "src" / "generated" / "voiceManifest.json"

BITRATES_V1_L3 = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0]
BITRATES_V2_L3 = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0]
SAMPLE_RATES = {
    3: [44100, 48000, 32000],
    2: [22050, 24000, 16000],
    0: [11025, 12000, 8000],
}


def locate_bundled_ffmpeg() -> Path | None:
    """Locate Remotion's bundled ffmpeg.exe so zero system ffmpeg installation is required."""
    remotion_dir = ROOT / "node_modules" / "@remotion"
    if remotion_dir.exists():
        for exe in remotion_dir.rglob("ffmpeg.exe"):
            return exe
        for exe in remotion_dir.rglob("ffmpeg"):
            if exe.is_file():
                return exe
    return None


def inject_ffmpeg_into_path() -> Path | None:
    ff = locate_bundled_ffmpeg()
    if ff is not None:
        ff_dir = str(ff.parent)
        cur_path = os.environ.get("PATH", "")
        if ff_dir.lower() not in cur_path.lower():
            os.environ["PATH"] = ff_dir + os.pathsep + cur_path
    return ff


def configure_hf_endpoint() -> None:
    """Disable Windows symlink warnings & flaky xet transport; prefer fast hf-mirror if reachable."""
    os.environ.setdefault("HF_HUB_DISABLE_SYMLINKS_WARNING", "1")
    os.environ.setdefault("HF_HUB_DISABLE_XET", "1")
    if os.environ.get("HF_ENDPOINT"):
        return
    try:
        req = urllib.request.Request("https://hf-mirror.com", method="HEAD")
        with urllib.request.urlopen(req, timeout=3):
            os.environ["HF_ENDPOINT"] = "https://hf-mirror.com"
            print("[hf] Using fast mirror https://hf-mirror.com")
            return
    except Exception:
        return


def measure_wav_duration_sec(file_path: Path) -> float:
    with wave.open(str(file_path), "rb") as wf:
        frames = wf.getnframes()
        rate = wf.getframerate()
        return round(max(0.3, frames / float(rate)), 3)


def measure_mp3_duration_sec(file_path: Path) -> float:
    data = file_path.read_bytes()
    n = len(data)
    pos = 0
    if n >= 10 and data[:3] == b"ID3":
        tag_size = (
            ((data[6] & 0x7F) << 21)
            | ((data[7] & 0x7F) << 14)
            | ((data[8] & 0x7F) << 7)
            | (data[9] & 0x7F)
        )
        pos = 10 + tag_size

    total_sec = 0.0
    while pos + 4 <= n:
        b0, b1, b2 = data[pos], data[pos + 1], data[pos + 2]
        if b0 != 0xFF or (b1 & 0xE0) != 0xE0:
            pos += 1
            continue

        version_id = (b1 >> 3) & 0x03
        layer_id = (b1 >> 1) & 0x03
        bitrate_idx = (b2 >> 4) & 0x0F
        sr_idx = (b2 >> 2) & 0x03
        padding = (b2 >> 1) & 0x01

        if version_id == 1 or layer_id != 1 or bitrate_idx in (0, 15) or sr_idx == 3:
            pos += 1
            continue

        sr = SAMPLE_RATES[version_id][sr_idx]
        if version_id == 3:
            bitrate_kbps = BITRATES_V1_L3[bitrate_idx]
            samples_per_frame = 1152
            frame_len = (144000 * bitrate_kbps) // sr + padding
        else:
            bitrate_kbps = BITRATES_V2_L3[bitrate_idx]
            samples_per_frame = 576
            frame_len = (72000 * bitrate_kbps) // sr + padding

        if frame_len < 4 or pos + frame_len > n:
            break

        total_sec += samples_per_frame / float(sr)
        pos += frame_len

    return round(max(0.4, total_sec), 3)


def find_reference_audio(cfg: dict) -> Path | None:
    clone_cfg = cfg.get("voiceClone", {})
    explicit = clone_cfg.get("refAudio")
    if explicit:
        p = (ROOT / explicit).resolve()
        if p.exists():
            return p

    for ext in (".wav", ".mp3", ".m4a", ".flac", ".ogg", ".aac"):
        cand = VOICE_SAMPLES_DIR / f"my_voice{ext}"
        if cand.exists():
            return cand
    return None


def read_reference_text(cfg: dict) -> str:
    clone_cfg = cfg.get("voiceClone", {})
    ref_text_file = clone_cfg.get("refTextFile", "voice-samples/ref_text.txt")
    p = (ROOT / ref_text_file).resolve()
    if p.exists():
        content = p.read_text(encoding="utf-8").strip()
        if content:
            return content
    return str(clone_cfg.get("refText", "")).strip()


def prepare_reference_wav(raw_audio: Path, ffmpeg_exe: Path | None, trim_start: float | None = None, trim_end: float | None = None) -> Path:
    """Convert any user audio (m4a/mp3/stereo wav) to clean 24kHz mono 16-bit PCM WAV."""
    prepared = VOICE_SAMPLES_DIR / "_prepared_ref.wav"
    VOICE_SAMPLES_DIR.mkdir(parents=True, exist_ok=True)
    if ffmpeg_exe is None:
        if raw_audio.suffix.lower() == ".wav":
            return raw_audio
        raise RuntimeError(
            f"Reference file is {raw_audio.suffix}, but ffmpeg was not found. "
            "Please convert it to .wav or run `npm install` first."
        )

    cmd = [str(ffmpeg_exe), "-y"]
    if trim_start is not None and trim_start > 0:
        cmd += ["-ss", f"{trim_start:.3f}"]
    if trim_end is not None and trim_end > 0:
        cmd += ["-to", f"{trim_end:.3f}"]
    cmd += [
        "-i",
        str(raw_audio),
        "-ac",
        "1",
        "-ar",
        "24000",
        "-c:a",
        "pcm_s16le",
        str(prepared),
    ]
    res = subprocess.run(cmd, capture_output=True, text=True)
    if res.returncode != 0:
        raise RuntimeError(f"ffmpeg failed converting reference audio: {res.stderr.strip()}")
    return prepared


def normalize_spoken_text_for_f5(text: str) -> str:
    """Keep subtitle display untouched while smoothing tricky code tokens for F5-TTS speech."""
    s = text
    replacements = {
        "ZMDebugKit": "Z M Debug Kit",
        "Debug.Log": "Debug dot Log",
        "Debuger.Watch": "Debuger Watch",
        "Debuger.Measure": "Debuger Measure",
        "AGENTS.md": "AGENTS 文档",
        "OPEN_LOG": "OPEN LOG",
        "jslib": "J S lib",
        "tgz": "T G Z",
        "1% Low": "百分之一 Low",
        "100%": "百分之百",
        "V3": "V 三",
        "F12": "F 十二",
        "P95": "P 九五",
        "P99": "P 九九",
        "2021.3": "二零二一 点三",
        "2022.3": "二零二二 点三",
    }
    for k, v in replacements.items():
        s = s.replace(k, v)
    s = re.sub(r"\s+", " ", s).strip()
    return s


def clear_old_audio_files() -> None:
    AUDIO_DIR.mkdir(parents=True, exist_ok=True)
    for f in AUDIO_DIR.iterdir():
        if f.is_file() and f.suffix.lower() in (".mp3", ".wav"):
            f.unlink()


def run_f5_tts(cfg: dict, smoke_test: bool = False) -> None:
    ffmpeg_exe = inject_ffmpeg_into_path()
    configure_hf_endpoint()

    import soundfile as sf
    import torch
    from f5_tts.api import F5TTS

    device = "cuda" if torch.cuda.is_available() else "cpu"
    gpu_name = torch.cuda.get_device_name(0) if device == "cuda" else "CPU"
    print(f"[f5-tts] Device: {device} ({gpu_name})")

    clone_cfg = cfg.get("voiceClone", {})
    model_name = clone_cfg.get("model", "F5TTS_v1_Base")
    speed = float(clone_cfg.get("speed", 1.05))
    nfe_step = int(clone_cfg.get("nfeStep", 32))
    cfg_strength = float(clone_cfg.get("cfgStrength", 2.0))
    seed = clone_cfg.get("seed", 42)

    local_model_dir = ROOT / "models" / model_name
    local_ckpt = local_model_dir / "model_1250000.safetensors"
    local_vocab = local_model_dir / "vocab.txt"
    f5_kwargs = {"model": model_name, "device": device}
    if local_ckpt.exists():
        f5_kwargs["ckpt_file"] = str(local_ckpt)
    if local_vocab.exists():
        f5_kwargs["vocab_file"] = str(local_vocab)

    trim_start = clone_cfg.get("refTrimStartSec")
    trim_end = clone_cfg.get("refTrimEndSec")

    if smoke_test:
        ref_raw = find_reference_audio(cfg)
        if ref_raw is not None:
            ref_text = read_reference_text(cfg)
        else:
            fallback_mp3 = AUDIO_DIR / "s01_hook_00.mp3"
            if not fallback_mp3.exists():
                raise FileNotFoundError(
                    "No my_voice.* in voice-samples/ and no fallback sample in public/audio/."
                )
            ref_raw = fallback_mp3
            ref_text = cfg["scenes"][0]["cues"][0]
            trim_start = None
            trim_end = None
            print(f"[smoke-test] Using existing sample as mock ref: {ref_raw.name}")

        ref_wav = prepare_reference_wav(ref_raw, ffmpeg_exe, trim_start, trim_end)
        t0 = time.perf_counter()
        print(f"[f5-tts] Loading model {model_name} (local_ckpt={local_ckpt.exists()})...")
        tts = F5TTS(**f5_kwargs)
        t_load = time.perf_counter() - t0
        print(f"[f5-tts] Model ready in {t_load:.1f}s")

        t1 = time.perf_counter()
        test_text = normalize_spoken_text_for_f5("ZMDebugKit 本地声音克隆测试成功，零依赖全平台通吃！")
        wav, sr, _ = tts.infer(
            ref_file=str(ref_wav),
            ref_text=ref_text,
            gen_text=test_text,
            nfe_step=nfe_step,
            cfg_strength=cfg_strength,
            speed=speed,
            seed=seed,
        )
        t_inf = time.perf_counter() - t1
        tmp_out = VOICE_SAMPLES_DIR / "_smoke_test_out.wav"
        sf.write(str(tmp_out), wav, sr)
        dur = measure_wav_duration_sec(tmp_out)
        tmp_out.unlink(missing_ok=True)
        print(
            f"[PASS] GPU Voice Cloning Smoke Test OK! "
            f"Generated {dur:.2f}s @ {sr}Hz in {t_inf:.2f}s (RTF={t_inf / max(0.01, dur):.2f}x on {gpu_name})"
        )
        return

    ref_raw = find_reference_audio(cfg)
    if ref_raw is None:
        print(
            "\n[ERROR] 未找到你的参考干音！\n"
            "请按以下步骤操作：\n"
            f"  1. 录制 10~20 秒清晰人声（照读 {VOICE_SAMPLES_DIR / 'ref_text.txt'}）\n"
            f"  2. 将录音放入 {VOICE_SAMPLES_DIR} 并命名为 my_voice.wav（也支持 .mp3 / .m4a）\n"
            "  3. 重新运行: npm run tts:clone\n",
            file=sys.stderr,
        )
        sys.exit(2)

    ref_text = read_reference_text(cfg)
    ref_wav = prepare_reference_wav(ref_raw, ffmpeg_exe, trim_start, trim_end)
    ref_dur = measure_wav_duration_sec(ref_wav)
    print(f"[f5-tts] Reference voice: {ref_raw.name} ({ref_dur:.2f}s) | ref_text={ref_text[:40]}...")
    if ref_dur > 25.0:
        print("[WARN] Reference audio is longer than 25s; 10~18s gives the cleanest F5-TTS cloning quality.")

    print(f"[f5-tts] Loading model {model_name} on {gpu_name} (local_ckpt={local_ckpt.exists()})...")
    tts = F5TTS(**f5_kwargs)

    clear_old_audio_files()
    MANIFEST_OUT.parent.mkdir(parents=True, exist_ok=True)

    cue_gap = float(cfg.get("cueGapSec", 0.14))
    scene_tail = float(cfg.get("sceneTailSec", 0.45))

    manifest = {
        "generated": True,
        "engine": "f5-tts",
        "voice": f"cloned:{ref_raw.name}",
        "rate": f"{speed}x",
        "scenes": {},
    }

    total_video_sec = 0.0
    t_all = time.perf_counter()
    for s_idx, scene in enumerate(cfg["scenes"]):
        sid = scene["id"]
        cues_out = []
        cursor = 0.25
        print(f"[{s_idx + 1}/{len(cfg['scenes'])}] Cloning voice for {sid} ({len(scene['cues'])} cues)...")

        for c_idx, text in enumerate(scene["cues"]):
            fname = f"{sid.lower()}_{c_idx:02d}.wav"
            out_file = AUDIO_DIR / fname
            spoken = normalize_spoken_text_for_f5(text)
            wav, sr, _ = tts.infer(
                ref_file=str(ref_wav),
                ref_text=ref_text,
                gen_text=spoken,
                nfe_step=nfe_step,
                cfg_strength=cfg_strength,
                speed=speed,
                seed=(seed + s_idx * 100 + c_idx) if seed is not None else None,
            )
            sf.write(str(out_file), wav, sr)
            dur = measure_wav_duration_sec(out_file)
            cues_out.append({
                "text": text,
                "audio": f"audio/{fname}",
                "startSec": round(cursor, 3),
                "endSec": round(cursor + dur, 3),
                "durationSec": dur,
            })
            cursor += dur + cue_gap

        scene_dur = round(cursor - cue_gap + scene_tail, 3)
        total_video_sec += scene_dur
        manifest["scenes"][sid] = {
            "durationSec": scene_dur,
            "cues": cues_out,
        }
        print(f"    -> {sid}: {scene_dur:.2f}s")

    manifest["totalDurationSec"] = round(total_video_sec, 3)
    MANIFEST_OUT.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    elapsed = time.perf_counter() - t_all
    print(
        f"\n[DONE] Cloned voiceover ready! Total video={total_video_sec:.2f}s, "
        f"synthesized in {elapsed:.1f}s on {gpu_name}."
    )


async def run_edge_tts_async(cfg: dict) -> None:
    try:
        import edge_tts
    except ImportError:
        print("[ERROR] edge-tts is not installed.", file=sys.stderr)
        sys.exit(1)

    voice = cfg.get("voice", "zh-CN-YunxiNeural")
    rate = cfg.get("voiceRate", "+6%")
    pitch = cfg.get("voicePitch", "+0Hz")
    cue_gap = float(cfg.get("cueGapSec", 0.14))
    scene_tail = float(cfg.get("sceneTailSec", 0.45))

    clear_old_audio_files()
    MANIFEST_OUT.parent.mkdir(parents=True, exist_ok=True)

    manifest = {
        "generated": True,
        "engine": "edge-tts",
        "voice": voice,
        "rate": rate,
        "scenes": {},
    }

    total_video_sec = 0.0
    for s_idx, scene in enumerate(cfg["scenes"]):
        sid = scene["id"]
        cues_out = []
        cursor = 0.25
        print(f"[{s_idx + 1}/{len(cfg['scenes'])}] Generating edge-tts ({voice}) for {sid} ({len(scene['cues'])} cues)...")

        for c_idx, text in enumerate(scene["cues"]):
            fname = f"{sid.lower()}_{c_idx:02d}.mp3"
            out_file = AUDIO_DIR / fname
            communicate = edge_tts.Communicate(text=text, voice=voice, rate=rate, pitch=pitch)
            await communicate.save(str(out_file))
            dur = measure_mp3_duration_sec(out_file)
            cues_out.append({
                "text": text,
                "audio": f"audio/{fname}",
                "startSec": round(cursor, 3),
                "endSec": round(cursor + dur, 3),
                "durationSec": dur,
            })
            cursor += dur + cue_gap

        scene_dur = round(cursor - cue_gap + scene_tail, 3)
        total_video_sec += scene_dur
        manifest["scenes"][sid] = {
            "durationSec": scene_dur,
            "cues": cues_out,
        }
        print(f"    -> {sid}: {scene_dur:.2f}s")

    manifest["totalDurationSec"] = round(total_video_sec, 3)
    MANIFEST_OUT.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"\n[DONE] Edge-TTS manifest written to {MANIFEST_OUT} (total {total_video_sec:.2f}s).")


def load_dotenv_local() -> None:
    """Load key=value pairs from promo-video/.env.local without overwriting existing env vars."""
    env_file = ROOT / ".env.local"
    if not env_file.exists():
        return
    for raw_line in env_file.read_text(encoding="utf-8").splitlines():
        line = raw_line.strip()
        if not line or line.startswith("#") or "=" not in line:
            continue
        k, v = line.split("=", 1)
        k = k.strip()
        v = v.strip().strip('"').strip("'")
        if k and v and k not in os.environ:
            os.environ[k] = v


def run_fish_audio(cfg: dict) -> None:
    load_dotenv_local()
    api_key = os.environ.get("FISH_API_KEY", "").strip()
    voice_id = os.environ.get("FISH_VOICE_ID", "").strip() or cfg.get("fishAudio", {}).get("referenceId", "").strip()
    model = os.environ.get("FISH_MODEL", "").strip() or cfg.get("fishAudio", {}).get("model", "").strip()
    audio_format = cfg.get("fishAudio", {}).get("format", "mp3").lower()
    if audio_format not in ("mp3", "wav"):
        audio_format = "mp3"

    if not api_key:
        print(
            "\n[ERROR] 未配置 FISH_API_KEY！\n"
            "请按以下步骤 3 分钟完成配置：\n"
            "  1. 打开 https://fish.audio 登录并上传 15 秒干音创建你的专属声音\n"
            "  2. 在网站获取 API Key 和你的声音 Model ID (reference_id)\n"
            f"  3. 复制 {ROOT / '.env.example'} 为 {ROOT / '.env.local'} 并填入 FISH_API_KEY 与 FISH_VOICE_ID\n"
            "  4. 运行: npm run tts:fish\n",
            file=sys.stderr,
        )
        sys.exit(2)

    if not voice_id:
        print(
            "\n[ERROR] 未配置 FISH_VOICE_ID（你在 Fish Audio 上克隆的声音 ID）！\n"
            f"请在 {ROOT / '.env.local'} 中填写 FISH_VOICE_ID=... 后重新运行 npm run tts:fish。\n",
            file=sys.stderr,
        )
        sys.exit(2)

    url = "https://api.fish.audio/v1/tts"
    headers = {
        "Authorization": f"Bearer {api_key}",
        "Content-Type": "application/json",
        "User-Agent": "ZMDebugKit-PromoStudio/1.6",
    }
    if model:
        headers["model"] = model

    clear_old_audio_files()
    MANIFEST_OUT.parent.mkdir(parents=True, exist_ok=True)

    cue_gap = float(cfg.get("cueGapSec", 0.14))
    scene_tail = float(cfg.get("sceneTailSec", 0.45))

    manifest = {
        "generated": True,
        "engine": "fish-audio",
        "voice": f"fish:{voice_id}",
        "rate": "1.0x",
        "scenes": {},
    }

    total_video_sec = 0.0
    t_all = time.perf_counter()
    for s_idx, scene in enumerate(cfg["scenes"]):
        sid = scene["id"]
        cues_out = []
        cursor = 0.25
        print(f"[{s_idx + 1}/{len(cfg['scenes'])}] Fish Audio cloning {sid} ({len(scene['cues'])} cues)...")

        for c_idx, text in enumerate(scene["cues"]):
            fname = f"{sid.lower()}_{c_idx:02d}.{audio_format}"
            out_file = AUDIO_DIR / fname
            payload = {
                "text": text,
                "reference_id": voice_id,
                "format": audio_format,
                "normalize": True,
            }
            req = urllib.request.Request(
                url,
                data=json.dumps(payload, ensure_ascii=False).encode("utf-8"),
                headers=headers,
                method="POST",
            )
            try:
                with urllib.request.urlopen(req, timeout=45) as resp:
                    audio_bytes = resp.read()
            except urllib.error.HTTPError as e:
                err_body = e.read().decode("utf-8", errors="replace")
                raise RuntimeError(f"Fish Audio API HTTP {e.code} on {sid} cue {c_idx}: {err_body}") from e

            out_file.write_bytes(audio_bytes)
            dur = (
                measure_wav_duration_sec(out_file)
                if audio_format == "wav"
                else measure_mp3_duration_sec(out_file)
            )
            cues_out.append({
                "text": text,
                "audio": f"audio/{fname}",
                "startSec": round(cursor, 3),
                "endSec": round(cursor + dur, 3),
                "durationSec": dur,
            })
            cursor += dur + cue_gap

        scene_dur = round(cursor - cue_gap + scene_tail, 3)
        total_video_sec += scene_dur
        manifest["scenes"][sid] = {
            "durationSec": scene_dur,
            "cues": cues_out,
        }
        print(f"    -> {sid}: {scene_dur:.2f}s")

    manifest["totalDurationSec"] = round(total_video_sec, 3)
    MANIFEST_OUT.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    elapsed = time.perf_counter() - t_all
    print(f"\n[DONE] Fish Audio cloned voiceover ready! Total video={total_video_sec:.2f}s (generated in {elapsed:.1f}s).")


def main() -> None:
    parser = argparse.ArgumentParser(description="ZMDebugKit AI Voiceover Generator")
    parser.add_argument(
        "--engine",
        choices=["fish-audio", "edge-tts", "f5-tts"],
        default=None,
        help="Override TTS engine",
    )
    parser.add_argument("--smoke-test", action="store_true", help="Verify local GPU F5-TTS model & CUDA inference")
    args = parser.parse_args()

    cfg = json.loads(SCRIPT_PATH.read_text(encoding="utf-8"))
    if args.smoke_test:
        run_f5_tts(cfg, smoke_test=True)
        return

    engine = args.engine or cfg.get("ttsEngine", "edge-tts")
    if engine == "fish-audio":
        run_fish_audio(cfg)
    elif engine == "f5-tts":
        run_f5_tts(cfg, smoke_test=False)
    else:
        asyncio.run(run_edge_tts_async(cfg))


if __name__ == "__main__":
    main()

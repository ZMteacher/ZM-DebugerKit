#!/usr/bin/env python3
"""
ZMDebugKit Upbeat Modern Tech / Electronic Commercial BGM & UI SFX Generator (v2).

Style: Crisp 118 BPM Future-Tech / Modern Bilibili Tech Showcase groove (E major / C# minor)
  - Punchy tight electronic kick + crisp layered studio clap + driving 16th hi-hat groove
  - Syncopated resonant synth bassline with lively forward momentum
  - Bright rhythmic sidechain-pumped chord stabs + catchy glassy pluck lead motif
  - Dynamic 9-scene arc synced to `src/generated/voiceManifest.json` (energetic opening pulse
    -> riser + bright drop on S01 hero reveal @ 22.85s -> evolving grooves -> crisp outro)
  - Balanced presence pocket (-2.0 dB @ 2.4 kHz) keeping both music energy and vocal clarity crisp
"""

import json
import math
import subprocess
import wave
from pathlib import Path

import numpy as np
from scipy import signal

ROOT = Path(__file__).resolve().parent.parent
VOICE_MANIFEST = ROOT / "src" / "generated" / "voiceManifest.json"
BGM_DIR = ROOT / "public" / "bgm"
OUT_BGM_MP3 = BGM_DIR / "zmdebugkit_bgm.mp3"
OUT_SFX_TRANS = BGM_DIR / "sfx_transition.wav"
OUT_SFX_REVEAL = BGM_DIR / "sfx_reveal.wav"

SR = 48000
BPM = 118.0
BEAT_SEC = 60.0 / BPM         # ~0.5085s
BAR_SEC = BEAT_SEC * 4.0      # ~2.0339s
STEP_SEC = BEAT_SEC / 4.0     # ~0.1271s (16th note)

RNG = np.random.default_rng(20260888)


def locate_bundled_ffmpeg() -> Path:
    remotion_dir = ROOT / "node_modules" / "@remotion"
    if remotion_dir.exists():
        for exe in remotion_dir.rglob("ffmpeg.exe"):
            return exe
        for exe in remotion_dir.rglob("ffmpeg"):
            if exe.is_file():
                return exe
    raise FileNotFoundError("Bundled ffmpeg not found under node_modules/@remotion.")


def midi_to_hz(midi: float) -> float:
    return 440.0 * (2.0 ** ((midi - 69.0) / 12.0))


def biquad_peaking(fc: float, gain_db: float, q: float, sr: int = SR):
    a_lin = 10.0 ** (gain_db / 40.0)
    w0 = 2.0 * math.pi * fc / sr
    alpha = math.sin(w0) / (2.0 * q)
    cos_w0 = math.cos(w0)
    b0 = 1.0 + alpha * a_lin
    b1 = -2.0 * cos_w0
    b2 = 1.0 - alpha * a_lin
    a0 = 1.0 + alpha / a_lin
    a1 = -2.0 * cos_w0
    a2 = 1.0 - alpha / a_lin
    return np.array([b0 / a0, b1 / a0, b2 / a0]), np.array([1.0, a1 / a0, a2 / a0])


def apply_stereo_filter(buf: np.ndarray, b: np.ndarray, a: np.ndarray) -> np.ndarray:
    out = np.empty_like(buf)
    out[0] = signal.lfilter(b, a, buf[0])
    out[1] = signal.lfilter(b, a, buf[1])
    return out


def add_stereo(dst: np.ndarray, src: np.ndarray, start_idx: int, gain_l: float, gain_r: float):
    n = src.shape[-1]
    if start_idx >= dst.shape[1] or start_idx + n <= 0:
        return
    src_s = max(0, -start_idx)
    dst_s = max(0, start_idx)
    length = min(n - src_s, dst.shape[1] - dst_s)
    if length <= 0:
        return
    if src.ndim == 1:
        seg = src[src_s : src_s + length]
        dst[0, dst_s : dst_s + length] += seg * gain_l
        dst[1, dst_s : dst_s + length] += seg * gain_r
    else:
        dst[0, dst_s : dst_s + length] += src[0, src_s : src_s + length] * gain_l
        dst[1, dst_s : dst_s + length] += src[1, src_s : src_s + length] * gain_r


def bandlimited_saw(freq: float, t: np.ndarray, max_harm: int = 10, phase: float = 0.0) -> np.ndarray:
    """Clean alias-free additive sawtooth up to max_harm harmonics."""
    sig = np.zeros_like(t, dtype=np.float64)
    nyq_limit = int(min(max_harm, (SR * 0.42) / max(freq, 20.0)))
    for h in range(1, nyq_limit + 1):
        # Smooth rolloff on upper harmonics for glossy modern analog warmth
        w = (1.0 / h) * (0.92 ** (h - 1))
        sig += w * np.sin(2.0 * math.pi * (freq * h) * t + phase * h)
    return sig * 0.58


def synth_modern_kick(velocity: float = 0.9) -> np.ndarray:
    """Tight punchy modern pop/tech kick (crisp attack click + fast 160->48Hz body)."""
    n = int(0.18 * SR)
    t = np.arange(n, dtype=np.float64) / SR
    f_inst = 48.0 + 115.0 * np.exp(-t / 0.020)
    phase = 2.0 * math.pi * np.cumsum(f_inst) / SR
    body = np.sin(phase) * (1.0 - np.exp(-t / 0.0018)) * np.exp(-t / 0.068)
    # Subtle crisp beater transient so kick is clearly felt even on laptop/phone speakers
    click_noise = RNG.standard_normal(n)
    b, a = signal.butter(2, [1400.0 / (SR * 0.5), 4200.0 / (SR * 0.5)], btype="band")
    click = signal.lfilter(b, a, click_noise) * np.exp(-t / 0.0045) * 0.32
    sig = np.tanh((body * 1.35 + click) * 1.1) * (0.42 * velocity)
    return sig.astype(np.float32)


def synth_crisp_clap(velocity: float = 0.85) -> np.ndarray:
    """Studio layered stereo electronic clap + tight snare snap."""
    n = int(0.17 * SR)
    t = np.arange(n, dtype=np.float64) / SR
    noise_l = RNG.standard_normal(n)
    noise_r = RNG.standard_normal(n)

    # 3 micro-flam claps (0ms, 9ms, 18ms) + crisp tail
    env_l = np.zeros(n, dtype=np.float64)
    env_r = np.zeros(n, dtype=np.float64)
    for d_ms, amp in [(0.0, 0.72), (8.5, 0.82), (17.0, 1.0)]:
        d_s = d_ms / 1000.0
        dt_l = np.maximum(0.0, t - d_s)
        dt_r = np.maximum(0.0, t - (d_s + 0.0012))
        decay = 0.042 if d_ms > 12 else 0.007
        env_l += np.where(t >= d_s, np.exp(-dt_l / decay) * amp, 0.0)
        env_r += np.where(t >= d_s + 0.0012, np.exp(-dt_r / decay) * amp, 0.0)

    b, a = signal.butter(2, [950.0 / (SR * 0.5), 6200.0 / (SR * 0.5)], btype="band")
    clap_l = signal.lfilter(b, a, noise_l * env_l)
    clap_r = signal.lfilter(b, a, noise_r * env_r)

    # Tight punchy 215 Hz snare body underneath
    body = np.sin(2.0 * math.pi * (215.0 + 70.0 * np.exp(-t / 0.01)) * t) * np.exp(-t / 0.028) * 0.34
    out = np.vstack([clap_l * 0.30 + body, clap_r * 0.30 + body]) * velocity
    return np.tanh(out * 1.2).astype(np.float32)


def synth_hihat(open_hat: bool = False, velocity: float = 0.7) -> np.ndarray:
    """Crisp metallic modern electronic closed/open hi-hat."""
    dur = 0.14 if open_hat else 0.048
    n = int(dur * SR)
    t = np.arange(n, dtype=np.float64) / SR
    noise = RNG.standard_normal(n)
    # Add faint metallic partials for realistic TR-style sheen
    metal = (
        np.sin(2.0 * math.pi * 6310.0 * t)
        + np.sin(2.0 * math.pi * 7890.0 * t)
        + np.sin(2.0 * math.pi * 9420.0 * t)
    ) * 0.12
    b, a = signal.butter(2, [6500.0 / (SR * 0.5), 14500.0 / (SR * 0.5)], btype="band")
    hh = signal.lfilter(b, a, noise + metal)
    tau = 0.048 if open_hat else 0.011
    env = (1.0 - np.exp(-t / 0.0012)) * np.exp(-t / tau)
    return (hh * env * (0.14 * velocity)).astype(np.float32)


def synth_perc_rim(velocity: float = 0.65) -> np.ndarray:
    """Tight modern crisp percussion snap for intro & syncopation."""
    n = int(0.055 * SR)
    t = np.arange(n, dtype=np.float64) / SR
    tone = np.sin(2.0 * math.pi * 1120.0 * t) * np.exp(-t / 0.007)
    noise = RNG.standard_normal(n)
    b, a = signal.butter(2, [1600.0 / (SR * 0.5), 4800.0 / (SR * 0.5)], btype="band")
    snap = signal.lfilter(b, a, noise) * np.exp(-t / 0.009)
    return ((tone * 0.45 + snap * 0.70) * (0.20 * velocity)).astype(np.float32)


def synth_punchy_bass(freq: float, dur_sec: float, velocity: float = 0.85, bright: float = 1.0) -> np.ndarray:
    """Bouncy modern pluck synth bass (sub sine + filtered saw pluck)."""
    n = int((dur_sec + 0.09) * SR)
    t = np.arange(n, dtype=np.float64) / SR
    atk = 1.0 - np.exp(-t / 0.005)
    rel = np.where(t > dur_sec, np.exp(-(t - dur_sec) / 0.028), 1.0)

    # Clean sub fundamental + rich low-mid saw grit with snappy pluck decay
    sub = np.sin(2.0 * math.pi * freq * t) * 0.65
    saw = bandlimited_saw(freq, t, max_harm=8)
    b_lo, a_lo = signal.butter(2, (340.0 + 380.0 * bright) / (SR * 0.5), btype="low")
    b_hi, a_hi = signal.butter(2, (880.0 + 520.0 * bright) / (SR * 0.5), btype="low")
    saw_body = signal.lfilter(b_lo, a_lo, saw)
    saw_bite = signal.lfilter(b_hi, a_hi, saw) * np.exp(-t / 0.085) * 0.65

    sig = (sub + saw_body * 0.55 + saw_bite) * atk * rel * (0.30 * velocity)
    tail = min(192, n)
    sig[-tail:] *= np.linspace(1.0, 0.0, tail)
    return np.tanh(sig * 1.1).astype(np.float32)


def synth_chord_stab(midi_notes: list[int], dur_sec: float, velocity: float = 0.78, bright: float = 1.0) -> np.ndarray:
    """Crisp wide stereo future-tech supersaw-lite synth chord pluck."""
    total_sec = dur_sec + 0.45
    n = int(total_sec * SR)
    t = np.arange(n, dtype=np.float64) / SR

    atk = 1.0 - np.exp(-t / 0.006)
    decay = 0.42 + 0.58 * np.exp(-t / 0.22)
    rel = np.where(t > dur_sec, np.exp(-(t - dur_sec) / 0.14), 1.0)
    env = atk * decay * rel

    out_l = np.zeros(n, dtype=np.float64)
    out_r = np.zeros(n, dtype=np.float64)

    for idx, m in enumerate(midi_notes):
        f = midi_to_hz(m)
        det = 2.0 ** ((7.5 + idx * 1.1) / 1200.0)
        ph1 = RNG.uniform(0.0, 2.0 * math.pi)
        ph2 = RNG.uniform(0.0, 2.0 * math.pi)
        w = 1.0 / (len(midi_notes) ** 0.72)

        # Dual detuned clean bandlimited saw + glossy sine octave sparkle
        out_l += (bandlimited_saw(f * det, t, max_harm=7, phase=ph1) + 0.22 * np.sin(2.0 * math.pi * f * t)) * w
        out_r += (bandlimited_saw(f / det, t, max_harm=7, phase=ph2) + 0.22 * np.sin(2.0 * math.pi * f * t)) * w

    buf = np.vstack([out_l * env, out_r * env])
    # Dynamic bright pluck filter (blend open & warm layers via decay envelope)
    cutoff_open = min(4600.0, 2300.0 + 1800.0 * bright)
    b1, a1 = signal.butter(2, cutoff_open / (SR * 0.5), btype="low")
    b2, a2 = signal.butter(2, 1150.0 / (SR * 0.5), btype="low")
    filt_env = np.exp(-t / 0.14)
    layer_bright = apply_stereo_filter(buf, b1, a1)
    layer_warm = apply_stereo_filter(buf, b2, a2)
    out = (layer_bright * filt_env + layer_warm * (1.0 - filt_env * 0.65)) * (0.20 * velocity)
    tail = min(256, n)
    out[:, -tail:] *= np.linspace(1.0, 0.0, tail)
    return out.astype(np.float32)


def synth_bright_pluck(freq: float, velocity: float = 0.72) -> np.ndarray:
    """Catchy crisp modern bell/kalimba synth pluck for top tech riff."""
    n = int(0.42 * SR)
    t = np.arange(n, dtype=np.float64) / SR
    atk = 1.0 - np.exp(-t / 0.0025)
    env = atk * np.exp(-t / 0.115)
    # Subtle bright FM bite (ratio 2:1 & 3:1) decaying fast for sleek glassy attack
    fm = 0.42 * np.exp(-t / 0.030) * np.sin(2.0 * math.pi * (freq * 2.0) * t)
    sig = (
        np.sin(2.0 * math.pi * freq * t + fm)
        + 0.30 * np.sin(2.0 * math.pi * (2.0 * freq) * t) * np.exp(-t / 0.060)
        + 0.12 * np.sin(2.0 * math.pi * (3.0 * freq) * t) * np.exp(-t / 0.035)
    ) * env * (0.19 * velocity)
    tail = min(192, n)
    sig[-tail:] *= np.linspace(1.0, 0.0, tail)
    return sig.astype(np.float32)


def synth_riser(dur_sec: float = 1.6) -> np.ndarray:
    """Crisp upward filtered noise + shimmer swell leading into the S01 hero drop."""
    n = int(dur_sec * SR)
    t = np.arange(n, dtype=np.float64) / SR
    p = t / dur_sec
    noise_l = RNG.standard_normal(n)
    noise_r = RNG.standard_normal(n)
    # Crossfade 3 progressively brighter bands to simulate smooth filter sweep upward
    bands = [(300, 900, 0.25), (800, 2400, 0.62), (2000, 6800, 0.92)]
    out_l = np.zeros(n, dtype=np.float64)
    out_r = np.zeros(n, dtype=np.float64)
    for lo, hi, peak_p in bands:
        b, a = signal.butter(2, [lo / (SR * 0.5), hi / (SR * 0.5)], btype="band")
        w = np.exp(-0.5 * ((p - peak_p) / 0.24) ** 2) * (p ** 1.3)
        out_l += signal.lfilter(b, a, noise_l) * w
        out_r += signal.lfilter(b, a, noise_r) * w
    # Clean cutoff right before the drop impact
    fo = int(0.03 * SR)
    out_l[-fo:] *= np.linspace(1.0, 0.0, fo)
    out_r[-fo:] *= np.linspace(1.0, 0.0, fo)
    return (np.vstack([out_l, out_r]) * 0.16).astype(np.float32)


def apply_pingpong_delay(buf: np.ndarray, delay_sec: float, feedback: float = 0.28, mix: float = 0.30) -> np.ndarray:
    delay_samples = int(delay_sec * SR)
    wet = np.zeros_like(buf, dtype=np.float64)
    tap_l = buf[0].astype(np.float64)
    tap_r = buf[1].astype(np.float64)
    b, a = signal.butter(1, 2800.0 / (SR * 0.5), btype="low")
    gain = feedback
    for i in range(1, 4):
        shift = delay_samples * i
        if shift >= buf.shape[1]:
            break
        src_l, src_r = (tap_r, tap_l) if (i % 2 == 1) else (tap_l, tap_r)
        src_l = signal.lfilter(b, a, src_l)
        src_r = signal.lfilter(b, a, src_r)
        wet[0, shift:] += src_l[:-shift] * gain
        wet[1, shift:] += src_r[:-shift] * gain
        gain *= feedback
    return (buf + wet * mix).astype(np.float32)


def apply_tight_room_reverb(buf: np.ndarray, wet_mix: float = 0.18, rt60: float = 1.15) -> np.ndarray:
    """Tight modern studio plate/room reverb (keeps rhythm punchy, never washed out)."""
    ir_len = int(rt60 * SR)
    pre_delay = int(0.012 * SR)
    ir_l = np.zeros(ir_len, dtype=np.float64)
    ir_r = np.zeros(ir_len, dtype=np.float64)
    for sec, gl, gr in [(0.014, 0.32, 0.15), (0.025, 0.18, 0.30), (0.041, 0.20, 0.18)]:
        idx = int(sec * SR)
        if idx < ir_len:
            ir_l[idx] += gl
            ir_r[idx] += gr

    tail_len = ir_len - pre_delay
    decay = np.exp(-6.9 * np.linspace(0.0, 1.0, tail_len))
    n_l = RNG.standard_normal(tail_len) * decay
    n_r = RNG.standard_normal(tail_len) * decay
    b, a = signal.butter(2, 4200.0 / (SR * 0.5), btype="low")
    ir_l[pre_delay:] += signal.lfilter(b, a, n_l) * 0.18
    ir_r[pre_delay:] += signal.lfilter(b, a, n_r) * 0.18

    energy = math.sqrt(np.mean(ir_l ** 2 + ir_r ** 2) * ir_len) + 1e-9
    ir_l /= energy
    ir_r /= energy
    wet_l = signal.fftconvolve(buf[0].astype(np.float64), ir_l, mode="full")[: buf.shape[1]]
    wet_r = signal.fftconvolve(buf[1].astype(np.float64), ir_r, mode="full")[: buf.shape[1]]
    out = np.empty_like(buf, dtype=np.float32)
    out[0] = (buf[0] * (1.0 - wet_mix * 0.25) + wet_l * wet_mix).astype(np.float32)
    out[1] = (buf[1] * (1.0 - wet_mix * 0.25) + wet_r * wet_mix).astype(np.float32)
    return out


def load_scene_timeline() -> tuple[float, dict[str, tuple[float, float]], float]:
    if not VOICE_MANIFEST.exists():
        return 273.0, {}, 22.85
    data = json.loads(VOICE_MANIFEST.read_text(encoding="utf-8"))
    scenes = data.get("scenes", {})
    cursor = 0.0
    bounds: dict[str, tuple[float, float]] = {}
    s01_hero_sec = 22.85
    for sid, info in scenes.items():
        dur = float(info.get("durationSec", 25.0))
        bounds[sid] = (cursor, cursor + dur)
        if sid == "S01_Hook":
            cues = info.get("cues", [])
            if len(cues) > 4:
                s01_hero_sec = cursor + float(cues[4].get("startSec", 22.85))
        cursor += dur
    return max(cursor, 60.0), bounds, s01_hero_sec


def classify_bar_section(bar_sec: float, bounds: dict[str, tuple[float, float]], hero_sec: float, total_sec: float) -> str:
    if bar_sec < hero_sec - 0.8:
        return "intro_pulse"
    if bar_sec >= total_sec - 4.8:
        return "outro_finish"
    for sid, (s, e) in bounds.items():
        if s <= bar_sec < e:
            if sid in ("S01_Hook", "S02_Compare", "S03_ControlCenter", "S04_ModernViewer"):
                return "main_groove"
            if sid in ("S05_HeadlessBench", "S06_SnapshotAndShare"):
                return "tech_drive"
            if sid == "S07_AiSkills":
                return "ai_sparkle"
            if sid == "S08_QuickStart":
                return "quickstart_lift"
            if sid == "S09_Outro":
                return "outro_groove"
    return "main_groove"


def generate_bgm() -> np.ndarray:
    total_sec, bounds, hero_sec = load_scene_timeline()
    render_sec = total_sec + 1.5
    total_samples = int(render_sec * SR)
    num_bars = int(math.ceil(render_sec / BAR_SEC))

    print(
        f"[bgm-v2] Composing {render_sec:.1f}s ({num_bars} bars @ {BPM:.0f} BPM, E major / C#m upbeat tech) "
        f"| Hero drop @ {hero_sec:.2f}s"
    )

    stem_chords = np.zeros((2, total_samples), dtype=np.float32)
    stem_lead = np.zeros((2, total_samples), dtype=np.float32)
    stem_bass = np.zeros((2, total_samples), dtype=np.float32)
    stem_drums = np.zeros((2, total_samples), dtype=np.float32)

    # Modern upbeat E major / C#m voicings: (bass_midi, chord_midis, riff_scale_midis)
    chords = {
        "C#m7":   (37, [56, 61, 64, 68], [68, 71, 73, 76, 80]),
        "Amaj7":  (33, [57, 61, 64, 68], [69, 73, 76, 80, 81]),
        "Eadd9":  (40, [56, 59, 64, 66], [68, 71, 76, 78, 83]),
        "Badd11": (35, [54, 59, 63, 66], [66, 71, 75, 78, 83]),
        "F#m9":   (42, [54, 57, 61, 64], [69, 73, 76, 80, 81]),
        "G#m7":   (44, [56, 59, 63, 66], [68, 71, 75, 78, 83]),
    }

    progressions = {
        "intro_pulse":     ["C#m7", "C#m7", "Amaj7", "Badd11"],
        "main_groove":     ["C#m7", "Amaj7", "Eadd9", "Badd11", "C#m7", "Amaj7", "F#m9", "Badd11"],
        "tech_drive":      ["F#m9", "Amaj7", "C#m7", "Badd11", "F#m9", "Amaj7", "Eadd9", "Badd11"],
        "ai_sparkle":      ["Amaj7", "Badd11", "C#m7", "G#m7"],
        "quickstart_lift": ["Amaj7", "Badd11", "C#m7", "Eadd9"],
        "outro_groove":    ["Amaj7", "Badd11", "Eadd9", "Eadd9"],
        "outro_finish":    ["Eadd9", "Eadd9", "Eadd9", "Eadd9"],
    }

    # Pre-synthesize crisp drum kit
    kick_main = synth_modern_kick(0.92)
    kick_ghost = synth_modern_kick(0.55)
    clap_main = synth_crisp_clap(0.84)
    hh_closed_hi = synth_hihat(False, 0.80)
    hh_closed_lo = synth_hihat(False, 0.42)
    hh_open = synth_hihat(True, 0.62)
    rim_snap = synth_perc_rim(0.75)

    # Add crisp riser leading into hero drop @ hero_sec
    riser = synth_riser(1.55)
    add_stereo(stem_chords, riser, int((hero_sec - 1.55) * SR), 0.9, 0.9)

    for bar in range(num_bars):
        bar_t = bar * BAR_SEC
        bar_idx = int(bar_t * SR)
        sec_name = classify_bar_section(bar_t, bounds, hero_sec, total_sec)
        prog = progressions[sec_name]
        chord_name = prog[bar % len(prog)]
        bass_midi, chord_notes, riff_notes = chords[chord_name]

        # 1) Driving Modern Drums
        if sec_name == "intro_pulse":
            # Tight rhythmic hook beat right from 0:00 (kick + rim snap + crisp 8th hats!)
            add_stereo(stem_drums, kick_main, bar_idx, 0.78, 0.78)
            add_stereo(stem_drums, kick_ghost, bar_idx + int(10 * STEP_SEC * SR), 0.65, 0.65)
            add_stereo(stem_drums, rim_snap, bar_idx + int(4 * STEP_SEC * SR), 0.85, 0.95)
            add_stereo(stem_drums, rim_snap, bar_idx + int(12 * STEP_SEC * SR), 0.95, 0.85)
            for st in range(0, 16, 2):
                h = hh_closed_hi if st % 4 == 2 else hh_closed_lo
                add_stereo(stem_drums, h, bar_idx + int(st * STEP_SEC * SR), 0.62, 0.68)
        elif sec_name == "outro_finish":
            # Crisp downbeat chord impact on first outro_finish bar, then clean decay
            if bar_t < total_sec - 2.6:
                add_stereo(stem_drums, kick_main, bar_idx, 0.72, 0.72)
                add_stereo(stem_drums, hh_open, bar_idx, 0.50, 0.55)
        else:
            # Full upbeat commercial tech groove!
            # Kick: punchy syncopated pop-electronic pattern (0, 6, 8, 10 or 4-on-floor lift in quickstart)
            if sec_name == "quickstart_lift":
                kick_steps = [(0, 1.0), (4, 0.88), (8, 1.0), (12, 0.88), (14, 0.52)]
            elif sec_name == "ai_sparkle":
                kick_steps = [(0, 0.82), (6, 0.55), (10, 0.70)]
            else:
                kick_steps = [(0, 1.0), (6, 0.62), (8, 0.92), (10, 0.58)]

            for st, k_g in kick_steps:
                k_src = kick_main if k_g > 0.75 else kick_ghost
                add_stereo(stem_drums, k_src, bar_idx + int(st * STEP_SEC * SR), k_g, k_g)

            # Crisp layered studio clap on beats 2 & 4 (steps 4 & 12)
            clap_g = 0.78 if sec_name != "ai_sparkle" else 0.52
            add_stereo(stem_drums, clap_main, bar_idx + int(4 * STEP_SEC * SR), clap_g, clap_g)
            add_stereo(stem_drums, clap_main, bar_idx + int(12 * STEP_SEC * SR), clap_g, clap_g)
            # Occasional tasteful pre-clap ghost rim on step 15 every 2nd bar
            if bar % 2 == 1 and sec_name != "ai_sparkle":
                add_stereo(stem_drums, rim_snap, bar_idx + int(15 * STEP_SEC * SR), 0.55, 0.65)

            # Driving 16th-note hi-hats + open hat lift on step 14
            hat_g = 0.82 if sec_name in ("main_groove", "quickstart_lift", "tech_drive") else 0.65
            for st in range(16):
                if st == 14 and bar % 2 == 1:
                    add_stereo(stem_drums, hh_open, bar_idx + int(st * STEP_SEC * SR), hat_g * 0.85, hat_g * 0.95)
                elif st % 2 == 0:
                    h = hh_closed_hi if st % 4 == 2 else hh_closed_lo
                    gl = hat_g * (0.95 if st % 4 == 2 else 0.72)
                    gr = hat_g * (0.72 if st % 4 == 2 else 0.95)
                    add_stereo(stem_drums, h, bar_idx + int(st * STEP_SEC * SR), gl, gr)
                elif sec_name in ("tech_drive", "quickstart_lift") and st in (3, 7, 11, 15):
                    add_stereo(stem_drums, hh_closed_lo, bar_idx + int(st * STEP_SEC * SR), hat_g * 0.45, hat_g * 0.55)

        # 2) Bright Rhythmic Chord Stabs (catchy syncopated comping, NOT static sleepy pad!)
        if sec_name == "intro_pulse":
            stab_steps = [(0, 0.36, 0.62), (6, 0.28, 0.55), (12, 0.28, 0.52)]
            bright = 0.58
        elif sec_name == "outro_finish":
            stab_steps = [(0, 1.85, 0.80)] if bar_t < total_sec - 2.6 else []
            bright = 0.85
        elif sec_name == "ai_sparkle":
            stab_steps = [(0, 0.65, 0.72), (8, 0.65, 0.68)]
            bright = 0.92
        else:
            # Upbeat modern syncopated future-tech rhythm: 1, 2.5 (step 6), 3.5 (step 10), 4.5 (step 14)
            stab_steps = [(0, 0.38, 0.82), (6, 0.30, 0.74), (10, 0.28, 0.70), (14, 0.22, 0.58)]
            bright = 1.05 if sec_name == "quickstart_lift" else 0.92

        for st, dur_s, vel in stab_steps:
            stab = synth_chord_stab(chord_notes, dur_s, velocity=vel, bright=bright)
            add_stereo(stem_chords, stab, bar_idx + int(st * STEP_SEC * SR), 0.95, 0.95)

        # 3) Bouncy Syncopated Synth Bassline
        if sec_name != "outro_finish":
            bf = midi_to_hz(bass_midi)
            bf_oct = midi_to_hz(bass_midi + 12)
            if sec_name == "intro_pulse":
                b_pat = [(0, 0.34, bf, 0.75), (6, 0.24, bf, 0.62), (10, 0.24, bf, 0.68)]
            elif sec_name == "ai_sparkle":
                b_pat = [(0, 0.65, bf, 0.78), (8, 0.65, bf, 0.72)]
            else:
                # Groovy upbeat synth-pop / tech bassline with octave bounce on step 14!
                b_pat = [
                    (0, 0.32, bf, 0.90),
                    (3, 0.16, bf, 0.55),
                    (6, 0.24, bf, 0.78),
                    (8, 0.26, bf, 0.85),
                    (10, 0.22, bf, 0.74),
                    (14, 0.18, bf_oct, 0.64),
                ]
            for st, dur_s, freq_b, vel in b_pat:
                bn = synth_punchy_bass(freq_b, dur_s, velocity=vel, bright=0.85 if sec_name != "intro_pulse" else 0.55)
                add_stereo(stem_bass, bn, bar_idx + int(st * STEP_SEC * SR), 0.85, 0.85)

        # 4) Catchy Bright Bell-Pluck Top Tech Riff (gives unmistakable personality & energy!)
        if sec_name in ("main_groove", "tech_drive", "ai_sparkle", "quickstart_lift", "outro_groove"):
            # Musical 2-bar call-and-response riff so it sounds composed & catchy (not random notes!)
            if sec_name == "ai_sparkle":
                # Sparkling ascending cyber-arpeggio
                riff_pat = [(0, 0), (2, 1), (4, 2), (6, 3), (8, 4), (10, 3), (12, 2), (14, 1)]
                v_mul = 0.78
            elif bar % 2 == 0:
                # Call bar: punchy upbeat syncopated motif
                riff_pat = [(0, 2), (3, 3), (6, 4), (10, 2), (12, 1), (14, 2)]
                v_mul = 0.82
            else:
                # Response bar: bright resolving turnaround
                riff_pat = [(0, 3), (3, 4), (6, 2), (8, 3), (11, 1), (14, 0)]
                v_mul = 0.78

            for st, note_idx in riff_pat:
                m = riff_notes[note_idx % len(riff_notes)]
                vel = (0.76 if st in (0, 6, 8) else 0.56) * v_mul
                plk = synth_bright_pluck(midi_to_hz(m), velocity=vel)
                pan = 0.30 if (st % 4 < 2) else -0.30
                g_l = math.sqrt(0.5 * (1.0 - pan))
                g_r = math.sqrt(0.5 * (1.0 + pan))
                add_stereo(stem_lead, plk, bar_idx + int(st * STEP_SEC * SR), g_l, g_r)

    # Spatial Polish: Crisp stereo ping-pong delay on lead + tight studio room on melodic bus
    print("[bgm-v2] Applying stereo delay, tight studio room reverb, and lively broadcast mastering...")
    stem_lead = apply_pingpong_delay(stem_lead, delay_sec=STEP_SEC * 3.0, feedback=0.26, mix=0.30)

    # Subtle rhythmic kick-sidechain ducking on chord stabs for modern commercial bounce!
    t_all = np.arange(total_samples, dtype=np.float64) / SR
    beat_phase = (t_all % BEAT_SEC) / BEAT_SEC
    sidechain = 0.76 + 0.24 * np.minimum(1.0, beat_phase / 0.28)
    stem_chords[0] *= sidechain.astype(np.float32)
    stem_chords[1] *= sidechain.astype(np.float32)

    melodic = stem_chords * 0.95 + stem_lead * 0.90
    melodic = apply_tight_room_reverb(melodic, wet_mix=0.17, rt60=1.15)

    mix = melodic + stem_bass * 0.92 + stem_drums * 1.05

    # Clean mastering EQ: preserve crisp energy, gentle -2.0 dB vocal pocket @ 2.4 kHz
    b_hp, a_hp = signal.butter(2, 34.0 / (SR * 0.5), btype="high")
    mix = apply_stereo_filter(mix, b_hp, a_hp)
    b_pk, a_pk = biquad_peaking(2400.0, -2.0, 1.0)
    mix = apply_stereo_filter(mix, b_pk, a_pk)

    # Musical bus glue soft-limiting
    peak = float(np.max(np.abs(mix))) + 1e-9
    mix = np.tanh((mix / peak) * 1.35) * 0.90

    # Crisp 0.6s intro fade-in (instant hook!) and smooth 2.4s outro fade-out
    fi = int(0.6 * SR)
    mix[:, :fi] *= np.linspace(0.0, 1.0, fi) ** 1.2
    fo_end = min(total_samples, int(total_sec * SR))
    fo_start = max(0, fo_end - int(2.4 * SR))
    fo_len = fo_end - fo_start
    if fo_len > 0:
        mix[:, fo_start:fo_end] *= np.linspace(1.0, 0.0, fo_len) ** 1.6
    if fo_end < total_samples:
        mix[:, fo_end:] = 0.0

    return mix.astype(np.float32)


def synth_pink_noise(n: int) -> np.ndarray:
    white = RNG.standard_normal(n)
    freqs = np.fft.rfftfreq(n, 1.0 / SR)
    spec = np.fft.rfft(white)
    scale = np.ones_like(freqs)
    mask = freqs > 20.0
    scale[mask] = 1.0 / np.sqrt(freqs[mask] / 20.0)
    scale[0] = 0.0
    pink = np.fft.irfft(spec * scale, n=n)
    pink /= float(np.max(np.abs(pink))) + 1e-9
    return pink


def generate_sfx_transition() -> np.ndarray:
    """Crisp 0.44s airy glass whoosh + bright E-major harmonic micro-chime (matches 118 BPM key)."""
    dur = 0.44
    n = int(dur * SR)
    t = np.arange(n, dtype=np.float64) / SR

    pink_l = synth_pink_noise(n)
    pink_r = synth_pink_noise(n)
    layers = [
        (320.0, 780.0, 0.09, 0.12),
        (680.0, 1850.0, 0.16, 0.10),
        (400.0, 960.0, 0.25, 0.13),
    ]
    whoosh_l = np.zeros(n, dtype=np.float64)
    whoosh_r = np.zeros(n, dtype=np.float64)
    for f_lo, f_hi, center, width in layers:
        b, a = signal.butter(2, [f_lo / (SR * 0.5), f_hi / (SR * 0.5)], btype="band")
        env = np.exp(-0.5 * ((t - center) / width) ** 2)
        whoosh_l += signal.lfilter(b, a, pink_l) * env
        whoosh_r += signal.lfilter(b, a, pink_r) * env

    pan_l = np.linspace(1.08, 0.65, n)
    pan_r = np.linspace(0.65, 1.08, n)
    whoosh = np.vstack([whoosh_l * pan_l, whoosh_r * pan_r]) * 0.36

    # Bright E5 + B5 harmonic fifth chime (in key with E major BGM!)
    chime_l = np.zeros(n, dtype=np.float64)
    chime_r = np.zeros(n, dtype=np.float64)
    notes = [
        (midi_to_hz(76), 0.07, 0.68, 0.85, 0.62),  # E5
        (midi_to_hz(83), 0.095, 0.52, 0.62, 0.85), # B5
    ]
    for freq, offset, vel, gl, gr in notes:
        dt = np.maximum(0.0, t - offset)
        active = t >= offset
        env = np.where(active, (1.0 - np.exp(-dt / 0.006)) * np.exp(-dt / 0.12), 0.0)
        sig = (np.sin(2.0 * math.pi * freq * dt) + 0.18 * np.sin(2.0 * math.pi * (2.0 * freq) * dt) * np.exp(-dt / 0.045)) * env * vel
        chime_l += sig * gl
        chime_r += sig * gr

    out = whoosh + np.vstack([chime_l, chime_r]) * 0.24
    fi = int(0.012 * SR)
    fo = int(0.055 * SR)
    out[:, :fi] *= np.linspace(0.0, 1.0, fi)
    out[:, -fo:] *= np.linspace(1.0, 0.0, fo)
    peak = float(np.max(np.abs(out))) + 1e-9
    return (out / peak * 0.56).astype(np.float32)


def generate_sfx_reveal() -> np.ndarray:
    """Bright 0.88s Eadd9 shimmer reveal swell for S01 ZMDebugKit hero logo."""
    dur = 0.88
    n = int(dur * SR)
    t = np.arange(n, dtype=np.float64) / SR

    pink_l = synth_pink_noise(n)
    pink_r = synth_pink_noise(n)
    b, a = signal.butter(2, [380.0 / (SR * 0.5), 2200.0 / (SR * 0.5)], btype="band")
    sw_env = np.exp(-0.5 * ((t - 0.22) / 0.14) ** 2)
    swell = np.vstack([signal.lfilter(b, a, pink_l) * sw_env, signal.lfilter(b, a, pink_r) * sw_env]) * 0.30

    # Shimmering strummed Eadd9 glass chord (E4, B4, F#5, G#5, E6)
    chord_l = np.zeros(n, dtype=np.float64)
    chord_r = np.zeros(n, dtype=np.float64)
    chord_notes = [
        (midi_to_hz(64), 0.12, 0.68, 0.86, 0.70),
        (midi_to_hz(71), 0.15, 0.62, 0.72, 0.86),
        (midi_to_hz(78), 0.18, 0.56, 0.88, 0.68),
        (midi_to_hz(80), 0.21, 0.50, 0.66, 0.90),
    ]
    for freq, offset, vel, gl, gr in chord_notes:
        dt = np.maximum(0.0, t - offset)
        active = t >= offset
        env = np.where(active, (1.0 - np.exp(-dt / 0.010)) * np.exp(-dt / 0.26), 0.0)
        sig = (
            np.sin(2.0 * math.pi * freq * dt)
            + 0.20 * np.sin(2.0 * math.pi * (2.0 * freq) * dt) * np.exp(-dt / 0.10)
        ) * env * vel
        chord_l += sig * gl
        chord_r += sig * gr

    out = swell + np.vstack([chord_l, chord_r]) * 0.28
    fo = int(0.11 * SR)
    out[:, -fo:] *= np.linspace(1.0, 0.0, fo)
    peak = float(np.max(np.abs(out))) + 1e-9
    return (out / peak * 0.58).astype(np.float32)


def write_stereo_wav(path: Path, audio: np.ndarray):
    path.parent.mkdir(parents=True, exist_ok=True)
    clipped = np.clip(audio, -1.0, 1.0)
    interleaved = np.empty(clipped.shape[1] * 2, dtype=np.int16)
    interleaved[0::2] = (clipped[0] * 32767.0).astype(np.int16)
    interleaved[1::2] = (clipped[1] * 32767.0).astype(np.int16)
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(SR)
        wf.writeframes(interleaved.tobytes())


def encode_loudnorm_mp3(src_wav: Path, dst_mp3: Path, ffmpeg_exe: Path, target_lufs: float = -14.0):
    cmd = [
        str(ffmpeg_exe), "-y", "-i", str(src_wav),
        "-af", f"loudnorm=I={target_lufs}:TP=-1.2:LRA=7",
        "-c:a", "libmp3lame", "-b:a", "256k", "-ar", str(SR),
        str(dst_mp3),
    ]
    res = subprocess.run(cmd, capture_output=True, text=True)
    if res.returncode != 0:
        raise RuntimeError(f"FFmpeg MP3 encode failed:\n{res.stderr[-600:]}")


def main():
    BGM_DIR.mkdir(parents=True, exist_ok=True)
    ffmpeg_exe = locate_bundled_ffmpeg()

    bgm = generate_bgm()
    tmp_wav = BGM_DIR / "_tmp_zmdebugkit_bgm.wav"
    write_stereo_wav(tmp_wav, bgm)
    print(f"[bgm-v2] Loudnorm (-14 LUFS) & encoding 256kbps stereo MP3 -> {OUT_BGM_MP3.name}")
    encode_loudnorm_mp3(tmp_wav, OUT_BGM_MP3, ffmpeg_exe, target_lufs=-14.0)
    tmp_wav.unlink(missing_ok=True)

    write_stereo_wav(OUT_SFX_TRANS, generate_sfx_transition())
    print(f"[sfx-v2] Generated crisp E-major transition -> {OUT_SFX_TRANS.name}")

    write_stereo_wav(OUT_SFX_REVEAL, generate_sfx_reveal())
    print(f"[sfx-v2] Generated bright Eadd9 hero reveal -> {OUT_SFX_REVEAL.name}")

    mp3_mb = OUT_BGM_MP3.stat().st_size / (1024 * 1024)
    print(f"[done] Upbeat BGM v2 ({mp3_mb:.2f} MB) + 2 SFX ready in {BGM_DIR}")


if __name__ == "__main__":
    main()

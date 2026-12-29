import React from "react";
import { Audio, Sequence, interpolate, staticFile } from "remotion";
import bgmRaw from "../generated/bgmManifest.json";
import { ResolvedScene, TIMELINE, VIDEO_FPS } from "../timeline";

interface BgmManifest {
  bgm: {
    path: string;
    isCustom: boolean;
    durationSec?: number;
  } | null;
  sfxTransition: string | null;
  sfxReveal: string | null;
}

const bgmManifest = bgmRaw as unknown as BgmManifest;

// Calibrated for -15 LUFS voiceover + -14 LUFS upbeat tech BGM (lively presence, crystal-clear speech)
const BGM_SPEECH_VOLUME = 0.22;
const BGM_BREATH_VOLUME = 0.34;
const SFX_TRANSITION_VOLUME = 0.28;
const SFX_REVEAL_VOLUME = 0.3;

interface SpeechWindow {
  start: number;
  end: number;
}

function buildSpeechWindows(scenes: ResolvedScene[]): SpeechWindow[] {
  const windows: SpeechWindow[] = [];
  for (const scene of scenes) {
    if (scene.cues.length === 0) continue;
    const firstCue = scene.cues[0];
    const lastCue = scene.cues[scene.cues.length - 1];
    const start = scene.fromFrame + firstCue.startFrame;
    const end = scene.fromFrame + lastCue.startFrame + lastCue.durationInFrames;
    windows.push({ start, end });
  }
  return windows;
}

const SPEECH_WINDOWS = buildSpeechWindows(TIMELINE.scenes);

/**
 * Smooth per-frame BGM gain curve:
 *  - Gently ducks under human speech (-17 dB relative -> crystal-clear narration)
 *  - Lifts subtly in inter-scene transitions and outro breathing tail
 *  - Applies global 1.2s intro fade-in and 3.0s outro fade-out (works for custom MP3s too)
 */
function computeBgmVolume(globalFrame: number, totalFrames: number, localFrame: number, segmentFrames: number, isLooped: boolean): number {
  const duckRamp = Math.round(VIDEO_FPS * 0.22); // 220ms smooth duck/release

  // Compute speech presence in [0, 1] across all scene narration windows
  let speechPresence = 0;
  for (const win of SPEECH_WINDOWS) {
    if (globalFrame >= win.start - duckRamp && globalFrame <= win.end + duckRamp) {
      const enter = interpolate(globalFrame, [win.start - duckRamp, win.start + 4], [0, 1], {
        extrapolateLeft: "clamp",
        extrapolateRight: "clamp",
      });
      const exit = interpolate(globalFrame, [win.end - 4, win.end + duckRamp], [1, 0], {
        extrapolateLeft: "clamp",
        extrapolateRight: "clamp",
      });
      speechPresence = Math.max(speechPresence, Math.min(enter, exit));
    }
  }

  let vol = interpolate(speechPresence, [0, 1], [BGM_BREATH_VOLUME, BGM_SPEECH_VOLUME]);

  // Global intro fade-in (1.2s) and outro fade-out (3.0s)
  const introFade = interpolate(globalFrame, [0, Math.round(VIDEO_FPS * 1.2)], [0, 1], {
    extrapolateLeft: "clamp",
    extrapolateRight: "clamp",
  });
  const outroFade = interpolate(
    globalFrame,
    [Math.max(0, totalFrames - Math.round(VIDEO_FPS * 3.0)), totalFrames],
    [1, 0],
    {
      extrapolateLeft: "clamp",
      extrapolateRight: "clamp",
    }
  );
  vol *= introFade * outroFade;

  // Seamless crossfade at custom-loop boundaries when user drops a shorter MP3
  if (isLooped) {
    const seam = Math.round(VIDEO_FPS * 0.45);
    const loopIn =
      globalFrame === localFrame
        ? 1
        : interpolate(localFrame, [0, seam], [0, 1], {
            extrapolateLeft: "clamp",
            extrapolateRight: "clamp",
          });
    const loopOut =
      globalFrame + (segmentFrames - localFrame) >= totalFrames
        ? 1
        : interpolate(localFrame, [Math.max(0, segmentFrames - seam), segmentFrames], [1, 0], {
            extrapolateLeft: "clamp",
            extrapolateRight: "clamp",
          });
    vol *= loopIn * loopOut;
  }

  return vol;
}

export const SoundtrackLayer: React.FC = () => {
  const totalFrames = TIMELINE.totalFrames;
  const bgm = bgmManifest.bgm;
  const sfxTransition = bgmManifest.sfxTransition;
  const sfxReveal = bgmManifest.sfxReveal;

  // Calculate loop segments if a shorter custom BGM was dropped into public/bgm/
  const bgmSegments: Array<{ from: number; duration: number }> = [];
  let isLooped = false;
  if (bgm?.path) {
    const trackFrames =
      bgm.durationSec && bgm.durationSec > 4
        ? Math.floor(bgm.durationSec * VIDEO_FPS)
        : totalFrames;
    if (trackFrames < totalFrames - Math.round(VIDEO_FPS * 0.5)) {
      isLooped = true;
      let cursor = 0;
      while (cursor < totalFrames) {
        const dur = Math.min(trackFrames, totalFrames - cursor);
        bgmSegments.push({ from: cursor, duration: dur });
        cursor += dur;
      }
    } else {
      bgmSegments.push({ from: 0, duration: totalFrames });
    }
  }

  // S01 hero brand reveal cue index = 4
  const s01 = TIMELINE.scenes[0];
  const heroRevealFrame =
    s01 && s01.cues.length > 4 ? s01.fromFrame + s01.cues[4].startFrame : null;

  return (
    <>
      {/* Continuous minimal-tech BGM with automatic speech ducking */}
      {bgm?.path
        ? bgmSegments.map((seg, idx) => (
            <Sequence
              key={`bgm_${idx}`}
              from={seg.from}
              durationInFrames={seg.duration}
              name={`BGM ${idx + 1}`}
            >
              <Audio
                src={staticFile(bgm.path)}
                volume={(localFrame) =>
                  computeBgmVolume(seg.from + localFrame, totalFrames, localFrame, seg.duration, isLooped)
                }
              />
            </Sequence>
          ))
        : null}

      {/* Soft warm Amaj9 shimmer on S01 hero brand reveal */}
      {sfxReveal && heroRevealFrame !== null ? (
        <Sequence
          from={Math.max(0, heroRevealFrame - 10)}
          durationInFrames={Math.round(VIDEO_FPS * 1.0)}
          name="SFX · Hero Reveal"
        >
          <Audio src={staticFile(sfxReveal)} volume={SFX_REVEAL_VOLUME} />
        </Sequence>
      ) : null}

      {/* Ultra-subtle airy glass whoosh + harmonic micro-chime on scene switches (S02..S09) */}
      {sfxTransition
        ? TIMELINE.scenes.slice(1).map((scene) => (
            <Sequence
              key={`sfx_trans_${scene.id}`}
              from={Math.max(0, scene.fromFrame - 4)}
              durationInFrames={Math.round(VIDEO_FPS * 0.6)}
              name={`SFX · ${scene.id}`}
            >
              <Audio src={staticFile(sfxTransition)} volume={SFX_TRANSITION_VOLUME} />
            </Sequence>
          ))
        : null}
    </>
  );
};

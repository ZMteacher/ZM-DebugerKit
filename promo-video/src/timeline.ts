import scriptRaw from "./scriptData.json";
import voiceRaw from "./generated/voiceManifest.json";
import clipRaw from "./generated/clipManifest.json";

export interface TimedCue {
  text: string;
  audio?: string;
  startSec: number;
  endSec: number;
  startFrame: number;
  durationInFrames: number;
}

export interface ClipInfo {
  path: string;
  durationSec?: number;
  width?: number;
  height?: number;
}

export interface ResolvedScene {
  id: string;
  index: number;
  chapter: string;
  title: string;
  clipId?: string;
  clip?: ClipInfo;
  clipPath?: string;
  sceneAudio?: string;
  sceneAudioStartFrame?: number;
  fromFrame: number;
  durationInFrames: number;
  durationSec: number;
  cues: TimedCue[];
}

interface RawScriptScene {
  id: string;
  chapter: string;
  title: string;
  clipId?: string;
  clipFile?: string;
  defaultDurationSec: number;
  cues: string[];
}

interface VoiceCue {
  text: string;
  audio?: string;
  startSec: number;
  endSec: number;
  durationSec: number;
}

interface VoiceManifest {
  generated: boolean;
  voice: string;
  rate: string;
  totalDurationSec?: number;
  scenes: Record<
    string,
    {
      durationSec: number;
      sceneAudio?: string;
      sceneAudioStartSec?: number;
      cues: VoiceCue[];
    }
  >;
}

export const VIDEO_FPS = scriptRaw.fps;
export const VIDEO_WIDTH = scriptRaw.width;
export const VIDEO_HEIGHT = scriptRaw.height;

const voiceManifest = voiceRaw as unknown as VoiceManifest;
const clipManifest = clipRaw as unknown as Record<string, string | ClipInfo>;

function normalizeClip(entry: string | ClipInfo | undefined): ClipInfo | undefined {
  if (!entry) return undefined;
  if (typeof entry === "string") return { path: entry };
  return entry.path ? entry : undefined;
}

function buildFallbackCues(texts: string[], totalSec: number, fps: number): TimedCue[] {
  const lead = 0.3;
  const tail = 0.4;
  const usable = Math.max(2, totalSec - lead - tail);
  const totalChars = texts.reduce((acc, s) => acc + Math.max(4, s.length), 0);

  let cursor = lead;
  return texts.map((text) => {
    const share = (Math.max(4, text.length) / totalChars) * usable;
    const startSec = cursor;
    const endSec = cursor + share;
    cursor = endSec;
    return {
      text,
      startSec,
      endSec,
      startFrame: Math.round(startSec * fps),
      durationInFrames: Math.max(15, Math.round(share * fps)),
    };
  });
}

export function resolveTimeline(): {
  scenes: ResolvedScene[];
  totalFrames: number;
  hasVoiceover: boolean;
  realClipCount: number;
} {
  let cursorFrame = 0;
  let realClipCount = 0;
  const rawScenes = scriptRaw.scenes as RawScriptScene[];

  const scenes: ResolvedScene[] = rawScenes.map((scene, index) => {
    const voiceEntry = voiceManifest.generated ? voiceManifest.scenes[scene.id] : undefined;
    const durationSec = voiceEntry ? voiceEntry.durationSec : scene.defaultDurationSec;
    const durationInFrames = Math.max(VIDEO_FPS * 4, Math.ceil(durationSec * VIDEO_FPS));

    const cues: TimedCue[] = voiceEntry
      ? voiceEntry.cues.map((c) => ({
          text: c.text,
          audio: c.audio,
          startSec: c.startSec,
          endSec: c.endSec,
          startFrame: Math.round(c.startSec * VIDEO_FPS),
          durationInFrames: Math.max(12, Math.round(c.durationSec * VIDEO_FPS)),
        }))
      : buildFallbackCues(scene.cues, durationSec, VIDEO_FPS);

    const clip = scene.clipId ? normalizeClip(clipManifest[scene.clipId]) : undefined;
    const clipPath = clip?.path;
    if (clipPath) {
      realClipCount += 1;
    }

    const resolved: ResolvedScene = {
      id: scene.id,
      index,
      chapter: scene.chapter,
      title: scene.title,
      clipId: scene.clipId,
      clip,
      clipPath,
      sceneAudio: voiceEntry?.sceneAudio,
      sceneAudioStartFrame:
        voiceEntry?.sceneAudioStartSec != null
          ? Math.round(voiceEntry.sceneAudioStartSec * VIDEO_FPS)
          : 0,
      fromFrame: cursorFrame,
      durationInFrames,
      durationSec,
      cues,
    };
    cursorFrame += durationInFrames;
    return resolved;
  });

  return {
    scenes,
    totalFrames: cursorFrame,
    hasVoiceover: Boolean(voiceManifest.generated),
    realClipCount,
  };
}

export const TIMELINE = resolveTimeline();

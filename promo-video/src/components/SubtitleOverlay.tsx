import React from "react";
import {
  AbsoluteFill,
  Audio,
  Sequence,
  interpolate,
  spring,
  staticFile,
  useCurrentFrame,
  useVideoConfig,
} from "remotion";
import { TimedCue } from "../timeline";
import { THEME } from "./theme";

interface SubtitleOverlayProps {
  cues: TimedCue[];
  sceneAudio?: string;
  sceneAudioStartFrame?: number;
}

export const SubtitleOverlay: React.FC<SubtitleOverlayProps> = ({
  cues,
  sceneAudio,
  sceneAudioStartFrame = 0,
}) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();

  const activeCue = cues.find(
    (c) => frame >= c.startFrame && frame < c.startFrame + c.durationInFrames + 6
  );

  return (
    <AbsoluteFill style={{ pointerEvents: "none", zIndex: 40 }}>
      {/* Continuous scene-level human recording (zero seams between sentences) OR per-cue AI audio */}
      {sceneAudio ? (
        <Sequence from={sceneAudioStartFrame}>
          <Audio src={staticFile(sceneAudio)} volume={1.0} />
        </Sequence>
      ) : (
        cues.map((cue, idx) =>
          cue.audio ? (
            <Sequence
              key={`${cue.audio}_${idx}`}
              from={cue.startFrame}
              durationInFrames={cue.durationInFrames + 12}
            >
              <Audio src={staticFile(cue.audio)} volume={1.0} />
            </Sequence>
          ) : null
        )
      )}

      {/* Broadcast-grade Bilibili captions */}
      {activeCue ? (
        <CaptionPill cue={activeCue} localFrame={frame - activeCue.startFrame} fps={fps} />
      ) : null}
    </AbsoluteFill>
  );
};

const CaptionPill: React.FC<{ cue: TimedCue; localFrame: number; fps: number }> = ({
  cue,
  localFrame,
  fps,
}) => {
  const pop = spring({
    frame: localFrame,
    fps,
    config: { damping: 18, stiffness: 220, mass: 0.7 },
  });
  const fadeOut = interpolate(
    localFrame,
    [Math.max(0, cue.durationInFrames - 6), cue.durationInFrames + 5],
    [1, 0],
    { extrapolateLeft: "clamp", extrapolateRight: "clamp" }
  );

  return (
    <div
      style={{
        position: "absolute",
        bottom: 36,
        left: 110,
        right: 110,
        display: "flex",
        justifyContent: "center",
        opacity: Math.min(pop, fadeOut),
        transform: `translateY(${interpolate(pop, [0, 1], [14, 0])}px) scale(${interpolate(
          pop,
          [0, 1],
          [0.97, 1]
        )})`,
      }}
    >
      <div
        style={{
          maxWidth: 1520,
          padding: "13px 30px",
          borderRadius: 16,
          backgroundColor: "rgba(9, 13, 22, 0.86)",
          border: `1px solid rgba(56, 189, 248, 0.32)`,
          boxShadow: "0 14px 36px rgba(0, 0, 0, 0.55)",
          textAlign: "center",
        }}
      >
        <span
          style={{
            fontFamily: THEME.fontSans,
            fontSize: 33,
            fontWeight: 700,
            lineHeight: 1.38,
            color: "#F8FAFC",
            textShadow: "0 2px 10px rgba(0, 0, 0, 0.75)",
            letterSpacing: 0.3,
          }}
        >
          {cue.text.replace(/[，；：、。]+$/u, "")}
        </span>
      </div>
    </div>
  );
};

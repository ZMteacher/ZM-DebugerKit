import React from "react";
import { AbsoluteFill, interpolate, useCurrentFrame, useVideoConfig } from "remotion";
import { THEME } from "./theme";

interface BackdropProps {
  chapter: string;
  sceneIndex: number;
  totalScenes: number;
  globalFrame: number;
  totalFrames: number;
  accentColor?: string;
}

export const Backdrop: React.FC<BackdropProps> = ({
  chapter,
  sceneIndex,
  totalScenes,
  globalFrame,
  totalFrames,
  accentColor = THEME.accentBlue,
}) => {
  const frame = useCurrentFrame();
  const { width } = useVideoConfig();

  const orb1X = interpolate(frame, [0, 900], [-120, 140]);
  const orb1Y = interpolate(frame, [0, 900], [-60, 80]);
  const orb2X = interpolate(frame, [0, 900], [160, -100]);
  const progressRatio = Math.min(1, Math.max(0, globalFrame / Math.max(1, totalFrames)));

  return (
    <AbsoluteFill
      style={{
        backgroundColor: THEME.bgDeep,
        fontFamily: THEME.fontSans,
        overflow: "hidden",
      }}
    >
      {/* Subtle architectural grid */}
      <AbsoluteFill
        style={{
          backgroundImage: `
            linear-gradient(to right, rgba(148, 163, 184, 0.055) 1px, transparent 1px),
            linear-gradient(to bottom, rgba(148, 163, 184, 0.055) 1px, transparent 1px)
          `,
          backgroundSize: "64px 64px",
          maskImage: "radial-gradient(ellipse 85% 75% at 50% 45%, black 35%, transparent 100%)",
          WebkitMaskImage: "radial-gradient(ellipse 85% 75% at 50% 45%, black 35%, transparent 100%)",
        }}
      />

      {/* Ambient cyber light orbs */}
      <div
        style={{
          position: "absolute",
          left: -180 + orb1X,
          top: -180 + orb1Y,
          width: 780,
          height: 780,
          borderRadius: "50%",
          background: `radial-gradient(circle, ${accentColor}26 0%, transparent 68%)`,
          filter: "blur(30px)",
        }}
      />
      <div
        style={{
          position: "absolute",
          right: -200 + orb2X,
          bottom: -220,
          width: 720,
          height: 720,
          borderRadius: "50%",
          background: `radial-gradient(circle, ${THEME.accentCyan}1F 0%, transparent 68%)`,
          filter: "blur(36px)",
        }}
      />

      {/* Top HUD bar */}
      <div
        style={{
          position: "absolute",
          top: 28,
          left: 48,
          right: 48,
          display: "flex",
          alignItems: "center",
          justifyContent: "space-between",
          zIndex: 20,
        }}
      >
        <div
          style={{
            display: "flex",
            alignItems: "center",
            gap: 12,
            padding: "8px 16px",
            borderRadius: 999,
            backgroundColor: "rgba(15, 20, 31, 0.78)",
            border: `1px solid ${THEME.border}`,
          }}
        >
          <div
            style={{
              width: 9,
              height: 9,
              borderRadius: "50%",
              backgroundColor: accentColor,
              boxShadow: `0 0 12px ${accentColor}`,
            }}
          />
          <span
            style={{
              color: THEME.textPrimary,
              fontSize: 18,
              fontWeight: 700,
              letterSpacing: 0.4,
            }}
          >
            ZMDebugKit
          </span>
          <span style={{ color: THEME.textMuted, fontSize: 16 }}>|</span>
          <span style={{ color: THEME.accentCyan, fontSize: 17, fontWeight: 600 }}>
            {chapter}
          </span>
        </div>

        <div
          style={{
            display: "flex",
            alignItems: "center",
            gap: 10,
            padding: "8px 16px",
            borderRadius: 999,
            backgroundColor: "rgba(15, 20, 31, 0.72)",
            border: `1px solid ${THEME.border}`,
            color: THEME.textSecondary,
            fontSize: 16,
            fontFamily: THEME.fontMono,
          }}
        >
          <span>UNITY 2021.3 / 2022.3 / UNITY 6</span>
          <span style={{ color: THEME.borderStrong }}>•</span>
          <span style={{ color: THEME.textPrimary, fontWeight: 700 }}>
            {String(sceneIndex + 1).padStart(2, "0")} / {String(totalScenes).padStart(2, "0")}
          </span>
        </div>
      </div>

      {/* Bottom ultra-clean progress rail */}
      <div
        style={{
          position: "absolute",
          left: 0,
          bottom: 0,
          width,
          height: 5,
          backgroundColor: "rgba(255,255,255,0.06)",
          zIndex: 50,
        }}
      >
        <div
          style={{
            width: `${progressRatio * 100}%`,
            height: "100%",
            background: `linear-gradient(90deg, ${THEME.accentBlue}, ${THEME.accentCyan})`,
            boxShadow: `0 0 12px ${THEME.accentCyan}`,
          }}
        />
      </div>
    </AbsoluteFill>
  );
};

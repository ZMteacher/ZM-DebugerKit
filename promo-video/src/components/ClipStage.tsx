import React from "react";
import {
  Loop,
  OffthreadVideo,
  interpolate,
  spring,
  staticFile,
  useCurrentFrame,
  useVideoConfig,
} from "remotion";
import { ClipInfo } from "../timeline";
import { THEME } from "./theme";

interface ClipStageProps {
  title: string;
  badgeText?: string;
  clip?: ClipInfo;
  clipPath?: string;
  sceneDurationInFrames?: number;
  /** Optional non-destructive top crop fraction (0..0.3), e.g. 0.028 to hide OS title bar */
  cropTop?: number;
  /** Optional non-destructive bottom crop fraction (0..0.3), e.g. 0.047 to hide Windows taskbar */
  cropBottom?: number;
  width?: number;
  height?: number;
  fallback: React.ReactNode;
}

/**
 * 商业展示视窗容器：
 * - 若 public/clips/ 下已放入对应 OBS 实录 MP4，自动无缝播放真机/Unity 录屏：
 *   1) 自动匹配 16:9 画面完整展示（支持无损微裁切顶/底系统栏，不拉伸、不裁左右内容）
 *   2) 根据实录时长与当前幕配音时长智能平滑调速（0.62x~1.48x）或无缝循环，绝不黑屏定格
 * - 若暂未录屏，自动展示内置的高保真交互动效演示，无需等待即可完整预览与渲染
 */
export const ClipStage: React.FC<ClipStageProps> = ({
  title,
  badgeText,
  clip,
  clipPath,
  sceneDurationInFrames,
  cropTop = 0,
  cropBottom = 0,
  width = 1180,
  height = 684,
  fallback,
}) => {
  const frame = useCurrentFrame();
  const { fps, durationInFrames: compDurationInFrames } = useVideoConfig();
  const effectiveDurationInFrames = sceneDurationInFrames ?? compDurationInFrames;

  const resolvedPath = clip?.path ?? clipPath;
  const sceneSec = effectiveDurationInFrames / fps;
  const clipSec = clip?.durationSec;

  const safeCropTop = resolvedPath ? Math.max(0, Math.min(0.3, cropTop)) : 0;
  const safeCropBottom = resolvedPath ? Math.max(0, Math.min(0.3, cropBottom)) : 0;
  const hasVerticalCrop = safeCropTop > 0 || safeCropBottom > 0;
  const visibleVFrac = Math.max(0.5, 1 - safeCropTop - safeCropBottom);
  const chromeHeight = 44;
  const stageHeight = hasVerticalCrop
    ? Math.round(chromeHeight + (height - chromeHeight) * visibleVFrac)
    : height;

  // Smart playbackRate & loop calculation so real recordings never end early or cut off the climax
  let playbackRate = 1.0;
  let loopFrames: number | null = null;
  if (clipSec && clipSec > 0.5) {
    const ratio = clipSec / sceneSec;
    if (ratio >= 0.62 && ratio <= 1.48) {
      // Smoothly fit full clip to exact scene duration (slight buffer so final frame never overflows)
      playbackRate = Math.max(0.62, Math.min(1.48, (clipSec - 0.15) / sceneSec));
    } else if (ratio < 0.62) {
      playbackRate = 0.85;
      loopFrames = Math.max(30, Math.floor(((clipSec - 0.1) / playbackRate) * fps));
    } else {
      playbackRate = 1.45;
    }
  }

  const enter = spring({
    frame,
    fps,
    config: { damping: 16, stiffness: 120, mass: 0.9 },
  });

  const gentleZoom = interpolate(frame, [0, effectiveDurationInFrames], [1.0, 1.022], {
    extrapolateRight: "clamp",
  });

  const videoNode = resolvedPath ? (
    <OffthreadVideo
      src={staticFile(resolvedPath)}
      muted
      playbackRate={playbackRate}
      style={
        hasVerticalCrop
          ? {
              position: "absolute",
              left: 0,
              top: `${(-(safeCropTop / visibleVFrac) * 100).toFixed(4)}%`,
              width: "100%",
              height: `${(100 / visibleVFrac).toFixed(4)}%`,
              objectFit: "cover",
              backgroundColor: "#0B0F17",
              transform: `scale(${gentleZoom})`,
              transformOrigin: "center center",
            }
          : {
              width: "100%",
              height: "100%",
              objectFit: "contain",
              backgroundColor: "#0B0F17",
              transform: `scale(${gentleZoom})`,
            }
      }
    />
  ) : null;

  return (
    <div
      style={{
        width,
        height: stageHeight,
        borderRadius: 18,
        backgroundColor: THEME.bgSurface,
        border: `1.5px solid ${THEME.borderStrong}`,
        boxShadow:
          "0 28px 80px rgba(0, 0, 0, 0.62), 0 0 0 1px rgba(59, 130, 246, 0.14)",
        overflow: "hidden",
        display: "flex",
        flexDirection: "column",
        transform: `translateY(${interpolate(enter, [0, 1], [34, 0])}px) scale(${interpolate(
          enter,
          [0, 1],
          [0.95, 1]
        )})`,
        opacity: enter,
      }}
    >
      {/* Window chrome */}
      <div
        style={{
          height: 44,
          padding: "0 18px",
          backgroundColor: "#111726",
          borderBottom: `1px solid ${THEME.border}`,
          display: "flex",
          alignItems: "center",
          justifyContent: "space-between",
          flexShrink: 0,
        }}
      >
        <div style={{ display: "flex", alignItems: "center", gap: 9 }}>
          <span style={{ width: 11, height: 11, borderRadius: "50%", backgroundColor: "#EF4444" }} />
          <span style={{ width: 11, height: 11, borderRadius: "50%", backgroundColor: "#F59E0B" }} />
          <span style={{ width: 11, height: 11, borderRadius: "50%", backgroundColor: "#22C55E" }} />
          <span
            style={{
              marginLeft: 12,
              fontSize: 15,
              fontWeight: 600,
              color: THEME.textSecondary,
              fontFamily: THEME.fontSans,
            }}
          >
            {title}
          </span>
        </div>

        <div style={{ display: "flex", alignItems: "center", gap: 10 }}>
          {badgeText ? (
            <span
              style={{
                padding: "3px 11px",
                borderRadius: 999,
                fontSize: 13,
                fontWeight: 700,
                backgroundColor: resolvedPath ? THEME.successSoft : THEME.accentBlueSoft,
                color: resolvedPath ? THEME.successText : THEME.accentBlueBright,
                border: `1px solid ${resolvedPath ? "rgba(34,197,94,0.35)" : "rgba(59,130,246,0.38)"}`,
              }}
            >
              {resolvedPath ? "REAL UNITY RECORDING" : badgeText}
            </span>
          ) : null}
        </div>
      </div>

      {/* Viewport */}
      <div style={{ position: "relative", flex: 1, overflow: "hidden", backgroundColor: "#0B0F17" }}>
        {resolvedPath ? (
          loopFrames ? (
            <Loop durationInFrames={loopFrames}>{videoNode}</Loop>
          ) : (
            videoNode
          )
        ) : (
          <div style={{ width: "100%", height: "100%" }}>{fallback}</div>
        )}
      </div>
    </div>
  );
};

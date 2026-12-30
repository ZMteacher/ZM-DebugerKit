import React from "react";
import {
  AbsoluteFill,
  Img,
  interpolate,
  spring,
  staticFile,
  useCurrentFrame,
  useVideoConfig,
} from "remotion";
import { THEME } from "../components/theme";

const PLATFORMS = ["Windows", "macOS", "Android", "iOS", "WebGL", "微信小游戏"];

export const S09OutroScene: React.FC = () => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();

  const logoPop = spring({ frame, fps, config: { damping: 14, stiffness: 120 } });
  const ctaPop = spring({ frame: frame - 65, fps, config: { damping: 14, stiffness: 130 } });

  return (
    <AbsoluteFill
      style={{
        display: "flex",
        flexDirection: "column",
        alignItems: "center",
        justifyContent: "center",
        paddingBottom: 70,
        fontFamily: THEME.fontSans,
      }}
    >
      <div
        style={{
          display: "flex",
          alignItems: "center",
          gap: 28,
          marginBottom: 28,
          opacity: logoPop,
          transform: `scale(${interpolate(logoPop, [0, 1], [0.9, 1])})`,
        }}
      >
        <div
          style={{
            padding: 14,
            borderRadius: 28,
            background: "linear-gradient(145deg, rgba(34,211,238,0.18), rgba(59,130,246,0.08))",
            border: "1.5px solid rgba(34,211,238,0.5)",
            boxShadow: "0 0 60px rgba(34,211,238,0.28)",
          }}
        >
          <Img
            src={staticFile("branding/logo_a_cyber_shield.png")}
            style={{ width: 136, height: 136, objectFit: "contain", borderRadius: 20 }}
          />
        </div>
        <div>
          <div
            style={{
              fontSize: 74,
              fontWeight: 900,
              background: "linear-gradient(90deg, #F8FAFC 15%, #38BDF8 70%, #FBBF24 100%)",
              WebkitBackgroundClip: "text",
              WebkitTextFillColor: "transparent",
              lineHeight: 1.08,
            }}
          >
            ZMDebugKit
          </div>
          <div style={{ fontSize: 28, color: THEME.textSecondary, fontWeight: 600, marginTop: 6 }}>
            全平台 · 零依赖 · 开源免费的 Unity 商业级调试框架
          </div>
        </div>
      </div>

      {/* Platform pill strip */}
      <div style={{ display: "flex", gap: 14, marginBottom: 34 }}>
        {PLATFORMS.map((p, idx) => (
          <span
            key={p}
            style={{
              padding: "9px 20px",
              borderRadius: 999,
              backgroundColor: THEME.bgSurface,
              border: `1px solid ${idx === 5 ? THEME.success : THEME.borderStrong}`,
              color: idx === 5 ? THEME.successText : THEME.textPrimary,
              fontSize: 20,
              fontWeight: 700,
            }}
          >
            ✓ {p}
          </span>
        ))}
      </div>

      {/* GitHub Repo Card */}
      <div
        style={{
          padding: "24px 44px",
          borderRadius: 20,
          backgroundColor: "rgba(15, 22, 36, 0.92)",
          border: `1.5px solid ${THEME.accentBlue}`,
          boxShadow: "0 24px 64px rgba(59, 130, 246, 0.25)",
          textAlign: "center",
          marginBottom: 34,
          opacity: ctaPop,
          transform: `translateY(${interpolate(ctaPop, [0, 1], [24, 0])}px)`,
        }}
      >
        <div style={{ fontSize: 18, color: THEME.accentCyan, fontWeight: 700, marginBottom: 8 }}>
          GITHUB 开源地址 & UPM 一键安装链接见置顶评论
        </div>
        <div
          style={{
            fontSize: 32,
            fontWeight: 800,
            fontFamily: THEME.fontMono,
            color: THEME.textPrimary,
            letterSpacing: 0.4,
          }}
        >
          github.com/ZMteacher/ZMDebugKit-Unity
        </div>
      </div>

      {/* Bilibili Triple Action Bar */}
      <div
        style={{
          display: "flex",
          gap: 24,
          opacity: ctaPop,
        }}
      >
        {[
          { icon: "👍", label: "点 个 赞", color: "#38BDF8" },
          { icon: "🪙", label: "投 个 币", color: "#FBBF24" },
          { icon: "⭐", label: "收 藏 + Star", color: "#FB7185" },
        ].map((btn) => (
          <div
            key={btn.label}
            style={{
              padding: "14px 30px",
              borderRadius: 999,
              backgroundColor: `${btn.color}1E`,
              border: `1.5px solid ${btn.color}88`,
              color: btn.color,
              fontSize: 24,
              fontWeight: 800,
              display: "flex",
              alignItems: "center",
              gap: 10,
            }}
          >
            <span>{btn.icon}</span>
            <span>{btn.label}</span>
          </div>
        ))}
      </div>
    </AbsoluteFill>
  );
};

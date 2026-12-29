import React from "react";
import { AbsoluteFill, Img, staticFile } from "remotion";
import { THEME } from "./components/theme";

/**
 * 1920x1080 高点击率 B站商业封面（Remotion Still 一键导出 PNG，中文字体 100% 锐利零乱码）
 */
export const BilibiliCover: React.FC = () => {
  return (
    <AbsoluteFill
      style={{
        backgroundColor: "#080C15",
        fontFamily: THEME.fontSans,
        overflow: "hidden",
        padding: "64px 76px",
        display: "flex",
        flexDirection: "row",
        alignItems: "center",
        justifyContent: "space-between",
        gap: 48,
      }}
    >
      {/* Background cyber grid + glow */}
      <AbsoluteFill
        style={{
          backgroundImage: `
            linear-gradient(to right, rgba(56, 189, 248, 0.08) 1px, transparent 1px),
            linear-gradient(to bottom, rgba(56, 189, 248, 0.08) 1px, transparent 1px)
          `,
          backgroundSize: "56px 56px",
        }}
      />
      <div
        style={{
          position: "absolute",
          left: -180,
          top: -160,
          width: 900,
          height: 900,
          borderRadius: "50%",
          background: "radial-gradient(circle, rgba(59,130,246,0.32) 0%, transparent 65%)",
          filter: "blur(30px)",
        }}
      />
      <div
        style={{
          position: "absolute",
          right: -140,
          bottom: -180,
          width: 820,
          height: 820,
          borderRadius: "50%",
          background: "radial-gradient(circle, rgba(34,211,238,0.28) 0%, transparent 65%)",
          filter: "blur(36px)",
        }}
      />

      {/* Left: High-impact headline + badges */}
      <div style={{ position: "relative", zIndex: 10, flex: 1.08, display: "flex", flexDirection: "column" }}>
        <div style={{ display: "flex", alignItems: "center", gap: 16, marginBottom: 26 }}>
          <span
            style={{
              padding: "10px 24px",
              borderRadius: 12,
              background: "linear-gradient(90deg, #EF4444, #F97316)",
              color: "#FFFFFF",
              fontSize: 30,
              fontWeight: 900,
              boxShadow: "0 10px 30px rgba(239,68,68,0.45)",
            }}
          >
            开源免费
          </span>
          <span
            style={{
              padding: "10px 22px",
              borderRadius: 12,
              backgroundColor: "rgba(34,211,238,0.16)",
              border: "2px solid rgba(34,211,238,0.55)",
              color: "#22D3EE",
              fontSize: 28,
              fontWeight: 800,
            }}
          >
            UNITY 2021 ~ UNITY 6
          </span>
        </div>

        <div
          style={{
            fontSize: 88,
            fontWeight: 900,
            lineHeight: 1.12,
            color: "#F8FAFC",
            textShadow: "0 8px 32px rgba(0,0,0,0.7)",
            marginBottom: 18,
          }}
        >
          别再用 <span style={{ color: "#F87171", textDecoration: "line-through" }}>Debug.Log</span> 了！
        </div>

        <div
          style={{
            fontSize: 56,
            fontWeight: 900,
            lineHeight: 1.2,
            background: "linear-gradient(90deg, #38BDF8 0%, #4ADE80 55%, #FBBF24 100%)",
            WebkitBackgroundClip: "text",
            WebkitTextFillColor: "transparent",
            marginBottom: 34,
          }}
        >
          全平台商业级 Unity 日志调试框架
        </div>

        <div style={{ display: "flex", flexDirection: "column", gap: 16 }}>
          {[
            { icon: "⚡", text: "编译期真 0 开销 · 零外部包依赖", color: "#38BDF8" },
            { icon: "📊", text: "无头静默压测 · 异常前 100 条快照", color: "#FBBF24" },
            { icon: "🤖", text: "支持微信小游戏 + 钉钉推送 + AI 自动排错", color: "#4ADE80" },
          ].map((row) => (
            <div
              key={row.text}
              style={{
                display: "flex",
                alignItems: "center",
                gap: 14,
                padding: "14px 22px",
                borderRadius: 14,
                backgroundColor: "rgba(17, 24, 39, 0.88)",
                border: `2px solid ${row.color}66`,
                fontSize: 32,
                fontWeight: 800,
                color: "#F8FAFC",
              }}
            >
              <span>{row.icon}</span>
              <span>{row.text}</span>
            </div>
          ))}
        </div>
      </div>

      {/* Right: Cyber Shield Hero + Miniature Feature Card */}
      <div
        style={{
          position: "relative",
          zIndex: 10,
          width: 610,
          display: "flex",
          flexDirection: "column",
          alignItems: "center",
          gap: 24,
        }}
      >
        <div
          style={{
            padding: 26,
            borderRadius: 42,
            background: "linear-gradient(145deg, rgba(34,211,238,0.22), rgba(15,23,42,0.92))",
            border: "2.5px solid rgba(34,211,238,0.65)",
            boxShadow: "0 28px 90px rgba(34,211,238,0.32)",
            display: "flex",
            flexDirection: "column",
            alignItems: "center",
            width: "100%",
          }}
        >
          <Img
            src={staticFile("branding/logo_a_cyber_shield.png")}
            style={{ width: 280, height: 280, objectFit: "contain", borderRadius: 28, marginBottom: 16 }}
          />
          <div style={{ fontSize: 56, fontWeight: 900, color: "#F8FAFC", letterSpacing: 0.5 }}>
            ZMDebugKit <span style={{ color: "#38BDF8", fontSize: 34 }}>v1.6</span>
          </div>
          <div
            style={{
              marginTop: 18,
              width: "100%",
              padding: "16px 20px",
              borderRadius: 16,
              backgroundColor: "#0B0F18",
              border: "1.5px solid #27344D",
              display: "grid",
              gridTemplateColumns: "1fr 1fr",
              gap: 12,
              fontFamily: THEME.fontMono,
              fontSize: 22,
              fontWeight: 700,
            }}
          >
            <div style={{ color: "#4ADE80" }}>● OPEN_LOG 剔除</div>
            <div style={{ color: "#38BDF8" }}>● 0 DrawCall 隐藏</div>
            <div style={{ color: "#FBBF24" }}>● P95 / 1% Low</div>
            <div style={{ color: "#C084FC" }}>● 双 AI Skill</div>
          </div>
        </div>
      </div>
    </AbsoluteFill>
  );
};

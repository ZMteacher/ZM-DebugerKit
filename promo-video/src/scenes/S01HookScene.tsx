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
import { TimedCue } from "../timeline";
import { THEME } from "../components/theme";

const PAIN_POINTS = [
  {
    tag: "GC 掉帧 + 泄密风险",
    title: "正式包忘删 Debug.Log",
    detail: "字符串拼接照常分配堆内存，低端机卡顿、内部数据泄露",
    accent: THEME.danger,
    bg: THEME.dangerSoft,
    cueIndex: 1,
  },
  {
    tag: "真机排错黑盒",
    title: "手机出 Bug 抓不到日志",
    detail: "没带数据线、QA 只截了最后一行报错，崩溃上下文全丢失",
    accent: THEME.warning,
    bg: THEME.warningSoft,
    cueIndex: 2,
  },
  {
    tag: "小游戏直接崩",
    title: "微信小游戏报错 + 满屏 □□□",
    detail: "多线程写盘直接异常，缺少系统字体中文全变豆腐块",
    accent: "#A855F7",
    bg: "rgba(168, 85, 247, 0.16)",
    cueIndex: 3,
  },
];

export const S01HookScene: React.FC<{ cues: TimedCue[] }> = ({ cues }) => {
  const frame = useCurrentFrame();
  const { fps, durationInFrames } = useVideoConfig();

  // Trigger brand hero reveal on exact cue 4 ("今天把我打磨多年的商业级日志与调试框架 ZMDebugKit 彻底开源")
  const heroStart = cues[4]?.startFrame ?? Math.round(durationInFrames * 0.65);
  const painFadeOut = interpolate(frame, [heroStart - 22, heroStart - 4], [1, 0], {
    extrapolateLeft: "clamp",
    extrapolateRight: "clamp",
  });
  const heroEnter = spring({
    frame: frame - heroStart,
    fps,
    config: { damping: 14, stiffness: 110 },
  });

  const headingPop = spring({ frame, fps, config: { damping: 15, stiffness: 140 } });

  return (
    <AbsoluteFill style={{ fontFamily: THEME.fontSans }}>
      {/* Part A: Pain-point slam */}
      {painFadeOut > 0.01 ? (
        <AbsoluteFill
          style={{
            padding: "110px 88px 140px",
            display: "flex",
            flexDirection: "column",
            justifyContent: "center",
            opacity: painFadeOut,
            transform: `scale(${interpolate(painFadeOut, [0, 1], [0.95, 1])})`,
          }}
        >
          <div
            style={{
              textAlign: "center",
              marginBottom: 44,
              opacity: headingPop,
              transform: `translateY(${interpolate(headingPop, [0, 1], [24, 0])}px)`,
            }}
          >
            <div
              style={{
                display: "inline-block",
                padding: "6px 18px",
                borderRadius: 999,
                backgroundColor: THEME.dangerSoft,
                border: "1px solid rgba(239,68,68,0.45)",
                color: THEME.dangerText,
                fontSize: 20,
                fontWeight: 700,
                marginBottom: 16,
              }}
            >
              UNITY 商业项目高频踩坑现场
            </div>
            <div
              style={{
                fontSize: 64,
                fontWeight: 900,
                color: THEME.textPrimary,
                letterSpacing: -0.5,
              }}
            >
              你是不是还在用原生 <span style={{ color: THEME.dangerText }}>Debug.Log</span> ？
            </div>
          </div>

          <div style={{ display: "flex", gap: 28, justifyContent: "center" }}>
            {PAIN_POINTS.map((p, idx) => {
              const enterAt = cues[p.cueIndex]?.startFrame ?? (45 + idx * 120);
              const cardSpring = spring({
                frame: frame - enterAt,
                fps,
                config: { damping: 14, stiffness: 150 },
              });
              return (
                <div
                  key={idx}
                  style={{
                    flex: 1,
                    padding: "32px 28px",
                    borderRadius: 20,
                    backgroundColor: THEME.bgSurface,
                    border: `1.5px solid ${p.accent}66`,
                    boxShadow: `0 22px 54px rgba(0,0,0,0.5), inset 0 1px 0 ${p.accent}44`,
                    opacity: cardSpring,
                    transform: `translateY(${interpolate(cardSpring, [0, 1], [54, 0])}px)`,
                  }}
                >
                  <div
                    style={{
                      display: "inline-block",
                      padding: "5px 14px",
                      borderRadius: 8,
                      backgroundColor: p.bg,
                      color: p.accent,
                      fontSize: 17,
                      fontWeight: 700,
                      marginBottom: 18,
                    }}
                  >
                    {p.tag}
                  </div>
                  <div
                    style={{
                      fontSize: 30,
                      fontWeight: 800,
                      color: THEME.textPrimary,
                      marginBottom: 14,
                    }}
                  >
                    {p.title}
                  </div>
                  <div
                    style={{
                      fontSize: 21,
                      lineHeight: 1.55,
                      color: THEME.textSecondary,
                    }}
                  >
                    {p.detail}
                  </div>
                </div>
              );
            })}
          </div>
        </AbsoluteFill>
      ) : null}

      {/* Part B: Brand Hero Reveal */}
      {frame >= heroStart - 4 ? (
        <AbsoluteFill
          style={{
            display: "flex",
            flexDirection: "column",
            alignItems: "center",
            justifyContent: "center",
            paddingBottom: 60,
            opacity: heroEnter,
            transform: `scale(${interpolate(heroEnter, [0, 1], [0.88, 1])})`,
          }}
        >
          <div
            style={{
              position: "relative",
              marginBottom: 24,
              padding: 18,
              borderRadius: 34,
              background: "linear-gradient(145deg, rgba(34,211,238,0.16), rgba(59,130,246,0.08))",
              border: "1.5px solid rgba(34, 211, 238, 0.45)",
              boxShadow: "0 0 80px rgba(34, 211, 238, 0.25)",
            }}
          >
            <Img
              src={staticFile("branding/logo_a_cyber_shield.png")}
              style={{ width: 176, height: 176, objectFit: "contain", borderRadius: 24 }}
            />
          </div>

          <div
            style={{
              fontSize: 82,
              fontWeight: 900,
              letterSpacing: -1,
              background: "linear-gradient(90deg, #F8FAFC 15%, #38BDF8 65%, #FBBF24 100%)",
              WebkitBackgroundClip: "text",
              WebkitTextFillColor: "transparent",
              marginBottom: 12,
            }}
          >
            ZMDebugKit
          </div>

          <div
            style={{
              fontSize: 32,
              fontWeight: 600,
              color: THEME.textSecondary,
              marginBottom: 30,
            }}
          >
            全平台 · 零外部依赖 · Unity 商业级日志与性能调试框架
          </div>

          <div style={{ display: "flex", gap: 16 }}>
            {["完全开源免费", "0 外部包依赖", "编译期真 0 开销", "支持微信小游戏 + AI 排错"].map(
              (badge, i) => (
                <div
                  key={i}
                  style={{
                    padding: "10px 22px",
                    borderRadius: 999,
                    backgroundColor: "rgba(15, 23, 42, 0.85)",
                    border: `1px solid ${i === 3 ? THEME.warning : THEME.accentCyan}66`,
                    color: i === 3 ? THEME.warningText : THEME.accentCyan,
                    fontSize: 20,
                    fontWeight: 700,
                  }}
                >
                  {badge}
                </div>
              )
            )}
          </div>
        </AbsoluteFill>
      ) : null}
    </AbsoluteFill>
  );
};

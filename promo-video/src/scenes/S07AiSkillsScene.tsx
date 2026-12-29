import React from "react";
import { AbsoluteFill, interpolate, spring, useCurrentFrame, useVideoConfig } from "remotion";
import { ClipStage } from "../components/ClipStage";
import { THEME } from "../components/theme";
import { ClipInfo } from "../timeline";

interface Props {
  clip?: ClipInfo;
  sceneDurationInFrames: number;
}

export const S07AiSkillsScene: React.FC<Props> = ({ clip, sceneDurationInFrames }) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();
  const enter = spring({ frame, fps, config: { damping: 16, stiffness: 130 } });

  return (
    <AbsoluteFill
      style={{
        padding: "96px 60px 132px",
        display: "flex",
        flexDirection: "column",
        fontFamily: THEME.fontSans,
      }}
    >
      <div
        style={{
          display: "flex",
          alignItems: "flex-end",
          justifyContent: "space-between",
          marginBottom: 22,
          opacity: enter,
        }}
      >
        <div style={{ fontSize: 44, fontWeight: 900, color: THEME.textPrimary }}>
          AI 时代专属王牌：原生自带 <span style={{ color: THEME.accentCyan }}>AGENTS.md</span> +{" "}
          <span style={{ color: THEME.warningText }}>双 AI Skill</span>
        </div>
        <span
          style={{
            padding: "8px 16px",
            borderRadius: 999,
            backgroundColor: THEME.accentCyanSoft,
            border: "1px solid rgba(34,211,238,0.45)",
            color: THEME.accentCyan,
            fontSize: 16,
            fontWeight: 700,
          }}
        >
          Cursor · Claude Code · Antigravity · Copilot 即刻生效
        </span>
      </div>

      <div style={{ display: "flex", gap: 28, flex: 1, alignItems: "center" }}>
        <ClipStage
          title="AI Agent Workflow — 自动写对零 GC 日志 & 3 秒诊断崩溃快照"
          badgeText="AI-NATIVE SDK"
          clip={clip}
          sceneDurationInFrames={sceneDurationInFrames}
          width={1160}
          height={696}
          fallback={<AiSkillMockup frame={frame} />}
        />

        <div style={{ flex: 1, display: "flex", flexDirection: "column", gap: 18 }}>
          <div
            style={{
              padding: "22px 24px",
              borderRadius: 16,
              backgroundColor: THEME.bgSurface,
              border: `1.5px solid ${THEME.accentCyan}66`,
            }}
          >
            <div style={{ fontSize: 14, fontFamily: THEME.fontMono, color: THEME.accentCyan, fontWeight: 700, marginBottom: 8 }}>
              SKILL #1 · .agents/skills/zmdebugkit
            </div>
            <div style={{ fontSize: 23, fontWeight: 800, color: THEME.textPrimary, marginBottom: 8 }}>
              让 AI 自动写出规范日志
            </div>
            <div style={{ fontSize: 17, color: THEME.textSecondary, lineHeight: 1.55 }}>
              自动禁止裸 Debug.Log，统一改用 ModuleLogger、LogInterval、Measure 与脱敏规范，避免 AI 乱写 Update 刷屏代码。
            </div>
          </div>

          <div
            style={{
              padding: "22px 24px",
              borderRadius: 16,
              backgroundColor: THEME.bgSurface,
              border: `1.5px solid ${THEME.warning}66`,
            }}
          >
            <div style={{ fontSize: 14, fontFamily: THEME.fontMono, color: THEME.warningText, fontWeight: 700, marginBottom: 8 }}>
              SKILL #2 · .agents/skills/zmdebugkit-log-diagnose
            </div>
            <div style={{ fontSize: 23, fontWeight: 800, color: THEME.textPrimary, marginBottom: 8 }}>
              把快照 JSON 扔给 AI 秒定位根因
            </div>
            <div style={{ fontSize: 17, color: THEME.textSecondary, lineHeight: 1.55 }}>
              直接解析导出的 .log、F06 异常快照 .json 与 F05 无头压测报告，自动还原崩溃链路、卡顿尖刺与代码修复补丁！
            </div>
          </div>
        </div>
      </div>
    </AbsoluteFill>
  );
};

const AiSkillMockup: React.FC<{ frame: number }> = ({ frame }) => {
  const step1 = interpolate(frame, [20, 50], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp" });
  const step2 = interpolate(frame, [95, 130], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp" });
  const step3 = interpolate(frame, [190, 235], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp" });

  return (
    <div
      style={{
        height: "100%",
        padding: 24,
        backgroundColor: "#0A0E17",
        display: "flex",
        flexDirection: "column",
        gap: 16,
        fontFamily: THEME.fontSans,
      }}
    >
      {/* User prompt bubble */}
      <div
        style={{
          alignSelf: "flex-end",
          maxWidth: "82%",
          padding: "14px 18px",
          borderRadius: 14,
          backgroundColor: "#1D3461",
          border: "1px solid #3B82F6",
          color: "#F8FAFC",
          fontSize: 16,
          opacity: step1,
        }}
      >
        📎 <b>snap_20261227_2120_13.json</b> — 帮我分析一下测试机刚导出的战斗崩溃快照！
      </div>

      {/* AI Skill activation pill */}
      <div
        style={{
          alignSelf: "flex-start",
          padding: "8px 16px",
          borderRadius: 999,
          backgroundColor: "rgba(34,211,238,0.14)",
          border: "1px solid rgba(34,211,238,0.45)",
          color: "#22D3EE",
          fontSize: 14,
          fontFamily: THEME.fontMono,
          fontWeight: 700,
          opacity: step2,
        }}
      >
        ⚡ Loaded Skill: zmdebugkit-log-diagnose · Parsed 100 context logs + perf sample
      </div>

      {/* AI Diagnosis card */}
      <div
        style={{
          flex: 1,
          padding: "20px 22px",
          borderRadius: 14,
          backgroundColor: "#111827",
          border: "1px solid #2A3852",
          display: "flex",
          flexDirection: "column",
          gap: 12,
          opacity: step3,
          transform: `translateY(${interpolate(step3, [0, 1], [18, 0])}px)`,
        }}
      >
        <div style={{ fontSize: 19, fontWeight: 800, color: "#4ADE80" }}>
          ✓ 根因已定位（基于触发前第 97~100 条上下文关联分析）
        </div>
        <div style={{ fontSize: 15, color: "#CBD5E1", lineHeight: 1.65 }}>
          <div>1. <b>异常链路</b>：断线重连后 BattleSync 在配表异步加载完成前收到 SkillCast(id=4021)，导致 SkillConfigManager.Get(4021) 返回 null。</div>
          <div>2. <b>附带性能线索</b>：同一帧 Asset.LoadHeroPrefab 耗时 23.4ms，引发 1 帧卡顿尖刺。</div>
          <div>3. <b>建议修复</b>：在 SkillExecutor.cs:84 增加空表防御 + 改用 Log.Warn 限频上报，不中断主战斗循环。</div>
        </div>
        <div
          style={{
            marginTop: "auto",
            padding: "12px 14px",
            borderRadius: 9,
            backgroundColor: "#090D16",
            border: "1px solid #1F5B3B",
            fontFamily: THEME.fontMono,
            fontSize: 14,
            color: "#4ADE80",
          }}
        >
          + if (!SkillTable.TryGet(id, out var cfg)) &#123; BattleLog.Warn(&quot;Missing skill=&quot;, id); return; &#125;
        </div>
      </div>
    </div>
  );
};

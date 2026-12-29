import React from "react";
import { AbsoluteFill, interpolate, spring, useCurrentFrame, useVideoConfig } from "remotion";
import { ClipStage } from "../components/ClipStage";
import { THEME } from "../components/theme";
import { ClipInfo, TimedCue } from "../timeline";

interface Props {
  clip?: ClipInfo;
  cues: TimedCue[];
  sceneDurationInFrames: number;
}

export const S03ControlCenterScene: React.FC<Props> = ({ clip, cues, sceneDurationInFrames }) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();

  const headerEnter = spring({ frame, fps, config: { damping: 16, stiffness: 130 } });
  const selectedPresetIdx =
    frame < sceneDurationInFrames * 0.28 ? 0 : frame < sceneDurationInFrames * 0.56 ? 1 : 2;
  const jumpAt = cues[3]?.startFrame ?? Math.round(sceneDurationInFrames * 0.65);
  const jumpReveal = spring({ frame: frame - jumpAt, fps, config: { damping: 15, stiffness: 140 } });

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
          opacity: headerEnter,
        }}
      >
        <div>
          <div style={{ fontSize: 44, fontWeight: 900, color: THEME.textPrimary }}>
            商业级可视化控制中心 & <span style={{ color: THEME.accentCyan }}>Console 精准跳转</span>
          </div>
        </div>
        <div style={{ display: "flex", gap: 10 }}>
          {["三预设差异预览", "V3 归属防误删", "双击直达业务行"].map((t, i) => (
            <span
              key={i}
              style={{
                padding: "7px 14px",
                borderRadius: 999,
                backgroundColor: THEME.bgSurface,
                border: `1px solid ${THEME.borderStrong}`,
                color: THEME.textSecondary,
                fontSize: 16,
                fontWeight: 700,
              }}
            >
              {t}
            </span>
          ))}
        </div>
      </div>

      <div style={{ display: "flex", gap: 28, flex: 1, alignItems: "center" }}>
        <ClipStage
          title="ZM / DebugKit / 调试工具中心 — 商业级 IMGUI 配置台"
          badgeText="F01 CONTROL CENTER"
          clip={clip}
          sceneDurationInFrames={sceneDurationInFrames}
          cropTop={0.045}
          cropBottom={0.052}
          width={1180}
          height={708}
          fallback={<ControlCenterMockup activePreset={selectedPresetIdx} />}
        />

        {/* Right callout column: Console Double-Click Redirection */}
        <div style={{ flex: 1, display: "flex", flexDirection: "column", gap: 18 }}>
          <div
            style={{
              padding: "22px 24px",
              borderRadius: 16,
              backgroundColor: THEME.bgSurface,
              border: `1.5px solid ${THEME.borderStrong}`,
            }}
          >
            <div style={{ fontSize: 15, color: THEME.accentCyan, fontWeight: 700, marginBottom: 8 }}>
              零静默污染原则
            </div>
            <div style={{ fontSize: 24, fontWeight: 800, color: THEME.textPrimary, marginBottom: 10 }}>
              先预览差异，再显式保存
            </div>
            <div style={{ fontSize: 18, color: THEME.textSecondary, lineHeight: 1.55 }}>
              打开工具中心绝不偷偷改场景或脚本宏；内置历史 .log 末尾只读浏览与 V3 文件确权，绝不误删业务日志。
            </div>
          </div>

          <div
            style={{
              padding: "22px 24px",
              borderRadius: 16,
              backgroundColor: "#111A2B",
              border: `1.5px solid ${THEME.accentBlue}`,
              boxShadow: "0 16px 40px rgba(59,130,246,0.22)",
              opacity: Math.max(0.35, jumpReveal),
              transform: `translateY(${interpolate(jumpReveal, [0, 1], [20, 0])}px)`,
            }}
          >
            <div style={{ fontSize: 15, color: THEME.accentBlueBright, fontWeight: 700, marginBottom: 10 }}>
              CONSOLE DOUBLE-CLICK REDIRECTION
            </div>
            <div style={{ fontFamily: THEME.fontMono, fontSize: 15, display: "flex", flexDirection: "column", gap: 8 }}>
              <div style={{ color: THEME.textMuted, textDecoration: "line-through" }}>
                × Debuger.LogApi.cs:200 (跳过)
              </div>
              <div style={{ color: THEME.textMuted, textDecoration: "line-through" }}>
                × LogEventHub.cs:179 (跳过)
              </div>
              <div
                style={{
                  padding: "10px 12px",
                  borderRadius: 8,
                  backgroundColor: THEME.successSoft,
                  border: "1px solid rgba(34,197,94,0.45)",
                  color: THEME.successText,
                  fontWeight: 700,
                }}
              >
                → ZMDebugKitExperienceDemo.cs : 53 ✓
              </div>
            </div>
          </div>
        </div>
      </div>
    </AbsoluteFill>
  );
};

const ControlCenterMockup: React.FC<{ activePreset: number }> = ({ activePreset }) => {
  const presets = [
    { name: "开发预设", badge: "详细调试", desc: "Trace 全级别 · 本地落盘 · 完整堆栈" },
    { name: "测试预设", badge: "推荐联调", desc: "Debug 等级 · 错误汇总 · 异常快照 · 磨砂面板" },
    { name: "正式预设", badge: "上线安全", desc: "关闭日志与面板 · 移除 OPEN_LOG · 发布体检" },
  ];
  const tabs = [
    "基础与预设",
    "日志等级",
    "文件与历史",
    "开发者与颜色",
    "业务模块",
    "性能与快照",
    "调试面板",
    "发布检查",
  ];

  return (
    <div style={{ display: "flex", flexDirection: "column", height: "100%", backgroundColor: "#11141A" }}>
      {/* Header */}
      <div
        style={{
          height: 54,
          padding: "0 20px",
          backgroundColor: "#181D26",
          borderBottom: "1px solid #273040",
          display: "flex",
          alignItems: "center",
          justifyContent: "space-between",
        }}
      >
        <div style={{ display: "flex", alignItems: "center", gap: 10 }}>
          <span style={{ fontSize: 18, fontWeight: 800, color: "#EEF2F8" }}>ZMDebugKit 调试工具中心</span>
          <span
            style={{
              padding: "2px 8px",
              borderRadius: 6,
              backgroundColor: "#1F2633",
              color: "#B4C0D2",
              fontSize: 12,
            }}
          >
            v1.6
          </span>
        </div>
        <div style={{ display: "flex", gap: 8, fontSize: 13 }}>
          <span style={{ padding: "4px 12px", borderRadius: 999, backgroundColor: "#1F2633", color: "#B4C0D2" }}>
            ● Android · IL2CPP
          </span>
          <span style={{ padding: "4px 12px", borderRadius: 999, backgroundColor: "#142B22", color: "#4ADE80" }}>
            ● OPEN_LOG 已开启
          </span>
        </div>
      </div>

      {/* Body */}
      <div style={{ display: "flex", flex: 1 }}>
        {/* Sidebar */}
        <div
          style={{
            width: 190,
            backgroundColor: "#141820",
            borderRight: "1px solid #273040",
            padding: "14px 10px",
            display: "flex",
            flexDirection: "column",
            gap: 4,
          }}
        >
          {tabs.map((t, i) => (
            <div
              key={t}
              style={{
                padding: "9px 12px",
                borderRadius: 7,
                fontSize: 14,
                fontWeight: i === 0 ? 700 : 500,
                backgroundColor: i === 0 ? "#1A2942" : "transparent",
                color: i === 0 ? "#EEF2F8" : "#9AA7BD",
                borderLeft: i === 0 ? "3px solid #3B82F6" : "3px solid transparent",
              }}
            >
              {t}
            </div>
          ))}
        </div>

        {/* Main Panel */}
        <div style={{ flex: 1, padding: "20px 22px", display: "flex", flexDirection: "column", gap: 16 }}>
          <div style={{ fontSize: 19, fontWeight: 800, color: "#EEF2F8" }}>环境预设 · 差异预览</div>
          <div style={{ display: "flex", gap: 14 }}>
            {presets.map((p, idx) => {
              const sel = idx === activePreset;
              return (
                <div
                  key={p.name}
                  style={{
                    flex: 1,
                    padding: 16,
                    borderRadius: 10,
                    backgroundColor: sel ? "#182336" : "#181D26",
                    border: sel ? "1.5px solid #3B82F6" : "1px solid #273040",
                    display: "flex",
                    flexDirection: "column",
                    gap: 10,
                  }}
                >
                  <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center" }}>
                    <span style={{ fontSize: 16, fontWeight: 800, color: "#EEF2F8" }}>{p.name}</span>
                    <span
                      style={{
                        padding: "2px 8px",
                        borderRadius: 5,
                        fontSize: 12,
                        backgroundColor: sel ? "#192842" : "#1F2633",
                        color: sel ? "#60A5FA" : "#B4C0D2",
                      }}
                    >
                      {p.badge}
                    </span>
                  </div>
                  <div style={{ fontSize: 13, color: "#9AA7BD", lineHeight: 1.45, flex: 1 }}>{p.desc}</div>
                  <div
                    style={{
                      textAlign: "center",
                      padding: "7px 0",
                      borderRadius: 6,
                      fontSize: 13,
                      fontWeight: 700,
                      backgroundColor: sel ? "#3B82F6" : "#1F2633",
                      color: "#F8FAFC",
                    }}
                  >
                    {sel ? "已预览 · 确认应用" : "预览差异"}
                  </div>
                </div>
              );
            })}
          </div>

          {/* Diff preview panel */}
          <div
            style={{
              padding: "14px 16px",
              borderRadius: 10,
              backgroundColor: "#141A24",
              border: "1px solid #273040",
              borderLeft: "3px solid #3B82F6",
              display: "flex",
              flexDirection: "column",
              gap: 8,
            }}
          >
            <div style={{ fontSize: 14, fontWeight: 700, color: "#60A5FA" }}>
              即将变更（{presets[activePreset].name}差异预览）
            </div>
            {[
              ["minLogLevel（最低等级）", "Trace", activePreset === 2 ? "Off" : activePreset === 1 ? "Debug" : "Trace"],
              ["panelMode（调试面板）", "LegacyReporter", activePreset === 2 ? "Disabled" : "ModernViewer"],
              ["平台脚本宏 OPEN_LOG", "已开启", activePreset === 2 ? "确保移除" : "确保开启"],
            ].map(([k, before, after], r) => (
              <div
                key={r}
                style={{
                  display: "flex",
                  justifyContent: "space-between",
                  alignItems: "center",
                  padding: "7px 12px",
                  borderRadius: 6,
                  backgroundColor: "#0D1016",
                  border: "1px solid #232B38",
                  fontSize: 13,
                }}
              >
                <span style={{ color: "#B4C0D2" }}>{k}</span>
                <div style={{ display: "flex", alignItems: "center", gap: 8 }}>
                  <span style={{ padding: "2px 8px", borderRadius: 4, backgroundColor: "#1F2633", color: "#8D9BB0" }}>
                    {before}
                  </span>
                  <span style={{ color: "#60A5FA", fontWeight: 700 }}>→</span>
                  <span style={{ padding: "2px 8px", borderRadius: 4, backgroundColor: "#142B22", color: "#4ADE80" }}>
                    {after}
                  </span>
                </div>
              </div>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
};

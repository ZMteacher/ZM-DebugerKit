import React from "react";
import { AbsoluteFill, interpolate, spring, useCurrentFrame, useVideoConfig } from "remotion";
import { ClipStage } from "../components/ClipStage";
import { THEME } from "../components/theme";
import { ClipInfo } from "../timeline";

interface Props {
  clip?: ClipInfo;
  sceneDurationInFrames: number;
}

export const S04ModernViewerScene: React.FC<Props> = ({ clip, sceneDurationInFrames }) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();

  const headerEnter = spring({ frame, fps, config: { damping: 16, stiffness: 130 } });
  const hpVal = Math.round(100 - ((frame * 0.4) % 45));
  const rttVal = 24 + Math.round(Math.sin(frame / 18) * 9);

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
        <div style={{ fontSize: 44, fontWeight: 900, color: THEME.textPrimary }}>
          极低 DrawCall <span style={{ color: THEME.accentCyan }}>磨砂 HUD 面板</span> & 实时 Watch
        </div>
        <span
          style={{
            padding: "8px 16px",
            borderRadius: 999,
            backgroundColor: THEME.successSoft,
            border: "1px solid rgba(34,197,94,0.4)",
            color: THEME.successText,
            fontSize: 16,
            fontWeight: 700,
          }}
        >
          纯净隐藏模式：0 遮挡 · 0 DrawCall（摇一摇 / 三指 / F12 唤出）
        </span>
      </div>

      <div style={{ display: "flex", gap: 28, flex: 1, alignItems: "center" }}>
        <ClipStage
          title="ModernViewer (F07) — 零 UGUI / TMP 依赖磨砂运行时面板"
          badgeText="F07 MODERN VIEWER"
          clip={clip}
          sceneDurationInFrames={sceneDurationInFrames}
          width={1180}
          height={708}
          fallback={<ModernViewerMockup frame={frame} hpVal={hpVal} rttVal={rttVal} />}
        />

        <div style={{ flex: 1, display: "flex", flexDirection: "column", gap: 16 }}>
          {[
            {
              tag: "低端机友好",
              title: "单纹理合批 + SDF 矢量图标",
              body: "告别传统调试面板暴涨 200+ DrawCall；自带 DPI 自适应与 A-/A+ 实时字号缩放，手机上一样清晰。",
              color: THEME.accentCyan,
            },
            {
              tag: "拒绝 Update 刷屏",
              title: "Debuger.Watch 实时仪表盘",
              body: "面板关闭时完全不执行采样回调（零开销），展开后 4 Hz 实时刷新血量、金币、网络 RTT，绑定 owner 自动防泄漏。",
              color: THEME.accentBlueBright,
            },
            {
              tag: "0 干扰模式",
              title: "纯净隐藏随时唤出",
              body: "录演示视频或低端机测试可一键隐藏悬浮胶囊，摇一摇手机、三指长按或按 F12 立刻唤回。",
              color: THEME.successText,
            },
          ].map((item, i) => {
            const p = spring({ frame: frame - (20 + i * 34), fps, config: { damping: 16, stiffness: 130 } });
            return (
              <div
                key={i}
                style={{
                  padding: "20px 22px",
                  borderRadius: 16,
                  backgroundColor: THEME.bgSurface,
                  border: `1px solid ${THEME.borderStrong}`,
                  opacity: p,
                  transform: `translateX(${interpolate(p, [0, 1], [28, 0])}px)`,
                }}
              >
                <div style={{ fontSize: 14, fontWeight: 700, color: item.color, marginBottom: 6 }}>
                  {item.tag}
                </div>
                <div style={{ fontSize: 22, fontWeight: 800, color: THEME.textPrimary, marginBottom: 8 }}>
                  {item.title}
                </div>
                <div style={{ fontSize: 17, color: THEME.textSecondary, lineHeight: 1.5 }}>{item.body}</div>
              </div>
            );
          })}
        </div>
      </div>
    </AbsoluteFill>
  );
};

const ModernViewerMockup: React.FC<{ frame: number; hpVal: number; rttVal: number }> = ({
  frame,
  hpVal,
  rttVal,
}) => {
  const logs = [
    { lv: "INFO", mod: "Network", col: "#38BDF8", msg: "连接战斗网关成功, rtt=24ms" },
    { lv: "DEBUG", mod: "Battle", col: "#4ADE80", msg: "[铸梦] 资源加载完成 Hero_Saber.prefab (12.4ms)" },
    { lv: "WARN", mod: "Battle", col: "#FBBF24", msg: "[Measure] Battle.SyncFrame 耗时 18.7ms > 阈值 16ms" },
    { lv: "WARN", mod: "Network", col: "#FBBF24", msg: "[LogInterval] 心跳重连检测中 (本窗口抑制 118 条)" },
    { lv: "ERROR", mod: "Asset", col: "#F87171", msg: "NullReferenceException: SkillConfig #4021 missing" },
  ];

  return (
    <div
      style={{
        height: "100%",
        padding: 20,
        background: "radial-gradient(circle at 20% 20%, #17253D, #0B101A 70%)",
        display: "flex",
        flexDirection: "column",
        gap: 14,
      }}
    >
      {/* Top tab strip */}
      <div
        style={{
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          padding: "10px 14px",
          borderRadius: 12,
          backgroundColor: "rgba(18, 25, 38, 0.92)",
          border: "1px solid #2A3852",
        }}
      >
        <div style={{ display: "flex", gap: 8 }}>
          {["日志", "性能", "快照", "监视", "模块", "文件", "设置"].map((t, idx) => (
            <span
              key={t}
              style={{
                padding: "6px 14px",
                borderRadius: 8,
                fontSize: 14,
                fontWeight: 700,
                backgroundColor: idx === 0 ? "#3B82F6" : "#1B2435",
                color: idx === 0 ? "#FFFFFF" : "#9AA7BD",
              }}
            >
              {t}
            </span>
          ))}
        </div>
        <div style={{ display: "flex", gap: 8, fontSize: 13, fontFamily: THEME.fontMono }}>
          <span style={{ padding: "5px 10px", borderRadius: 6, backgroundColor: "#1B2435", color: "#E2E8F0" }}>
            A- / A+
          </span>
          <span style={{ padding: "5px 12px", borderRadius: 6, backgroundColor: "#142B22", color: "#4ADE80" }}>
            60.0 FPS · 16.5ms
          </span>
        </div>
      </div>

      {/* Main split: virtualized logs + watch panel */}
      <div style={{ display: "flex", gap: 14, flex: 1 }}>
        <div
          style={{
            flex: 1.45,
            borderRadius: 12,
            backgroundColor: "rgba(11, 15, 24, 0.9)",
            border: "1px solid #253147",
            padding: 14,
            display: "flex",
            flexDirection: "column",
            gap: 10,
          }}
        >
          <div style={{ display: "flex", justifyContent: "space-between", fontSize: 13, color: "#7E8FA8" }}>
            <span>虚拟化日志控制台 · 支持模块/等级筛选 & 重复折叠</span>
            <span>64 条/帧预算保护</span>
          </div>
          {logs.map((l, i) => {
            const visible = interpolate(frame, [i * 16, i * 16 + 12], [0, 1], {
              extrapolateLeft: "clamp",
              extrapolateRight: "clamp",
            });
            return (
              <div
                key={i}
                style={{
                  padding: "11px 14px",
                  borderRadius: 8,
                  backgroundColor: "#141B29",
                  borderLeft: `3px solid ${l.col}`,
                  display: "flex",
                  alignItems: "center",
                  gap: 10,
                  fontFamily: THEME.fontMono,
                  fontSize: 14,
                  opacity: visible,
                }}
              >
                <span
                  style={{
                    padding: "2px 7px",
                    borderRadius: 4,
                    backgroundColor: `${l.col}22`,
                    color: l.col,
                    fontWeight: 700,
                    fontSize: 12,
                  }}
                >
                  {l.lv}
                </span>
                <span style={{ color: "#94A3B8", fontWeight: 700 }}>[{l.mod}]</span>
                <span style={{ color: "#E2E8F0" }}>{l.msg}</span>
              </div>
            );
          })}
        </div>

        {/* Live Watch side panel */}
        <div
          style={{
            flex: 0.72,
            borderRadius: 12,
            backgroundColor: "rgba(18, 25, 38, 0.92)",
            border: "1px solid #253147",
            padding: 16,
            display: "flex",
            flexDirection: "column",
            gap: 12,
          }}
        >
          <div style={{ fontSize: 15, fontWeight: 800, color: "#38BDF8" }}>F08 实时监视 (4 Hz)</div>
          {[
            { label: "角色 · 玩家血量", val: `${hpVal} / 100`, pct: hpVal / 100, col: "#4ADE80" },
            { label: "网络 · 战斗服 RTT", val: `${rttVal} ms`, pct: rttVal / 80, col: "#38BDF8" },
            { label: "内存 · Managed Heap", val: "42.6 MB", pct: 0.42, col: "#FBBF24" },
          ].map((w) => (
            <div
              key={w.label}
              style={{
                padding: 12,
                borderRadius: 9,
                backgroundColor: "#0D121D",
                border: "1px solid #232D42",
              }}
            >
              <div style={{ display: "flex", justifyContent: "space-between", fontSize: 13, marginBottom: 8 }}>
                <span style={{ color: "#9AA7BD" }}>{w.label}</span>
                <span style={{ color: w.col, fontWeight: 800, fontFamily: THEME.fontMono }}>{w.val}</span>
              </div>
              <div style={{ height: 7, borderRadius: 99, backgroundColor: "#1E293B", overflow: "hidden" }}>
                <div
                  style={{
                    width: `${Math.round(w.pct * 100)}%`,
                    height: "100%",
                    backgroundColor: w.col,
                    borderRadius: 99,
                  }}
                />
              </div>
            </div>
          ))}
        </div>
      </div>
    </div>
  );
};

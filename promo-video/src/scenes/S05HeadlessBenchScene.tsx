import React from "react";
import { AbsoluteFill, interpolate, spring, useCurrentFrame, useVideoConfig } from "remotion";
import { ClipStage } from "../components/ClipStage";
import { THEME } from "../components/theme";
import { ClipInfo } from "../timeline";

interface Props {
  clip?: ClipInfo;
  sceneDurationInFrames: number;
}

export const S05HeadlessBenchScene: React.FC<Props> = ({ clip, sceneDurationInFrames }) => {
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
          独创 <span style={{ color: THEME.warningText }}>无头静默压测</span>，彻底消除观察者效应
        </div>
        <span
          style={{
            padding: "8px 16px",
            borderRadius: 999,
            backgroundColor: THEME.warningSoft,
            border: "1px solid rgba(245,158,11,0.42)",
            color: THEME.warningText,
            fontSize: 16,
            fontWeight: 700,
          }}
        >
          Debuger.StartHeadlessBenchmark(60f, &quot;主城跑图&quot;)
        </span>
      </div>

      <div style={{ display: "flex", gap: 28, flex: 1, alignItems: "center" }}>
        <ClipStage
          title="F05 Headless Benchmark — 自动隐藏全部调试 UI，纯后台零干扰录帧"
          badgeText="0 DEBUG DRAWCALL"
          clip={clip}
          sceneDurationInFrames={sceneDurationInFrames}
          width={1180}
          height={708}
          fallback={<BenchmarkMockup frame={frame} />}
        />

        <div style={{ flex: 1, display: "flex", flexDirection: "column", gap: 16 }}>
          {[
            { k: "平均 FPS / 1% Low", v: "59.6 / 51.8", sub: "一眼看穿低端机偶发尖刺掉帧", col: THEME.successText },
            { k: "P50 / P95 / P99 帧耗时", v: "16.4 / 17.8 / 21.3 ms", sub: "自动统计 >16.7ms 与 >33.3ms 严重卡顿次数", col: THEME.accentCyan },
            { k: "纯游戏 Batches & GC", v: "Avg 84 · Peak 112 · GC 0", sub: "压测期间调试 HUD 零绘制，数据 100% 干净", col: THEME.accentBlueBright },
            { k: "F04 Measure P95 排行", v: "Top 慢调用自动归因", sub: "using (Debuger.Measure(\"Tag\", 16f)) 零分配计时", col: THEME.warningText },
          ].map((m, i) => {
            const p = spring({ frame: frame - (35 + i * 26), fps, config: { damping: 16, stiffness: 135 } });
            return (
              <div
                key={i}
                style={{
                  padding: "18px 20px",
                  borderRadius: 14,
                  backgroundColor: THEME.bgSurface,
                  border: `1px solid ${THEME.borderStrong}`,
                  opacity: p,
                  transform: `translateY(${interpolate(p, [0, 1], [18, 0])}px)`,
                }}
              >
                <div style={{ fontSize: 15, color: THEME.textMuted, marginBottom: 4 }}>{m.k}</div>
                <div
                  style={{
                    fontSize: 24,
                    fontWeight: 800,
                    color: m.col,
                    fontFamily: THEME.fontMono,
                    marginBottom: 4,
                  }}
                >
                  {m.v}
                </div>
                <div style={{ fontSize: 16, color: THEME.textSecondary }}>{m.sub}</div>
              </div>
            );
          })}
        </div>
      </div>
    </AbsoluteFill>
  );
};

const BenchmarkMockup: React.FC<{ frame: number }> = ({ frame }) => {
  const sampleCount = 46;
  const revealed = Math.min(sampleCount, Math.max(4, Math.floor(frame / 4)));
  const points = Array.from({ length: revealed }, (_, i) => {
    const spike = i === 18 || i === 34 ? 9 : 0;
    const ms = 15.8 + Math.sin(i * 0.65) * 1.1 + spike;
    const x = 40 + (i / (sampleCount - 1)) * 980;
    const y = 210 - (ms - 10) * 9.5;
    return `${x.toFixed(1)},${Math.max(24, y).toFixed(1)}`;
  }).join(" ");

  return (
    <div
      style={{
        height: "100%",
        padding: 24,
        backgroundColor: "#0C111C",
        display: "flex",
        flexDirection: "column",
        gap: 18,
      }}
    >
      <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center" }}>
        <div>
          <div style={{ fontSize: 22, fontWeight: 800, color: "#F1F5FB" }}>
            无头静默压测报告 · 场景「主城跑图 60s」
          </div>
          <div style={{ fontSize: 14, color: "#8D9BB0", marginTop: 4 }}>
            压测全程已自动隐藏全部调试 HUD · 纯游戏采样 3,576 帧 · 支持一键推钉钉群归档
          </div>
        </div>
        <span
          style={{
            padding: "8px 16px",
            borderRadius: 999,
            backgroundColor: "#142B22",
            border: "1px solid #1F5B3B",
            color: "#4ADE80",
            fontSize: 14,
            fontWeight: 700,
          }}
        >
          ✓ 压测完成 · 无观察者误差
        </span>
      </div>

      {/* Animated SVG Frame-time chart */}
      <div
        style={{
          borderRadius: 12,
          backgroundColor: "#111827",
          border: "1px solid #253147",
          padding: "14px 16px",
        }}
      >
        <div style={{ display: "flex", justifyContent: "space-between", fontSize: 13, color: "#94A3B8", marginBottom: 6 }}>
          <span>帧耗时波形 (ms) — 16.67ms 满帧基线</span>
          <span style={{ color: "#FBBF24" }}>检测到 2 次尖刺 (&gt;24ms) 已关联慢调用</span>
        </div>
        <svg width="1060" height="230" viewBox="0 0 1060 230">
          <line x1="40" y1="146" x2="1020" y2="146" stroke="#22C55E" strokeDasharray="6 6" strokeOpacity="0.45" />
          <line x1="40" y1="65" x2="1020" y2="65" stroke="#EF4444" strokeDasharray="6 6" strokeOpacity="0.4" />
          <polyline
            fill="none"
            stroke="#22D3EE"
            strokeWidth="3.5"
            strokeLinejoin="round"
            points={points}
          />
        </svg>
      </div>

      {/* Top slow scopes table */}
      <div
        style={{
          flex: 1,
          borderRadius: 12,
          backgroundColor: "#111827",
          border: "1px solid #253147",
          padding: "14px 18px",
          display: "flex",
          flexDirection: "column",
          gap: 10,
        }}
      >
        <div style={{ fontSize: 15, fontWeight: 800, color: "#60A5FA" }}>
          F04 Debuger.Measure Top 慢调用排行（256 样本环形窗 P95）
        </div>
        {[
          ["Battle.SyncFrame", "P95: 14.8 ms", "Max: 24.9 ms", "Calls: 1,240", "#FBBF24"],
          ["Asset.LoadHeroPrefab", "P95: 11.2 ms", "Max: 23.4 ms", "Calls: 38", "#38BDF8"],
          ["UI.RefreshBagGrid", "P95: 4.1 ms", "Max: 7.6 ms", "Calls: 192", "#4ADE80"],
        ].map(([name, p95, max, calls, col]) => (
          <div
            key={name}
            style={{
              display: "grid",
              gridTemplateColumns: "1.6fr 1fr 1fr 1fr",
              padding: "9px 12px",
              borderRadius: 8,
              backgroundColor: "#0B0F18",
              fontFamily: THEME.fontMono,
              fontSize: 14,
              alignItems: "center",
            }}
          >
            <span style={{ color: "#F1F5FB", fontWeight: 700 }}>{name}</span>
            <span style={{ color: col, fontWeight: 700 }}>{p95}</span>
            <span style={{ color: "#CBD5E1" }}>{max}</span>
            <span style={{ color: "#7E8FA8", textAlign: "right" }}>{calls}</span>
          </div>
        ))}
      </div>
    </div>
  );
};

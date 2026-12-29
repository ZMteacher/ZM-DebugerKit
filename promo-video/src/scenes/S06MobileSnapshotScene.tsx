import React from "react";
import { AbsoluteFill, interpolate, spring, useCurrentFrame, useVideoConfig } from "remotion";
import { ClipStage } from "../components/ClipStage";
import { THEME } from "../components/theme";
import { ClipInfo } from "../timeline";

interface Props {
  clip?: ClipInfo;
  sceneDurationInFrames: number;
}

export const S06MobileSnapshotScene: React.FC<Props> = ({ clip, sceneDurationInFrames }) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();

  const headerEnter = spring({ frame, fps, config: { damping: 16, stiffness: 130 } });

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
          异常前 <span style={{ color: THEME.dangerText }}>100 条快照</span> + 钉钉微信 +{" "}
          <span style={{ color: THEME.successText }}>微信小游戏</span>
        </div>
        <span
          style={{
            padding: "8px 16px",
            borderRadius: 999,
            backgroundColor: THEME.accentBlueSoft,
            border: "1px solid rgba(59,130,246,0.4)",
            color: THEME.accentBlueBright,
            fontSize: 16,
            fontWeight: 700,
          }}
        >
          失败封闭式脱敏 · 异常永不泄露 Token / 密钥
        </span>
      </div>

      <div style={{ display: "flex", gap: 28, flex: 1, alignItems: "center" }}>
        <ClipStage
          title="F06 异常现场快照 · Android/iOS 原生分享 · 钉钉 Webhook · WebGL/微信小游戏桥接"
          badgeText="CROSS-PLATFORM CLOSURE"
          clip={clip}
          sceneDurationInFrames={sceneDurationInFrames}
          width={1150}
          height={691}
          fallback={<CrossPlatformMockup frame={frame} />}
        />

        <div style={{ flex: 1, display: "flex", flexDirection: "column", gap: 16 }}>
          {[
            {
              title: "F06 异常前 100 条上下文快照",
              desc: "未处理异常触发瞬间，按 SequenceId 原子冻结前 100 条日志 + 性能状态，30 秒同类合并防刷爆，零反射 JSON 落盘。",
              accent: THEME.dangerText,
            },
            {
              title: "Android 零 AndroidX / iOS 分享 + 钉钉直推",
              desc: "内置独立 FileProvider 与原生 iOS ShareSheet，直发微信/钉钉；支持 HMAC-SHA256 加签 Webhook 推送 Markdown 诊断卡片。",
              accent: THEME.accentBlueBright,
            },
            {
              title: "WebGL / 微信小游戏开箱即用",
              desc: "内置零依赖 .jslib 桥接：单线程安全、浏览器直下日志、小游戏直调 wx.setClipboardData、无字体自动切英文防 □□□。",
              accent: THEME.successText,
            },
          ].map((c, i) => {
            const p = spring({ frame: frame - (20 + i * 36), fps, config: { damping: 16, stiffness: 130 } });
            return (
              <div
                key={i}
                style={{
                  padding: "20px 22px",
                  borderRadius: 16,
                  backgroundColor: THEME.bgSurface,
                  border: `1px solid ${THEME.borderStrong}`,
                  borderLeft: `4px solid ${c.accent}`,
                  opacity: p,
                  transform: `translateX(${interpolate(p, [0, 1], [24, 0])}px)`,
                }}
              >
                <div style={{ fontSize: 21, fontWeight: 800, color: c.accent, marginBottom: 8 }}>
                  {c.title}
                </div>
                <div style={{ fontSize: 17, color: THEME.textSecondary, lineHeight: 1.52 }}>
                  {c.desc}
                </div>
              </div>
            );
          })}
        </div>
      </div>
    </AbsoluteFill>
  );
};

const CrossPlatformMockup: React.FC<{ frame: number }> = ({ frame }) => {
  const pushProgress = interpolate(frame, [120, 175], [0, 1], {
    extrapolateLeft: "clamp",
    extrapolateRight: "clamp",
  });

  return (
    <div
      style={{
        height: "100%",
        padding: 22,
        backgroundColor: "#0B101A",
        display: "grid",
        gridTemplateColumns: "1.05fr 0.95fr",
        gap: 18,
      }}
    >
      {/* Left: F06 Exception Snapshot JSON */}
      <div
        style={{
          borderRadius: 12,
          backgroundColor: "#111827",
          border: "1px solid #2A3852",
          padding: 16,
          display: "flex",
          flexDirection: "column",
          gap: 10,
        }}
      >
        <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center" }}>
          <span style={{ fontSize: 15, fontWeight: 800, color: "#F87171" }}>
            snap_20261227_2120_13.json
          </span>
          <span
            style={{
              padding: "2px 8px",
              borderRadius: 5,
              backgroundColor: "rgba(239,68,68,0.16)",
              color: "#F87171",
              fontSize: 12,
              fontWeight: 700,
            }}
          >
            前 100 条上下文已冻结
          </span>
        </div>

        <pre
          style={{
            margin: 0,
            flex: 1,
            padding: 14,
            borderRadius: 9,
            backgroundColor: "#090D16",
            color: "#CBD5E1",
            fontFamily: THEME.fontMono,
            fontSize: 13.5,
            lineHeight: 1.55,
            overflow: "hidden",
          }}
        >{`{
  "schemaVersion": 1,
  "exception": "NullReferenceException",
  "coalescedCount": 4,
  "perf": {
    "fps": 58.2,
    "managedMB": 64.3,
    "scene": "BattleArena_02"
  },
  "sanitized": true,
  "contextCount": 100,
  "contextTail": [
    "[Network] Recv SkillCast id=4021",
    "[Battle]  SpawnFX token=***REDACTED***",
    "[ERROR]   SkillConfig #4021 is null"
  ]
}`}</pre>
      </div>

      {/* Right: DingTalk Card + WeChat Mini Game */}
      <div style={{ display: "flex", flexDirection: "column", gap: 16 }}>
        <div
          style={{
            flex: 1,
            borderRadius: 12,
            backgroundColor: "#111B2E",
            border: "1px solid #2B528F",
            padding: 16,
            opacity: Math.max(0.4, pushProgress),
            transform: `translateY(${interpolate(pushProgress, [0, 1], [16, 0])}px)`,
          }}
        >
          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 10 }}>
            <span style={{ fontSize: 15, fontWeight: 800, color: "#60A5FA" }}>
              钉钉群机器人 · Markdown 诊断卡片
            </span>
            <span style={{ fontSize: 12, color: "#4ADE80", fontWeight: 700 }}>HMAC-SHA256 加签</span>
          </div>
          <div style={{ fontSize: 14, color: "#E2E8F0", lineHeight: 1.65 }}>
            <div>• <b>设备</b>：Xiaomi 14 / Android 14 / IL2CPP</div>
            <div>• <b>摘要</b>：NullReferenceException (合并 4 次)</div>
            <div>• <b>性能</b>：Avg 58.2 FPS · 1% Low 49.6 · 64.3 MB</div>
            <div>• <b>脱敏状态</b>：已通过 Fail-Closed 隐私脱敏 ✓</div>
          </div>
        </div>

        <div
          style={{
            flex: 0.9,
            borderRadius: 12,
            backgroundColor: "#0F221C",
            border: "1px solid #1F5B3B",
            padding: 16,
          }}
        >
          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 10 }}>
            <span style={{ fontSize: 15, fontWeight: 800, color: "#4ADE80" }}>
              WebGL & 微信小游戏 · .jslib 零依赖桥接
            </span>
            <span style={{ fontSize: 12, color: "#4ADE80", fontWeight: 700 }}>WASM SAFE</span>
          </div>
          <div style={{ fontFamily: THEME.fontMono, fontSize: 13.5, color: "#A7F3D0", lineHeight: 1.65 }}>
            <div>✓ 自动禁用后台写盘线程，单线程零异常</div>
            <div>✓ WebGL 浏览器一键触发 .log/.json 本地下载</div>
            <div>✓ 微信小游戏自动识别 wx.setClipboardData</div>
            <div>✓ 未配中文字体自动切换清晰英文，拒绝 □□□</div>
          </div>
        </div>
      </div>
    </div>
  );
};

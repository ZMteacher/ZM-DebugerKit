import React from "react";
import { AbsoluteFill, interpolate, spring, useCurrentFrame, useVideoConfig } from "remotion";
import { CodeBlock } from "../components/CodeBlock";
import { THEME } from "../components/theme";
import { TimedCue } from "../timeline";

const ROWS = [
  {
    metric: "正式包性能开销",
    unity: "仅禁打印，字符串拼接/装箱仍产 GC",
    zm: "[Conditional(\"OPEN_LOG\")] 编译期整行抹除 (0 CPU / 0 GC)",
  },
  {
    metric: "本地日志落盘",
    unity: "无内置落盘与轮转",
    zm: "主线程零磁盘 I/O · 有界双优先队列 · 10MiB 自动分片",
  },
  {
    metric: "日志风暴防护",
    unity: "易 OOM 或淹没关键异常",
    zm: "满队列优先保 Error/Exception · LogInterval / LogOnce 限频",
  },
  {
    metric: "外部包依赖",
    unity: "开源插件常强依赖 TMP/UGUI/AndroidX",
    zm: "ZM.DebugerKit.asmdef 零依赖 (\"references\": [])",
  },
];

export const S02CompareScene: React.FC<{ cues: TimedCue[] }> = ({ cues }) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();

  const titleEnter = spring({ frame, fps, config: { damping: 16, stiffness: 130 } });
  const stripAt = cues[2]?.startFrame ?? 220;
  const stripped = frame >= stripAt;

  return (
    <AbsoluteFill
      style={{
        padding: "102px 64px 136px",
        display: "flex",
        flexDirection: "column",
        fontFamily: THEME.fontSans,
      }}
    >
      <div
        style={{
          marginBottom: 28,
          opacity: titleEnter,
          transform: `translateY(${interpolate(titleEnter, [0, 1], [18, 0])}px)`,
        }}
      >
        <div style={{ fontSize: 48, fontWeight: 900, color: THEME.textPrimary }}>
          编译期真正 <span style={{ color: THEME.accentCyan }}>0 开销</span>，从架构底层降维打击
        </div>
      </div>

      <div style={{ display: "flex", gap: 32, flex: 1, alignItems: "stretch" }}>
        {/* Left: Comparison Matrix */}
        <div
          style={{
            flex: 1.18,
            borderRadius: 18,
            backgroundColor: THEME.bgSurface,
            border: `1.5px solid ${THEME.borderStrong}`,
            padding: "20px 24px",
            display: "flex",
            flexDirection: "column",
            gap: 14,
          }}
        >
          <div
            style={{
              display: "grid",
              gridTemplateColumns: "180px 1fr 1.25fr",
              gap: 14,
              padding: "10px 14px",
              borderRadius: 10,
              backgroundColor: "#101624",
              fontSize: 18,
              fontWeight: 700,
              color: THEME.textSecondary,
            }}
          >
            <span>核心维度</span>
            <span style={{ color: THEME.dangerText }}>原生 Debug.Log</span>
            <span style={{ color: THEME.accentCyan }}>ZMDebugKit v1.6</span>
          </div>

          {ROWS.map((row, idx) => {
            const pop = spring({
              frame: frame - (20 + idx * 28),
              fps,
              config: { damping: 16, stiffness: 140 },
            });
            return (
              <div
                key={idx}
                style={{
                  display: "grid",
                  gridTemplateColumns: "180px 1fr 1.25fr",
                  gap: 14,
                  alignItems: "center",
                  padding: "18px 14px",
                  borderRadius: 12,
                  backgroundColor: THEME.bgCanvas,
                  border: `1px solid ${THEME.border}`,
                  opacity: pop,
                  transform: `translateY(${interpolate(pop, [0, 1], [20, 0])}px)`,
                }}
              >
                <span style={{ fontSize: 19, fontWeight: 700, color: THEME.textPrimary }}>
                  {row.metric}
                </span>
                <span style={{ fontSize: 17, color: THEME.textMuted, lineHeight: 1.45 }}>
                  ✗ {row.unity}
                </span>
                <span
                  style={{
                    fontSize: 18,
                    fontWeight: 700,
                    color: THEME.successText,
                    lineHeight: 1.45,
                  }}
                >
                  ✓ {row.zm}
                </span>
              </div>
            );
          })}
        </div>

        {/* Right: IL Stripping Code Proof */}
        <div
          style={{
            flex: 0.82,
            display: "flex",
            flexDirection: "column",
            justifyContent: "space-between",
            gap: 20,
          }}
        >
          <CodeBlock
            filename="BattleSystem.cs"
            startFrame={35}
            staggerFrames={10}
            fontSize={19}
            lines={[
              { code: "private static readonly ModuleLogger Log =", tone: "normal" },
              { code: '    Debuger.GetLogger("Battle");', tone: "accent" },
              { code: "", tone: "muted" },
              { code: "// 正式包关闭 OPEN_LOG 宏：", tone: "muted" },
              {
                code: 'Log.Info("hp=", hp, ", pos=", transform.position);',
                highlight: true,
                tone: stripped ? "muted" : "success",
                strikethrough: stripped,
              },
              {
                code: "Debuger.LogInterval(2f, \"心跳同步\", LogLevel.Debug);",
                highlight: true,
                tone: stripped ? "muted" : "success",
                strikethrough: stripped,
              },
            ]}
          />

          <div
            style={{
              padding: "24px 26px",
              borderRadius: 16,
              backgroundColor: stripped ? THEME.successSoft : THEME.accentBlueSoft,
              border: `1.5px solid ${stripped ? "rgba(34,197,94,0.45)" : "rgba(59,130,246,0.45)"}`,
            }}
          >
            <div
              style={{
                fontSize: 16,
                fontFamily: THEME.fontMono,
                color: stripped ? THEME.successText : THEME.accentBlueBright,
                marginBottom: 8,
                fontWeight: 700,
              }}
            >
              {stripped ? "RELEASE BUILD (OPEN_LOG OFF) -> IL VERIFIED" : "DEBUG BUILD (OPEN_LOG ON)"}
            </div>
            <div style={{ fontSize: 24, fontWeight: 800, color: THEME.textPrimary, marginBottom: 8 }}>
              {stripped ? "整行调用 + 实参求值 100% 剔除" : "开发期全彩分级 + 模块过滤"}
            </div>
            <div style={{ fontSize: 18, color: THEME.textSecondary, lineHeight: 1.5 }}>
              {stripped
                ? "连 hp 装箱、transform.position 读取和数组分配在编译期全部消失，正式包 0 负担。"
                : "无需手写满屏 #if OPEN_LOG，保持业务代码清爽可读。"}
            </div>
          </div>
        </div>
      </div>
    </AbsoluteFill>
  );
};

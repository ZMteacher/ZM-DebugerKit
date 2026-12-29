import React from "react";
import { AbsoluteFill, interpolate, spring, useCurrentFrame, useVideoConfig } from "remotion";
import { ClipStage } from "../components/ClipStage";
import { CodeBlock } from "../components/CodeBlock";
import { THEME } from "../components/theme";
import { ClipInfo } from "../timeline";

interface Props {
  clip?: ClipInfo;
  sceneDurationInFrames: number;
}

export const S08QuickStartScene: React.FC<Props> = ({ clip, sceneDurationInFrames }) => {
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
          <span style={{ color: THEME.accentCyan }}>30 秒极速上手</span>：UPM 一键安装 + 零代码挂载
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
          内置 CI 发布红线校验 · 正式包零残留保障
        </span>
      </div>

      <div style={{ display: "flex", gap: 28, flex: 1, alignItems: "center" }}>
        <ClipStage
          title="Unity Package Manager — Add package from git URL & Samples 一键导入体验"
          badgeText="3-STEP ONBOARDING"
          clip={clip}
          sceneDurationInFrames={sceneDurationInFrames}
          cropTop={0.036}
          cropBottom={0.052}
          width={1120}
          height={674}
          fallback={<QuickStartMockup frame={frame} />}
        />

        <div style={{ flex: 1, display: "flex", flexDirection: "column", gap: 16 }}>
          {[
            {
              step: "STEP 1",
              title: "UPM Git URL 一键安装",
              desc: "支持 Git URL、离线 .tgz 包与本地磁盘安装；零第三方 DLL，绝不与宿主冲突。",
            },
            {
              step: "STEP 2",
              title: "ZM / DebugKit / 打开日志系统",
              desc: "或在「调试工具中心」一键切换 Development / Testing / Release 预设。",
            },
            {
              step: "STEP 3",
              title: "挂载 LogSystem 零代码启动",
              desc: "也能直接 Import 官方 Experience Demo，一键体验全部 F01–F08 核心能力！",
            },
          ].map((s, i) => {
            const p = spring({ frame: frame - (18 + i * 32), fps, config: { damping: 16, stiffness: 135 } });
            return (
              <div
                key={i}
                style={{
                  padding: "20px 22px",
                  borderRadius: 16,
                  backgroundColor: THEME.bgSurface,
                  border: `1.5px solid ${i === 0 ? THEME.accentCyan : THEME.borderStrong}`,
                  opacity: p,
                  transform: `translateY(${interpolate(p, [0, 1], [20, 0])}px)`,
                }}
              >
                <div style={{ fontSize: 14, fontFamily: THEME.fontMono, color: THEME.accentCyan, fontWeight: 800, marginBottom: 6 }}>
                  {s.step}
                </div>
                <div style={{ fontSize: 22, fontWeight: 800, color: THEME.textPrimary, marginBottom: 6 }}>
                  {s.title}
                </div>
                <div style={{ fontSize: 17, color: THEME.textSecondary, lineHeight: 1.5 }}>{s.desc}</div>
              </div>
            );
          })}
        </div>
      </div>
    </AbsoluteFill>
  );
};

const QuickStartMockup: React.FC<{ frame: number }> = ({ frame }) => {
  return (
    <div
      style={{
        height: "100%",
        padding: 24,
        backgroundColor: "#0B101A",
        display: "flex",
        flexDirection: "column",
        gap: 18,
      }}
    >
      {/* UPM Git URL bar */}
      <div
        style={{
          padding: "16px 18px",
          borderRadius: 12,
          backgroundColor: "#141B29",
          border: "1px solid #3B82F6",
        }}
      >
        <div style={{ fontSize: 14, color: "#60A5FA", fontWeight: 700, marginBottom: 8 }}>
          Window → Package Manager → + → Add package from git URL...
        </div>
        <div
          style={{
            padding: "12px 14px",
            borderRadius: 8,
            backgroundColor: "#090D16",
            border: "1px solid #253147",
            fontFamily: THEME.fontMono,
            fontSize: 15,
            color: "#4ADE80",
          }}
        >
          https://github.com/ZMteacher/ZM-DebugerKit.git?path=ZMDebugKit/Assets/ZMPackages/ZMDebuger
        </div>
      </div>

      {/* Zero-code / Minimal code example */}
      <CodeBlock
        filename="GameLauncher.cs (仅需 3 行代码，或直接挂零代码 LogSystem 组件)"
        startFrame={35}
        staggerFrames={10}
        fontSize={16.5}
        lines={[
          { code: "using ZM.DebugerKit;", tone: "accent" },
          { code: "", tone: "muted" },
          { code: "private static readonly ModuleLogger NetLog = Debuger.GetLogger(\"Network\");", tone: "normal" },
          { code: "", tone: "muted" },
          { code: "void Awake() {", tone: "normal" },
          { code: "    Debuger.InitLog();  // 自动读取调试工具中心配置资产", highlight: true, tone: "success" },
          { code: "    NetLog.Info(\"连接网关成功, rtt=\", 24, \"ms\");", tone: "normal" },
          { code: "    using (Debuger.Measure(\"InitSubsystems\", 16f)) InitSubsystems();", highlight: true, tone: "accent" },
          { code: "}", tone: "normal" },
        ]}
      />

      {/* CI Release Validator pass strip */}
      <div
        style={{
          marginTop: "auto",
          padding: "14px 18px",
          borderRadius: 10,
          backgroundColor: "#12261E",
          border: "1px solid #1F5B3B",
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          fontSize: 15,
          opacity: interpolate(frame, [160, 200], [0.35, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp" }),
        }}
      >
        <span style={{ color: "#4ADE80", fontWeight: 800 }}>
          ✓ LogBuildValidator 正式发布红线体检通过
        </span>
        <span style={{ color: "#A7F3D0", fontFamily: THEME.fontMono, fontSize: 13 }}>
          OPEN_LOG=OFF · 0 残留面板 · build_info Clean
        </span>
      </div>
    </div>
  );
};

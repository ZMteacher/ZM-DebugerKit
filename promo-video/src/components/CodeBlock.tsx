import React from "react";
import { interpolate, useCurrentFrame } from "remotion";
import { THEME } from "./theme";

export interface CodeLine {
  code: string;
  highlight?: boolean;
  tone?: "normal" | "accent" | "success" | "danger" | "muted";
  strikethrough?: boolean;
}

interface CodeBlockProps {
  filename: string;
  lines: CodeLine[];
  startFrame?: number;
  staggerFrames?: number;
  fontSize?: number;
}

export const CodeBlock: React.FC<CodeBlockProps> = ({
  filename,
  lines,
  startFrame = 0,
  staggerFrames = 6,
  fontSize = 18,
}) => {
  const frame = useCurrentFrame();

  const colorForTone = (tone: CodeLine["tone"]) => {
    switch (tone) {
      case "accent":
        return THEME.accentCyan;
      case "success":
        return THEME.successText;
      case "danger":
        return THEME.dangerText;
      case "muted":
        return THEME.textMuted;
      default:
        return "#E2E8F0";
    }
  };

  return (
    <div
      style={{
        borderRadius: 14,
        backgroundColor: THEME.bgInput,
        border: `1px solid ${THEME.borderStrong}`,
        overflow: "hidden",
        boxShadow: "0 18px 48px rgba(0, 0, 0, 0.45)",
      }}
    >
      <div
        style={{
          padding: "10px 16px",
          backgroundColor: "#121826",
          borderBottom: `1px solid ${THEME.border}`,
          display: "flex",
          alignItems: "center",
          justifyContent: "space-between",
          fontFamily: THEME.fontMono,
          fontSize: 14,
          color: THEME.textSecondary,
        }}
      >
        <span>{filename}</span>
        <span style={{ color: THEME.accentCyan }}>C# / Unity</span>
      </div>
      <div style={{ padding: "14px 18px", fontFamily: THEME.fontMono, fontSize, lineHeight: 1.65 }}>
        {lines.map((line, i) => {
          const reveal = interpolate(
            frame,
            [startFrame + i * staggerFrames, startFrame + i * staggerFrames + 10],
            [0, 1],
            { extrapolateLeft: "clamp", extrapolateRight: "clamp" }
          );
          return (
            <div
              key={i}
              style={{
                display: "flex",
                alignItems: "center",
                gap: 14,
                padding: "2px 8px",
                borderRadius: 6,
                backgroundColor: line.highlight ? "rgba(59, 130, 246, 0.16)" : "transparent",
                borderLeft: line.highlight ? `3px solid ${THEME.accentCyan}` : "3px solid transparent",
                opacity: reveal,
                transform: `translateX(${interpolate(reveal, [0, 1], [12, 0])}px)`,
              }}
            >
              <span
                style={{
                  width: 28,
                  textAlign: "right",
                  color: "#475569",
                  userSelect: "none",
                  flexShrink: 0,
                  fontSize: fontSize - 3,
                }}
              >
                {i + 1}
              </span>
              <span
                style={{
                  color: colorForTone(line.tone),
                  textDecoration: line.strikethrough ? "line-through" : "none",
                  whiteSpace: "pre",
                }}
              >
                {line.code}
              </span>
            </div>
          );
        })}
      </div>
    </div>
  );
};

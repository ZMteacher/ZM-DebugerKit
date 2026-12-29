import React from "react";
import { AbsoluteFill, Sequence, useCurrentFrame } from "remotion";
import { Backdrop } from "./components/Backdrop";
import { SoundtrackLayer } from "./components/SoundtrackLayer";
import { SubtitleOverlay } from "./components/SubtitleOverlay";
import { THEME } from "./components/theme";
import { ResolvedScene, TIMELINE } from "./timeline";
import { S01HookScene } from "./scenes/S01HookScene";
import { S02CompareScene } from "./scenes/S02CompareScene";
import { S03ControlCenterScene } from "./scenes/S03ControlCenterScene";
import { S04ModernViewerScene } from "./scenes/S04ModernViewerScene";
import { S05HeadlessBenchScene } from "./scenes/S05HeadlessBenchScene";
import { S06MobileSnapshotScene } from "./scenes/S06MobileSnapshotScene";
import { S07AiSkillsScene } from "./scenes/S07AiSkillsScene";
import { S08QuickStartScene } from "./scenes/S08QuickStartScene";
import { S09OutroScene } from "./scenes/S09OutroScene";

const SCENE_ACCENTS: Record<string, string> = {
  S01_Hook: THEME.danger,
  S02_Compare: THEME.accentCyan,
  S03_ControlCenter: THEME.accentBlue,
  S04_ModernViewer: THEME.accentCyan,
  S05_HeadlessBench: THEME.warning,
  S06_SnapshotAndShare: THEME.success,
  S07_AiSkills: "#A855F7",
  S08_QuickStart: THEME.accentBlue,
  S09_Outro: THEME.accentCyan,
};

function renderSceneBody(scene: ResolvedScene): React.ReactNode {
  switch (scene.id) {
    case "S01_Hook":
      return <S01HookScene cues={scene.cues} />;
    case "S02_Compare":
      return <S02CompareScene cues={scene.cues} />;
    case "S03_ControlCenter":
      return (
        <S03ControlCenterScene
          clip={scene.clip}
          cues={scene.cues}
          sceneDurationInFrames={scene.durationInFrames}
        />
      );
    case "S04_ModernViewer":
      return (
        <S04ModernViewerScene
          clip={scene.clip}
          sceneDurationInFrames={scene.durationInFrames}
        />
      );
    case "S05_HeadlessBench":
      return (
        <S05HeadlessBenchScene
          clip={scene.clip}
          sceneDurationInFrames={scene.durationInFrames}
        />
      );
    case "S06_SnapshotAndShare":
      return (
        <S06MobileSnapshotScene
          clip={scene.clip}
          sceneDurationInFrames={scene.durationInFrames}
        />
      );
    case "S07_AiSkills":
      return (
        <S07AiSkillsScene
          clip={scene.clip}
          sceneDurationInFrames={scene.durationInFrames}
        />
      );
    case "S08_QuickStart":
      return (
        <S08QuickStartScene
          clip={scene.clip}
          sceneDurationInFrames={scene.durationInFrames}
        />
      );
    case "S09_Outro":
      return <S09OutroScene />;
    default:
      return null;
  }
}

export const ZMDebugKitPromo: React.FC = () => {
  const globalFrame = useCurrentFrame();

  return (
    <AbsoluteFill style={{ backgroundColor: THEME.bgDeep }}>
      <SoundtrackLayer />
      {TIMELINE.scenes.map((scene) => (
        <Sequence
          key={scene.id}
          from={scene.fromFrame}
          durationInFrames={scene.durationInFrames}
          name={scene.chapter}
        >
          <Backdrop
            chapter={scene.chapter}
            sceneIndex={scene.index}
            totalScenes={TIMELINE.scenes.length}
            globalFrame={globalFrame}
            totalFrames={TIMELINE.totalFrames}
            accentColor={SCENE_ACCENTS[scene.id] ?? THEME.accentBlue}
          />
          {renderSceneBody(scene)}
          <SubtitleOverlay
            cues={scene.cues}
            sceneAudio={scene.sceneAudio}
            sceneAudioStartFrame={scene.sceneAudioStartFrame}
          />
        </Sequence>
      ))}
    </AbsoluteFill>
  );
};

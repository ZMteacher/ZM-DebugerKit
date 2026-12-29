import React from "react";
import { Composition, Still } from "remotion";
import { ZMDebugKitPromo } from "./ZMDebugKitPromo";
import { BilibiliCover } from "./BilibiliCover";
import { TIMELINE, VIDEO_FPS, VIDEO_HEIGHT, VIDEO_WIDTH } from "./timeline";

export const RemotionRoot: React.FC = () => {
  return (
    <>
      <Composition
        id="ZMDebugKitPromo"
        component={ZMDebugKitPromo}
        durationInFrames={TIMELINE.totalFrames}
        fps={VIDEO_FPS}
        width={VIDEO_WIDTH}
        height={VIDEO_HEIGHT}
      />
      <Still
        id="BilibiliCover"
        component={BilibiliCover}
        width={VIDEO_WIDTH}
        height={VIDEO_HEIGHT}
      />
    </>
  );
};

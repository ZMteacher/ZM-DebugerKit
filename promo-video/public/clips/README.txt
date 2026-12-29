把你用 OBS 录好的 Unity / 真机实操片段（1920x1080 60fps MP4）直接丢到这个目录，
文件名按以下对应关系命名，然后运行 `npm run sync-clips` 或直接 `npm run render:video` 即可自动嵌入成片：

  01_control_center.mp4       -> S03 商业级调试工具中心 + Console 双击精准跳转
  02_modern_viewer_hud.mp4    -> S04 ModernViewer 磨砂玻璃 HUD + Watch 监视 + 纯净隐藏
  03_headless_benchmark.mp4   -> S05 无头静默压测（隐藏 UI -> 弹出完整压测报告）
  04_mobile_and_dingtalk.mp4  -> S06 异常前 100 条快照 + 分享/钉钉 Markdown 卡片
  05_ai_skill_diagnose.mp4    -> S07 Cursor / Claude / Antigravity 调用 AI Skill 自动排错
  06_upm_quickstart.mp4       -> S08 Package Manager 粘贴 Git URL 安装 + Experience Demo 运行

没有放入的文件会自动渲染高保真内置动画演示，你可以逐段录制、逐段替换！

=== 本地 RTX 4070 Ti SUPER 声音克隆使用说明 ===

1. 录制一段 10~20 秒清晰人声干音（安静房间，无 BGM，正常说话音量）：
   - 推荐照着同目录的 ref_text.txt 朗读（顺口自然、约 10 秒）：
     “哈喽大家好，平时做 Unity 开发的时候，排查 Bug 和优化性能其实挺费时间的。今天分享一套我自己一直在用的小工具，上手特别简单。”
   - 如果你念的是其他内容，把你实际念的逐字稿替换进 ref_text.txt 即可（必须与录音内容一致，否则克隆容易吞字）。

2. 把录音文件直接拖进本目录，命名为任意以下格式之一：
   - my_voice.wav（最推荐）
   - my_voice.mp3
   - my_voice.m4a（手机语音备忘录直接拖进来即可，脚本会自动调用内置 ffmpeg 转成标准 24kHz 干音）

3. 在 promo-video/ 目录运行一键克隆配音：
   npm run tts:clone

4. 预览和导出：
   npm run studio
   npm run render:all

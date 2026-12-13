[Cutie](../README.md) / 使用指南

# 媒体预览

要检查剪辑和效果叠加后的画面，请截取时间线。要分析未经剪辑的素材，请从素材池提取片段。两者的时间起点不同。

## 时间线截图

调用 `get_preview_frame`，传入相对工程起点的 `atMs`，返回合成画面的 PNG。与 `save_preview_snapshot` 一样，若无法激活 Cutie 停靠视图，工具会在调用 VEGAS 截图前报错，请重新打开插件视图。激活成功也不能保证原生截图不会阻塞，见[截图排查记录](preview-snapshot-analysis.md)。

## 原始素材片段

先调用 `list_media` 获取 `mediaId`，再调用 `get_media_segment`。`startMs` 相对源文件起点，默认值为 `0`；`lengthMs` 默认为 `5000`，范围为 `1–10000`。接近文件末尾时，片段可能短于请求时长。VEGAS 失焦时即使报告离线或时长为零，只要源文件仍可读，工具仍会尝试提取。

| `kind` | 返回内容 | 适用场景 |
| --- | --- | --- |
| `av` | WAV 和带目标时间的 JPEG 序列 | 对照声音与画面，需要同时有音视频流 |
| `audio` | WAV | 提取音频 |
| `video` | MP4 内嵌资源 | 查看连续视频 |
| `storyboard` | 3 × 2 分镜图（PNG） | 快速浏览镜头顺序 |
| `spectrum` | 频谱图（PNG） | 查看频率随时间的变化 |

### 联合视听预览

素材同时有音轨和视频轨时，可用一次 `get_media_segment` 调用获取 WAV 和多张 JPEG。例如，查看原素材第 10 至 13 秒可传入以下参数。

```json
{"mediaId":36,"kind":"av","startMs":10000,"lengthMs":3000,"frameCount":6,"maxWidth":640}
```

响应依次包含片段信息、音频块和若干对时间文本与图片块。`frameCount` 默认为 6（1–24），`maxWidth` 默认为 640（160–1280），同时限制宽高并保持比例。全部媒体合计超过 2 MiB 时，请减少帧数、尺寸或时长。单一音轨请用 `audio`，无声视频可用 `storyboard`。

每帧标注请求区间等分后的目标中点。`targetSourceMs` 相对素材起点，`targetOffsetMs` 相对片段起点。示例首帧分别为 10250 和 250 毫秒。目标时间不代表解码帧的精确 PTS。接近结尾时以 `returnedFrameCount` 为准，未取到帧时请缩短区间。

## 依赖与限制

素材片段需要支持 libx264、AAC 的 FFmpeg，默认路径为 `%ProgramFiles%\FFmpeg\ffmpeg.exe`，也可在启动 VEGAS 前设置环境变量 `CUTIE_FFMPEG` 指向可执行文件的绝对路径。截图不依赖 FFmpeg。

预览仅支持独立调用，同时处理一个请求，忙时请稍后重试。单次媒体上限为 2 MiB（编码为 Base64 前），转码超时 30 秒。音频返回 24 kHz 单声道 WAV；视频返回 15 fps、最大 854×480 的 MP4 内嵌资源，保留可用的第一路音频。客户端必须能将相应内容转交模型，仅显示资源不代表模型已读取视频。

若客户端只显示文本或资源引用，可将 `kind` 改为 `storyboard`（按时间顺序排列的 3×2 分镜图，按请求时长等分采样）或 `spectrum`（单声道频谱图，横轴为时间，纵轴为 0–4000 Hz）。两者均返回 PNG，不等同于连续视频、语音或原声理解。片段接近素材结尾时请缩短请求时长，避免分镜缺帧。

## 验证客户端的媒体转发

在 VS Code 的“MCP: 列出服务器”中启动 Cutie（工作区配置指向 `127.0.0.1:57231`）。运行 `pwsh -File .\tests\integration\New-PreviewBlindTest.ps1`，将输出的 MP4 导入测试工程的素材池。请勿将同名 JSON 答案提供给模型。

让模型只通过 Cutie 的 `get_media_segment` 请求一次 `kind="av"`、`startMs=0`、`lengthMs=6000`、`frameCount=6`，逐秒报告画面颜色和音调高低。单独测试 `audio` 和 `video` 时请换一份新样片。若只收到资源描述或文本，记录为未识别。模型作答后再对照 JSON。本地解码、提前读取答案或调用其他工具分析不算通过。测试结束后移除测试素材并删除生成的两个文件。

无需启动 VEGAS 的编码回归测试可将环境变量 `CUTIE_TEST_BLIND_CLIP` 指向脚本生成的六秒 MP4，再运行 `Cutie.BatchTests.exe`。该测试检查完整片段和跨文件末尾的返回结构，不验证客户端的媒体转发。

[返回项目首页](../README.md) · [调试启动器](debug-launcher.md)

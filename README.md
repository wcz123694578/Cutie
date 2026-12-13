# Vegas Cutie 插件
由于我图方便直接在脚本层面实现mcp，写完工具调用后去拉mcp aspnet的包才发现不支持.net standard，于是让gpt大人帮我写了一个httpserver。

## 使用方法
1. 把下载的文件夹解压到用户文件夹下的`Vegas Application Extensions`目录里，重启Vegas Pro。
2. 在Vegas Pro的`工具>扩展`菜单项中点击 `CutieCommand`，打开插件界面。
3. 在设置界面中设置好MCP Server的端口号，在主界面点击开启MCP按钮。

## 多模态预览

- `get_preview_frame`：传入 `atMs`，返回时间线合成画面的 PNG。与 `save_preview_snapshot` 一样，若无法激活 Cutie 停靠视图，会在调用 VEGAS 截图前报错，请重新打开插件视图。激活成功也不能保证原生截图不会阻塞，见[截图排查记录](docs/preview-snapshot-analysis.md)。
- `get_media_segment`：从 `list_media` 获取 `mediaId`，传入 `kind`（`av`、`audio`、`video`、`storyboard` 或 `spectrum`）、`startMs`（默认 0）和 `lengthMs`（默认 5000，范围 1–10000）。时间相对原始素材，不含时间线效果，接近结尾时可能短于请求时长。VEGAS 失焦时即使报告离线或时长为零，只要工程中的源文件仍可读，工具仍会尝试提取。

### 联合视听预览

素材同时有音轨和视频轨时，可用一次 `get_media_segment` 调用获取 WAV 和多张 JPEG。例如，查看原素材第 10 至 13 秒可传入以下参数。

```json
{"mediaId":36,"kind":"av","startMs":10000,"lengthMs":3000,"frameCount":6,"maxWidth":640}
```

响应依次包含片段信息、音频块和若干对时间文本与图片块。`frameCount` 默认为 6（1–24），`maxWidth` 默认为 640（160–1280），同时限制宽高并保持比例。全部媒体合计超过 2 MiB 时，请减少帧数、尺寸或时长。单一音轨请用 `audio`，无声视频可用 `storyboard`。

每帧标注请求区间等分后的目标中点。`targetSourceMs` 相对素材起点，`targetOffsetMs` 相对片段起点。示例首帧分别为 10250 和 250 毫秒。目标时间不代表解码帧的精确 PTS。接近结尾时以 `returnedFrameCount` 为准，未取到帧时请缩短区间。

素材片段需要支持 libx264、AAC 的 FFmpeg，默认路径为 `%ProgramFiles%\FFmpeg\ffmpeg.exe`，也可在启动 VEGAS 前设置环境变量 `CUTIE_FFMPEG` 指向可执行文件的绝对路径。截图不依赖 FFmpeg。

预览仅支持独立调用，同时处理一个请求，忙时请稍后重试。单次媒体上限为 2 MiB（编码为 Base64 前），转码超时 30 秒。音频返回 24 kHz 单声道 WAV；视频返回 15 fps、最大 854×480 的 MP4 内嵌资源，保留可用的第一路音频。客户端必须能将相应内容转交模型，仅显示资源不代表模型已读取视频。

若客户端只显示文本或资源引用，可将 `kind` 改为 `storyboard`（按时间顺序排列的 3×2 分镜图，按请求时长等分采样）或 `spectrum`（单声道频谱图，横轴为时间，纵轴为 0–4000 Hz）。两者均返回 PNG，不等同于连续视频、语音或原声理解。片段接近素材结尾时请缩短请求时长，避免分镜缺帧。

### 媒体盲测

在 VS Code 的“MCP: 列出服务器”中启动 Cutie（工作区配置指向 `127.0.0.1:57231`）。运行 `pwsh -File .\tests\integration\New-PreviewBlindTest.ps1`，将输出的 MP4 导入测试工程的素材池。请勿将同名 JSON 答案提供给模型。

让模型只通过 Cutie 的 `get_media_segment` 请求一次 `kind="av"`、`startMs=0`、`lengthMs=6000`、`frameCount=6`，逐秒报告画面颜色和音调高低。单独测试 `audio` 和 `video` 时请换一份新样片。若只收到资源描述或文本，记录为未识别。模型作答后再对照 JSON。本地解码、提前读取答案或调用其他工具分析不算通过。测试结束后移除测试素材并删除生成的两个文件。

无需启动 VEGAS 的编码回归测试可将环境变量 `CUTIE_TEST_BLIND_CLIP` 指向脚本生成的六秒 MP4，再运行 `Cutie.BatchTests.exe`。该测试检查完整片段和跨文件末尾的返回结构，不验证客户端的媒体转发。

## 常见问题

`update_track` 的可选参数 `volumeDb` 用于设置音频轨道音量（-96 至 0 dB），省略不变。`list_tracks` 返回当前电平，视频轨或零增益时该值为 `null`。

批量操作使用 `execute_batch` / `start_batch`，默认整批一次撤销。接口、对象引用、执行边界与测试方法见 [批量操作说明](docs/batch-operations.md)。

## 开发调试
将解决方案内的 `Cutie.Launcher` 设为启动项目，按 F5 配置并启动 VEGAS 调试。详见 [调试启动器说明](docs/debug-launcher.md)。

轨道复制入口、通用 API 分流及撤销边界见 [复制轨道说明](docs/track-duplication.md)。

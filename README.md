<div align="center">

# Cutie

**简体中文** · [English](README.en.md) · [日本語](README.ja.md)

**通过 Model Context Protocol (MCP) 在 VEGAS Pro 中查看素材、编辑时间线和执行批量操作。**

![Windows](https://img.shields.io/badge/平台-Windows-0078D4)
![.NET Framework 4.8.1](https://img.shields.io/badge/.NET_Framework-4.8.1-512BD4)
![MCP over HTTP](https://img.shields.io/badge/MCP-HTTP-176B53)

[快速开始](#快速开始) · [使用示例](#使用示例) · [文档](#文档) · [参与开发](#参与开发)

</div>

Cutie 是运行在 VEGAS Pro 内部的应用程序扩展。它通过本机 HTTP 服务将当前工程提供给支持 MCP 的客户端。你可以先让助手列出素材和轨道，查看指定时间的合成画面，再确认要执行的剪辑操作。编辑结果保留在 VEGAS 时间线上，方便继续手动调整。

## 快速开始

需要 Windows、VEGAS Pro、.NET Framework 4.8.1 和支持 HTTP MCP 的客户端。提取原始素材片段还需要 [FFmpeg](docs/media-preview.md#依赖与限制)；时间线截图不需要。

### 1. 加载扩展

- **使用已编译的插件**：将插件文件夹解压到用户文档目录下的 `VEGAS Application Extensions`，重启 VEGAS Pro。
- **从源码运行**：使用 Visual Studio 打开 [Cutie.slnx](Cutie.slnx)，将 `Cutie.Launcher` 设为启动项目，按 **F5**。详见[调试启动器指南](docs/debug-launcher.md)。

在 VEGAS Pro 中选择 **工具 → 扩展 → CutieCommand**，在插件面板中开启 MCP 服务。

### 2. 连接客户端

使用 VS Code 打开本仓库时，可直接使用已有的 [MCP 配置](.vscode/mcp.json)。其他 VS Code 工作区可在 `.vscode/mcp.json` 的 `servers` 中添加 `Cutie`：

```json
{
  "servers": {
    "Cutie": {
      "type": "http",
      "url": "http://127.0.0.1:57231/"
    }
  }
}
```

在命令面板中运行 **MCP: 列出服务器**，选择 **Cutie → 启动**。其他客户端请使用相同的 HTTP 地址，配置格式以客户端文档为准。

### 3. 验证连接

在 VEGAS 中打开测试工程，向助手发送：

> 使用 Cutie 调用 `get_project_info` 和 `list_tracks`，列出当前工程的分辨率、帧率和轨道名称。不要修改工程。

将返回结果与 VEGAS 中的工程属性和轨道列表对照。如果连接失败，请确认插件面板中的服务已开启，并在客户端重新连接。

> [!IMPORTANT]
> Cutie 可以修改当前工程。首次尝试批量编辑前请另存工程副本。批次执行失败时，已经完成的操作不会自动回滚。

## 使用示例

| 任务 | 可以这样告诉助手 |
| --- | --- |
| 查看合成效果 | 截取时间线第 5 秒的画面，检查字幕是否遮挡主体。 |
| 浏览原始素材 | 列出素材池中的视频，将第一段视频的前 6 秒生成分镜图。 |
| 调整音轨 | 找到名为 BGM 的音轨，将轨道电平设为 −12 dB，并回读确认。 |
| 批量编辑 | 列出选中事件的起点，等我确认后再为每个起点添加标记。 |

`update_track` 的 `volumeDb` 参数仅用于音轨，范围为 −96 至 0 dB，省略时保持原值。`list_tracks` 在视频轨或零增益时返回 `null`。

> [!NOTE]
> 客户端能显示媒体资源，不代表模型能直接听到音频或观看视频。若客户端只转发图片，可使用分镜图或频谱图。参见[媒体转发验证](docs/media-preview.md#验证客户端的媒体转发)。

## 文档

| 指南 | 内容 |
| --- | --- |
| [媒体预览](docs/media-preview.md) | 时间线截图、素材片段、FFmpeg 配置与客户端验证 |
| [批量操作](docs/batch-operations.md) | `execute_batch`、`start_batch`、对象引用与撤销边界 |
| [复制轨道](docs/track-duplication.md) | 复制入口、API 选择与撤销行为 |
| [调试启动器](docs/debug-launcher.md) | 从源码运行、切换 SDK、离线检查与故障排查 |
| [截图排查记录](docs/preview-snapshot-analysis.md) | VEGAS 原生截图阻塞的已知情况 |

## 参与开发

插件实现位于 [Cutie](Cutie/)，MCP 工具按功能组织在 [Tools](Cutie/Tools/)。修改前可先阅读[调试启动器指南](docs/debug-launcher.md)，并在[测试目录](tests/)查找对应的回归场景。

欢迎通过 [Issues](https://github.com/wcz123694578/Cutie/issues) 报告问题。请附上 VEGAS 版本、MCP 客户端、最小复现步骤、预期结果和实际结果。提交拉取请求时，请说明验证过的宿主与 SDK 组合，并移除日志中的私人路径和素材信息。

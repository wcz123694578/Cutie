<div align="center">

# Cutie

[简体中文](README.md) · **English** · [日本語](README.ja.md)

**Preview media, edit the timeline, and run batch operations in VEGAS Pro through the Model Context Protocol (MCP).**

![Windows](https://img.shields.io/badge/Platform-Windows-0078D4)
![.NET Framework 4.8.1](https://img.shields.io/badge/.NET_Framework-4.8.1-512BD4)
![MCP over HTTP](https://img.shields.io/badge/MCP-HTTP-176B53)

[Quick start](#quick-start) · [Examples](#examples) · [Documentation](#documentation) · [Contributing](#contributing)

</div>

Cutie runs inside VEGAS Pro and connects MCP clients to the open project through a local HTTP server. Ask your assistant to list media and tracks or preview a composited frame before you approve an edit. You can fine-tune the results directly on the VEGAS timeline.

## Quick start

You need Windows, VEGAS Pro, .NET Framework 4.8.1, and an MCP client that supports HTTP. Extracting clips from source media also requires [FFmpeg](docs/media-preview.md#依赖与限制). Timeline snapshots do not.

### 1. Load the extension

- **Prebuilt extension:** Extract the extension folder into `VEGAS Application Extensions` under your Documents folder, then restart VEGAS Pro.
- **From source:** Open [Cutie.slnx](Cutie.slnx) in Visual Studio, set `Cutie.Launcher` as the startup project, and press **F5**. See the [debug launcher guide](docs/debug-launcher.md) for details.

In VEGAS Pro, select **Tools → Extensions → CutieCommand** and start the MCP server in the Cutie panel.

### 2. Connect your client

If you opened this repository in VS Code, use the existing [MCP configuration](.vscode/mcp.json). In another workspace, add the `Cutie` entry under `servers` in `.vscode/mcp.json`:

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

Run **MCP: List Servers** from the Command Palette and select **Cutie → Start**. For other clients, use the same HTTP URL with the configuration format your client requires.

### 3. Verify the connection

Open a test project in VEGAS and ask your assistant:

> Use Cutie to call `get_project_info` and `list_tracks`. Report the project resolution, frame rate, and track names. Do not modify the project.

Compare the results with the project properties and track list in VEGAS. If the connection fails, check that the server is running in the Cutie panel, then reconnect your client.

> [!IMPORTANT]
> Cutie can modify the open project. Save a copy before trying batch edits. If a batch fails, completed operations are not rolled back automatically.

## Examples

| Task | Example prompt |
| --- | --- |
| Check the composite | Capture the timeline at 5 seconds and check whether the subtitles cover the subject. |
| Browse source media | List the videos in the media pool and create a storyboard of the first 6 seconds of the first video. |
| Adjust an audio track | Set the track named BGM to −12 dB, then read the level back to confirm. |
| Add markers in bulk | List the start times of the selected events. Wait for my approval before adding a marker at each start time. |

The optional `volumeDb` parameter of `update_track` accepts −96 to 0 dB for audio tracks only. Omit it to leave the level unchanged. `list_tracks` returns `null` for video tracks and for audio tracks with zero linear gain.

> [!NOTE]
> A client may display a media resource without passing the audio or video to the model. If your client forwards only images, try a storyboard or spectrogram. See [how to verify media delivery](docs/media-preview.md#验证客户端的媒体转发).

## Documentation

The following guides are in Simplified Chinese.

| Guide | Topics |
| --- | --- |
| [Media previews](docs/media-preview.md) | Timeline snapshots, source clips, FFmpeg setup, and client verification |
| [Batch operations](docs/batch-operations.md) | `execute_batch`, `start_batch`, object references, and undo behavior |
| [Track duplication](docs/track-duplication.md) | Duplication methods, API selection, and undo behavior |
| [Debug launcher](docs/debug-launcher.md) | Running from source, switching SDKs, offline checks, and troubleshooting |
| [Snapshot troubleshooting](docs/preview-snapshot-analysis.md) | Known cases where native VEGAS capture can hang |

## Contributing

The extension lives in [Cutie](Cutie/), with MCP tools grouped by feature in [Tools](Cutie/Tools/). Before making changes, read the [debug launcher guide](docs/debug-launcher.md) and look for relevant regression scenarios in [tests](tests/).

To [report an issue](https://github.com/wcz123694578/Cutie/issues), include your VEGAS version, MCP client, minimal steps to reproduce, and expected and actual results. In pull requests, list the host and SDK combinations you tested. Remove personal paths and private media details from logs before sharing them.

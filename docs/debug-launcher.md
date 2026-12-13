[Cutie](../README.md) / 开发指南

# 使用 Visual Studio 调试 Cutie

[Cutie.Launcher](../Cutie.Launcher/) 从 Visual Studio 启动一个新的 VEGAS 进程，加载本次生成的 Cutie，并让当前 VS 附加到该进程。它不会接管已经打开的 VEGAS，也不需要把插件复制到安装目录。

[首次调试](#首次调试) · [切换版本](#再次调试与切换版本) · [构建过程](#本机配置与构建过程) · [故障排查](#故障排查)

## 首次调试

| 环境 | 要求 |
| --- | --- |
| Visual Studio | 支持 `.slnx`，已安装“.NET 桌面开发”工作负载 |
| 目标框架 | .NET Framework 4.8.1 开发工具 |
| VEGAS Pro | 本机已安装宿主，编译 SDK 包含下表所列的两个程序集 |
| NuGet | 能够还原项目依赖 |

### 启动调试会话

1. 用 VS 打开 [Cutie.slnx](../Cutie.slnx)，右键 `Cutie.Launcher` → **设为启动项目**。建议使用 `Debug` 配置。
2. 在 **工具 → 选项 → 项目和解决方案 → 生成并运行** 中开启“运行时仅生成启动项目和依赖项”。启动器不依赖 Cutie，首次配置时即使插件尚未解析 VEGAS 引用，也能先打开选择窗口。
3. 按 **F5**，等待扫描完成。核对下面两个选项，首次调试建议选同一套安装。仅打开窗口不会启动 VEGAS。
4. 点击 **生成并启动 VEGAS**。启动器会保存配置和 VS 中打开的文档。日志依次显示生成结果、实际加载路径、启动程序和进程 ID。
5. 等到显示 **调试器已附加到 VEGAS（PID …）**，在新开的 VEGAS 中选择 **工具 → 扩展 → CutieCommand**。

| 选项 | 决定什么 | 扫描不到时手动选择 |
| --- | --- | --- |
| 调试版本 | 实际运行的 VEGAS 宿主 | 主程序文件，例如 `vegas180.exe` 或 `vegas2026.exe` |
| 编译 SDK | 编译插件时引用的 API | 同时包含 `ScriptPortal.Vegas.dll` 和 `ScriptPortal.MediaSoftware.Skins.dll` 的目录，不是 DLL 文件 |

> [!IMPORTANT]
> 切换调试版本不会自动切换已选 SDK。首次扫描时，启动器默认选择列表中的首个宿主和最旧的可用 SDK。启动前请分别核对两项。

### 验证插件和断点

在 [CutieCommand.cs](../Cutie/CustomCommands/CutieCommand.cs) 中给打开扩展时执行的代码设置断点，再从 VEGAS 菜单打开扩展。VS 同时显示启动器和 VEGAS 属于正常现象。检查调用栈或模块时，选择日志中 PID 对应的 **VEGAS** 进程。

调试器是在进程启动后才附加的，早期初始化代码可能已经执行。要继续验证 MCP，请按[快速开始](../README.md#快速开始)连接客户端，再检查[媒体转发](media-preview.md#验证客户端的媒体转发)。

## 再次调试与切换版本

1. 保存 VEGAS 工程，在 VS 中停止调试。若之前的 VEGAS 仍在运行并占用插件 DLL，手动退出该实例。
2. 再按 **F5**。启动器会回填上次保存的配置；按需要更换宿主、SDK 或两者。
3. 点击 **生成并启动 VEGAS**，核对日志中的目标路径和新 PID。使用新版 SDK 编译通过，不代表旧宿主能加载或执行新版 API。

扫描结束后可直接关闭选择窗口取消启动。扫描、生成或附加期间需等待操作完成。成功附加后，本次窗口不再允许重复启动；关闭窗口不会主动关闭 VEGAS，停止调试时进程由 VS 管理。

## 本机配置与构建过程

仓库根目录的 [Directory.Build.props](../Directory.Build.props) 按需导入以下两个文件。它们均由 Git 忽略，无需提交。

| 文件 | 来源与用途 |
| --- | --- |
| `Vegas.local.props` | 点击启动按钮并通过路径校验后写入 `VegasExecutable` 和 `VegasSdkDirectory` 的绝对路径。即使随后生成失败，下次仍会读到这次选择。 |
| `NuGet.props.user` | 可选的本机还原设置。仅在需要独立包缓存时手动创建，见下文。 |

若要重置版本选择，关闭启动器后移走 `Vegas.local.props`，再按 F5。VS 提示重新加载项目时接受即可。路径可以包含空格，但不能包含 `$`、`@`、`%`、分号或换行。

### 从生成到附加

1. [VisualStudioSession](../Cutie.Launcher/VisualStudioSession.cs) 通过父进程链和 COM 运行对象表定位启动它的 VS，核对解决方案目录，读取 Cutie 项目的活动配置与平台。无需额外安装 VS 扩展。
2. [DebugLaunch](../Cutie.Launcher/DebugLaunch.cs) 使用该 VS 自带的 MSBuild 在独立进程中还原并生成 [Cutie.csproj](../Cutie/Cutie.csproj)，将输出转发到启动器日志。生成失败时不会启动 VEGAS。
3. `VegasSdkDirectory` 作为 MSBuild 全局属性传给主项目和 [Cutie.Shared](../Cutie.Shared/Cutie.Shared.csproj)。共享项目的输出和中间目录都带有 `sdk-<路径哈希>`，不同 SDK 目录之间切换通常无需清理。该隔离针对路径，不区分同一路径下被替换的 DLL。
4. 启动器读取构建返回的 `TargetPath`，确认 `Cutie.dll` 存在后，将其**所在目录**通过 `-CMDMODULE:"<输出目录>"` 传给 VEGAS。无需写死输出路径，也不需要随插件分发 VEGAS 自带的 DLL。
5. VS 仅向新进程的 PID 附加 .NET Framework 调试器。若附加失败，保留 VEGAS 进程供手动附加。

### 只编译，不启动 VEGAS

在 Visual Studio 的 **Developer PowerShell** 中进入仓库根目录。已配置 `Vegas.local.props` 时直接运行第一条；临时改用其他 SDK 时改跑第二组，替换示例目录即可。命令行覆盖只对本次生成有效。

```powershell
MSBuild.exe .\Cutie\Cutie.csproj /restore /t:Build /p:Configuration=Debug

$sdk = 'C:\Program Files\VEGAS\VEGAS Pro 18.0'
MSBuild.exe .\Cutie\Cutie.csproj /restore /t:Build /p:Configuration=Debug "/p:VegasSdkDirectory=$sdk"
```

修改启动器后，可单独运行[启动器离线检查](../tests/Cutie.LauncherTests/)。这是控制台程序，不会启动 VEGAS，也不验证实际附加过程。

```powershell
MSBuild.exe .\tests\Cutie.LauncherTests\Cutie.LauncherTests.csproj /restore /p:Configuration=Release
if ($LASTEXITCODE -eq 0) {
    & .\tests\Cutie.LauncherTests\bin\Release\net481\Cutie.LauncherTests.exe
}
```

## GitHub Actions 打包

[Package Cutie](../.github/workflows/package.yml) 在 GitHub 托管的 `windows-2022` 上编译 Release，无需自托管 Runner 或本机在线。不启动 VEGAS，不创建 GitHub Release。

1. 准备获授权用于云端构建的 **VEGAS Pro 18** 私有 SDK ZIP。将同一套 18 版安装目录中的 `ScriptPortal.Vegas.dll` 和 `ScriptPortal.MediaSoftware.Skins.dll` 放在压缩包根目录。工作流要求前者的程序集主版本为 18；后者可以是 11。不要将 SDK 或下载链接提交到仓库。
2. 将 `vegas-sdk-18.zip` 放在私有仓库 `wcz123694578/cutie-sdk` 默认分支的根目录。工作流在解压前校验 SHA-256。更换 ZIP 时，对可信原始文件执行 `(Get-FileHash -LiteralPath .\vegas-sdk-18.zip -Algorithm SHA256).Hash`，同步更新工作流中的 `$expected`。
3. [创建细粒度令牌](https://github.com/settings/personal-access-tokens/new)，只选择 `cutie-sdk`，授予 **Contents → Read-only**。在 **Cutie** 的 **Settings → Secrets and variables → Actions → New repository secret** 中保存为 `CUTIE_SDK_TOKEN`，到期后更新。默认的 `GITHUB_TOKEN` 无权读取另一个私有仓库。无需配置下载地址或哈希变量。
4. 工作流进入默认分支后，在 **Actions → Package Cutie → Run workflow** 选择可信分支运行。推送 `v` 开头的标签（如 `v0.1.0`）也会触发打包；标签指向的提交必须包含工作流。普通分支推送和拉取请求不会触发。
5. 在运行摘要的 **Artifacts** 下载 `Cutie-<运行编号>-<尝试次数>`。将 ZIP 解压到用户文档下的 `VEGAS Application Extensions`，确认得到 `Cutie\Cutie.dll`。依赖由 Costura 嵌入，不包含 VEGAS SDK、调试符号或 FFmpeg。

## 故障排查

先看启动器日志中最后成功的步骤。**已经出现 VEGAS 的 PID 时，先检查该进程，不要反复启动。**

| 现象 | 处理方法 |
| --- | --- |
| F5 后先报缺少 VEGAS 引用，没有版本窗口 | 确认启动项目是 `Cutie.Launcher`，且仅生成启动项目及其依赖项，不要先生成整个解决方案。 |
| 找不到所属 VS 或当前解决方案 | 不要双击启动器 EXE。用打开当前解决方案的 VS 按 F5，确保 Cutie 项目已加载，VS 与启动器权限一致。 |
| 提示 VS 正在调试其他进程 | 停止当前 VS 中的其他调试会话，再按 F5。 |
| 版本列表为空或已保存路径失效 | 分别浏览选择主程序和 SDK 目录；确认两个 ScriptPortal DLL 都存在。 |
| DLL 被占用，生成无法写入 | 保存工程并退出占用该输出的 VEGAS。仅关闭 Cutie 面板不等于卸载插件。 |
| 生成成功但自动附加失败 | 在当前 VS 选择 **调试 → 附加到进程**，按日志 PID 定位 VEGAS，选择托管的 .NET Framework 代码类型后附加。 |
| 断点空心或未命中 | 在 **调试 → 窗口 → 模块** 中检查 VEGAS 加载的 `Cutie.dll` 路径是否与日志一致，确认符号已加载，再触发附加后的操作。 |
| 插件可用但 MCP 不通 | 核对 Cutie 服务是否在运行，客户端地址是否为 `http://127.0.0.1:57231/`。重启 VEGAS 后重新连接客户端。 |

### NuGet 缓存拒绝访问

如果还原日志明确指向默认包缓存中的 `FodyCommon.dll` 拒绝访问，可在仓库根目录创建 `NuGet.props.user`。若文件已存在，将属性合并到现有 `PropertyGroup`，不要覆盖其他本机设置。

```xml
<Project>
  <PropertyGroup>
    <RestorePackagesPath>$(LOCALAPPDATA)\Cutie\NuGetPackages</RestorePackagesPath>
  </PropertyGroup>
</Project>
```

重新生成以还原依赖。启动器和解决方案构建都会使用这个目录，不会修改全局 NuGet 配置。要恢复默认缓存，移除该属性并重新还原。

## 维护启动器界面

在 VS 中打开 WinForms 设计器编辑布局。窗体采用 96 DPI 基线及 DPI 自动缩放，[App.config](../Cutie.Launcher/App.config) 启用 `PerMonitorV2`。调整布局后，请检查不同缩放比例下的路径显示和按钮位置。

| 文件 | 职责 |
| --- | --- |
| [LauncherForm.cs](../Cutie.Launcher/LauncherForm.cs) | 扫描安装、处理用户操作、更新界面状态 |
| [LauncherForm.Designer.cs](../Cutie.Launcher/LauncherForm.Designer.cs) | 控件声明和 `InitializeComponent` |
| [LauncherForm.resx](../Cutie.Launcher/LauncherForm.resx) | 窗体资源 |

[返回项目首页](../README.md) · [媒体预览](media-preview.md) · [批量操作](batch-operations.md)

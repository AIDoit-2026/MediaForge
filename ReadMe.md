# MediaForge

当前版本 **[1.2.1](CHANGELOG.md)** · Windows x64

Windows 上的本地音视频批量转换工具。用中文选项配置 FFmpeg 命令，按文件名筛选素材，再把多个文件加入转换队列。窗口收进托盘后，仍能查看每个文件和整个队列的预计剩余时间。

[快速开始](#快速开始) · [批量转换](#批量转换) · [配置预设](#配置预设) · [版本历史](CHANGELOG.md) · [编译与测试](#编译与测试)

## 快速开始

**运行环境**为 Windows 10 1809（17763）及以上或 Windows 11，x64。自包含单文件版已带 .NET 和 Windows App SDK 运行时。转换需要另行准备同一套 [FFmpeg](https://ffmpeg.org/) 中的 `ffmpeg.exe` 和 `ffprobe.exe`。

1. 将 `MediaForge.exe` 放到一个可写目录，保留文件名。程序会在旁边创建 `config` 和 `Presents`。
2. 把两个工具放到程序同目录，或按下方结构存放，然后在「设置 → FFmpeg 目录」填写 `.\ffmpeg`。相对路径以程序所在目录为基准。
3. 在「转换」页拖入文件，选择预设和输出目录，点击「开始转换」。默认输出到源文件旁的 `output` 文件夹，例如 `片段_01_开场.converted.mp4`。

```text
MediaForge/
├── MediaForge.exe
└── ffmpeg/
    ├── ffmpeg.exe
    └── ffprobe.exe
```

程序优先检查设置中的目录，其次检查程序同目录。它不会从 `PATH` 搜索或自动下载 FFmpeg。

## 批量转换

点击「添加文件夹」，可按关键字、通配符或正则表达式筛选文件，也可包含子文件夹。以下示例在「过滤方式」中选择「正则表达式」，筛选以“片段_”和两位数字开头的 MP4 文件。

```regex
^片段_\d{2}.*\.mp4$
```

下图中，三个匹配的文件共用自定义的 H.265 + AAC 预设。前两个文件分别以 75% 和 120% 的音量并行转换，第三个文件保留原音量，等待空位。

![MediaForge 正在批量转换正则筛选出的三个 MP4 文件，显示总进度、单个文件进度、倍速和剩余时间](docs/screenshots/conversion.png)

- **输出位置**可选源文件同级的 `output` 文件夹、设置中的默认文件夹，或在转换页直接指定。
- **并行任务**可在设置中调整，范围为 1 至 4。任务越多，每个任务能分到的计算资源通常越少。
- **后台运行**时，最小化或点击窗口关闭按钮会将程序收进托盘。双击托盘图标或重新运行程序可恢复窗口。要完全退出，请使用「退出应用」。
- **托盘进度**显示总进度、队列估时和各文件的转换速度。例如 `42% 1.25× 剩余约 01:35` 表示每秒处理约 1.25 秒视频，该文件预计还需 1 分 35 秒。队列估时还计入等待文件的时长和可用并发数，数据不足时显示 `…`。整批结束后会收到结果汇总通知。

### 再次生成已完成的文件

1. 选择新的预设和输出目录。需要修改音量时，先选中对应的已完成文件，再调节音量。
2. 右键单击该文件，选择「再次生成」。任务会从原始文件重新转换，只更新这一行的进度，其他待转换文件不会一起启动。
3. 如果目标文件已存在，新文件会自动加上序号，例如 `片段_01_开场.converted (1).mp4`，保留上一次输出。

重新打开程序后仍可对已完成的任务执行此操作。请保留原始文件。再次生成时，即使设置中选择了覆盖或跳过同名文件，也会自动另存。

![右键点击已完成的文件，选择再次生成](docs/screenshots/regenerate.png)

## 配置预设

在「预设」页点击「新增预设」或「编辑命令」。带星号的项目为必选项，每组单选。选项会更新下方的命令，也可以直接编辑命令文本。点击「用作当前预设」或在转换页选择预设后，程序立即记住选择，无需先执行转换。

![编辑预设命令窗口，已选 MP4、H.265 压缩、去除音轨和保留原尺寸](docs/screenshots/presets.png)

### 调节音量

在「转换」页选择带音频编码的预设，点击「输出目录」右侧的「音量」。先选中文件再拖动滑块，可以单独调整一个文件，也可以按住 Ctrl 多选。未选中文件时，调节会应用到全部待转换文件、已完成文件的下次生成以及后续添加的文件。文件加入队列后，音量随任务固定。选中已完成的文件调节音量后，在右键菜单核对「再次生成」旁的百分比，再点击生成。完成后请试听状态栏显示的新文件，原有文件的音量不会改变。

音量范围为 0% 至 300%，步长为 1%。100% 保持原音量，0% 保留静音音轨。放大音量可能造成失真，建议先试听。选择「直接复制」音频或「去除音轨」时，程序隐藏音量控件，转换命令不添加 `-af volume`。

音量不再写入预设。旧预设中的音量参数会在加载时忽略，原文件保持不变，重新保存后会移除该参数。

### 示例：将 MP3 或 WAV 转为 OGG

在「转换」页选择「OGG 音频（Vorbis）」，添加 MP3 或 WAV 文件，点击「开始转换」。生成的 `.ogg` 文件只包含音频。默认使用 Vorbis 编码器的默认画质，也可在「编辑命令」中选择音频码率或切换为 Opus。转换 MP3 或 WAV 时请使用编码器，避免选择「直接复制」。

```text
ffmpeg -i {input} -vn -c:a libvorbis {output}
```

### 示例：保留原分辨率，压缩成无声 MP4

按图选择视频、音频和分辨率，向下滚动，将画质设为「小体积 26」，编码速度设为「中等」。对应的命令如下。

```text
ffmpeg -i {input} -c:v libx265 -crf 26 -preset medium -an {output}
```

| 参数 | 作用 |
| --- | --- |
| `{input}`、`{output}` | 固定占位符。程序为每项任务填入路径，含空格也无需自行加引号。 |
| `-c:v libx265` | 使用 x265 编码 H.265 视频。此示例没有缩放参数，保留原尺寸。 |
| `-crf 26` | 控制画质。同一编码器下，数值越低通常画质越高，文件也越大。 |
| `-preset medium` | 选择中等编码速度。 |
| `-an` | 移除音轨。 |

预设支持单输入、单输出及常用参数，例如 `-c:a`、`-vn`、`-b:v`、`-b:a`、`-vf scale=1920:1080`、`-r`、`-pix_fmt` 和 `-movflags +faststart`。码率可写成 `192k`。未指定编码器时，保留的流默认直接复制。预设不接受额外文件、管道或脚本。可用编码器取决于本机 FFmpeg 构建。

### 配置与迁移

| 位置 | 内容 |
| --- | --- |
| `config/settings.json` | 语言、主题、工具路径、输出目录和并发设置 |
| `config/selected-preset.json` | 上次选择的预设 ID，预设改名后仍可恢复 |
| `config/queue.json`、`config/logs/` | 任务队列和运行日志 |
| `Presents/` | 内置预设和自定义预设，迁移时请保留此目录名 |

新建或编辑保存的预设文件以 `.<输出格式>.ffmpeg` 结尾。首行是 `# 预设名称`，下一行是命令。外部编辑后点击「重新加载文件」。旧 JSON 预设仍可读取，编辑保存后会转换为命令文件。

## 编译与测试

项目使用 C#、.NET 10、WinUI 3 和 Windows App SDK。开发需要 .NET 10 SDK 和 WinUI 3 开发环境。构建自包含单文件版还需要 Visual Studio 的 C++ x64 工具及其可再发行文件。以下命令均在仓库根目录的 PowerShell 中执行。

### 发布自包含单文件版

```powershell
.\releaseSingleExe.ps1
```

生成 `output\MediaForge.exe`。发布前请退出该目录中正在运行的程序。此脚本不打包 FFmpeg 或 FFprobe。

### 调试与验证

```powershell
dotnet restore .\src\MediaForge.App\MediaForge.App.csproj -p:Platform=x64
dotnet build .\src\MediaForge.App\MediaForge.App.csproj -c Debug -p:Platform=x64
& .\src\MediaForge.App\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\MediaForge.exe
```

将本机测试用的两个 FFmpeg 工具放进仓库根目录的 `ffmpeg\`，然后执行以下命令进行还原、Release 构建、核心测试、集成测试和框架依赖版发布。

```powershell
.\eng\verify.ps1
```

仅发布框架依赖版可运行 `.\releaseExe.ps1`。请整体复制 `artifacts\publish\framework-dependent-win-x64\`，目标电脑需安装匹配的 x64 .NET 10 运行时和 Windows App Runtime 1.8。

## 项目资料

[版本历史](CHANGELOG.md) · [需求文档](docs/Requirement.md) · [设计文档](docs/Design.md) · [任务清单](docs/Tasks.md) · [兼容矩阵](docs/CompatibilityMatrix.md) · [测试媒体](docs/TestMedia.md)

项目最初使用 Grok 网页端生成英文需求草案，由 Codex 翻译并重构为中文需求、整理设计和任务清单，随后使用 Codex CLI（GPT-5.6 Sol）开发 WinUI 3 应用。

## 作者与许可

作者为 **ccimage**。Copyright © 2026 AIDoit。

[项目源码](https://github.com/AIDoit-2026/MediaForge) 按 [MIT + No Capture License（MITNC-1.1）](LICENSE) 提供，属于源码可用许可。详见[协议原文](https://github.com/the-shop/mitnc/blob/v1.1/LICENSE)。外置 FFmpeg 适用其自身的许可协议，详见[第三方软件说明](THIRD_PARTY_NOTICES.md)。

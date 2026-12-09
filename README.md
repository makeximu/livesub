# LiveSub

LiveSub 捕获 Windows 播放设备的声音，在悬浮窗显示双语字幕。Windows 实时字幕和 Whisper 模式在本机识别、翻译。选择「阿里云实时同传」后，所选播放设备的音频会发送到用户配置的阿里云百炼业务空间。

![LiveSub](docs/screenshot.png)

## 功能

- WASAPI 系统音频回环捕获，不需要虚拟声卡。
- 阿里云实时同传使用 `qwen3.8-livetranslate-flash-realtime`，自动识别输入语种，流式显示原文和中文，支持北京、新加坡地域。
- Windows 实时字幕识别（Windows 11 22H2+，需要英语/日语/韩语语言包）。
- 本地 Whisper 识别；`.en` 模型只支持英文，日语/韩语需要多语言模型。
- 本地 Qwen2.5 GGUF 翻译，支持英语、日语、韩语 → 简体中文。
- 译文流式显示，减少等待完整翻译的时间。
- 悬浮字幕可移动，背景透明度、字体透明度、字体大小分别可调。
- 系统原生字幕可独立显示/隐藏；隐藏时保持透明且不占用底部工作区。
- 模型管理支持 hf-mirror、Hugging Face、ModelScope 回退和断点续传。

## 下载

从 [Releases](https://github.com/Jwforever/livesub/releases) 下载：

- `LiveSub-<version>-win-x64.zip`：便携版。解压后运行 `LiveSub.exe`，不需要安装，也不需要管理员权限。
- `LiveSub-<version>-setup.exe`：中文安装向导，按用户安装（默认 `%LOCALAPPDATA%\Programs\LiveSub`），创建开始菜单快捷方式，可从“应用和功能”卸载。

本地模式所需的模型可在应用内下载，默认保存到 `%LOCALAPPDATA%\LiveSub\models`，大约需要 2 GB 磁盘空间。阿里云模式无需下载模型。

## 用耳机验证阿里云实时同传

1. 解压完整的 Windows x64 便携包，双击 `LiveSub.exe`。在「识别引擎」中选择「阿里云实时同传」。
2. 点击「百炼设置」，选择地域，填写该地域的业务空间 ID 和 API Key 并保存。密钥保存在当前用户的 Windows 凭据管理器，可在此窗口替换或清除。
3. 在 Windows 和 LiveSub 里选中同一副耳机，点击「开始字幕」，用浏览器连续播放两三句英文。观察悬浮窗上行的英文和下行的中文是否随同一句更新。
4. 暂停视频，等上一句结束后对麦克风说话，应无新字幕。继续播放，点击「停止字幕」，字幕应立即停止更新。用于 Zoom 时，将其「扬声器」设为刚验证的耳机。

## Windows SmartScreen / 安装提示

Release 产物没有代码签名。首次运行 setup 或解压后的 exe 时，Windows 可能提示“Windows 已保护你的电脑 / 未知发布者”。原因是文件来自 Internet 且没有签名，并不代表检测到病毒。

- 弹窗中选择“更多信息”→“仍要运行”。
- 或先解除文件锁定：

```powershell
Unblock-File .\LiveSub-<version>-setup.exe
Unblock-File .\LiveSub-<version>-win-x64.zip
# 已解压的便携版
Get-ChildItem .\LiveSub-<version> -Recurse | Unblock-File
```

彻底消除提示需要代码签名证书，并在构建时对 exe 和安装包签名。仅升级版本不会自动消除 SmartScreen 提示。

## 使用

1. 启动 LiveSub。
2. 选择识别引擎：
   - **Windows 实时字幕**：先在 Windows 实时字幕中安装并选择对应语言包；应用会校验系统字幕语言是否与“原文语言”一致。
   - **本地 Whisper**：英文选 `.en` 模型；日语/韩语选 `base` / `small` 等多语言模型。
3. 选择原文语言（英语、日语、韩语）。
4. 点击“开始翻译”，播放系统声音。
5. 用“显示原文/关闭原文”、两个透明度滑块和“字幕字体大小”调整悬浮字幕。
6. “显示系统字幕/隐藏系统字幕”控制系统原生字幕；隐藏时不会保留底部空条。

## 系统要求

- Windows 10 2004+ x64（本地 Whisper 路径）。
- Windows 11 22H2+ 才能使用 Windows 实时字幕。
- 建议 8 GB 以上内存；模型约需 2 GB 磁盘。
- 首次下载模型需要网络；国内优先使用 hf-mirror / ModelScope。

## 构建

```powershell
dotnet build src/LiveSub/LiveSub.csproj
dotnet run --project src/LiveSub/LiveSub.csproj
```

自包含发布（win-x64）：

```powershell
dotnet publish src/LiveSub/LiveSub.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=false -o publish
```

## 测试

文本断句/去重回归：

```powershell
dotnet run --project scripts/caption-tracker-tests/CaptionTrackerTests.csproj
```

悬浮窗回归需要 Windows 桌面环境，手动运行：

```powershell
powershell -ExecutionPolicy Bypass -File scripts/overlay-tests/run-tests.ps1
```

## 分支与发布

- `main`：只保留可发布代码，默认分支。
- `dev`：日常开发分支；先在 `dev` 提交并跑 CI，准备发布时再合并到 `main`。
- Release 只在 `main` 或 `v*` 标签上运行；从 `dev` 手动触发会被跳过。

发布步骤：

1. 在 `dev` 完成开发和测试，推送后等 CI 通过。
2. 合并 `dev` → `main`，再次确认 `main` 的 CI 通过。
3. Actions → Release → Run workflow，输入新版本（例如 `1.0.1`）；或推送 `v1.0.1` 标签。

工作流会运行文本回归、生成自包含便携 ZIP、生成按用户安装包，并创建对应的 GitHub Release。版本号从 **1.0.0** 开始。

## 隐私与许可

音频、识别和翻译均在本机完成；只有下载模型时会访问 hf-mirror、Hugging Face 或 ModelScope。第三方依赖（LLamaSharp、NAudio、Whisper.net）及模型（Qwen2.5、Whisper GGML）遵循各自的许可证。

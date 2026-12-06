
# 依赖与来源

| 组件 | 用途 | 默认取得方式 |
| --- | --- | --- |
| Windows x64、.NET Framework 4.8+ | 游戏桥与编译运行环境 | Doctor 读取本机版本。新版 Windows 通常已内置相应 Framework。[微软下载页](https://dotnet.microsoft.com/download/dotnet-framework/net48) |
| Visual C++ v14 x64 | 游戏脚本加载器及本机依赖 | 按需用 WinGet 补齐。[微软发布页](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist) |
| Python 3.10–3.12 x64 | 音频与命令路由 | 找到兼容的现有 Python 后复用，缺少时用 WinGet 安装 3.11。[Python 下载](https://www.python.org/downloads/windows/) |
| Git for Windows | 获取上游 iFruit 源码、应用补丁 | 缺少时用 WinGet 安装。[Git for Windows](https://git-scm.com/download/win) |
| GTA V 传承版单机 | 游戏本体 | 用户从官方启动器安装并登录自己的账号。Steam App 271590。 |
| Script Hook V + ASI Loader | 在单机加载 SHVDN | 按 GTA 的构建号检测。尝试作者 ZIP，失败时用手动下载的原包接续。[作者发布页](https://www.dev-c.com/gtav/scripthookv/) |
| ScriptHookVDotNet nightly.211 | 游戏内 C# API 与热重载 | 缺少时使用固定 GitHub 发布包并校验 SHA-256。[nightly.211](https://github.com/scripthookvdotnet/scripthookvdotnet-nightly/releases/tag/v3.7.0-nightly.211) |
| iFruit Jailbreak | 手机联系人、拨号、来电 | 从上游固定提交获取源文件，应用仓库中的等候音频就绪补丁后本机编译。[上游](https://github.com/sruckstar/iFruitJailbreak/tree/8cf72f486d6a39d39d80c32b5158031cd73c60a1) |
| Microsoft Roslyn 4.14.0 | 将 C# 编译为 Framework x64 产物 | 从 NuGet 自动下载并校验。[编译器包](https://www.nuget.org/packages/Microsoft.Net.Compilers.Toolset/4.14.0) |
| Codex 原生 CLI 与 ChatGPT 登录 | App Server、实时语音、动态游戏工具 | 优先探测现有原生可执行文件。协议不匹配时下载官方 0.173.0 包并验证 SHA-256。用户在自己的浏览器完成登录。[Codex CLI](https://developers.openai.com/codex/cli/) · [固定版本](https://github.com/openai/codex/releases/tag/rust-v0.173.0) |
| aiortc、PyAV、NumPy、sounddevice | WebRTC、编解码、麦克风与扬声器 | 从 requirements.txt 安装到本仓库的虚拟环境。[PyPI](https://pypi.org/) |

Codex 的 realtime v3、WebRTC 与动态工具属于可变的实验接口。安装器生成本机 CLI 的实际协议文件来探测能力。这个探测不等同于账号或地区已可使用实时会话。电话会用自己机器上的音频输入和输出，直连 OpenAI 的语音服务。Python 依赖不需要额外安装 OBS、FFmpeg、Whisper 模型或本地合成音。

## 可选

| 组件 | 什么时候用 |
| --- | --- |
| Simple Trainer 18.4 或使用相同 INI 格式的版本 | F3 本身、已安装车型和人物列表、F3 传送槽及启动默认值。电话的游戏后台动作由本项目实现，可以单独工作。[作者页](https://www.gta5-mods.com/scripts/simple-trainer-for-gtav) |
| OpenIV 和适配的 gameconfig/容量工具 | 安装车辆和赛道 DLC 时按各自作者说明准备。[OpenIV](https://openiv.com/) |
| BRZ 和 GR86 Add-On | 漂移反打辅助需要本机模型代码 subbrz22 或 toygr86。 |
| 毁灭博士人物 Add-On | 毁灭博士事件与首领战需要本机已安装 drdoom。 |
| 其他车辆、人物、赛道和头像 | 可按各发布者说明单独安装。手机联系人默认图标即可使用，桥会识别用户另行合法装入的 CODXICON。 |

第三方二进制和游戏资产按各自作者的条款取得。仓库只包含项目源文件、iFruit 适配差异、依赖清单和文档。

自动驾驶由本项目的 C# 游戏桥实现，无需额外安装 TeslaAutoPilot。可选车包只影响相应车型与玩法。

## 可选手机与中控模块

| 用途 | 来源 |
| --- | --- |
| 抖音官方网页与扫码 | [抖音](https://www.douyin.com/) |
| WebView2 运行时及编译 SDK | [微软运行时](https://developer.microsoft.com/microsoft-edge/webview2/) · [NuGet SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4370.26) |
| 使用 mods 目录挂载生成 DLC 和第三方车辆 | [OpenIV](https://openiv.com/) |
| 无线 CarPlay 接收器 | [PlayPort](https://github.com/youcci/playport) · [本仓库 Windows 补丁及 GPLv3](../extras/playport) |
| Model 3 车模 | [Navid Braj 的 24model3 v1.2](https://www.gta5-mods.com/vehicles/2024-tesla-model-3-add-on) |

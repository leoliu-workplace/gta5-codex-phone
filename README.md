
# GTA V 手机里的 Codex

给 **Windows x64 的 GTA V 传承版故事模式**装一个可拨打的 Codex 联系人。手机通话桥通过 Codex App Server 的实时语音会话收发音频，游戏桥在故事模式执行指令并返回回执。召车、改装、天气、NPC、保镖、自动驾驶、后台查问题后回拨都可以从同一通电话发起。

## 交给你的 Codex 安装

用桌面 Codex 或 CLI 打开这个仓库，把下面一句粘贴给它。

> 请读 AGENTS.md，先检测我电脑上的 GTA V 传承版和依赖，然后安装 GTA 手机 Codex。能自动补的请补齐。遇到登录、游戏还在运行或作者下载需要浏览器操作时再告诉我。装好后启动故事模式，确认游戏手机里出现 Codex 联系人。

自己操作也可以。打开仓库目录下的 PowerShell。

```powershell
.\bootstrap.ps1 -Mode Doctor
.\bootstrap.ps1 -Mode Install
.\bootstrap.ps1 -Mode Launch
```

- **Doctor** 查找 Steam 库、Epic 安装清单和 Rockstar 注册表中的传承版，报告 GTA 文件版本、Script Hook V、SHVDN、F3、Codex 实时接口、登录及 Python 环境。若连 Python 都缺，直接运行 Install。
- **Install** 按需用 WinGet 安装 Python、Git 和 Visual C++ x64 运行库，创建项目虚拟环境，从官方源获取可用的 Codex、SHVDN 和编译器，编译修补后的 iFruit、游戏桥和语音进程。安装会备份覆盖的文件并打印回滚路径。
- **Launch** 启动 Steam 版 App 271590 的故事模式并等游戏桥报到。Epic 和 Rockstar 版请在自己的官方启动器进入传承版故事模式。系统找不到游戏时，加 `-GameDir 'D:\Games\Grand Theft Auto V'`。
- 若 Script Hook V 作者站未把 ZIP 交给脚本，请按作者页下载匹配安装版本的 ZIP，再运行 `.\bootstrap.ps1 -Mode Install -ScriptHookZip 'D:\Downloads\ScriptHookV.zip'`。已装且版本匹配时跳过这步。
- 如果提示未登录，运行安装器打印的 Codex 登录命令，在浏览器完成 ChatGPT 登录。协议检查和登录成功只是预检，真正的实时语音还取决于账户可用性和网络。
- Windows PowerShell 需要按照本机执行策略运行脚本。已有 Python 的用户可用 `py -3.11 setup_gta.py doctor`、`install`、`launch`，对应路径参数拼写为 `--game-dir`、`--script-hook-zip` 和 `--codex`。

项目验证基准是 **GTA V Legacy 1.0.3889.0、SHVDN 3.7.0.211、Codex CLI 0.173.0 的协议**。请在 GTA 大更新后重新核对 Script Hook V 与 iFruit 全局索引。Enhanced 使用不同的游戏桥和索引，此版本仅支持 Legacy。

## 第一次打电话

进入故事模式自由活动，按 **↑ → 联系人 → Codex → 拨号**。等接通后说「现在游戏里几点？」再说「把时间调到晚上八点」。确认收到游戏回执后，可以试连续口令。

> 给我一台白色 Comet，车牌 ABC 1234，整车无敌，引擎和避震装到当前车型的最高级，直接坐进去。然后把时间调到晚上七点，天气调晴。

想测试回拨，在故事模式里说「后台帮我查这个 Mod 的出处，找到后打给我」，听到任务编号后挂断。结果完成时保持故事模式自由活动，游戏手机会有来电。

## 功能和维护

- [开口就能用的口令与连续操作](docs/PLAYBOOK.md)
- [116 个后台动作与参数](docs/ACTIONS.md)
- [F3 对照和可选 Mod](docs/F3.md)
- [游戏内安装手册和下载请求交接](MOD-INSTALL.md)
- [依赖下载来源、基础和可选组件](docs/DEPENDENCIES.md)
- [检查与回滚](docs/VERIFY.md)

这个项目会把通话音频送到 Codex 语音服务。使用你自己的 Codex 登录。语音线程为临时会话，通过本机文件队列执行游戏指令，麦克风只在通话连接流程中使用。游戏电话的后台研究会记录请求与结果在本机。发布时请提交 Git 追踪的源文件，`.local`、`runtime`、安装备份、个人配置、游戏文件和第三方车包均为本地资料。

发布包包含项目源码和安装流程。第三方依赖通过各自作者或官方来源下载。

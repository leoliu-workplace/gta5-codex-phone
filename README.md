# GTA V Codex Phone 和 Model 3 车机

给 Windows 上的 **GTA V 传承版故事模式**扩展游戏手机和车机。可以打电话让 Codex 操作游戏、在 iFruit 刷抖音、用 iPhone 连 CarPlay，或在 Model 3 车机上看导航、选车位和唤醒语音助手。

| 模块 | 安装后能做什么 | 配置和验收 |
| --- | --- | --- |
| 手机 Codex | iFruit 联系人拨号、查游戏键位和攻略、召车改装、调时间天气、连续执行，后台任务完成后回拨 | [手机 Codex](docs/PHONE-CODEX.md) |
| 手机抖音 | 从 iFruit 主页直接到推荐流，原生手机屏内显示，保持视频比例、播放声音、上下切换 | [抖音扫码与播放](docs/DOUYIN.md) |
| iPhone CarPlay | 同一个 Windows 接收器供手机 App 和 Model 3 中控使用，首次配对后保留本机状态 | [PlayPort 构建与 iPhone 配对](docs/CARPLAY.md) |
| Model 3 车机 | 原车中控材质、实时车流和路线、夜间视图、FSD 风格辅助驾驶、推荐车位、倒车入库和侧方泊车、座位视角和车机语音 | [车模、车机和快捷键](docs/MODEL3.md) |

## 交给 Codex、Claude 或豆包安装

打开解压后的项目目录，将下面这段发给有本机终端权限的助手。网页版聊天只能提供指导。

> 请先读 AGENTS.md 和 README.md。在 Windows 上检测我的 GTA V 传承版目录和依赖，再装手机 Codex、抖音、CarPlay 和 Model 3 车机。按各模块的文档自动准备可自动安装的依赖。需要我登录、出示 iPhone、在游戏里测试或从作者页取得车模时，告诉我当前要做的那一步。安装后进故事模式逐项验证，告诉我哪些通过、哪些仍需我操作。

Claude Code 自动入口是 [CLAUDE.md](CLAUDE.md)。其他助手也可直接读取 [AGENTS.md](AGENTS.md)。游戏电话和车机实际使用 **Codex CLI 的实时语音服务**，用 Claude 或豆包安装时也需要用户自己的 Codex 登录。

## 换电脑后继续开发

1. 在新电脑拉取本仓库的 `main`，用 Codex 打开仓库目录。运行 `.\bootstrap.ps1 -Mode Doctor -Extras Douyin,CarPlay,Model3`，重新检测 GTA V 传承版、工具链和选装模块。Codex 和抖音在新电脑上重新登录，iPhone 在新接收器上重新配对。
2. 下载 [CarPlay-identity.zip](CarPlay-identity.zip)，并从旧电脑单独带来解压密码。先按文档准备好新电脑的 PlayPort 接收器，再用支持 AES 加密 ZIP 的解压工具打开压缩包，在工具的密码提示中输入密码。 [PlayPort 构建步骤](docs/CARPLAY.md#准备-windows-接收器) Password: 5jkrPu41ridBSVV7AR2UeFH9nh2Rr-Mzo_SelyQ2frkO-c869x5ZWLm2ZH_GXslG
3. 将 `identity.pk8` 和 `certificate.p7b` 直接解压到 **PlayPort 接收器根目录下的 `identity/offline-mfi/`**。按本项目文档的目录安装时，两份文件应与下面的路径完全一致。

   ```text
   .local/playport/identity/offline-mfi/identity.pk8
   .local/playport/identity/offline-mfi/certificate.p7b
   ```

4. 在项目根目录运行下列命令。接收器装在别处时，把 `$receiver` 改成实际路径。先按文档完成蓝牙和 Wi-Fi 配置，再执行启动命令。iPhone 确认配对后，在 GTA V 传承版故事模式打开 iFruit → CarPlay，检查画面和声音。 [iPhone 首次连接](docs/CARPLAY.md#第一次连接)

   ```powershell
   $receiver = Join-Path $PWD '.local\playport'
   .\bootstrap.ps1 -Mode Install -Extras CarPlay -PlayPortRoot $receiver
   & (Join-Path $receiver 'windows\start-playport.ps1')
   ```

可直接发给新电脑上的 Codex

> 先读 AGENTS.md 和 README 的「换电脑后继续开发」。检测 GTA V 传承版和依赖，按文档准备 PlayPort。检查 `identity.pk8` 与 `certificate.p7b` 都在实际接收器的 `identity/offline-mfi/` 下，运行安装和启动命令。配对完成后在故事模式验证 CarPlay，再继续开发。解压后的配件凭据和密码保存在本机。

## 自己安装

在解压后的项目目录打开 PowerShell。先选要用的模块。只安装原来的手机 Codex 时省略 `-Extras`。

```powershell
.\bootstrap.ps1 -Mode Doctor -Extras Douyin,CarPlay,Model3
.\bootstrap.ps1 -Mode Install -Extras Douyin,CarPlay,Model3
```

1. **检查及安装。** Doctor 找 Steam、Epic 和 Rockstar 安装，只读报告路径、游戏版本、依赖和已配置的模块。Windows 缺 Python 时可直接用 Install。多个副本时加 `-GameDir 'D:\Games\Grand Theft Auto V'`。
2. **挂载手机纹理。** 抖音与手机 CarPlay 需要把安装器生成的 `codexmedia` 放进 Legacy 的 DLC 清单，只有首次安装需要用 OpenIV 确认。老用户的 `codexphone` 已含纹理时沿用原有挂载。[OpenIV 步骤](docs/DOUYIN.md#挂载游戏手机纹理)
3. **登录及配对。** 按 [手机 Codex](docs/PHONE-CODEX.md) 完成 Codex 登录，按 [手机抖音](docs/DOUYIN.md) 在同一 WebView2 配置扫码。按 [CarPlay](docs/CARPLAY.md) 准备接收器和已获授权的配件身份，再运行带 `-PlayPortRoot` 的 Install。
4. **安装车模。** 按 [Model 3](docs/MODEL3.md) 从作者页取得 `24model3` 并挂载，进游戏后坐进这台车。
5. **启动及验收。** Steam 运行 `.\bootstrap.ps1 -Mode Launch`。Epic、Rockstar 通过各自官方启动器进入 Legacy 故事模式。第一次拨 Codex 问「现在游戏里几点？」再试召车、播放和泊车。[检查与回滚](docs/VERIFY.md)

可以分次选装模块。再次运行 Install 时，安装器会保留此前已启用的模块和接收器、渲染器路径。已安装的本机车模、手机图标和账号状态可继续使用。首次安装请在 Doctor 中分别确认 DLC 文件与清单登记。

可选模块碰到游戏版本不符时会停止安装。原生画面验证基准为 **GTA V Legacy 1.0.3889.0、SHVDN 3.7.0.211**。Codex CLI 使用 App Server v3、WebRTC 和动态工具。整包限单机故事模式。

## 安装内容与外部依赖

- 安装器会编译脚本，按需准备 Python、Git、VC++ 与 WebView2，并下载匹配的依赖、生成手机专用纹理 DLC 和备份记录。[依赖来源](docs/DEPENDENCIES.md)
- Model 3 车模从作者页安装，真实 CarPlay 需要用户自己的 iPhone 和合法可用的配件身份。独立高空场景渲染器需要用户已有的兼容构建。基础版车机使用游戏实时数据绘制路线和车辆，`Ctrl+F10` 仍可切换游戏原生高空镜头。[Model 3 画面与选装项](docs/MODEL3.md)
- 新用户在本机完成账号登录和手机配对。GTA 安装备份、登录态、网络密码、个人设备、车模包和 GTA 原资源均留在各自机器。

[口令与连续操作](docs/PLAYBOOK.md) · [后台动作对照](docs/ACTIONS.md) · [F3 与可选 Mod](docs/F3.md) · [Mod 安装手册](MOD-INSTALL.md) · [下载源码 ZIP](https://github.com/leoliu-workplace/gta5-codex-phone/archive/refs/heads/main.zip)

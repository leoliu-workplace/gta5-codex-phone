# 给本机安装助手的入口

本文件给 Codex、Claude Code、豆包或其他可操作本机的代理阅读。通话的提示词在 GAME-VOICE.md。首次安装按下列顺序完成。

## 检测和安装

1. 打开 README.md，按用户选择的模块阅读对应文档。用 Windows PowerShell 运行 `.\bootstrap.ps1 -Mode Doctor`。安装全部加 `-Extras Douyin,CarPlay,Model3`。安装器识别已购买的 Legacy 游戏。多路径以用户指定的 GTA5.exe 为准。Enhanced 不是 Legacy。
2. 若系统只缺 Python、Git、VC++ 或 WebView2，可按流程运行 Install 自动补齐。准备版本吻合的 Script Hook V、SHVDN 和 iFruit。若作者页不能自动提供 ZIP，用匹配版本的正版作者下载并传 `-ScriptHookZip`。游戏正在运行时可以先执行 BuildOnly，实际写游戏目录前请让用户保存并正常退出。
3. 保留原版存档和已有 Mod。若启用抖音或 CarPlay，按 docs/DOUYIN.md 检查并在 OpenIV 的 mods 目录中挂载纹理。Model 3 从 docs/MODEL3.md 指向的作者页获取 `24model3`，只在 mods 的 DLC 清单加一项。避免重写已有 dlclist、gameconfig 或覆盖其他电话插件。
4. 抖音按照 docs/DOUYIN.md 运行登录窗口，由用户扫码。CarPlay 按 docs/CARPLAY.md 准备独立接收器、合法的配件身份、蓝牙和 Wi-Fi 配对。账号密码、二维码、Wi-Fi 密钥、身份材料或浏览器令牌应由用户留在本机。CLI 登录由用户通过 Codex 的官方浏览器流程完成。
5. 安装后打印备份路径。用 Launch 启动 Steam Legacy，Epic 或 Rockstar 由相应启动器打开。启动后确认游戏桥心跳、电话联系人和选装功能。若配置换了目录，重新运行对应安装命令。

## 实际验收

| 功能 | 现场检查 |
| --- | --- |
| 电话 | 拨号问时间，获得回执。再用一句话召车、改色、改车牌、坐上驾驶位后调天气，按实际结果报告。 |
| 抖音 | 从 iFruit 主屏进入推荐流，检查原比例、声音以及上下两次切换。 |
| CarPlay | iPhone 确认配对，依次验证 iFruit 与 Model 3 中控的画面、操作和音频。关闭再打开验证是否能复用会话。 |
| Model 3 | 坐进 `24model3`，确认实车屏幕动态更新，试座位视角、导航和低速泊车。用已设置标点验证车机唤醒和挂断。 |

编译、运行日志和用户看到的实际画面分开记录。BuildOnly 不等于游戏验收，检测到配对配置也不等于 iPhone 已连接。参见 docs/VERIFY.md。当前游戏退出后才能安装或回滚 DLC 和 ASI。已在本机部署的 SHVDN DLL 热重载见 docs/VERIFY.md。

## 后续使用

- `trainer-actions.json` 和 docs/ACTIONS.md 列出实际支持的后台动作。游戏里的 F3 是可选 Simple Trainer。
- MOD-INSTALL.md 是非打包 Mod 的本机安装手册。安装请求先进入本机待办，由用户授权后操作对应文件。
- 账号和本机安装结果不能提交。发布只用 Git 追踪的源码与文档，链接第三方作者的资源。CarPlay 的 Windows 补丁保留 GPLv3 声明。

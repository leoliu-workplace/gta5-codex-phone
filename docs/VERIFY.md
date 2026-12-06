
# 安装检查与回滚

## v0.1.0 实机验收

从发布 ZIP 解压到一个新目录，自动检测到 Steam 传承版 1.0.3889.0，创建 Python 虚拟环境并取得编译依赖。另用缺少加载器的隔离目录验证 Script Hook V 和 SHVDN 可自动下载与编译。实机通过启动器进入故事模式，iFruit 注册了 Codex。

- 从游戏手机拨出，连接实时语音，收到原版 Comet 的召车回执，并在驾驶座读回车辆。
- 同一通电话继续改车牌、车辆无敌、游戏时间和天气。第一次复合口令漏了车色，随后补充车型与改装提示，并加入扬声器回声屏蔽。
- 用修正后的语音程序重新拨号，玩家用一句话完成白色原版 Sultan、TEST123 车牌、车辆无敌、引擎与避震各第 4/4 档、直接上车，再调到 14:00 和晴天。结果由游戏内状态和回执确认。

验证基准是一台 Windows x64 上的 Steam Legacy；其他发行商的传承版、所有可选 Mod 和全部 116 项动作需按各自场景验证。

## 分段验证

1. **检测**运行 bootstrap Doctor，核对选中的 GTA5.exe 确实是 Legacy，确认 ASI、SHVDN 和原生 Codex。该步骤不会写 GTA 安装目录。
2. **编译**可运行 `.\bootstrap.ps1 -Mode Install -BuildOnly`，在 `.local/build-test` 得到本机产物，不改 GTA。正常安装备份同名文件，并写游戏目录的 scripts/GtaCodexBridge.home 指向仓库。
3. **游戏加载**进入故事模式，看 GTA 根目录的 ScriptHookVDotNet.log 是否出现 Started script GtaCodexBridge。运行 `.\.venv\Scripts\python.exe control.py status`，或检查 `runtime/state.json` 中的 phone、phone_error、trainer_api。要取当前会话的回执，不能靠历史日志判断。
4. **通话**拨号并试 [30 秒验收口令](PLAYBOOK.md#30-秒验收)。通话期间核对实际车辆和按顺序产生的动作回执。最后挂断，确认麦克风停止。
5. **连续命令**在安全空地一次说「给我一台白色 Comet，车牌 ABC 1234，整车无敌、引擎和避震改满，我直接上车」。读 `vehicle_info` 的确认。遇到车辆模型不支持相应槽位，回执会报告。
6. **回拨**说「挂断后查一个问题，找到打给我」。待安装桥的电话来电出现，再接听。后台任务可看 `runtime/repair-jobs` 与 `runtime/callbacks`。
7. **热重载**用 `script_reload` 与 `script_reload_status` 验证一次。F9 是部分机器的配置，SHVDN 的实际控制台键位查本机 INI。

使用项目虚拟环境运行 `.\.venv\Scripts\python.exe verify.py voice` 可用合成静音实测 App Server 的 WebRTC 连接，无需打开游戏或麦克风。游戏已经就绪时可运行 `.\.venv\Scripts\python.exe verify.py ring` 发一通测试来电。

## 常见问题

- 找不到 GTA。Steam 里选择浏览本地文件，向安装器传 -GameDir；需要选含 GTA5.exe 的 Legacy 根目录。
- 没有 Codex 联系人。先进入故事模式自由活动，核对 ScriptHookVDotNet.log、runtime/state.json 的 phone_error，并检查 iFruit 是否支持运行中的游戏版本。避免两份处理同一电话的 iFruit 脚本同时加载。
- 显示 Codex voice could not connect。先核对 paths.json 中的原生 CLI 是否还在，再检查登录、运行 `doctor`，查看 `runtime/voice-events.log`。包不自动安装其他语音后端。WebRTC 或账户功能受限时，CLI 的确定型后台操作可以独立用来验证游戏桥。
- 显示 Codex voice ended 或无声。检查麦克风静音、Windows 默认输入输出和会话日志。用项目 Python 运行 `-m sounddevice` 查看设备名称，再设定 `voice-settings.json` 的 input_device 子串。每次拨号重新加载该配置。
- 使用扬声器时，默认在 Codex 播放回复期间短暂屏蔽麦克风音频，以减少回声被当作新命令。戴耳机、需要随时插话时，可将 `voice-settings.json` 的 `mute_mic_during_reply` 改为 `false`，下次拨号生效。
- F3 车型列表空。先在故事模式运行一次 Simple Trainer，让它生成当前用户的 Legacy 配置，再查车型。车辆本身还需实际安装。使用后端动作时无需打开 F3。
- 确认已安装但游戏不稳定。对照 ScriptHookV.log、ScriptHookVDotNet.log 和 ASI loader 日志定位，检查安装前后的版本和文件，按备份回滚。

## 回滚

保存并退出 GTA 后运行下面命令，替换为当次安装打印的目录。

```powershell
py -3.11 setup_gta.py rollback '.local\install-实际目录'
```

回滚会校验每个被安装文件的当前哈希。如果你随后更新了任何一个，脚本会停下并给出需要人工处理的文件。仓库内虚拟环境、依赖缓存和日志保留，可自行清理。已安装的其他车包、赛道和玩家存档不在本工具管理范围内。

## 手机视频、车机与独立场景

- 用 `.\bootstrap.ps1 -Mode Doctor -Extras Douyin,CarPlay,Model3` 检查手机纹理和车模 DLC、抖音 WebView2 配置、PlayPort 8080、独立渲染器路径和预热。在能读取的 OpenIV 清单中，Doctor 会分别核对文件存在与 DLC 已登记。对某些加密或不同布局的 RPF，仍需在 OpenIV 里直接核对清单。
- `.\bootstrap.ps1 -Mode Install -Extras Douyin,CarPlay,Model3 -BuildOnly` 编译手机媒体 DLL 和 WebView2 宿主，生成用于新安装的手机纹理包。需要验证安装与回滚时，使用复制出的 Legacy 测试目录，避免覆盖用户的车包和配置。
- `Prepare-PlayPort.ps1 -RunTests` 从固定上游版本重建 Windows 蓝牙辅助组件、网页和接收器，并执行网页与 JVM 测试。这个检查可以在没有 iPhone 的情况下完成。
- 实机验收包括用自己的抖音账号扫码，检查播放、声音和上下切换；用获授权的 iPhone 配对后检查两个 CarPlay 入口；在 `24model3` 中检查夜间导航、推荐泊位、倒车和侧方。将编译通过和实机通过分别记录。
- 手机纹理和车辆 DLC 需要在启动前修改 `dlclist.xml`，这一步由 OpenIV 完成。若回滚，移除本次在 OpenIV 添加的对应条目。Windows 接收器和它的本地配对记录独立保留。

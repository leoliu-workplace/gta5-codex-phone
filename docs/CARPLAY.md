# iPhone CarPlay

同一个 Windows PlayPort 接收器可以给 iFruit 里的 CarPlay 和 `24model3` 中控提供画面、音频和输入。接收器保留本机配对记录，关闭游戏里的屏幕时接收器继续运行。配对和接收的可用性取决于 iPhone、无线网络和配件认证。

## 准备 Windows 接收器

1. 需要兼容无线 CarPlay 的 iPhone、PC 蓝牙和 WPA2-Personal Wi-Fi。先用 [Node.js LTS](https://nodejs.org/)（验证为 24）和 [Eclipse Temurin JDK 25](https://adoptium.net/temurin/releases/?version=25) 准备构建工具，确认终端能找到 Git 和 npm。
2. 在项目目录运行以下命令。构建脚本锁定 [PlayPort](https://github.com/youcci/playport) 的源码版本，应用本项目的 Windows 补丁，并构建蓝牙辅助进程、网页和本机接收器。

```powershell
$receiver = Join-Path $PWD '.local\playport'
.\extras\playport\Prepare-PlayPort.ps1 -Destination $receiver -JavaHome 'C:\Path\To\jdk-25'
.\bootstrap.ps1 -Mode Install -Extras Douyin,CarPlay,Model3 -PlayPortRoot $receiver
```

只装手机 CarPlay，把 `-Extras` 改为 `CarPlay`。若已经有兼容的 PlayPort Windows 构建，可以直接指定它。查看 [手机纹理](DOUYIN.md#挂载游戏手机纹理)，手机端需要在 Legacy 的 DLC 列表挂载生成的纹理。

3. 接收器需要你获授权使用的 **CarPlay 配件身份**。按 [PlayPort 的身份目录格式](https://github.com/youcci/playport/blob/9a0882dd0ffe48e467b59d58b12d81391df55ade/identity/README.md) 把所需文件放在接收器 `identity\offline-mfi\`。没有符合条件的配件身份时，可以先使用项目的其他模块。准备脚本会构建接收器，物理配对由 iPhone 和配件完成。

## 第一次连接

1. 在 Windows「蓝牙和设备」用蓝牙添加 iPhone。PC 和 iPhone 都连接同一个可信 Wi-Fi，关闭路由器的访客设备隔离。
2. 从 Windows「设备管理器 → 蓝牙 → 对应 iPhone → 属性 → 详细信息 → 设备实例路径」找 `BTHENUM\DEV_…` 后的 12 位地址，分成 6 对、加冒号。用 `Get-NetAdapter` 找 Wi-Fi 网卡的 **Name**，并确认 Wi-Fi 名称。只在本机窗口填写。

```powershell
& (Join-Path $receiver 'windows\Pair-PlayPort.ps1') -PhoneBluetoothAddress 'AA:BB:CC:DD:EE:FF' -WifiSsid '你的 Wi-Fi 名称' -WifiInterface 'Wi-Fi'
```

脚本会在 Windows 终端用安全输入收集 Wi-Fi 密码，该密码用当前用户的 Windows DPAPI 保护。无特殊情况 Wi-Fi 信道用自动值。

3. 首次建议在终端执行 `& (Join-Path $receiver 'windows\start-playport.ps1')`，保留终端方便定位错误。解锁 iPhone，在「设置 → 通用 → CarPlay 车载」选择 PlayPort，并确认连接弹窗。若该构建要求 PIN，按上游默认 `3939`。
4. 先看手机是否显示所选 CarPlay 设备，再打开 GTA 的 iFruit → CarPlay。Model 3 上用 `Ctrl+F7` 打开中控的 CarPlay。首次进入等待接收器启动和 iPhone 确认。

## 操作和再次连接

| 位置 | 控制 |
| --- | --- |
| iFruit | 方向键移动，Enter 确认，`[` CarPlay 返回，`]` CarPlay 主页，Backspace 退出 iFruit 的 CarPlay |
| Model 3 中控 | 停车时用 `Ctrl+方向键`、`Ctrl+Enter`、`Ctrl+Backspace`、`Ctrl+Home`。用 `Ctrl+F8` 切回驾驶页 |

首次配对后保留接收器所在目录、`local-state` 与配件身份。下次打开 App 会复用运行中的接收器，接收器已关时会尝试启动。更换电脑、清理状态或 iPhone 忘记设备后需要重新配对。iFruit 和中控共用同一个接收器的会话比例，若同时打开可能看到留边。手机使用抖音时仍可单独使用已打开的车机。

## 排查

- 等待页面一直显示。先在终端运行接收器检查 JDK、身份、蓝牙和局域网。确认 iPhone Wi-Fi 在同一网络，必要时重连 Wi-Fi 后再打开投屏。
- Windows 防火墙提示时，只对可信的专用网络允许 JDK 接收本地连接。HTTP 查看器使用本机 8080，投屏服务和 Bonjour 在局域网用到 7000、5353 和 IPv6。保留现有防火墙规则。
- 查询本机状态用 `Invoke-RestMethod http://localhost:8080/api/status`。`local-state\browser-url.txt` 内的查看器地址只用于本机，包含私密访问令牌。
- 查看器日志在 `%LOCALAPPDATA%\GtaCarPlayPhone\viewer.log`。移动网络、网卡或配件身份以后，重新打开接收器。分享日志前去除手机地址、用户名、私有路径和令牌。

# 2024 Model 3 车机

对应 Navid Braj 的 **2024 Tesla Model 3 [Add-on] v1.2**，召唤名 `24model3`。原车中控材质使用该包的特定网格和纹理槽，其他同名或 Enhanced 移植版可能对不上。

## 安装车辆和车机

1. 从 [车模作者发布页](https://www.gta5-mods.com/vehicles/2024-tesla-model-3-add-on) 下载，解压并找到 `24model3\dlc.rpf`。仓库安装器会检查车辆文件是否存在。
2. 用 [OpenIV](https://openiv.com/) 把整个 `24model3` 目录放到 GTA `mods\update\x64\dlcpacks\`。在 `mods\update\update.rpf\common\data\dlclist.xml` 的 `<Paths>` 内添加 `<Item>dlcpacks:/24model3/</Item>`，保留其他条目。
3. 游戏退出时运行 `.\bootstrap.ps1 -Mode Install -Extras Model3`。需要手机抖音或车机 CarPlay 时同时选择相应模块。车机 CarPlay 和手机 CarPlay 共用 [同一个接收器设置](CARPLAY.md)。
4. 正常重启 Legacy 故事模式。在电话中说「召唤模型 24model3，让我坐进驾驶位」或用已有生成菜单。坐进车后自动显示驾驶页。

也可以让安装器写入已下载并解压的车包，用 `.\bootstrap.ps1 -Mode Install -VehicleDlc 'D:\Downloads\24model3\dlc.rpf'`。这样会同时启用 Model 3 车机，并把覆盖的车包纳入回滚。随后按第 2 步在 OpenIV 登记。

从 GTA 游戏数据获取行驶方向、路线、附近车流和车灯状态，实时绘制到原车中控。白天和夜晚采用不同显示。游戏中的 FSD 风格辅助驾驶和泊车为单机模拟。

## 快捷键

| 操作 | 快捷键 |
| --- | --- |
| 切换独立高空场景（需兼容渲染器） | `Ctrl+F6` |
| 中控 CarPlay / 驾驶页 | `Ctrl+F7` / `Ctrl+F8` |
| 游戏原生高空视角 | `Ctrl+F10` |
| 泊车和候选车位 | `Ctrl+F11` |
| 从当前座位看中控，按一次再返回 | `Ctrl+F12` |
| 副驾、左后座、右后座切换 | `Ctrl+Shift+J` |
| 驾驶辅助启动 / 交还 | 先在地图设标点，驾驶页按 `Ctrl+Space` |
| 驾驶页选择地图目标 | 停车，`Ctrl+Enter` 打开选点，`Ctrl+方向键` 移动，`Ctrl+Enter` 确认 |
| 高空视角缩放 | `Ctrl+↑` / `Ctrl+↓` |

驾驶位切到乘客席前先停车。若已由 NPC 驾驶，乘客之间可换座。自动泊车期间等泊车结束再切座。坐副驾或后排按 `Ctrl+F12` 可从当前座位看中控。

## 泊车

1. 在停车位或路边低速按 `Ctrl+F11`，优先在空地或车少的位置试一次。
2. 用 `Ctrl+Tab` 在正向入库、倒车入库和侧方泊车间切换。用 `Ctrl+←/→` 选有效候选位，`Ctrl+Enter` 确认。未进入选位时第一次按确认进入选位，下一次才开始泊车。
3. 用 `Ctrl+Space` 切换手动选位，`Ctrl+方向键` 移动方框，`Ctrl+Page Up/Down` 微调角度。车辆开始泊入后可用 `Ctrl+Backspace` 或 `Ctrl+F11` 取消并取回控制。

## 语音

选装 Model3 后，进入对应车辆且 GTA 在前台时才启用本机唤醒检测。可以一次说「Hey Grok，带我去地图标记点」，说「再见」结束。也可以先问「Hey Grok，现在几点？」。车机使用与手机拨号相同的 Codex 实时语音通道。坐在车内时看屏幕底部的语音状态。

若想关车机唤醒，在游戏目录 `scripts` 下创建空文件 `GtaModel3Voice.disabled`，再重启或重载脚本。移除这个文件并重新加载可恢复。手机拨号仍可独立使用。麦克风配置同 [手机语音](PHONE-CODEX.md)。

## 原生高空镜头和独立渲染

基础包支持中控的实时遥测与泊车绘制。按 `Ctrl+F10` 时，游戏主画面切换到原生高空镜头。若本机 FFmpeg 在 PATH 且支持 gdigrab，可在兼容的窗口模式下取该视角的画面做中控预览。

要在保持主画面正常驾驶时，把单独渲染的高空地图持续送进车机，需要兼容 [Model3SceneProtocol.cs](../extras/game/Model3SceneProtocol.cs) 的本机渲染器。原试验构建基于 [CodeWalker](https://github.com/dexyfex/CodeWalker/blob/master/Readme_Src.txt) 的教育用途源码，公开包保留接口和车机逻辑。已有兼容本机构建可用 Install 时的 `-Renderer 'D:\Path\To\renderer.exe'` 指定，游戏进入故事模式后开始预热。渲染器缺失时车机会继续用实时遥测绘制。

已经配好独立渲染器，并希望它在 GTA 进程启动时就预热，可以在 x64 Visual Studio 开发人员终端从 [Model3Startup.cpp](../extras/renderer/Model3Startup.cpp) 构建启动器。编译命令如下。

```powershell
cl /nologo /std:c++17 /O2 /MT /EHsc /W4 /LD extras\renderer\Model3Startup.cpp /link shell32.lib /OUT:GtaModel3Prewarm.asi
```

退出 GTA 后把生成的 `GtaModel3Prewarm.asi` 放到游戏根目录。只在带 `-scofflineonly` 启动的 Legacy 上尝试预热。移除该 ASI 后会恢复为进入故事模式才预热。

车机无画面时查 `%LOCALAPPDATA%\GtaDouyinPhone\phone.log`，确认材质匹配、车模正确加载、GTA 版本受支持。装有独立渲染器时同目录检查 `live-map.log`。手机和车机分别使用自己的纹理来源。

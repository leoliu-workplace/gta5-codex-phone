# GTA 手机刷抖音

iFruit 原生手机屏幕内播放抖音网页推荐，保留完整视频比例和声音。主页条目叫「抖音」，默认由游戏可用的图标槽显示。打开后直接进入动画加载和推荐页。

## 安装

```powershell
.\bootstrap.ps1 -Mode Install -Extras Douyin
```

可同时选择 CarPlay 或 Model 3，也可分次追加。需要 Windows WebView2 Evergreen x64，装不上时从 [微软官网](https://developer.microsoft.com/microsoft-edge/webview2/) 下载 Evergreen Runtime 安装。游戏构建必须为 Legacy 1.0.3889.0。

### 挂载游戏手机纹理

1. 安装器已生成 `mods\update\x64\dlcpacks\codexmedia\dlc.rpf`。老用户显示已找到 `codexphone` 手机纹理时，保留已挂载的旧包。
2. 新装使用 [OpenIV](https://openiv.com/) 的 GTA V Windows 模式和 OpenIV.ASI。先确认编辑的是 **mods** 内的 `update.rpf`。如果还没有 mods 内的副本，按 OpenIV 的提示复制。
3. 打开 `mods\update\update.rpf\common\data\dlclist.xml`。备份后在 `<Paths>` 内加入一行 `<Item>dlcpacks:/codexmedia/</Item>`，保留原条目。车模与其他 DLC 用同一个列表。
4. 关闭 OpenIV 并正常重启游戏。新增 DLC 需要在启动时挂载。回滚时也要手工移除本次新增的对应行。

## 在本机扫码一次

收起 GTA 手机里的抖音，避免两个窗口同时使用账号。在游戏目录运行：

```powershell
.\scripts\DouyinPhone\DouyinFeedHost.exe --login
```

在打开的抖音官方网页点登录，用自己的抖音 App 扫码并确认。看到已登录后关闭登录窗口，再进游戏打开抖音。登录状态保存在当前 Windows 用户的 `%LOCALAPPDATA%\GtaDouyinPhone\Browser`。登录过期时再运行同一个窗口。Chrome 和抖音开放平台 CLI 的登录配置与此 WebView2 窗口独立。

## 在游戏里使用

`↑` 打开手机，选择「抖音」并确认。播放后按 `↓` 下一个、`↑` 上一个、`Backspace` 返回。视频暂未就绪时可按 Enter 重试。声音走 Windows 当前输出设备。

黑屏先查 `%LOCALAPPDATA%\GtaDouyinPhone\phone.log` 和同目录 `feed.log`。若退回低清兼容输出，先确认专用纹理已挂载。网页要求登录或验证时，用登录窗口按网页操作。抖音网页更新、地区和帐号状态会影响推荐流。

### 沿用本机的加载图

已做过自定义的 iFruit 图标会随原来的 OpenIV 模组资源保留。已有本机加载图时，可把文件命名为 `DouyinPhone.LoadingArtwork.png` 与 `CarPlayPhone.LoadingArtwork.png`，再在安装对应模块时传 `-ArtworkDir 'D:\Path\To\Artwork'`。这样能在新版继续显示原来的加载图和动态圆点。默认版使用文字与加载动画。

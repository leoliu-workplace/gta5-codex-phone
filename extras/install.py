"""Build selected media components and return a staged transaction for setup_gta.py."""
import os
import json
import shutil
import zipfile
from pathlib import Path
import urllib.error
import urllib.request

from .dlc_status import game_dlc_names
from .phone_pack import PACK, make_phone_pack

HERE = Path(__file__).resolve().parent
FEATURES = ("douyin", "carplay", "model3")
WEBVIEW = "1.0.4370.26"
WEBVIEW_SHA = "1c0dacac84b70109b3fd42f90c53a0ba942abc3a87590d7a4e0ccd86e4a06cf4"
WEBVIEW_DLLS = ("Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll")


def webview_runtime():
    roots = (os.environ.get("ProgramFiles(x86)"), os.environ.get("PROGRAMFILES"), os.environ.get("LOCALAPPDATA"))
    return any(next((Path(root) / "Microsoft/EdgeWebView/Application").glob("*/msedgewebview2.exe"), None)
               for root in roots if root)


def check_vehicle(game):
    for folder in ("mods/update/x64/dlcpacks", "update/x64/dlcpacks"):
        if (game / folder / "24model3/dlc.rpf").is_file():
            return True
    return False


def optional_path(path):
    return path.read_text(encoding="utf-8-sig").strip() if path.is_file() else ""


def receiver_root(game, override=None):
    value = override or optional_path(game / "scripts/CarPlayPhone/playport-root.txt")
    return Path(value).resolve() if value else None


def receiver_status():
    try:
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
        with opener.open("http://localhost:8080/api/status", timeout=1) as response:
            status = json.loads(response.read(65536))
    except (OSError, ValueError, urllib.error.URLError):
        return None
    return status if isinstance(status, dict) and status.get("deviceName") and isinstance(status.get("display"), dict) else None


def configured_extras(game):
    flags = optional_path(game / "scripts/GtaPhoneMedia.features").splitlines()
    return set(flags) & set(FEATURES)


def phone_pack_has_texture(path):
    if not path.is_file():
        return False
    with path.open("rb") as source:
        return b"dd_phone_video.ytd" in source.read(4 * 1024 * 1024)


def doctor(game, args):
    features = set(args.extras) | configured_extras(game)
    dlcs = game_dlc_names(game)
    print(f"  检查模块：{', '.join(sorted(features))}")
    print("  OpenIV.ASI：" + ("已找到" if (game / "OpenIV.asi").is_file() else "未检测到"))
    if dlcs is None:
        print("  模组 DLC 清单：无法只读确认。请在 OpenIV 里核对 mods/update/update.rpf 的 dlclist.xml。")
    if features & {"douyin", "carplay"}:
        print(f"  WebView2 Evergreen Runtime：{'已检测到' if webview_runtime() else '缺少'}")
        old = game / "mods/update/x64/dlcpacks/codexphone/dlc.rpf"
        new = game / f"mods/update/x64/dlcpacks/{PACK}/dlc.rpf"
        candidates = {name for name, path in (("codexphone", old), (PACK, new)) if phone_pack_has_texture(path)}
        if dlcs is not None:
            mounted = dlcs & candidates
            label = ", ".join(sorted(mounted)) or "未挂载"
            print(f"  手机高清纹理 DLC：{label}")
            if len(mounted) > 1:
                print("  两个包都有同名手机纹理，请保留一个已配置的包。")
        else:
            print(f"  找到含手机纹理的 DLC：{', '.join(sorted(candidates)) or '无'}")
    if "douyin" in features:
        profile = Path(os.environ.get("LOCALAPPDATA", "")) / "GtaDouyinPhone/Browser"
        print(f"  抖音 WebView2 配置：{'已创建，登录有效性需现场核对' if profile.is_dir() else '尚未创建'}")
    if "model3" in features:
        print(f"  Model 3 24model3 DLC：{'已检测到文件' if check_vehicle(game) else '缺少'}")
        if dlcs is not None:
            print(f"  Model 3 DLC 清单：{'已登记' if '24model3' in dlcs else '未登记'}")
        renderer = getattr(args, "renderer", None) or optional_path(game / "scripts/GtaModel3LiveMap.path")
        print(f"  独立高空渲染器：{'已找到 EXE' if renderer and Path(renderer).is_file() else '未配置，使用车机实时遥测'}")
        print(f"  启动预热 ASI：{'已找到' if (game / 'GtaModel3Prewarm.asi').is_file() else '未安装'}")
        print(f"  FFmpeg 窗口采集：{'已找到' if shutil.which('ffmpeg.exe') else '未找到'}")
    if "carplay" in features:
        receiver = receiver_root(game, args.playport_root)
        valid = receiver is not None and (receiver / "windows/start-playport.ps1").is_file()
        print(f"  PlayPort Windows 接收器：{'已找到入口' if valid else '未配置，见 docs/CARPLAY.md'}")
        status = receiver_status()
        if status is None:
            print("  PlayPort 本机 8080：未响应")
        else:
            projection = "iPhone 投屏中" if status.get("sessionActive") else "iPhone 当前未投屏"
            print(f"  PlayPort 本机 8080：在线，{projection}")


def prepare(setup, args, game, game_version, stage, shvdn, ifruit):
    if game_version != setup.TESTED_GAME:
        raise setup.SetupError(f"手机视频与车机材质目前只支持传承版 {setup.TESTED_GAME}，检测到 {game_version}。")
    features = set(args.extras) | configured_extras(game)
    stage.mkdir()
    scripts = game / "scripts"
    framework = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319"
    flags = ["/nologo", "/utf8output", "/langversion:9.0", "/platform:x64", "/optimize+", "/codepage:65001"]
    refs = [f"/reference:{framework / dll}" for dll in
            ("System.Drawing.dll", "System.Windows.Forms.dll", "System.Net.Http.dll", "System.Web.Extensions.dll")]
    compiler = setup.compiler()
    garage = stage / "GtaDouyinPhone.dll"
    setup.run(compiler, *flags, "/unsafe", "/target:library", f"/out:{garage}",
              f"/reference:{ifruit}", f"/reference:{shvdn}", *refs, *sorted((HERE / "game").glob("*.cs")))
    feature_file = stage / "GtaPhoneMedia.features"
    feature_file.write_text("\n".join(sorted(features)) + "\n", encoding="ascii")
    files = {scripts / garage.name: garage, scripts / feature_file.name: feature_file}

    if features & {"carplay", "douyin"}:
        stage_webview(setup, stage)
        references = [f"/reference:{stage / name}" for name in WEBVIEW_DLLS[:2]]
        if "douyin" in features:
            host = stage / "DouyinFeedHost.exe"
            setup.run(compiler, *flags, "/target:winexe", f"/out:{host}", *refs, *references, HERE / "hosts/DouyinFeedHost.cs")
            target = scripts / "DouyinPhone"
            files[target / host.name] = host
            files.update({target / name: stage / name for name in WEBVIEW_DLLS})
        if "carplay" in features:
            host = stage / "CarPlayNavigationHost.exe"
            setup.run(compiler, *flags, "/target:winexe", f"/out:{host}", *refs, *references, HERE / "hosts/CarPlayViewer.cs")
            target = scripts / "CarPlayPhone"
            files.update({target / "CarPlayNavigationHost.exe": host, target / "CarPlayDashboardHost.exe": host})
            files.update({target / name: stage / name for name in WEBVIEW_DLLS})
            files.update({target / name: HERE / "hosts" / name for name in ("CarPlayCapture.js", "CarPlayReceiver.ps1")})
            if args.playport_root:
                receiver = Path(args.playport_root).resolve()
                if not (receiver / "windows/start-playport.ps1").is_file():
                    raise setup.SetupError("PlayPort 路径缺少 windows/start-playport.ps1，请先准备 Windows 接收器。")
                pointer = stage / "playport-root.txt"
                pointer.write_text(str(receiver) + "\n", encoding="utf-8")
                files[target / pointer.name] = pointer
        old_pack = game / "mods/update/x64/dlcpacks/codexphone/dlc.rpf"
        mounted = game_dlc_names(game)
        if phone_pack_has_texture(old_pack) and (mounted is None or "codexphone" in mounted):
            print("找到原有 codexphone 手机纹理。保留原来的 DLC；若清单无法读取，请在 OpenIV 确认已挂载。")
        else:
            pack = stage / "codexmedia.rpf"
            make_phone_pack(pack)
            files[game / f"mods/update/x64/dlcpacks/{PACK}/dlc.rpf"] = pack
            print(f"需在 OpenIV 的 mods/update/update.rpf 中将 dlcpacks:/{PACK}/ 加入 dlclist.xml。")
        if not webview_runtime():
            print("需要 Microsoft Edge WebView2 Evergreen Runtime，详见 docs/DOUYIN.md。")

    if "model3" in features and not args.vehicle_dlc and not check_vehicle(game):
        print("未检测到 24model3。请先按 docs/MODEL3.md 安装车模，再启动故事模式。")
    if args.vehicle_dlc:
        vehicle = Path(args.vehicle_dlc).resolve()
        if vehicle.name.lower() != "dlc.rpf" or not vehicle.is_file():
            raise setup.SetupError("--vehicle-dlc 需要指向作者压缩包中解压出的 24model3/dlc.rpf。")
        with vehicle.open("rb") as source:
            if source.read(4) != b"7FPR":
                raise setup.SetupError("指定的车包不是 GTA V 的 RPF 文件。")
        target = game / "mods/update/x64/dlcpacks/24model3/dlc.rpf"
        if vehicle != target:
            files[target] = vehicle
        print("Model 3 需要在 OpenIV 的 dlclist.xml 中登记 dlcpacks:/24model3/。")
    if args.artwork_dir:
        supplied = Path(args.artwork_dir).resolve()
        count = 0
        for feature, name in (("douyin", "DouyinPhone.LoadingArtwork.png"),
                              ("carplay", "CarPlayPhone.LoadingArtwork.png")):
            if feature not in features or not (supplied / name).is_file():
                continue
            source = supplied / name
            with source.open("rb") as stream:
                if stream.read(8) != b"\x89PNG\r\n\x1a\n":
                    raise setup.SetupError(f"加载图不是 PNG：{name}")
            target = scripts / "GtaPhoneMediaArtwork" / name
            if source != target:
                files[target] = source
            count += 1
        if not count:
            raise setup.SetupError("--artwork-dir 中没有找到对应已启用模块的加载图。")
    if args.renderer:
        if "model3" not in features:
            raise setup.SetupError("--renderer 需要同时选择 model3。")
        renderer = Path(args.renderer).resolve()
        if not renderer.is_file() or renderer.suffix.lower() != ".exe":
            raise setup.SetupError("请指定实现 Model3SceneProtocol 的本机渲染器 EXE。")
        pointer = stage / "GtaModel3LiveMap.path"
        pointer.write_text(str(renderer) + "\n", encoding="utf-8")
        files[scripts / pointer.name] = pointer
    return files


def stage_webview(setup, stage):
    url = (f"https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/{WEBVIEW}/"
           f"microsoft.web.webview2.{WEBVIEW}.nupkg")
    package = setup.download(url, f"webview2-{WEBVIEW}.nupkg", WEBVIEW_SHA)
    with zipfile.ZipFile(package) as archive:
        for name in WEBVIEW_DLLS:
            directory = "runtimes/win-x64/native" if name == "WebView2Loader.dll" else "lib/net462"
            (stage / name).write_bytes(archive.read(f"{directory}/{name}"))

"""Build selected media components and return a staged transaction for setup_gta.py."""
import os
import zipfile
from pathlib import Path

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


def doctor(game, args):
    print(f"  可选模块：{', '.join(args.extras)}")
    if set(args.extras) & {"douyin", "carplay"}:
        print(f"  WebView2 Evergreen Runtime：{'已检测到' if webview_runtime() else '缺少'}")
    if "model3" in args.extras:
        print(f"  Model 3 24model3 DLC：{'已检测到文件' if check_vehicle(game) else '缺少'}")
    if "carplay" in args.extras:
        configured = args.playport_root or ""
        pointer = game / "scripts/CarPlayPhone/playport-root.txt"
        if not configured and pointer.is_file():
            configured = pointer.read_text(encoding="utf-8-sig").strip()
        valid = bool(configured) and (Path(configured) / "windows/start-playport.ps1").is_file()
        print(f"  PlayPort Windows 接收器：{'已找到入口' if valid else '未配置，见 docs/CARPLAY.md'}")


def prepare(setup, args, game, game_version, stage, shvdn, ifruit):
    if game_version != setup.TESTED_GAME:
        raise setup.SetupError(f"手机视频与车机材质目前只支持传承版 {setup.TESTED_GAME}，检测到 {game_version}。")
    features = set(args.extras)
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
        if old_pack.is_file() and b"dd_phone_video.ytd" in old_pack.read_bytes():
            print("已检测到旧版 codexphone 中的手机纹理。保留原来的 DLC。")
        else:
            pack = stage / "codexmedia.rpf"
            make_phone_pack(pack)
            files[game / f"mods/update/x64/dlcpacks/{PACK}/dlc.rpf"] = pack
            print(f"需在 OpenIV 的 mods/update/update.rpf 中将 dlcpacks:/{PACK}/ 加入 dlclist.xml。")
        if not webview_runtime():
            print("需要 Microsoft Edge WebView2 Evergreen Runtime，详见 docs/DOUYIN.md。")

    if "model3" in features and not check_vehicle(game):
        print("未检测到 24model3。请先按 docs/MODEL3.md 安装车模，再启动故事模式。")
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

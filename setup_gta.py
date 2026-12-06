
"""Install the GTA V Legacy phone bridge on Windows, with a read-only doctor."""
import argparse
import contextlib
import ctypes
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tarfile
import tempfile
import time
import urllib.request
import zipfile
from pathlib import Path, PurePosixPath
from uuid import uuid4

from extras import install as media

ROOT = Path(__file__).resolve().parent
LOCAL = ROOT / ".local"
CONFIG = ROOT / "paths.json"
RUNTIME = ROOT / "runtime"
STEAM_APP = "271590"
TESTED_GAME = "1.0.3889.0"
CLI_VERSION = "0.173.0"
IFRUIT_COMMIT = "8cf72f486d6a39d39d80c32b5158031cd73c60a1"
IFRUIT_REPO = "https://github.com/sruckstar/iFruitJailbreak.git"
SCRIPT_HOOK_SITE = "https://www.dev-c.com/gtav/scripthookv/"
SHVDN_FILES = ("ScriptHookVDotNet-Loader.asi", "ScriptHookVDotNet.dll",
               "ScriptHookVDotNet2.dll", "ScriptHookVDotNet3.dll")
HOOK_FILES = ("ScriptHookV.dll", "dinput8.dll")
BRIDGE_FILES = ("iFruit Jailbreak.dll", "GtaCodexBridge.dll", "GtaCodexBridge.home")
ARCHIVES = {
    "codex.tar.gz": (
        f"https://github.com/openai/codex/releases/download/rust-v{CLI_VERSION}/codex-package-x86_64-pc-windows-msvc.tar.gz",
        "898c1f28feb61d663993a101c2f63c6880fa8922e87e0933cfa3e88f7479f9c0",
    ),
    "shvdn.zip": (
        "https://github.com/scripthookvdotnet/scripthookvdotnet-nightly/releases/download/v3.7.0-nightly.211/ScriptHookVDotNet-v3.7.0-nightly.211.zip",
        "a084fee07d5a535eef793c24d94373ab3f6bfe3437121f295e36cdadae826d2d",
    ),
    "roslyn.nupkg": (
        "https://api.nuget.org/v3-flatcontainer/microsoft.net.compilers.toolset/4.14.0/microsoft.net.compilers.toolset.4.14.0.nupkg",
        "941a9cf3ea618d88d01a3dd6b1a45a06bcf07716a9f81ce4031caa3edd24a845",
    ),
}


class SetupError(Exception):
    pass


def run(*args, cwd=ROOT, capture=False, timeout=240, env=None):
    result = subprocess.run([str(arg) for arg in args], cwd=cwd, capture_output=capture,
                            timeout=timeout, encoding="utf-8", errors="replace", env=env)
    if result.returncode:
        detail = (result.stderr or result.stdout or "").strip()[-1000:] if capture else ""
        raise SetupError(f"命令失败 ({result.returncode}): {Path(args[0]).name} {args[1] if len(args) > 1 else ''} {detail}")
    return (result.stdout or "").strip()


def registry(hive, key, name):
    import winreg

    try:
        with winreg.OpenKey(getattr(winreg, hive), key) as handle:
            return winreg.QueryValueEx(handle, name)[0]
    except OSError:
        return None


def configured():
    return json.loads(CONFIG.read_text(encoding="utf-8-sig")) if CONFIG.is_file() else {}


def steam_install():
    options = (registry("HKEY_CURRENT_USER", r"Software\Valve\Steam", "SteamPath"),
               registry("HKEY_LOCAL_MACHINE", r"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"))
    return next((Path(p) for p in options if p and (Path(p) / "steam.exe").is_file()), None)


def discover_games():
    steam = steam_install()
    candidates = []
    if steam:
        libraries = [steam]
        catalogue = steam / "steamapps" / "libraryfolders.vdf"
        if catalogue.is_file():
            text = catalogue.read_text(encoding="utf-8-sig", errors="replace")
            libraries.extend(Path(value.replace("\\\\", "\\")) for value in re.findall(r'"path"\s+"([^"]+)"', text))
        for library in libraries:
            common = library / "steamapps" / "common"
            manifest = library / "steamapps" / f"appmanifest_{STEAM_APP}.acf"
            folder = ""
            if manifest.is_file():
                match = re.search(r'"installdir"\s+"([^"]+)"', manifest.read_text(encoding="utf-8-sig"))
                folder = match[1] if match else ""
            candidates.append(common / (folder or "Grand Theft Auto V"))
    for key in (r"SOFTWARE\Rockstar Games\Grand Theft Auto V",
                r"SOFTWARE\WOW6432Node\Rockstar Games\Grand Theft Auto V"):
        path = registry("HKEY_LOCAL_MACHINE", key, "InstallFolder")
        if path:
            candidates.append(Path(path))
    manifests = Path(os.environ.get("PROGRAMDATA", r"C:\ProgramData")) / "Epic/EpicGamesLauncher/Data/Manifests"
    for manifest in manifests.glob("*.item"):
        with contextlib.suppress(OSError, ValueError):
            data = json.loads(manifest.read_text(encoding="utf-8-sig"))
            if data.get("InstallLocation") and (
                "grand theft auto v" in data.get("DisplayName", "").lower()
                or Path(data.get("LaunchExecutable", "")).name.lower() == "gta5.exe"
            ):
                candidates.append(Path(data["InstallLocation"]))
    return list(dict.fromkeys(path.resolve() for path in candidates if (path / "GTA5.exe").is_file()))


def game_directory(override=None):
    saved = configured().get("game_dir")
    if override or (saved and (Path(saved) / "GTA5.exe").is_file()):
        game = Path(override or saved).expanduser().resolve()
        if (game / "GTA5.exe").is_file():
            return game
        raise SetupError(f"{game} 没有 GTA5.exe。请选择 GTA V 传承版的根目录。")
    games = discover_games()
    if len(games) == 1:
        return games[0]
    if games:
        raise SetupError("找到多个传承版目录，请用 --game-dir 指定一个：\n" + "\n".join(map(str, games)))
    raise SetupError("没有找到 GTA V 传承版。请在 Steam/启动器中打开游戏安装位置，再传 --game-dir。")


def file_version(path):
    version = ctypes.windll.version
    size = version.GetFileVersionInfoSizeW(str(path), None)
    if not size:
        return None
    buffer = ctypes.create_string_buffer(size)
    if not version.GetFileVersionInfoW(str(path), 0, size, buffer):
        return None
    pointer, length = ctypes.c_void_p(), ctypes.c_uint()
    if not version.VerQueryValueW(buffer, "\\", ctypes.byref(pointer), ctypes.byref(length)):
        return None
    fields = ctypes.cast(pointer, ctypes.POINTER(ctypes.c_uint32))
    if length.value < 16 or fields[0] != 0xFEEF04BD:
        return None
    ms, ls = fields[2], fields[3]
    return f"{ms >> 16}.{ms & 65535}.{ls >> 16}.{ls & 65535}"


def probe_protocol(codex):
    with tempfile.TemporaryDirectory(prefix="gta-codex-schema-") as temp:
        run(codex, "app-server", "generate-json-schema", "--experimental", "--out", temp,
            capture=True, timeout=25)
        schema_dir = Path(temp) / "v2"
        params = (schema_dir / "ThreadRealtimeStartParams.json").read_text(encoding="utf-8")
        thread = (schema_dir / "ThreadStartParams.json").read_text(encoding="utf-8")
        if not all(f'"{item}"' in params for item in ("v3", "webrtc", "initialItems", "includeStartupContext", "voiceSessionId")):
            raise SetupError("此 Codex 不支持项目需要的 realtime v3 / WebRTC。")
        if '"dynamicTools"' not in thread or not (schema_dir / "ThreadRealtimeAppendSpeechParams.json").is_file():
            raise SetupError("此 Codex 缺少游戏工具或回拨接口。")


def codex_candidates(override=None):
    if override:
        return [Path(override).expanduser().resolve()]
    appdata = Path(os.environ["APPDATA"])
    saved = configured().get("codex")
    path = shutil.which("codex.exe")
    options = [LOCAL / "codex/bin/codex.exe"]
    options.extend(Path(item) for item in (saved, path) if item)
    options.extend(appdata.glob("npm/node_modules/@openai/codex/**/vendor/*/bin/codex.exe"))
    options.extend(appdata.glob("npm/node_modules/@openai/codex/**/vendor/*/codex/codex.exe"))
    try:
        native = run("powershell.exe", "-NoProfile", "-Command",
                     "(Get-AppxPackage -Name OpenAI.Codex | Select-Object -First 1 -ExpandProperty InstallLocation)",
                     capture=True, timeout=12)
        if native:
            options.append(Path(native) / "app/resources/codex.exe")
    except (OSError, SetupError, subprocess.TimeoutExpired):
        pass
    return list(dict.fromkeys(path for path in options if path.is_file()))


def verified_codex(override=None):
    for path in codex_candidates(override):
        try:
            probe_protocol(path)
            return path
        except (OSError, SetupError, subprocess.TimeoutExpired) as error:
            if override:
                raise SetupError(f"无法使用指定的 Codex {path}: {error}") from error
    if override:
        raise SetupError(f"找不到指定的 Codex CLI: {override}")
    return None


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def download(url, filename, expected=None):
    directory = LOCAL / "downloads"
    directory.mkdir(parents=True, exist_ok=True)
    path = directory / filename
    if path.is_file() and (expected is None or sha256(path) == expected):
        return path
    print(f"下载 {filename}", flush=True)
    partial = path.with_suffix(".part")
    request = urllib.request.Request(url, headers={"User-Agent": "GTA-Codex-Phone/1.0"})
    try:
        with urllib.request.urlopen(request, timeout=60) as response, partial.open("wb") as output:
            shutil.copyfileobj(response, output, 1024 * 1024)
        if expected is not None and sha256(partial) != expected:
            raise SetupError(f"{filename} SHA-256 校验失败。")
        os.replace(partial, path)
        return path
    finally:
        partial.unlink(missing_ok=True)


def named_archive(name):
    url, digest = ARCHIVES[name]
    return download(url, name, digest)


def archive_destination(directory, name):
    parts = PurePosixPath(name).parts
    if not parts or any(part in ("..", "/") or ":" in part or "\\" in part for part in parts):
        raise SetupError(f"压缩包包含无法安全解压的路径: {name}")
    return directory.joinpath(*parts)


def install_codex():
    path = named_archive("codex.tar.gz")
    destination = LOCAL / "codex"
    with tarfile.open(path, "r:gz") as archive:
        for member in archive:
            if member.isdir():
                archive_destination(destination, member.name).mkdir(parents=True, exist_ok=True)
            elif member.isfile():
                target = archive_destination(destination, member.name)
                target.parent.mkdir(parents=True, exist_ok=True)
                with archive.extractfile(member) as source, target.open("wb") as output:
                    shutil.copyfileobj(source, output)
            else:
                raise SetupError(f"Codex 压缩包包含不支持的文件类型: {member.name}")
    codex = destination / "bin/codex.exe"
    probe_protocol(codex)
    return codex


def ensure_framework():
    release = registry("HKEY_LOCAL_MACHINE", r"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", "Release")
    if not isinstance(release, int) or release < 528040:
        raise SetupError("请先从微软安装 .NET Framework 4.8 或以上，再继续。")


def pyenv():
    env = ROOT / ".venv"
    python = env / "Scripts/python.exe"
    if not python.is_file():
        print("建立 Python 虚拟环境", flush=True)
        run(sys.executable, "-m", "venv", env)
    return python


def ensure_python_packages():
    python = pyenv()
    requirements = ROOT / "requirements.txt"
    marker = LOCAL / "requirements.sha256"
    digest = hashlib.sha256(requirements.read_bytes() + b"pypi-https").hexdigest()
    if not marker.is_file() or marker.read_text(encoding="ascii") != digest:
        print("从 PyPI 安装本项目的 Python 依赖", flush=True)
        env = {key: value for key, value in os.environ.items() if not key.upper().startswith("PIP_")}
        env["PIP_CONFIG_FILE"] = os.devnull
        run(python, "-m", "pip", "--disable-pip-version-check", "install",
            "--index-url", "https://pypi.org/simple", "-r", requirements, timeout=420, env=env)
        marker.write_text(digest, encoding="ascii")
    run(python, "-c", "import aiortc, av, numpy, sounddevice", capture=True, timeout=40)
    return python


def stage_zip(zip_path, stage, names, *, prefix=""):
    with zipfile.ZipFile(zip_path) as archive:
        for name in names:
            data = archive.read(prefix + name)
            output = stage / name
            output.parent.mkdir(parents=True, exist_ok=True)
            output.write_bytes(data)
    return {name: stage / name for name in names}


def hook_archive(args, game_version):
    if args.script_hook_zip:
        path = Path(args.script_hook_zip).expanduser().resolve()
        if not zipfile.is_zipfile(path):
            raise SetupError("--script-hook-zip 需要作者发布的 ZIP，收到的文件不是可读 ZIP。")
        return path

    curl = shutil.which("curl.exe")
    if curl and game_version == TESTED_GAME:
        name = "ScriptHookV_3889.0_1158.13.zip"
        expected = "b64c97c3353906f14621e7e9511e4aec2a7d436ecc21ed124d3816585e2e6188"
        folder = LOCAL / "downloads"
        folder.mkdir(parents=True, exist_ok=True)
        archive = folder / name
        if archive.is_file() and sha256(archive) == expected:
            return archive
        partial = archive.with_suffix(".part")
        print(f"下载 {name}", flush=True)
        try:
            run(curl, "--disable", "--fail", "--silent", "--show-error", "--location",
                "--max-time", "35", "--referer", SCRIPT_HOOK_SITE, "--output", partial,
                f"https://www.dev-c.com/files/{name}", capture=True, timeout=40)
            if zipfile.is_zipfile(partial) and sha256(partial) == expected:
                os.replace(partial, archive)
                return archive
        except SetupError:
            pass
        finally:
            partial.unlink(missing_ok=True)
    raise SetupError(f"未自动取得匹配 GTA {game_version} 的 Script Hook V ZIP。请从作者官网用浏览器下载，再用 --script-hook-zip 指定。")


def game_is_running():
    output = run("tasklist.exe", "/FO", "CSV", "/NH", capture=True, timeout=15)
    return bool(re.search(r'(?im)^"GTA5[^"]*\.exe",', output))


def plan_game_files(game, args, stage):
    targets = {}
    version = file_version(game / "GTA5.exe")
    if version is None:
        raise SetupError("无法读取 GTA5.exe 版本。")
    if not all((game / name).is_file() for name in HOOK_FILES):
        try:
            copies = stage_zip(hook_archive(args, version), stage / "hook", HOOK_FILES, prefix="bin/")
        except (OSError, KeyError, zipfile.BadZipFile) as error:
            raise SetupError("无法取得 Script Hook V。请从作者站下载 ZIP，再用 --script-hook-zip 指定。") from error
        hook_version = file_version(copies["ScriptHookV.dll"])
        if not hook_version or hook_version.split(".")[0] != version.split(".")[2]:
            raise SetupError(f"Script Hook V ({hook_version}) 不匹配 GTA ({version})。")
        targets.update({game / name: data for name, data in copies.items() if not (game / name).is_file()})
    if not all((game / name).is_file() for name in SHVDN_FILES):
        if (game / "ScriptHookVDotNet.asi").is_file() or any((game / name).is_file() for name in SHVDN_FILES):
            raise SetupError("发现已有但不完整的 SHVDN。请先用同一版官方包补齐，并移除旧命名的重复 Loader。")
        copies = stage_zip(named_archive("shvdn.zip"), stage / "shvdn", SHVDN_FILES)
        targets.update({game / name: data for name, data in copies.items()})
    if (game / "ScriptHookVDotNet.asi").is_file():
        raise SetupError("发现旧名 ScriptHookVDotNet.asi 与新版 Loader 共存，先备份并处理重复加载器。")
    script_hook = targets.get(game / "ScriptHookV.dll", game / "ScriptHookV.dll")
    hook_version = file_version(script_hook)
    if not hook_version or hook_version.split(".")[0] != version.split(".")[2]:
        raise SetupError(f"现有 Script Hook V ({hook_version}) 不匹配 GTA ({version})，请先按作者说明升级。")
    return version, targets


def compiler():
    stage = LOCAL / "roslyn"
    result = stage / "csc.exe"
    if not result.is_file():
        with zipfile.ZipFile(named_archive("roslyn.nupkg")) as archive:
            for item in archive.infolist():
                if item.filename.startswith("tasks/net472/") and not item.is_dir():
                    target = archive_destination(stage, item.filename.removeprefix("tasks/net472/"))
                    target.parent.mkdir(parents=True, exist_ok=True)
                    with archive.open(item) as source, target.open("wb") as output:
                        shutil.copyfileobj(source, output)
    return result


def compile_bridge(shvdn, output, game_version):
    output.mkdir(parents=True, exist_ok=True)
    git = shutil.which("git.exe") or shutil.which("git")
    if not git:
        raise SetupError("未找到 Git。可用 bootstrap.ps1 安装 Git for Windows。")
    checkout = output / "ifruit"
    checkout.mkdir()
    run(git, "init", "--quiet", checkout)
    run(git, "-C", checkout, "-c", "core.autocrlf=false", "fetch", "--quiet", "--depth=1", IFRUIT_REPO, IFRUIT_COMMIT)
    run(git, "-C", checkout, "-c", "core.autocrlf=false", "checkout", "--quiet", "--detach", "FETCH_HEAD")
    if run(git, "-C", checkout, "rev-parse", "HEAD", capture=True) != IFRUIT_COMMIT:
        raise SetupError("iFruit 上游版本不匹配。")
    run(git, "-C", checkout, "apply", "--check", ROOT / "patches/ifruit-pickup.patch")
    run(git, "-C", checkout, "apply", ROOT / "patches/ifruit-pickup.patch")
    cs = compiler()
    standard = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319"
    externals = [standard / "System.Drawing.dll", standard / "System.Windows.Forms.dll",
                 standard / "System.Net.Http.dll", standard / "System.Web.Extensions.dll"]
    flags = ["/nologo", "/utf8output", "/langversion:9.0", "/platform:x64", "/optimize+", "/codepage:65001"]
    references = [f"/reference:{path}" for path in externals]
    ifruit = output / "iFruit Jailbreak.dll"
    bridge = output / "GtaCodexBridge.dll"
    worker = output / "GtaCodexVoice.exe"
    assembly = output / "iFruit.AssemblyInfo.cs"
    assembly.write_text('using System.Reflection;\n[assembly: AssemblyVersion("3.1.0.0")]\n'
                        '[assembly: AssemblyFileVersion("3.1.0.0")]\n', encoding="utf-8")
    run(cs, *flags, "/target:library", "/unsafe", f"/out:{ifruit}", f"/reference:{shvdn}",
        *references, *sorted((checkout / "iFruit Jailbreak").glob("*.cs")), assembly)
    run(cs, *flags, "/target:library", f"/out:{bridge}", f"/reference:{shvdn}", f"/reference:{ifruit}",
        *references, *sorted(ROOT.glob("GtaCodexBridge*.cs")))
    run(cs, *flags, "/target:winexe", f"/out:{worker}", *references, ROOT / "GtaCodexVoice.cs")
    globals_cache = None
    if game_version == TESTED_GAME:
        database = (checkout / "ifruit_globals.ini").read_text(encoding="utf-8-sig")
        match = re.search(r"(?m)^\[1\.73\]\n([\s\S]*?)(?=^\[|\Z)", database)
        values = re.findall(r"(?m)^([A-Za-z][A-Za-z0-9]*=-?\d+)\s*$", match[1]) if match else []
        if not values:
            raise SetupError("iFruit 上游数据库缺少本机 GTA 构建的索引。")
        globals_cache = output / "ifruit_globals"
        globals_cache.write_text("version=1.73\ndbschema=6\n" + "\n".join(values) + "\n", encoding="utf-8")
    return ifruit, bridge, worker, globals_cache


def make_config(game, python, codex, current):
    steam = steam_install()
    return {
        "game_dir": str(game),
        "python": str(python),
        "codex": str(codex),
        "codex_model": current.get("codex_model", ""),
        "steam": str(steam / "steam.exe") if steam else "",
    }


def replace_file(source, target):
    target.parent.mkdir(parents=True, exist_ok=True)
    temporary = target.with_name(f"{target.name}.{uuid4().hex}.part")
    try:
        shutil.copyfile(source, temporary)
        os.replace(temporary, target)
    finally:
        temporary.unlink(missing_ok=True)


@contextlib.contextmanager
def install_lock():
    import msvcrt

    LOCAL.mkdir(exist_ok=True)
    with (LOCAL / "install.lock").open("a+b") as stream:
        stream.seek(0)
        try:
            msvcrt.locking(stream.fileno(), msvcrt.LK_NBLCK, 1)
        except OSError as error:
            raise SetupError("此仓库已有安装或回滚正在运行。") from error
        try:
            yield
        finally:
            stream.seek(0)
            msvcrt.locking(stream.fileno(), msvcrt.LK_UNLCK, 1)


def install(args):
    game = game_directory(args.game_dir)
    ensure_framework()
    if not args.build_only and game_is_running():
        raise SetupError("GTA 正在运行。请保存并正常退出后再安装。")
    LOCAL.mkdir(exist_ok=True)
    print(f"准备安装到 GTA V 传承版：{game}", flush=True)
    with tempfile.TemporaryDirectory(prefix="build-", dir=LOCAL) as temp:
        stage = Path(temp)
        version, targets = plan_game_files(game, args, stage)
        if version != TESTED_GAME:
            print(f"GTA {version} 与验证基准 {TESTED_GAME} 不同，安装后需要确认 iFruit 联系人能注册。")
        shvdn_path = game / "ScriptHookVDotNet3.dll"
        version_api = file_version(targets.get(shvdn_path, shvdn_path))
        if not version_api or tuple(map(int, version_api.split("."))) < (3, 7, 0, 211):
            raise SetupError(f"现有 ScriptHookVDotNet3.dll ({version_api}) 低于验证版本 3.7.0.211。")
        codex = verified_codex(args.codex) or install_codex()
        python = ensure_python_packages()
        print("编译 iFruit 电话库、游戏桥和语音进程", flush=True)
        ifruit, bridge, worker, globals_cache = compile_bridge(
            targets.get(shvdn_path, shvdn_path), stage / "build", version)
        extra_files = (media.prepare(sys.modules[__name__], args, game, version, stage / "media",
                                     targets.get(shvdn_path, shvdn_path), ifruit) if args.extras else {})
        state = make_config(game, python, codex, configured())
        config_file = stage / "paths.json"
        config_file.write_text(json.dumps(state, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        if args.build_only:
            output = LOCAL / "build-test"
            for source in (ifruit, bridge, worker, config_file):
                replace_file(source, output / source.name)
            for target, source in extra_files.items():
                replace_file(source, output / target.relative_to(game))
            print(f"构建验证完成。产物在 {output}。")
            return
        scripts = game / "scripts"
        if any(p.name.casefold() in {"ifruitaddon2.dll", "ifruitaddon2.compat.dll"} for p in scripts.glob("*.dll")):
            raise SetupError("发现 iFruitAddon2 兼容插件。请先核对现有手机 Mod，避免两个电话库同时修改同一联系人列表。")
        home = stage / "GtaCodexBridge.home"
        home.write_text(str(ROOT) + "\n", encoding="utf-8")
        targets.update({scripts / source.name: source for source in (ifruit, bridge, home)})
        targets.update(extra_files)
        if globals_cache and not (scripts / globals_cache.name).is_file():
            targets[scripts / globals_cache.name] = globals_cache
        targets.update({ROOT / worker.name: worker, CONFIG: config_file})
        if not (ROOT / "voice-settings.json").exists():
            targets[ROOT / "voice-settings.json"] = ROOT / "voice-settings.example.json"
        if game_is_running():
            raise SetupError("GTA 在准备期间启动了。请保存退出后重跑。")
        backup = Path(tempfile.mkdtemp(prefix="install-", dir=LOCAL))
        completed = []
        try:
            for i, (target, source) in enumerate(targets.items()):
                previous = backup / str(i) if target.is_file() else None
                if previous:
                    shutil.copy2(target, previous)
                replace_file(source, target)
                completed.append((target, previous))
            manifest = [{"target": str(target), "previous": previous.name if previous else None,
                         "installed_sha256": sha256(target)} for target, previous in completed]
            (backup / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
        except BaseException:
            for target, previous in reversed(completed):
                if previous:
                    replace_file(previous, target)
                else:
                    target.unlink()
            raise
    print(f"安装完成。备份和回滚记录：{backup}")
    login_status(codex)


def rollback(args):
    if game_is_running():
        raise SetupError("回滚前请保存并退出 GTA。")
    backup = Path(args.backup).resolve()
    if backup.parent != LOCAL.resolve() or not backup.name.startswith("install-"):
        raise SetupError("请使用安装结束时打印的 .local/install-* 备份目录。")
    data = json.loads((backup / "manifest.json").read_text(encoding="utf-8-sig"))
    for record in data:
        target = Path(record["target"])
        if not target.is_file() or sha256(target) != record["installed_sha256"]:
            raise SetupError(f"安装后文件已被改动，保留现有修改并停止自动回滚：{target}")
        if record["previous"] and not (backup / record["previous"]).is_file():
            raise SetupError("备份不完整。")
    with tempfile.TemporaryDirectory(prefix="rollback-", dir=LOCAL) as temp:
        completed = []
        try:
            for index, record in enumerate(reversed(data)):
                target = Path(record["target"])
                installed = Path(temp) / str(index)
                shutil.copy2(target, installed)
                if record["previous"]:
                    replace_file(backup / record["previous"], target)
                else:
                    target.unlink()
                completed.append((target, installed))
        except BaseException:
            for target, installed in reversed(completed):
                replace_file(installed, target)
            raise
    print("已恢复安装前的文件。")


def login_status(codex):
    result = subprocess.run([str(codex), "login", "status"], capture_output=True, timeout=20)
    if result.returncode == 0:
        print(f"Codex 已登录：{codex}")
    else:
        print(f'请用户执行 & "{codex}" login，完成浏览器中的 ChatGPT 登录。')


def doctor(args):
    print(f"Python: {sys.version.split()[0]} ({sys.executable})")
    try:
        ensure_framework()
        print(".NET Framework: 4.8+")
    except SetupError as error:
        print(error)
    print("Git:", shutil.which("git.exe") or "缺少")
    try:
        game = game_directory(args.game_dir)
    except SetupError as error:
        print(error)
    else:
        print("GTA V Legacy:", game, file_version(game / "GTA5.exe"))
        if args.extras or media.configured_extras(game):
            media.doctor(game, args)
        for name in HOOK_FILES + SHVDN_FILES + ("TrainerV.asi",):
            path = game / name
            print(f"  {name}: " + ((file_version(path) or "存在") if path.is_file() else "缺少"))
        for name in BRIDGE_FILES:
            print(f"  scripts/{name}: " + ("存在" if (game / "scripts" / name).is_file() else "缺少"))
        print("  GTA running:", game_is_running())
    codex = verified_codex(args.codex)
    if codex:
        print("Codex realtime v3 / WebRTC / dynamicTools: 协议检查通过")
        login_status(codex)
    else:
        print("没有检测到支持所需实时语音协议的 Codex。install 会从官方发布页安装。")
    print("Python venv:", "存在" if (ROOT / ".venv/Scripts/python.exe").is_file() else "缺少")


def launch(args):
    game = game_directory(args.game_dir)
    installed = configured()
    scripts = game / "scripts"
    home = scripts / "GtaCodexBridge.home"
    if not all((scripts / name).is_file() for name in BRIDGE_FILES):
        raise SetupError("请先安装游戏桥。")
    if Path(home.read_text(encoding="utf-8-sig").strip()).resolve() != ROOT:
        raise SetupError("游戏桥指向另一个项目目录。请从当前目录重新安装后再启动。")
    if game_is_running():
        print("GTA 已在运行，正在等待故事模式的游戏桥。", flush=True)
    else:
        steam = installed.get("steam")
        if not steam or not (game.parent.parent / f"appmanifest_{STEAM_APP}.acf").is_file():
            raise SetupError("无法识别为 Steam 安装。请在该副本的官方启动器以故事模式打开传承版。")
        subprocess.Popen([steam, "-applaunch", STEAM_APP, "-nobattleye", "-scofflineonly"], cwd=game)
        print("已启动传承版故事模式。正在等待游戏内联系人。", flush=True)
    import control

    deadline = time.monotonic() + 180
    while time.monotonic() < deadline:
        try:
            snapshot = control.state()
            if snapshot.get("phone"):
                print(control.execute("status"))
                print("按 ↑ 打开手机，进入联系人，选择 Codex 并拨号。")
                return
            if snapshot.get("phone_error"):
                raise SetupError("iFruit 联系人注册失败：" + snapshot["phone_error"])
        except control.ControlError:
            pass
        time.sleep(1)
    raise SetupError("等待故事模式超时。查看 GTA 窗口和 ScriptHookVDotNet.log，再运行 control.py status。")


def main():
    if os.name != "nt" or sys.maxsize <= 2**32 or not (3, 10) <= sys.version_info[:2] <= (3, 12):
        raise SetupError("使用 Windows x64 的 Python 3.10 至 3.12。")
    parser = argparse.ArgumentParser(description=__doc__)
    subs = parser.add_subparsers(dest="mode", required=True)
    commands = {"doctor": doctor, "install": install, "launch": launch, "rollback": rollback,
                "locate": lambda arguments: print(game_directory(arguments.game_dir))}
    for mode in ("doctor", "install", "launch", "locate"):
        sub = subs.add_parser(mode)
        sub.add_argument("--game-dir")
        if mode in ("doctor", "install"):
            sub.add_argument("--codex", help="指向原生 codex.exe，不使用 .cmd/.ps1 包装器")
            sub.add_argument("--extras", nargs="+", choices=media.FEATURES, default=[])
            sub.add_argument("--playport-root")
            sub.add_argument("--renderer")
        if mode == "install":
            sub.add_argument("--script-hook-zip")
            sub.add_argument("--build-only", action="store_true", help="只在 .local 生成构建产物")
            sub.add_argument("--vehicle-dlc")
            sub.add_argument("--artwork-dir")
    subs.add_parser("rollback").add_argument("backup")
    args = parser.parse_args()
    if args.mode in ("doctor", "install"):
        if args.playport_root and "carplay" not in args.extras:
            args.extras.append("carplay")
        if (args.renderer or getattr(args, "vehicle_dlc", None)) and "model3" not in args.extras:
            args.extras.append("model3")
    if args.mode == "install":
        if args.artwork_dir and not (set(args.extras) & {"douyin", "carplay"}):
            parser.error("--artwork-dir 需要同时选择 douyin 或 carplay。")
    if args.mode in ("install", "rollback"):
        with install_lock():
            commands[args.mode](args)
    else:
        commands[args.mode](args)


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    try:
        main()
    except (SetupError, OSError, ValueError, subprocess.TimeoutExpired, zipfile.BadZipFile) as error:
        print(error, file=sys.stderr)
        sys.exit(1)

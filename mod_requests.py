"""Persist a specifically requested GTA mod for installation review."""

import time
from urllib.parse import urlsplit
from uuid import uuid4

import control


def queue_mod(arguments):
    name = arguments.get("name", "")
    url = arguments.get("source_url", "")
    kind = arguments.get("kind", "unknown")
    if not all(isinstance(value, str) for value in (name, url, kind)) or not 1 <= len(name.strip()) <= 120:
        return False, "请提供已选 Mod 的准确名称和作者发布页。"
    if len(url) > 500 or url != url.strip() or any(ord(char) < 32 for char in url):
        return False, "作者发布页链接无效。"
    try:
        source = urlsplit(url)
        if source.scheme != "https" or not source.hostname or source.username or source.password or source.path in ("", "/"):
            return False, "请提供完整的 HTTPS 作者发布页。"
    except ValueError:
        return False, "作者发布页链接无效。"
    if kind not in {"dotnet_script", "dlc", "asi", "other", "unknown"}:
        return False, "Mod 类型无效。"
    details = {}
    for field, limit in (("version", 80), ("model_code", 120), ("install_notes", 1200)):
        value = arguments.get(field, "")
        if not isinstance(value, str) or len(value) > limit:
            return False, "安装资料格式有误或太长。"
        if value.strip():
            details[field] = value.strip()
    folder = control.ROOT / "mod-install-requests"
    folder.mkdir(exist_ok=True)
    request_id = uuid4().hex[:12]
    control.stable_json_write(folder / (request_id + ".json"), {
        "name": name.strip(), "source_url": url, "kind": kind, "at": time.time(), "status": "pending_review",
        **details,
    })
    messages = {"dlc": "此类新增 DLC 装好后需要重启 GTA。",
                "dotnet_script": "确认 ScriptHookVDotNet 和依赖兼容后，可尝试热重载。",
                "asi": "ASI 通常需要重启 GTA 才会生效。"}
    load = messages.get(kind, "具体加载方式要看作者说明和包内文件。")
    return True, f"已记录安装请求 {request_id}，等待桌面 Codex 检查安装。{load}"

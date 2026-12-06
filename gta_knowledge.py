"""Read-only reference lookups for the GTA V Story Mode phone."""

from functools import lru_cache
import json
from pathlib import Path
import re
import unicodedata

import control


TOPICS = {
    "controls": "键位与操作",
    "cheats": "原版 PC 故事模式秘籍",
    "places": "地图区域、地标和传送指引",
    "characters": "剧情人物和游戏人物模型",
    "missions": "任务、支线和收集",
    "tips": "驾驶、拍摄和玩法建议",
    "vehicles": "原版车辆模型",
    "weapons": "原版武器代码",
}
DATA = Path(__file__).resolve().parent / "docs"
MAX_RESULTS = 8


@lru_cache(maxsize=1)
def catalog():
    return tuple(row for name in ("gta-guide.json", "gta-index.json")
                 if (DATA / name).is_file()
                 for row in json.loads((DATA / name).read_text(encoding="utf-8")))


def normalized(text):
    return " ".join(re.findall(r"[^\W_]+", unicodedata.normalize("NFKC", text).casefold()))


def amount_of_match(row, query):
    title = normalized(row[1])
    aliases = [normalized(value) for value in row[2]]
    if query == title or query in aliases:
        return 40
    if query in title or any(query in alias for alias in aliases):
        return 25
    if any(len(alias) >= 2 and alias in query and (not alias.isascii() or f" {alias} " in f" {query} ")
           for alias in [title, *aliases]):
        return 20
    words = query.split()
    if len(words) > 1 and all(word in " ".join([title, *aliases]) for word in words):
        return 12
    if len(query) >= 3 and query in normalized(row[3]):
        return 5
    return 0


F3_KEYS = {
    "MenuKey": "打开菜单", "HideMenuKey": "隐藏菜单", "MenuKeyUp": "向上", "MenuKeyDown": "向下",
    "MenuKeyEnter": "确认", "MenuKeyBack": "返回上一级", "MenuKeyCancel": "关闭菜单",
    "MenuKeyScrollUp": "向右", "MenuKeyScrollDown": "向左",
    "MenuKeyQF": "切到右列", "MenuKeyQB": "切到左列",
}


def key_name(code):
    if 112 <= code <= 135:
        return f"F{code - 111}"
    if 96 <= code <= 105:
        return f"小键盘 {code - 96}"
    if 48 <= code <= 57 or 65 <= code <= 90:
        return chr(code)
    return {0: "未绑定", 8: "Backspace", 9: "Tab", 13: "Enter", 27: "Esc", 32: "空格",
            33: "Page Up", 34: "Page Down", 37: "←", 38: "↑", 39: "→", 40: "↓"}.get(code, f"虚拟键码 {code}")


def local_mod_keys(query):
    rows = []
    if any(word in query for word in ("f3", "trainer", "修改器", "简易修改器")):
        try:
            trainer = control.trainer_profile_text()
        except (control.ControlError, OSError):
            rows.append("本机 Simple Trainer 配置暂时不可读。")
        else:
            section = re.search(r"(?im)^\[KeyBindings\]\s*\n([\s\S]*?)(?=^\[|\Z)", trainer)
            if section:
                bindings = dict(re.findall(r"(?m)^(\w+)\s*=\s*(\d+)", section[1]))
                rows.append("本机 F3 配置：" + "，".join(f"{label} {key_name(int(bindings[key]))}"
                                                        for key, label in F3_KEYS.items() if key in bindings))
    if any(word in query for word in ("f9", "脚本控制台", "热载", "热重载", "scripthookvdotnet")):
        root = control.SETUP.get("game_dir")
        if root:
            try:
                config = (Path(root) / "ScriptHookVDotNet.ini").read_text(encoding="utf-8-sig")
            except OSError:
                pass
            else:
                binding = re.search(r"(?im)^\s*ConsoleKeyBinding\s*=\s*([A-Za-z0-9_+]+)", config)
                if binding:
                    rows.append(f"本机 SHVDN 脚本控制台键是 {binding[1]}。原版秘籍用 1 左边的键。")
    return rows


def lookup(topic, query=""):
    if topic != "all" and topic not in TOPICS:
        raise ValueError("未知知识主题")
    if not isinstance(query, str) or len(query) > 240:
        raise ValueError("请提供 240 字以内的 GTA 关键词。")
    term = normalized(query)
    rows = [row for row in catalog() if topic == "all" or row[0] == topic]
    if not term:
        counts = [f"{label} {sum(row[0] == key for row in rows)} 项" for key, label in TOPICS.items()
                  if topic in ("all", key)]
        return "、".join(counts) + "。请用具体地点、人物、按键、代码或玩法作关键词。"

    output = local_mod_keys(term) if topic in ("all", "controls") else []
    ranked = sorted(((amount_of_match(row, term), row) for row in rows), key=lambda pair: -pair[0])
    matches = [row for score, row in ranked if score > 0]
    if not matches and not output:
        return "本地 GTA 资料未命中。可换一个简称或英文名称，或核对可靠资料后再回答。请勿猜测键位、模型、坐标或解锁条件。"
    for row in matches[:MAX_RESULTS]:
        output.append(f"{row[1]}：{row[3]}")
    if len(matches) > MAX_RESULTS:
        output.append(f"匹配 {len(matches)} 条。可继续按具体名称查询。")
    links = list(dict.fromkeys(row[4] for row in matches[:MAX_RESULTS] if row[4]))
    if links:
        output.append("资料出处：" + "、".join(links))
    if any(row[0] == "controls" for row in matches[:MAX_RESULTS]):
        output.append("原版键位为 PC 默认 QWERTY。改过键位时以 GTA 暂停菜单 → 设置 → 键位绑定为准。")
    if any(row[0] in {"characters", "vehicles", "weapons"} and row[4].startswith("https://github.com/DurtyFree")
           for row in matches[:MAX_RESULTS]):
        output.append("模型索引覆盖多个游戏版本，能否在当前传承版故事模式使用，以本机模型与游戏回执为准。")
    return "\n".join(output)[:5000]

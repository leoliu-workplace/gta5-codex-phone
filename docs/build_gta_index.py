"""Build the compact query index from saved, public GTA V reference data."""

import json
from pathlib import Path
import re
import sys


CFX = "https://docs.fivem.net/docs/game-references/"
DUMP = "https://github.com/DurtyFree/gta-v-data-dumps/blob/master/"
CHEATS = "https://www.gtabase.com/grand-theft-auto-v/gta-5-cheats-pc-full-list-of-cheat-codes"
PC_CODES = """PAINKILLER|角色无敌|五分钟，无敌，人物无敌，金刚不坏|持续约五分钟。
TURTLE|生命和护甲全满|加血，满血，护甲，回血，生命|补满角色生命和护甲。
TOOLUP|获得武器和弹药|给武器，武器包，补弹药，武器秘籍|给一套武器和一批弹药。
FUGITIVE|提升通缉|加星，提高通缉，通缉等级|提升一级。
LAWYERUP|降低通缉|消星，去通缉，降星，消除警星|降低一级，可重复输入。
POWERUP|补充特殊能力|特殊能力，充能，技能条|补满当前角色的特殊能力。
CATCHME|快速跑步|快跑，跑得快，跑速|提高跑步速度。
GOTGILLS|快速游泳|游泳，快游，游得快|提高游泳速度。
SKYDIVE|获得降落伞|降落伞，伞包|给当前角色一把降落伞。
SLOWMO|慢动作|全局慢动作，慢放，子弹时间|重复输入调整效果级别。
DEADEYE|慢动作瞄准|慢速瞄准，慢镜瞄准|减慢瞄准时的时间，重复输入调整级别。
LIQUOR|醉酒模式|喝醉，喝酒|使当前角色进入醉酒状态。
HOPTOIT|超级跳跃|高跳，跳很高，超级跳|提高跳跃高度，长按跳跃键可跳更高。
FLOATER|月球重力|低重力，轻重力|降低重力。
SKYFALL|从空中坠落|空降，高空坠落|把角色送到空中自由下落。
SNOWDAY|车辆打滑|车打滑，低抓地，漂移秘籍|降低道路驾驶抓地力。
HOTHANDS|爆炸近战|爆炸拳，爆炸拳头|近战击中时产生爆炸效果。
HIGHEX|爆炸子弹|爆炸弹，爆裂弹|射击产生爆炸效果。
INCENDIARY|火焰子弹|燃烧弹，火焰弹|射击可点燃目标。
MAKEITRAIN|切换天气|调天气，下雨，改变天气|依次切换不同天气。
BANDIT|召唤 BMX|bmx，自行车，单车|召唤 BMX 自行车。
BUZZOFF|召唤 Buzzard|buzzard，小型武装直升机，秃鹰，直升机秘籍|召唤 Buzzard。应留够空间。
HOLEIN1|召唤 Caddy|caddy，高尔夫球车|召唤高尔夫球车。
COMET|召唤原版 Comet|comet2，comet，康美特|召唤原版 Comet 跑车。
FLYSPRAY|召唤 Duster|duster，农药机，喷药机|召唤 Duster 农用飞机。
BARNSTORM|召唤 Mallard|mallard，特技飞机|召唤 Mallard 特技机。
ROCKET|召唤 PCJ-600|pcj 600，公路摩托|召唤 PCJ-600 摩托。
RAPIDGT|召唤 Rapid GT|rapid gt，rapidgt|召唤 Rapid GT 跑车。
OFFROAD|召唤 Sanchez|sanchez，越野摩托|召唤 Sanchez 越野摩托。
VINEWOOD|召唤 Stretch|加长礼车，加长豪车，stretch|召唤 Stretch 加长礼车。
TRASHED|召唤 Trashmaster|垃圾车，trashmaster|召唤垃圾车。
EXTINCT|召唤 Dodo|dodo，渡渡鸟，水上飞机|先在故事模式解锁该载具。
DEATHCAR|召唤 Duke O’Death|duke o death，死亡公爵|先在故事模式解锁该载具。
BUBBLES|召唤 Kraken|kraken，海怪潜艇，潜水艇|先在故事模式解锁该载具。"""

ZONE_ALIASES = {
    "ALAMO": ["阿拉莫海"], "AIRP": ["洛圣都国际机场", "机场"], "BEACH": ["威斯普奇海滩"],
    "CHIL": ["好麦坞山"], "DESRT": ["大塞诺拉沙漠", "塞诺拉沙漠"], "DOWNT": ["市中心"],
    "DELPE": ["德尔佩罗"], "DELBE": ["德尔佩罗海滩"], "GRAPES": ["葡萄籽", "葡萄籽镇"],
    "LAGO": ["桑库多湖"], "MTCHIL": ["奇力耶德山", "千年山"], "MIRR": ["镜子公园", "镜湖公园"],
    "PALETO": ["佩立托湾", "佩利托湾"], "PBOX": ["碉堡山", "皮尔博克斯山"],
    "ROCKF": ["罗克福德山", "洛克福德山"], "SANDY": ["桑迪海岸"], "STRAW": ["草莓区"],
    "TATAMO": ["塔塔维昂山"], "VCANA": ["威斯普奇运河"], "ZANCUDO": ["桑库多堡", "军事基地"],
    "ISHEIST": ["佩里科岛", "小岛抢劫"],
}


def pipe_rows(source):
    for line in source.read_text(encoding="utf-8-sig").splitlines():
        if re.match(r"^\|\s*\d+\s*\|", line) and line.count("|") == 5:
            yield [item.strip().replace("\\_", "_").replace("\\[", "[") for item in line.strip()[1:-1].split("|")]


def labels(fields):
    fields = fields or {}
    return list(dict.fromkeys(fields[key] for key in ("SimplifiedChinese", "TraditionalChinese", "English")
                              if fields.get(key) and fields[key] not in {"NULL", "NULL_LABEL"}))


def list_records(source):
    for number, name, keyboard, controller in pipe_rows(source / "controls.md"):
        yield ["controls", name, [name.removeprefix("INPUT_").replace("_", " ")],
               f"编号 {number}。默认 PC 键鼠：{keyboard}。Xbox 手柄：{controller}。按键取决于当前操作场景。", CFX + "controls/"]

    zones = {}
    for _, _, code, name in pipe_rows(source / "zones.md"):
        if code and name:
            zones.setdefault(code, set()).add(name)
    for code, names in sorted(zones.items()):
        title = sorted(names)[0]
        extra = "。GTA Online 的岛屿，传承版原版故事地图中不可直接到达" if code == "ISHEIST" else ""
        yield ["places", title, [code, *sorted(names), *ZONE_ALIASES.get(code, [])], f"游戏区域代码 {code}{extra}。",
               CFX + "zones/"]

    mappings = [("peds", "characters", "TranslatedDirectorName", "Pedtype"),
                ("vehicles", "vehicles", "DisplayName", "Class"), ("weapons", "weapons", "TranslatedLabel", "Category")]
    for file, topic, name_key, class_key in mappings:
        filename = file + ".json"
        seen = set()
        for item in json.loads((source / filename).read_text(encoding="utf-8-sig")):
            code = item["Name"].casefold()
            if code in seen:
                continue
            seen.add(code)
            names = labels(item.get(name_key))
            title = " / ".join(names[:1] + [names[-1]] if len(names) > 1 else names) or code
            category = item.get(class_key)
            parts = [f"游戏模型或代码 {code}"]
            if category and category != "None":
                parts.append("类型 " + str(category))
            if item.get("DlcName"):
                parts.append("数据包 " + item["DlcName"])
            yield [topic, title, [code, *names], "，".join(parts) + "。", DUMP + filename]

    dial = str.maketrans("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "22233344455566677778889999")
    for line in PC_CODES.splitlines():
        code, title, aliases, note = line.split("|")
        number = code.translate(dial)
        yield ["cheats", title, [code, *aliases.split("，")], f"键盘代码 {code}，手机拨号 1-999-{number}。{note}", CHEATS]
    yield ["cheats", "进入导演模式", ["jrtalent", "导演模式", "电影模式", "director mode"],
           "可通过 Rockstar 编辑器进入，也可在故事模式输入 JRTALENT。受任务、通缉状态和当前活动限制。",
           "https://www.powerpyx.com/gta-v-all-cheats-list/"]
    yield ["cheats", "黑色手机彩蛋", ["black cellphone", "黑色手机", "黑手机", "empdrop"],
           "用角色手机拨 1-999-367-3767。这是游戏内彩蛋。",
           "https://www.powerpyx.com/gta-v-all-cheats-list/"]


if __name__ == "__main__":
    output = Path(__file__).with_name("gta-index.json")
    rows = list(list_records(Path(sys.argv[1])))
    output.write_text("[\n" + ",\n".join(json.dumps(row, ensure_ascii=False) for row in rows) + "\n]\n", encoding="utf-8")
    print(f"Wrote {len(rows)} GTA reference records")

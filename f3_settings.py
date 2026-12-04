"""Read F3 preferences and make explicit, reversible updates to its two INI files."""
import re
from pathlib import Path
from tempfile import NamedTemporaryFile, mkdtemp

DEFAULT_SWITCHES = """
EnabledOnStartup Speed_Km Speed_M Digits FastSwim FastRun SuperJump HideHud
ExplosiveAmmo ExplosiveMelee VehicleRockets No_Reload UnlimitedAmmo FreezeWeather
WindEnabled CarGDamage CarGVisual CarGTyres CarGBWheels CarGBDoors CarGBullet
CarGFire CarGExplosion CarGCollision CarGMelee CarGSeatB CarGBSeatB CarGDrag
CarGShot CarGRepair VehicleHDisplay SilenceAlarm ControllerEnabled UnlimitedParachute
MesAboveMinimap LowerCar PowerMult TorqueMult AimTime DriveTime WeaponDamage MpMap
""".split()
OPTIONS = {
    "Defaults": {
        **{key: (0, 1) for key in DEFAULT_SWITCHES},
        "MenuFont": (0, 6), "Weather": (0, 13), "MessageDuration": (1, 30),
        **{prefix + str(channel): (0, 255)
           for prefix in ("MenuColor", "HighLightColor", "ClockColor", "SpeedoColor", "CoordsColor")
           for channel in (1, 2, 3)},
    },
    "BodyGuards": {
        **{key: (0, 1) for key in
           ("GodMode", "DriveByWeapon", "AddBlip", "DropWeapon", "AutoDrive", "FollowDriver")},
        "PedHealth": (1, 1000), "PedMoney": (0, 100000),
        "DrivingSpeed": (3, 40), "RandomMin": (0, 115), "RandomMax": (0, 115),
        "Weapon": (0, 116),
    },
}
PUBLIC_SECTIONS = ("Defaults", "BodyGuards", "KeyBindings")
_HEADER = re.compile(rb"(?mi)^\[([A-Za-z0-9_]+)\][ \t]*\r?$")
_SETTING = re.compile(rb"(?m)^([A-Za-z][A-Za-z0-9_ ]*)[ \t]*=[ \t]*([^\r\n]*)")
_NUMBER = re.compile(rb"-?(?:\d+(?:\.\d+)?|\.\d+)")


def bounds(raw, section):
    matches = list(_HEADER.finditer(raw))
    for index, match in enumerate(matches):
        if match[1].decode("ascii").casefold() == section.casefold():
            return match.end(), matches[index + 1].start() if index + 1 < len(matches) else len(raw)
    raise ValueError(f"F3 配置里找不到 [{section}]。")


def entries(raw, section, duplicates=None):
    start, stop = bounds(raw, section)
    values = {}
    for match in _SETTING.finditer(raw, start, stop):
        key = match[1].decode("ascii").strip()
        value = match[2].split(b"//", 1)[0].rstrip()
        if key.casefold() in values:
            if duplicates is None:
                raise ValueError(f"F3 配置中的 {key} 重复。")
            duplicates.add(key.casefold())
            continue
        values[key.casefold()] = (key, value, match.start(2), match.start(2) + len(value))
    return values


def replace_values(raw, section, replacements):
    duplicates = set()
    indexed = entries(raw, section, duplicates)
    edits = []
    for key, value in replacements.items():
        current = indexed.get(key.casefold())
        if key.casefold() in duplicates:
            raise ValueError(f"F3 配置中 {section}.{key} 存在重复值。")
        if not current or not _NUMBER.fullmatch(current[1]):
            raise ValueError(f"F3 配置中的 {section}.{key} 缺失或格式异常。")
        edits.append((current[2], current[3], value))
    for start, stop, value in sorted(edits, reverse=True):
        raw = raw[:start] + value + raw[stop:]
    return raw


def atomic_write(path, data):
    with NamedTemporaryFile(dir=path.parent, prefix=path.name + ".", delete=False) as stream:
        temporary = Path(stream.name)
        stream.write(data)
    try:
        temporary.replace(path)
    finally:
        temporary.unlink(missing_ok=True)


def save_to_profiles(profiles, backups, replacements, section):
    original = {path: path.read_bytes() for path in profiles}
    prepared = {path: replace_values(data, section, replacements) for path, data in original.items()}
    if prepared == original:
        return
    backups.mkdir(parents=True, exist_ok=True)
    backup = Path(mkdtemp(prefix="ini-", dir=backups))
    for index, path in enumerate(profiles):
        (backup / f"{index}-{path.name}").write_bytes(original[path])
    changed = []
    try:
        for path in profiles:
            if original[path] == prepared[path]:
                continue
            if path.read_bytes() != original[path]:
                raise ValueError("写入期间 F3 配置发生变化，请重试。")
            atomic_write(path, prepared[path])
            changed.append(path)
            if path.read_bytes() != prepared[path]:
                raise OSError("未能核对保存的 F3 配置")
    except BaseException:
        for path in reversed(changed):
            if path.read_bytes() == prepared[path]:
                atomic_write(path, original[path])
        raise


def operate(profiles, backups, mode, section=None, key=None, value=None, index=None, coordinates=None):
    if mode == "save_teleport":
        if type(index) is not int or not 1 <= index <= 90 or coordinates is None:
            raise ValueError("请明确指定要覆盖的 F3 传送槽编号 1 到 90。")
        page, slot = divmod(index - 1, 10)
        section = f"Teleport{page + 1}Slot{slot}"
        save_to_profiles(profiles, backups, dict(zip("xyz", coordinates)), section)
        return f"已把当前位置写入 F3 第 {index} 个传送槽，原槽名保留。电话可以立即用新坐标；F3 菜单下次启动游戏时读取。"

    section = next((name for name in PUBLIC_SECTIONS
                    if name.casefold() == (section or "Defaults").casefold()), None)
    if section is None:
        raise ValueError("可查询 F3 的 Defaults、BodyGuards 或 KeyBindings。")
    duplicates = set()
    current = entries(profiles[0].read_bytes(), section, duplicates)
    if mode == "list":
        needle = (key or "").casefold()
        rows = [f"{name}=重复定义" if canonical in duplicates else f"{name}={value.decode('ascii')}"
                for canonical, (name, value, _, _) in current.items()
                if needle in canonical and _NUMBER.fullmatch(value)]
        return f"{section} 共 {len(rows)} 个匹配项。" + ("；".join(rows[:28]) if rows else "可换关键词查询。")
    if not isinstance(key, str) or key.casefold() not in current:
        raise ValueError("请提供 F3 配置里的确切设置名，可先按关键词查询。")
    if key.casefold() in duplicates:
        raise ValueError(f"F3 配置中 {section}.{key} 存在重复定义，无法确定唯一设置。")
    found = current[key.casefold()]
    if mode == "read":
        if not _NUMBER.fullmatch(found[1]):
            raise ValueError("这项配置不属于可返回的数字设置。")
        return f"F3 配置 {section}.{found[0]} 当前为 {found[1].decode('ascii')}。"
    if mode != "write":
        raise ValueError("请选择查询、列出或保存配置。")
    options = OPTIONS.get(section, {})
    canonical = next((name for name in options if name.casefold() == key.casefold()), None)
    if canonical is None:
        raise ValueError("该设置没有经过验证的写入范围，可从电话查询。")
    lo, hi = options[canonical]
    if type(value) is not int or not lo <= value <= hi:
        raise ValueError(f"{canonical} 的数值范围为 {lo} 到 {hi}。")
    if canonical == "RandomMin" and value > int(current["randommax"][1]):
        raise ValueError("随机武器的最小编号不能大于当前最大编号。")
    if canonical == "RandomMax" and value < int(current["randommin"][1]):
        raise ValueError("随机武器的最大编号不能小于当前最小编号。")
    save_to_profiles(profiles, backups, {canonical: str(value).encode("ascii")}, section)
    return f"已保存 F3 配置 {section}.{canonical}={value}，下次启动游戏时由 F3 读取。"

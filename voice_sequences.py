import re
import threading

import control

DEFAULT_NAMES = {"npc": "last_npc", "car": "last_car", "trip": "last_trip"}
REF_FIELDS = {"npc_ref": "npc", "car_ref": "car", "trip_ref": "trip"}
NPC_ACTIONS = {"npc_select", "npc_companion", "npc_task", "npc_option", "npc_animation",
               "clothing", "clothing_info", "prop_clothing", "weapon_option", "walk_style"}
CAR_ACTIONS = set("""
color plate repair wash flip vehicle_god engine lock siren vehicle_doors vehicle_lights
vehicle_info vehicle_mod vehicle_toggle_mod vehicle_max livery wheel_type window_tint
vehicle_neon vehicle_style_color vehicle_speed seat vehicle_option autopilot_start
""".split())
NAME_PATTERN = re.compile(r"[a-z][a-z0-9_]{0,23}")
KEY_PATTERN = re.compile(r"[a-f0-9]{32}")

def product(step):
    action = step["action"]
    if action == "ped_spawn":
        return "npc"
    if action in {"spawn", "spawn_random"} or action == "preset_load" and step.get("model") == "vehicle":
        return "car"
    if action == "autopilot_start":
        return "trip"
    return None

def accepts_ref(step, kind):
    action = step["action"]
    if kind == "npc":
        return action in NPC_ACTIONS and step.get("target") not in {"all_spawned", "player"}
    if kind == "trip":
        return action == "autopilot_wait"
    return (action in CAR_ACTIONS or
            action == "npc_task" and step.get("text") in {"ride", "leave"} or
            action == "guard_task" and step.get("text") == "board" or
            action == "object_transform" and step.get("text") == "attach_vehicle" or
            action == "preset_save" and step.get("model") == "vehicle")

def required_phase(step):
    action, task = step["action"], step.get("text")
    if action == "autopilot_wait":
        return "arrived"
    if action in {"npc_task", "guard_task"} and task == "dance":
        return "playing"
    if action == "npc_task":
        return {"ride": "seated", "leave": "outside"}.get(task)
    return None

class VoiceSequence:
    """Bindings persist across tool submissions for one phone call."""

    def __init__(self):
        self.bindings = {}
        self.instance = None
        self.lock = threading.Lock()

    def plan(self, actions):
        available = {key: kind for key, (kind, _) in self.bindings.items()}
        for index, step in enumerate(actions, 1):
            if not isinstance(step, dict) or not isinstance(step.get("action"), str) or step["action"] not in control.CATALOG:
                raise control.ControlError(f"第 {index} 步的游戏动作无效。")
            if set(step) - (control.INTENT_FIELDS.keys() | {"action", "remember_as"}):
                raise control.ControlError(f"第 {index} 步含有未知参数。")
            control.validate_fields({k:v for k,v in step.items() if k in control.INTENT_FIELDS})
            for field, kind in REF_FIELDS.items():
                alias = step.get(field)
                if alias is not None and (available.get(alias) != kind or not accepts_ref(step, kind)):
                    raise control.ControlError(f"第 {index} 步找不到适用的对象引用 {alias}。")
            nickname = step.get("remember_as")
            kind = product(step)
            if nickname is not None:
                if (not isinstance(nickname, str) or not NAME_PATTERN.fullmatch(nickname) or
                        nickname in DEFAULT_NAMES.values() or nickname in available or
                        nickname == "companion" or kind is None):
                    raise control.ControlError(f"第 {index} 步需要为新召唤的对象指定一个未用过的英文别名。")
                available[nickname] = kind
            if kind is not None:
                available[DEFAULT_NAMES[kind]] = kind
            if step["action"] == "npc_companion":
                if step.get("enabled"):
                    available["companion"] = "npc"
                else:
                    available.pop("companion", None)

    def run(self, actions, token, connection, log):
        if not isinstance(actions, list) or not 1 <= len(actions) <= 8:
            return False, "请提供一至八个明确的游戏动作。"
        with self.lock:
            try:
                snapshot = control.state()
                instance = (snapshot["pid"], snapshot.get("bridge_instance"))
                if snapshot.get("backend_actions", 1) < 11:
                    raise control.ControlError("请启动加载了新版游戏桥的传承版故事模式。", code="bridge-upgrade")
                if instance != self.instance:
                    self.bindings.clear()
                    self.instance = instance
                self.plan(actions)
            except control.ControlError as error:
                return False, str(error)
            replies = []
            # Legacy target=last refers to the previous ordinary spawn in this batch when present.
            batch_npc = None
            for index, original in enumerate(actions, 1):
                try:
                    if (connection is not None and not connection.is_set()) or not control.session_valid(token):
                        raise control.ControlError("通话断开，余下操作已取消。", code="call-ended")
                    step = dict(original)
                    name = step.pop("remember_as", None)
                    for field in REF_FIELDS:
                        if step.get(field) is not None:
                            step[field] = self.bindings[step[field]][1]
                    action = step["action"]
                    if action in NPC_ACTIONS and step.get("npc_ref") is None:
                        if step.get("target") == "last" and batch_npc:
                            step["npc_ref"] = batch_npc
                        elif step.get("target") == "companion" and "companion" in self.bindings:
                            step["npc_ref"] = self.bindings["companion"][1]
                    if action == "autopilot_wait" and step.get("trip_ref") is None and "last_trip" in self.bindings:
                        step["trip_ref"] = self.bindings["last_trip"][1]
                    receipt = control.execute_intent(step, token, with_receipt=True)
                    expected = required_phase(step)
                    if expected and receipt.get("phase") != expected:
                        raise control.ControlError("游戏还没确认这个动作的最终状态。")
                    kind = product(step)
                    if kind is not None:
                        key = receipt.get("reference")
                        if (not isinstance(key, str) or not KEY_PATTERN.fullmatch(key) or
                                receipt.get("reference_kind") != kind):
                            raise control.ControlError(receipt["message"] + " 未拿到可供下一步使用的对象编号。")
                        self.bindings[DEFAULT_NAMES[kind]] = (kind, key)
                        if name:
                            self.bindings[name] = (kind, key)
                        if kind == "npc":
                            batch_npc = key
                    if action == "bodyguard":
                        batch_npc = None
                    if action == "npc_companion":
                        key = receipt.get("reference")
                        if receipt.get("reference_kind") == "companion" and isinstance(key, str) and KEY_PATTERN.fullmatch(key):
                            self.bindings["companion"] = ("npc", key)
                        else:
                            self.bindings.pop("companion", None)
                    replies.append(f"{index}. {receipt['message']}")
                    log(f"codex-live-command-result action={action}")
                except control.ControlError as error:
                    log(f"codex-live-action-failed action={original['action']} reason={error.code}")
                    replies.append(f"第 {index} 步停止。{error}")
                    return False, " ".join(replies)
            return True, " ".join(replies)

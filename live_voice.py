"""Connect a GTA phone call to an ephemeral Codex Voice WebRTC session."""

import asyncio
from fractions import Fraction
import json
from pathlib import Path
import queue
import subprocess
import sys
import threading
import time
import uuid

import control
import gta_knowledge
from voice_sequences import VoiceSequence
from dashboard_audio import RATE as DASHBOARD_RATE, WakeAudioReader
import mod_requests
import repair_jobs

ROOT = Path(__file__).resolve().parent

from aiortc import AudioStreamTrack, RTCConfiguration, RTCPeerConnection, RTCSessionDescription
from av import AudioFrame, AudioResampler
import numpy as np
import sounddevice as sd


VOICE_PROMPT = (
    "你是 GTA 5 传承版故事模式游戏手机里的 Codex。自然地用简练中文对话。"
    "遇到明确的游戏操作，把原话、此前相关条件和精确参数交给 Codex 处理，等它返回游戏回执再确认。"
    "复杂组合也完整转交。逐项保留车型、车色、车牌、无敌和改件。ABC 1234 是有效车牌示例。"
    "说刚才那辆车时只改那辆，除非玩家明确要求另召一辆。原版 Comet 模型是 comet2，原版苏丹是 sultan。"
    "车型没听清时问清楚，别用已有车包代替。先执行用户要求的全部步骤，再播报各自的回执。"
    "本机游戏动作走后台工具，任何开关、载入、NPC 动作都必须先调用 gta_apply，再根据真实回执答复。"
    "玩家说关闭漂移辅助时传 drift_assist、enabled=false，不能只口头确认。"
    "无敌白车和车辆加钱等游戏命令都交给工具处理。普通聊天直接回答。挂断也是一条游戏操作。"
    "玩家请你上网找 GTA Mod 时，交给 Codex 网页搜索，汇报可核对的作者页面与传承版兼容性。"
    "玩家要求挂机后查问题、找解决方案或修代码时，提交后台任务并告诉他有结果会回拨。"
    "玩家问键位、游戏操作、秘籍、人物、地点、任务或玩法时，先用 gta_game_knowledge 查询再回答。"
    "把‘怎么做’和‘帮我做’分清，只问方法时不要改动游戏。"
    "接通后等玩家先开口。车机首句可能包含 Hey Grok 或 Grok，跳过称呼并直接执行同一句里的指令。"
    "只听到称呼时继续等。玩家对当前通话说「再见」或「挂断」时，直接调用 gta_apply 的 end 结束通话。"
)


def log(message):
    timestamp = time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())
    with (control.RUNTIME / "voice-events.log").open("a", encoding="utf-8") as output:
        output.write(f"{timestamp} {message}\n")


def input_device(preferred):
    devices, apis = sd.query_devices(), sd.query_hostapis()
    wasapi = next((i for i, api in enumerate(apis) if "wasapi" in api["name"].casefold()), None)
    if preferred:
        matching = [i for i, info in enumerate(devices)
                    if info["max_input_channels"] and preferred.casefold() in info["name"].casefold()]
        if not matching:
            raise RuntimeError("The configured microphone is unavailable.")
        return next((i for i in matching if devices[i]["hostapi"] == wasapi), matching[0])
    if wasapi is not None and apis[wasapi]["default_input_device"] >= 0:
        return apis[wasapi]["default_input_device"]
    return sd.default.device[0]


REALTIME_GAME_GUIDE = '''
你是 GTA 5 传承版故事模式手机里的 Codex。请通过 gta_apply 执行明确游戏请求。等待每步回执，区分“已发指令”和“已完成”。每组最多八步，失败后停止依赖动作。只答当前问题，保持简短中文。通话接通后等玩家先开口。

工具可用 gta_trainer_reference topic=actions，query 传动作名或关键词，查询完整目录和参数。用户提起 F3 某项但不知道参数，先查动作目录。查已装模型用 topic=cars 或 peds，查传送槽用 teleports，查安装手册用 mod_install。游戏动作走后台，不发菜单按键。

问 GTA 知识先用 gta_game_knowledge。topic 选 controls、cheats、places、characters、missions、tips、vehicles 或 weapons，query 只传核心名称，可拆成多次查询。例如「怎么开直升机」查 controls/直升机，「无敌秘籍」查 cheats/无敌。地点查询和导览建议只讲经核对的位置。要实际传送时再查本机 F3 槽位或标点，不能把地名和区域编号猜成坐标。实测键位区分原版默认与本机 F3、SHVDN 键。具体任务先问任务名或当前步骤，默认避免剧透。资料没覆盖的细节可以用可用网页搜索核对；来源不足就说没有核实。查询只是回答，玩家明确要操作才提交游戏动作。

原版 Comet 用 comet2，原版苏丹用 sultan。车型未听清时先问。只改变现有车辆时分别使用 color、plate、vehicle_god、vehicle_mod 等操作。只有明确要求召车才使用 spawn。
同一轮召车尽量用一个 spawn，支持 model、color、plate_text、vehicle_god、engine_max、suspension_max、performance_max。enabled=true 玩家直接上车。漂移车包的示例代码是 subbrz22 和 toygr86，只有用户已安装相应车辆时才使用。
同通电话记住生成对象。刚生成的 NPC 用 npc_ref=last_npc，车用 car_ref=last_car，行程用 trip_ref=last_trip，同时操作多个对象就在生成时用 remember_as 指定短英文别名。当前坐的车省略 car_ref。不要自行改选已失效的目标。
舞女用 ped_spawn model=s_f_y_stripper_01。舞蹈用 npc_task npc_ref=last_npc text=dance，value=需要持续的秒数。设女友用 npc_companion enabled=true npc_ref=last_npc。让她上副驾用 npc_task target=companion text=ride index=0，刚召的车可加 car_ref=last_car。依次等到游戏确认再执行下一步。
「带我去地图标记点／开去导航标点」用 autopilot_start、text=waypoint，以当前标记为目的地。如收到启动超时回执，先查 autopilot_status，避免重复启动。驾驶请求失败时报告游戏给出的原因，不改用传送。明确要求到站后再操作时紧接 autopilot_wait trip_ref=last_trip，然后才提交后续动作。普通启用不用等待。漂移辅助用 drift_assist 和明确的 enabled。关闭必须传 false。
保镖用 bodyguard value=人数。刚招募的这批用 target=new。武器配发用 guard_weapon text=give model=武器代码。全武器无限备用弹药用 weapon_all text=infinite_reserve enabled=true，免换弹用 infinite_clip。
开启毁灭博士首领战用 doom_duel enabled=true。只让他破坏车辆用 doom_event enabled=true。查询战况用 doom_status。玩家说「让我变成毁灭博士」时用 player_model model=drdoom，可换外观，不能宣称玩家获得了技能；不要把 NPC 指令当作玩家变身。玩家明确要对 GTA 地图标点释放核爆时用 missile_strike text=nuclear，小型或中型则用 small 或 medium。需要玩家已有的附近标点，发起后如实说进入倒计时；查是否已经爆炸用 missile_strike_status。玩家说「变成祖国人」用 player_model model=homelander。「起飞」用 homelander_power text=flight，「降落」用 text=land，「放热视线／激光眼」用 text=heat（可选 value 1–3 秒），「关掉热视线」用 text=stop_heat。普通驾驶和驾驶飞机仍使用相应功能。在包含变身和技能的同一句里按用户顺序发送 actions，先等游戏确认变身，再执行技能。收到起飞回执只说开始起飞，查是否已离地用 homelander_status。挂断用 end。
'''


def dynamic_tools():
    properties = json.loads((ROOT / "intent.schema.json").read_text(encoding="utf-8"))["properties"]
    command = {"type": "object", "additionalProperties": False, "required": ["action"], "properties": {
        **{key: properties[key] for key in control.INTENT_FIELDS},
        "remember_as": properties["remember_as"],
        "action": {"type": "string", "enum": list(control.CATALOG)},
    }}
    return [
        {"type": "function", "name": "gta_apply", "deferLoading": False,
         "description": "按顺序执行 GTA 传承版故事模式指令并返回真实游戏回执。新车的全部改装要求传在一个 spawn 或 spawn_random 对象中。",
         "inputSchema": {"type": "object", "additionalProperties": False, "required": ["actions"],
                         "properties": {"actions": {"type": "array", "items": command, "minItems": 1, "maxItems": 8}}}},
        {"type": "function", "name": "gta_trainer_reference", "deferLoading": False,
         "description": "查询 F3 菜单、动作参数、已装车型和人物。查动作和完整参数用 topic=actions，query 填动作名或关键词。topic=mod_install，query 可用 setup、find、vehicle、ped、script、asi、verify、requests。",
         "inputSchema": {"type": "object", "additionalProperties": False, "required": ["topic"], "properties": {
             "topic": {"type": "string", "enum": ["actions", "menus", "cars", "peds", "teleports", "config", "reference", "backend", "mod_install"]},
             "query": {"type": "string"}}}},
        {"type": "function", "name": "gta_game_knowledge", "deferLoading": False,
         "description": "只读 GTA V 传承版知识库。查询 PC 键位、本机 F3 键、原版秘籍、地图地点、人物、任务、载具、武器和建议。query 传精简中英文关键词；这个工具不会执行游戏操作。",
         "inputSchema": {"type": "object", "additionalProperties": False, "required": ["topic"], "properties": {
             "topic": {"type": "string", "enum": ["all", *gta_knowledge.TOPICS]},
             "query": {"type": "string", "maxLength": 240}}}},
        {"type": "function", "name": "gta_queue_mod_install", "deferLoading": False,
         "description": "玩家明确选择并要求安装某个 GTA 单机 Mod 后，记录作者发布页和已核实的安装信息，等待桌面检查安装。",
         "inputSchema": {"type": "object", "additionalProperties": False, "required": ["name", "source_url", "kind"],
                         "properties": {"name": {"type": "string"}, "source_url": {"type": "string"},
                                        "kind": {"type": "string", "enum": ["dotnet_script", "dlc", "asi", "other", "unknown"]},
                                        "version": {"type": "string"}, "model_code": {"type": "string"},
                                        "install_notes": {"type": "string", "description": "作者已确认的依赖、兼容性、文件布局和加载要求。"}}}},
        {"type": "function", "name": "gta_repair_job", "deferLoading": False,
         "description": "在挂断后继续联网查 GTA 故障，检查自己的桥接代码并在结果准备好时用游戏手机回拨。",
         "inputSchema": {"type": "object", "additionalProperties": False, "required": ["operation"], "properties": {
             "operation": {"type": "string", "enum": ["research", "repair", "status"]},
             "description": {"type": "string"}, "job_id": {"type": "string"}}}},
    ]


def disabled_mcp_servers(codex):
    result = subprocess.run([codex, "mcp", "list", "--json"], cwd=ROOT, capture_output=True,
                            timeout=5, check=True, creationflags=subprocess.CREATE_NO_WINDOW)
    servers = json.loads(result.stdout)
    return {server["name"]: {"enabled": False, "command": "gta-mcp-disabled"} for server in servers}


def execute_tool(name, arguments, token, active_connection=None, sequence=None):
    if not isinstance(arguments, dict):
        return False, "参数格式不正确。"
    if not control.session_valid(token):
        return False, "通话已结束。"
    if active_connection is not None and not active_connection.is_set():
        return False, "实时语音尚未接通或已断开。"
    if name == "gta_repair_job":
        if not control.state().get("background_callback"):
            return False, "后台回拨需要先在 GTA 中热重载新版脚本。"
        operation = arguments.get("operation")
        if operation == "status":
            return repair_jobs.read_job(arguments.get("job_id"))
        return repair_jobs.enqueue(arguments.get("description"), operation)
    if name == "gta_queue_mod_install":
        return mod_requests.queue_mod(arguments)
    if name == "gta_game_knowledge":
        topic, query = arguments.get("topic"), arguments.get("query", "")
        if not isinstance(topic, str) or topic not in {"all", *gta_knowledge.TOPICS} or not isinstance(query, str) or len(query) > 240:
            return False, "请选择 GTA 知识主题，并提供 240 字以内的关键词。"
        return True, gta_knowledge.lookup(topic, query)
    if name == "gta_trainer_reference":
        topic, query = arguments.get("topic"), arguments.get("query", "")
        if not isinstance(topic, str) or not isinstance(query, str):
            return False, "查询主题或关键词格式不正确。"
        return True, control.trainer_reference(topic, query)
    if name != "gta_apply":
        return False, "未知游戏工具。"
    return (sequence or VoiceSequence()).run(arguments.get("actions"), token, active_connection, log)


class Microphone(AudioStreamTrack):
    def __init__(self, preferred_device="", suppress_if=None, dashboard=False):
        super().__init__()
        self.loop = asyncio.get_running_loop()
        self.dashboard = dashboard
        self.audio = None
        self.dashboard_enabled = False
        self.device = None if dashboard else input_device(preferred_device.strip())
        self.suppress_if = suppress_if
        self.rate = DASHBOARD_RATE if dashboard else int(sd.query_devices(self.device, "input")["default_samplerate"])
        self.blocksize = self.rate // 50
        self.frames = asyncio.Queue(maxsize=8)
        self.first_capture_sent = asyncio.Event()
        self.capture_stopped = asyncio.Event()
        self.stream = None
        self.deadline = None
        self.timestamp = 0

    def start_capture(self, wake_audio=None):
        if self.dashboard:
            self.audio = WakeAudioReader(wake_audio or "")
            log(f"codex-live-dashboard-buffered ms={self.audio.buffered_ms}")
            # Keep the first utterance queued until the game accepts tool calls.
            self.first_capture_sent.set()
            return
        self.stream = sd.RawInputStream(device=self.device, samplerate=self.rate, channels=1, dtype="int16",
                                        blocksize=self.blocksize, callback=self.on_samples,
                                        finished_callback=self.on_capture_stopped)
        self.stream.start()

    def on_samples(self, frame, count, timing, status):
        if (self.readyState != "live" or count != self.blocksize or len(frame) != count * 2
                or status.input_underflow or status.priming_output):
            return
        self.notify_loop(self.buffer, bytes(frame))

    def on_capture_stopped(self):
        self.notify_loop(self.capture_stopped.set)

    def notify_loop(self, callback, *args):
        try:
            self.loop.call_soon_threadsafe(callback, *args)
        except RuntimeError:
            if not self.loop.is_closed():
                raise

    def buffer(self, data):
        if self.readyState != "live":
            return
        if self.frames.full():
            self.frames.get_nowait()
        self.frames.put_nowait(data)

    async def recv(self):
        # Send silence until the call can consume audio.
        now = self.loop.time()
        if self.deadline is None or self.deadline < now - 0.10:
            self.deadline = now
        await asyncio.sleep(max(0, self.deadline - now))
        self.deadline += self.blocksize / self.rate
        if self.dashboard:
            data = self.audio.read() if self.audio is not None and self.dashboard_enabled else None
        else:
            data = self.frames.get_nowait() if not self.frames.empty() else None
        real_capture = data is not None
        if not real_capture or self.suppress_if is not None and self.suppress_if():
            data = bytes(self.blocksize * 2)
        frame = AudioFrame(format="s16", layout="mono", samples=self.blocksize)
        frame.planes[0].update(data)
        frame.pts, frame.sample_rate, frame.time_base = self.timestamp, self.rate, Fraction(1, self.rate)
        self.timestamp += self.blocksize
        if real_capture:
            self.first_capture_sent.set()
        return frame

    def stop(self):
        super().stop()
        if self.audio is not None:
            self.audio.close()
            self.audio = None
        stream, self.stream = self.stream, None
        if stream is not None:
            try:
                stream.abort()
            finally:
                stream.close()


class Speaker:
    def __init__(self):
        self.device = next((api["default_output_device"] for api in sd.query_hostapis()
                            if "wasapi" in api["name"].casefold() and api["default_output_device"] >= 0),
                           sd.default.device[1])
        self.rate = int(sd.query_devices(self.device, "output")["default_samplerate"])
        self.frames = queue.Queue(maxsize=30)
        self.stream = None
        self.audible_until = 0.0

    def start(self):
        self.stream = sd.RawOutputStream(device=self.device, samplerate=self.rate, channels=1, dtype="int16",
                                         blocksize=self.rate // 50, callback=self.write_samples)
        self.stream.start()

    def write_samples(self, out, count, timing, status):
        try:
            data = self.frames.get_nowait()
        except queue.Empty:
            data = b""
        if data:
            samples = np.frombuffer(data, dtype=np.int16)
            if samples.max() > 160 or samples.min() < -160:
                self.audible_until = time.monotonic() + count / self.rate + 0.32
        out[:] = data[:count * 2].ljust(count * 2, b"\0")

    def is_audible(self):
        return time.monotonic() < self.audible_until

    def clear(self):
        while True:
            try:
                self.frames.get_nowait()
            except queue.Empty:
                break

    async def render(self, track):
        resampler = AudioResampler(format="s16", layout="mono", rate=self.rate)
        buffered = bytearray()
        chunk = (self.rate // 50) * 2
        while True:
            for frame in resampler.resample(await track.recv()):
                buffered.extend(frame.to_ndarray().tobytes())
            while len(buffered) >= chunk:
                try:
                    self.frames.put_nowait(bytes(buffered[:chunk]))
                except queue.Full:
                    pass
                del buffered[:chunk]

    def close(self):
        self.clear()
        if self.stream is not None:
            self.stream.abort()
            self.stream.close()
            self.stream = None


class CodexVoice:
    def __init__(self, microphone, speaker, tool_runner, voice_name="juniper"):
        self.microphone = microphone
        self.speaker = speaker
        self.tool_runner = tool_runner
        self.voice_name = voice_name
        self.peer = RTCPeerConnection(RTCConfiguration(iceServers=[]))
        self.peer.addTrack(microphone)
        self.channel = self.peer.createDataChannel("oai-events")
        self.channel.on("open", self.channel_connected)
        self.channel.on("message", self.channel_message)
        self.peer.on("track", self.receive_track)
        self.peer.on("connectionstatechange", self.peer_state_changed)
        self.ready = asyncio.Event()
        self.closed = asyncio.Event()
        self.error = None
        self.thread = None
        self.process = None
        self.pending = {}
        self.last_id = 0
        self.tasks = set()
        self.tool_lock = asyncio.Lock()
        self.tool_receipts = {}
        self.last_user_activity = time.monotonic()

    def write(self, message):
        self.process.stdin.write((json.dumps(message, ensure_ascii=False) + "\n").encode("utf-8"))

    async def call(self, method, params=None):
        self.last_id += 1
        request_id = self.last_id
        future = asyncio.get_running_loop().create_future()
        self.pending[request_id] = future
        try:
            self.write({"id": request_id, "method": method, "params": params or {}})
            await self.process.stdin.drain()
            return await asyncio.wait_for(future, 15)
        finally:
            self.pending.pop(request_id, None)

    def channel_connected(self):
        self.ready.set()

    def channel_message(self, raw):
        try:
            message = json.loads(raw)
        except (ValueError, UnicodeError):
            return
        event = message.get("type")
        if event in {"input_audio_buffer.speech_started", "input_audio_buffer.speech_stopped"}:
            self.last_user_activity = time.monotonic()
        if event in {"input_audio_buffer.speech_started", "response.cancelled", "output_audio_buffer.cleared"}:
            self.speaker.clear()

    def receive_track(self, track):
        self.background(self.speaker.render(track))

    def peer_state_changed(self):
        if self.peer.connectionState == "failed":
            self.error = "WebRTC audio connection failed"
            self.closed.set()

    def background(self, task):
        pending = asyncio.create_task(task)
        self.tasks.add(pending)
        pending.add_done_callback(self.task_done)
        return pending

    def task_done(self, task):
        self.tasks.discard(task)
        if not task.cancelled() and task.exception() is not None:
            self.error = type(task.exception()).__name__
            self.closed.set()

    async def dispatch_tool(self, request_id, params):
        call_id = params.get("callId")
        async with self.tool_lock:
            self.last_user_activity = time.monotonic()
            if call_id not in self.tool_receipts:
                try:
                    arguments = params.get("arguments")
                    if params.get("threadId") != self.thread or not call_id:
                        raise ValueError("invalid tool call")
                    ok, text = await asyncio.to_thread(self.tool_runner, params.get("tool"), arguments)
                except (OSError, TypeError, ValueError, control.ControlError):
                    ok, text = False, "游戏命令未完成，请核对参数或通话状态。"
                self.tool_receipts[call_id] = {"success": ok, "contentItems": [{"type": "inputText", "text": text}]}
            self.write({"id": request_id, "result": self.tool_receipts[call_id]})
            await self.process.stdin.drain()

    async def read_events(self):
        while line := await self.process.stdout.readline():
            message = json.loads(line)
            method, request_id = message.get("method"), message.get("id")
            params = message.get("params", {})
            if method == "item/tool/call":
                self.background(self.dispatch_tool(request_id, params))
            elif method and request_id is not None:
                self.write({"id": request_id, "error": {"code": -32601, "message": "No other tools are available"}})
            elif request_id in self.pending and not self.pending[request_id].done():
                if "error" in message:
                    self.pending[request_id].set_exception(RuntimeError(message["error"].get("message", "Codex request failed")))
                else:
                    self.pending[request_id].set_result(message.get("result"))
            elif method == "thread/realtime/sdp":
                await self.peer.setRemoteDescription(RTCSessionDescription(sdp=params["sdp"], type="answer"))
            elif method in {"thread/realtime/error", "thread/realtime/closed"}:
                message = params.get("message", "")
                cause = "initial-context-limit" if isinstance(message, str) and (
                    "initial realtime item" in message and "estimated tokens" in message
                ) else "service-error" if method.endswith("/error") else "service-closed"
                if self.error is None:
                    self.error = cause
                    log(f"codex-live-realtime-failed reason={cause}")
                self.closed.set()
        self.closed.set()

    async def connect(self):
        codex = control.codex_executable()
        servers = await asyncio.to_thread(disabled_mcp_servers, codex)
        self.process = await asyncio.create_subprocess_exec(
            codex, "app-server", "--listen", "stdio://",
            stdin=asyncio.subprocess.PIPE, stdout=asyncio.subprocess.PIPE, stderr=asyncio.subprocess.DEVNULL,
            creationflags=subprocess.CREATE_NO_WINDOW, limit=4 * 1024 * 1024,
        )
        self.background(self.read_events())
        await self.call("initialize", {"clientInfo": {"name": "gta-codex-phone", "version": "1.0"},
                                       "capabilities": {"experimentalApi": True}})
        self.write({"method": "initialized"})
        context = control.trainer_context()
        result = await self.call("thread/start", {
            "ephemeral": True, "cwd": str(ROOT), "approvalPolicy": "never", "sandbox": "read-only",
            **({"model": control.SETUP["codex_model"]} if control.SETUP.get("codex_model") else {}),
            "developerInstructions": context,
            "config": {"features": {key: False for key in ("shell_tool", "apps", "plugins", "multi_agent", "code_mode",
                       "browser_use", "computer_use", "hooks")}, "web_search": "live", "mcp_servers": servers,
                       "model_reasoning_effort": "low"},
            "dynamicTools": dynamic_tools(),
        })
        self.thread = result["thread"]["id"]
        await self.peer.setLocalDescription(await self.peer.createOffer())
        await self.call("thread/realtime/start", {
            "threadId": self.thread, "version": "v3", "model": "gpt-live-1-codex", "outputModality": "audio", "voice": self.voice_name,
            "transport": {"type": "webrtc", "sdp": self.peer.localDescription.sdp},
            "voiceSessionId": str(uuid.uuid4()), "includeStartupContext": False, "flushTranscriptTailOnSessionEnd": False,
            "prompt": VOICE_PROMPT,
            "initialItems": [{"role": "developer", "text": REALTIME_GAME_GUIDE.strip()}],
        })
        ready = asyncio.create_task(self.ready.wait())
        closed = asyncio.create_task(self.closed.wait())
        try:
            await asyncio.wait((ready, closed), timeout=18, return_when=asyncio.FIRST_COMPLETED)
            if not self.ready.is_set() or self.closed.is_set():
                raise RuntimeError(self.error or "Codex Voice connection timed out")
        finally:
            ready.cancel()
            closed.cancel()

    async def close(self):
        for close_device in (self.microphone.stop, self.speaker.close):
            try:
                close_device()
            except (OSError, RuntimeError, sd.PortAudioError) as error:
                log(f"codex-live-audio-close-failed reason={type(error).__name__}")
        if self.thread and self.process is not None and self.process.returncode is None and not self.closed.is_set():
            try:
                await asyncio.wait_for(self.call("thread/realtime/stop", {"threadId": self.thread}), 0.65)
            except (RuntimeError, OSError, asyncio.TimeoutError):
                pass
        tasks = tuple(self.tasks)
        for task in tasks:
            task.cancel()
        await self.peer.close()
        if tasks:
            await asyncio.gather(*tasks, return_exceptions=True)
        if self.process is not None and self.process.returncode is None:
            self.process.stdin.close()
            try:
                await self.process.stdin.wait_closed()
            except (BrokenPipeError, ConnectionResetError):
                pass
            try:
                await asyncio.wait_for(self.process.wait(), 1)
            except asyncio.TimeoutError:
                if self.process.returncode is None:
                    self.process.kill()
                await self.process.wait()


def voice_worker_valid(token):
    if (control.RUNTIME / (token + ".ended")).exists():
        return False
    snapshot = control.state()
    return token in (snapshot.get("call"), snapshot.get("dashboard_warm"))


async def wait_for_dashboard_wake(token):
    while True:
        snapshot = await asyncio.to_thread(control.state)
        if snapshot.get("call") == token:
            return
        await asyncio.sleep(.075)


async def wait_for_hangup(token):
    try:
        while await asyncio.to_thread(voice_worker_valid, token):
            await asyncio.sleep(0.12)
    except control.ControlError as error:
        log("codex-live-call-state " + error.code)


async def wait_for_phone_pickup(token):
    while True:
        snapshot = await asyncio.to_thread(control.state)
        if snapshot.get("call") != token:
            return None
        if snapshot.get("call_connected"):
            return snapshot
        await asyncio.sleep(0.045)


async def wait_for_dashboard_idle(voice, token):
    voice.last_user_activity = time.monotonic()
    path = control.RUNTIME / (token + ".dashboard-ui")
    last_phase = None
    try:
        while True:
            phase = "speaking" if voice.speaker.is_audible() else "working" if voice.tool_lock.locked() else "listening"
            if phase != "listening":
                voice.last_user_activity = time.monotonic()
            if phase != last_phase:
                try:
                    await asyncio.to_thread(control.stable_json_write, path, {"phase": phase})
                    last_phase = phase
                except OSError:
                    pass
            if time.monotonic() - voice.last_user_activity >= 45:
                return
            await asyncio.sleep(.12)
    finally:
        try:
            path.unlink(missing_ok=True)
        except OSError:
            pass


async def run_live(token, settings):
    initial = await asyncio.to_thread(control.state)
    prewarm = initial.get("dashboard_warm") == token
    dashboard = prewarm or initial.get("call_source") == "dashboard"
    connected = threading.Event()
    sequence = VoiceSequence()
    speaker = Speaker()
    suppress_if = speaker.is_audible if settings.get("mute_mic_during_reply", True) else None
    voice = CodexVoice(Microphone(settings.get("input_device", ""), suppress_if, dashboard=dashboard), speaker,
                       lambda name, arguments: execute_tool(name, arguments, token, connected, sequence),
                       voice_name=settings.get("voice", "juniper"))
    hangup = asyncio.create_task(wait_for_hangup(token))
    connection = asyncio.create_task(voice.connect())
    closed = asyncio.create_task(voice.closed.wait())
    stopped = asyncio.create_task(voice.microphone.capture_stopped.wait())
    tasks = [hangup, connection, closed, stopped]

    async def wait_while_active(task, timeout=None):
        await asyncio.wait((task, hangup, closed, stopped), timeout=timeout,
                           return_when=asyncio.FIRST_COMPLETED)
        if hangup.done() or not await asyncio.to_thread(voice_worker_valid, token):
            return False
        if closed.done() or stopped.done():
            raise RuntimeError(voice.error or "Codex Voice audio stopped")
        if not task.done():
            raise TimeoutError("Codex voice readiness timed out")
        return True

    try:
        if not await wait_while_active(connection):
            return
        await connection
        if prewarm:
            await asyncio.to_thread(control.stable_json_write, control.RUNTIME / (token + ".warm-ready"), {"ready": True})
            log("codex-live-dashboard-preconnected")
            wake = asyncio.create_task(wait_for_dashboard_wake(token))
            tasks.append(wake)
            if not await wait_while_active(wake):
                return
            await wake
        snapshot = await asyncio.to_thread(control.state)
        if snapshot.get("call") != token:
            return
        voice.speaker.start()
        voice.microphone.start_capture(snapshot.get("dashboard_audio"))
        first_capture = asyncio.create_task(voice.microphone.first_capture_sent.wait())
        tasks.append(first_capture)
        if not await wait_while_active(first_capture, timeout=6):
            return
        snapshot = await asyncio.to_thread(control.state)
        if snapshot.get("call") != token:
            return
        if snapshot.get("voice_pickup_gate"):
            ready_path = control.RUNTIME / (token + ".mic-ready")
            await asyncio.to_thread(control.stable_json_write, ready_path, {"call": token})
            log("codex-live-mic-ready")
            pickup = asyncio.create_task(wait_for_phone_pickup(token))
            tasks.append(pickup)
            if not await wait_while_active(pickup, timeout=6):
                return
            snapshot = await pickup
            if snapshot is None:
                return
        connected.set()
        voice.microphone.dashboard_enabled = dashboard
        log("codex-live-connected")
        if snapshot.get("callback_summary"):
            await voice.call("thread/realtime/appendSpeech", {"threadId": voice.thread,
                             "text": "后台排查有结果了。" + snapshot["callback_summary"][:650]})
        session_end = (closed, hangup, stopped)
        if snapshot.get("call_source") == "dashboard":
            idle = asyncio.create_task(wait_for_dashboard_idle(voice, token))
            tasks.append(idle)
            await asyncio.wait((*session_end, idle), return_when=asyncio.FIRST_COMPLETED)
            if idle.done():
                log("codex-live-dashboard-idle")
                return
        else:
            await asyncio.wait(session_end, return_when=asyncio.FIRST_COMPLETED)
        if not hangup.done():
            raise RuntimeError(voice.error or "Codex Voice audio stopped")
    finally:
        connected.clear()
        for task in tasks:
            task.cancel()
        await asyncio.gather(*tasks, return_exceptions=True)
        await voice.close()


if __name__ == "__main__":
    token = sys.argv[1]
    try:
        settings = json.loads((ROOT / "voice-settings.json").read_text(encoding="utf-8-sig"))
        asyncio.run(run_live(token, settings))
    except (OSError, ValueError, RuntimeError, subprocess.SubprocessError, asyncio.TimeoutError, sd.PortAudioError) as error:
        log(f"codex-live-failed reason={type(error).__name__}")
        sys.exit(1)


"""Independent voice transport check. Uses synthesized silence, with no microphone or game commands."""
import argparse
import asyncio
import json
import sys
import time
from uuid import uuid4

import control


class SilentSpeaker:
    def clear(self):
        pass

    def close(self):
        pass

    async def render(self, track):
        while True:
            await track.recv()


async def verify_voice():
    from aiortc import AudioStreamTrack
    from live_voice import CodexVoice

    options = control.ROOT / "voice-settings.json"
    settings = json.loads(options.read_text(encoding="utf-8-sig")) if options.is_file() else {}
    control.RUNTIME.mkdir(exist_ok=True)
    voice = CodexVoice(AudioStreamTrack(), SilentSpeaker(),
                       lambda *_: (False, "Voice transport test only"),
                       voice_name=settings.get("voice", "juniper"))
    try:
        await asyncio.wait_for(voice.connect(), timeout=55)
        print("Codex App Server 实时 WebRTC 已连接。此测试未启用麦克风或扬声器。")
    finally:
        await voice.close()


def verify_ring():
    snapshot = control.state()
    if not snapshot.get("phone") or not snapshot.get("background_callback"):
        raise RuntimeError("游戏尚未注册 Codex 联系人或回拨功能。")
    if snapshot.get("call") or not snapshot.get("trainer_ready"):
        raise RuntimeError("请先挂断当前通话，在故事模式自由活动中测试。")
    folder = control.RUNTIME / "callbacks"
    folder.mkdir(exist_ok=True)
    job = uuid4().hex[:12]
    request = folder / (job + ".json")
    offered = request.with_suffix(".json.offered")
    control.stable_json_write(request, {"id": job, "summary": "游戏手机的测试回拨已接通。"})
    try:
        for _ in range(30):
            if offered.exists():
                print("GTA 游戏桥确认已发出来电。切回游戏接听。")
                return
            time.sleep(0.25)
        raise RuntimeError("游戏未接收测试来电。请确认手机没有被任务或暂停菜单占用。")
    finally:
        request.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("voice", "ring"))
    if parser.parse_args().mode == "voice":
        asyncio.run(verify_voice())
    else:
        verify_ring()


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    try:
        main()
    except (OSError, ValueError, RuntimeError, TimeoutError, control.ControlError) as error:
        print(f"{type(error).__name__}: {error}")
        sys.exit(1)

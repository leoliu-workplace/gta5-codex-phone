"""Local, in-memory keyword spotting before the Model 3 opens a Codex call."""
from collections import deque
import ctypes
from ctypes import wintypes
import json
from pathlib import Path
import queue
import sys
import time
import wave

from av import AudioFrame, AudioResampler
from pocketsphinx import Decoder
import sounddevice as sd

from dashboard_audio import FRAME_BYTES, RATE, WakeAudioWriter
from live_voice import input_device, log

ROOT = Path(__file__).resolve().parent
WAKE_EXIT = 42
WAIT_TIMEOUT = 0x102


def recognizer():
    detector = Decoder(lm=None, samprate=RATE, kws_threshold=1e-18, loglevel="ERROR")
    detector.add_word("grok", "G R OW K", False)
    detector.add_keyphrase("dashboard", "grok")
    detector.activate_search("dashboard")
    detector.start_utt()
    return detector


def found(detector, block):
    detector.process_raw(block, False, False)
    return detector.hyp() is not None


def in_wave(filename):
    detector = recognizer()
    with wave.open(filename, "rb") as stream:
        if stream.getparams()[:3] != (1, 2, RATE):
            raise ValueError("Expected 16 kHz mono PCM16 audio.")
        for block in iter(lambda: stream.readframes(640), b""):
            if found(detector, block):
                return True
    return found(detector, bytes(RATE // 2))


def listen(game_pid, stop_name):
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    kernel.OpenProcess.restype = wintypes.HANDLE
    kernel.OpenEventW.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.LPCWSTR]
    kernel.OpenEventW.restype = wintypes.HANDLE
    kernel.SetEvent.argtypes = [wintypes.HANDLE]
    kernel.SetEvent.restype = wintypes.BOOL
    kernel.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
    kernel.WaitForSingleObject.restype = wintypes.DWORD
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    game = kernel.OpenProcess(0x00100000, False, game_pid)
    if not game:
        return 2
    stop = kernel.OpenEventW(0x00100000, False, stop_name)
    triggered = kernel.OpenEventW(0x0002, False, stop_name + ".triggered")
    if not stop or not triggered:
        if stop:
            kernel.CloseHandle(stop)
        if triggered:
            kernel.CloseHandle(triggered)
        kernel.CloseHandle(game)
        return 2
    writer = None
    try:
        if kernel.WaitForSingleObject(stop, 0) != WAIT_TIMEOUT:
            return 0
        settings = json.loads((ROOT / "voice-settings.json").read_text(encoding="utf-8-sig"))
        device = input_device(settings.get("input_device", "").strip())
        rate = int(sd.query_devices(device, "input")["default_samplerate"])
        resampler = None if rate == RATE else AudioResampler(format="s16", layout="mono", rate=RATE)
        blocks = queue.Queue(maxsize=16)
        detector = recognizer()
        next_reset = time.monotonic() + 45
        preroll = deque(maxlen=40)
        pcm = bytearray()

        def capture(block, count, timing, status):
            try:
                blocks.put_nowait(bytes(block))
            except queue.Full:
                pass

        with sd.RawInputStream(device=device, samplerate=rate, channels=1, dtype="int16",
                               blocksize=rate // 25, callback=capture):
            log("dashboard-wake-local-mic-ready keyword=grok")
            while (kernel.WaitForSingleObject(game, 0) == WAIT_TIMEOUT
                   and kernel.WaitForSingleObject(stop, 0) == WAIT_TIMEOUT):
                try:
                    block = blocks.get(timeout=0.19)
                except queue.Empty:
                    continue
                if resampler is None:
                    pcm.extend(block)
                else:
                    frame = AudioFrame(format="s16", layout="mono", samples=len(block) // 2)
                    frame.sample_rate = rate
                    frame.planes[0].update(block)
                    for converted in resampler.resample(frame):
                        pcm.extend(bytes(converted.planes[0])[:converted.samples * 2])
                while len(pcm) >= 2 * FRAME_BYTES:
                    pair = bytes(pcm[:2 * FRAME_BYTES])
                    del pcm[:2 * FRAME_BYTES]
                    first, second = pair[:FRAME_BYTES], pair[FRAME_BYTES:]
                    if writer is not None:
                        writer.write(first)
                        writer.write(second)
                        continue
                    preroll.extend((first, second))
                    if found(detector, pair):
                        writer = WakeAudioWriter(stop_name)
                        for samples in preroll:
                            writer.write(samples)
                        preroll.clear()
                        if not kernel.SetEvent(triggered):
                            raise ctypes.WinError(ctypes.get_last_error())
                if writer is None and time.monotonic() >= next_reset:
                    detector.end_utt()
                    detector.start_utt()
                    next_reset = time.monotonic() + 45
        return 0
    finally:
        if writer is not None:
            writer.close()
        kernel.CloseHandle(triggered)
        kernel.CloseHandle(stop)
        kernel.CloseHandle(game)


def main():
    if len(sys.argv) == 3 and sys.argv[1] == "--test-audio":
        return WAKE_EXIT if in_wave(sys.argv[2]) else 0
    if len(sys.argv) != 3 or not sys.argv[1].isdigit() or not sys.argv[2].startswith("Local\\GtaCodexWake."):
        return 2
    try:
        return listen(int(sys.argv[1]), sys.argv[2])
    except (OSError, ValueError, RuntimeError, sd.PortAudioError) as error:
        log("dashboard-wake-local-error " + type(error).__name__)
        return 5


if __name__ == "__main__":
    sys.exit(main())

"""Share post-wake audio between the Model 3 listener and its call, in memory."""

import mmap
import re
import struct


RATE = 16_000
FRAME_SAMPLES = RATE // 50
FRAME_BYTES = FRAME_SAMPLES * 2
CAPACITY = 50 * 45  # Covers the game bridge's 40-second voice connection deadline.
SEQUENCE = struct.Struct("<I")
SLOT_BYTES = SEQUENCE.size + FRAME_BYTES
MAP_BYTES = SEQUENCE.size + CAPACITY * SLOT_BYTES


def audio_map(name, access):
    if not re.fullmatch(r"Local\\GtaCodexWake\.[0-9a-f]{32}", name):
        raise ValueError("Invalid dashboard audio name")
    return mmap.mmap(-1, MAP_BYTES, tagname=name + ".pcm", access=access)


def slot_for(sequence):
    return SEQUENCE.size + (sequence - 1) % CAPACITY * SLOT_BYTES


class WakeAudioWriter:
    def __init__(self, name):
        self.map = audio_map(name, mmap.ACCESS_WRITE)
        self.sequence = 0

    def write(self, frame):
        if len(frame) != FRAME_BYTES:
            raise ValueError("Unexpected dashboard audio frame size")
        self.sequence += 1
        slot = slot_for(self.sequence)
        # Publish the slot only after its payload is complete. A reader also checks
        # the sequence again after copying to detect an overwrite during the copy.
        SEQUENCE.pack_into(self.map, slot, 0)
        start = slot + SEQUENCE.size
        self.map[start:start + FRAME_BYTES] = frame
        SEQUENCE.pack_into(self.map, slot, self.sequence)
        SEQUENCE.pack_into(self.map, 0, self.sequence)

    def close(self):
        self.map.close()


class WakeAudioReader:
    def __init__(self, name):
        self.map = audio_map(name, mmap.ACCESS_READ)
        if not self.latest:
            self.close()
            raise RuntimeError("Dashboard wake audio is unavailable")
        self.next = max(1, self.latest - CAPACITY + 1)

    @property
    def latest(self):
        return SEQUENCE.unpack_from(self.map, 0)[0]

    @property
    def buffered_ms(self):
        return max(0, self.latest - self.next + 1) * 20

    def read(self):
        latest = self.latest
        self.next = max(self.next, latest - CAPACITY + 1)
        if self.next > latest:
            return None
        slot = slot_for(self.next)
        if SEQUENCE.unpack_from(self.map, slot)[0] != self.next:
            return None
        start = slot + SEQUENCE.size
        frame = self.map[start:start + FRAME_BYTES]
        if SEQUENCE.unpack_from(self.map, slot)[0] != self.next:
            return None
        self.next += 1
        return frame

    def close(self):
        self.map.close()

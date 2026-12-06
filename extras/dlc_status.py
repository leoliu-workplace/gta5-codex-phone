"""Check the local mods DLC list when OpenIV exposes it in an OPEN archive."""
import re
import struct
import xml.etree.ElementTree as ET
import zlib

MAX_XML = 1024 * 1024
PACK_NAME = re.compile(r"dlcpacks:[/\\]([^/\\]+)[/\\]?", re.I)


def game_dlc_names(game):
    archive = game / "mods/update/update.rpf"
    if not archive.is_file():
        return None
    try:
        with archive.open("rb") as source:
            magic, count, name_size, protection = struct.unpack("<4sII4s", source.read(16))
            if magic != b"7FPR" or protection not in {b"OPEN", b"\0\0\0\0"}:
                return None
            if count > 200_000 or name_size > 4 * 1024 * 1024:
                return None
            entries = source.read(count * 16)
            names = source.read(name_size)
            matches = []
            for pos in range(0, len(entries), 16):
                row = entries[pos:pos + 16]
                offset = int.from_bytes(row[:2], "little")
                if names[offset:offset + 12].lower() == b"dlclist.xml\0":
                    matches.append(row)
            if len(matches) != 1:
                return None
            row, = matches
            compressed = int.from_bytes(row[2:5], "little")
            block = int.from_bytes(row[5:8], "little")
            size, encrypted = struct.unpack("<II", row[8:])
            if encrypted or block & 0x800000 or not (0 < size <= MAX_XML and compressed <= MAX_XML):
                return None
            source.seek(block * 512)
            data = source.read(compressed or size)
        if compressed:
            inflate = zlib.decompressobj(wbits=-15)
            data = inflate.decompress(data, size + 1)
            if not inflate.eof:
                return None
        if not 0 < len(data) <= size:
            return None
        entries = ET.fromstring(data).find("Paths")
        if entries is None:
            return None
        packs = (PACK_NAME.fullmatch(node.text.strip()) for node in entries.findall("Item") if node.text)
        return {pack[1].lower() for pack in packs if pack}
    except (OSError, struct.error, ET.ParseError, zlib.error):
        return None

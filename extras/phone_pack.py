"""Build a small OPEN RPF containing only this project's phone framebuffer."""
import struct
import zlib

SIZE = 512
TEXTURE = "dd_phone_screen"
PACK = "codexmedia"


def joaat(name):
    value = 0
    for octet in name.encode("ascii"):
        value = ((value + octet) * 1025) & 0xFFFFFFFF
        value ^= value >> 6
    value = (value * 9) & 0xFFFFFFFF
    return ((value ^ (value >> 11)) * 32769) & 0xFFFFFFFF


def blank_texture():
    virtual, physical = 0x50000000, 0x60000000
    keys, items, texture, name, pages = 0x40, 0x50, 0x60, 0xF0, 0x110
    system = bytearray(512)
    pixels = bytes((25, 16, 21, 255)) * (SIZE * SIZE)
    struct.pack_into("<Q", system, 8, virtual + pages)
    struct.pack_into("<I", system, 0x18, 1)
    struct.pack_into("<QHH", system, 0x20, virtual + keys, 1, 1)
    struct.pack_into("<QHH", system, 0x30, virtual + items, 1, 1)
    struct.pack_into("<I", system, keys, joaat(TEXTURE))
    struct.pack_into("<Q", system, items, virtual + texture)
    struct.pack_into("<QH", system, texture + 0x28, virtual + name, 1)
    struct.pack_into("<I", system, texture + 0x40, len(pixels))
    struct.pack_into("<4HI", system, texture + 0x50, SIZE, SIZE, 1, SIZE * 4, 21)
    system[texture + 0x5D] = 1
    struct.pack_into("<Q", system, texture + 0x70, physical)
    system[name:name + len(TEXTURE)] = TEXTURE.encode("ascii")
    system[pages:pages + 2] = bytes((1, 1))
    compressor = zlib.compressobj(wbits=-15)
    data = compressor.compress(system + pixels) + compressor.flush()
    return struct.pack("<4sIII", b"RSC7", 13, 0x08000000, 0xD0000013) + data


def rpf(files):
    names = bytearray(b"\0")
    items = bytearray(struct.pack("<4I", 0, 0x7FFFFF00, 1, len(files)))
    records = []
    for name, data in sorted(files.items()):
        name_offset = len(names)
        names.extend(name.encode("ascii") + b"\0")
        records.append((name_offset, data))
    names.extend(bytes(-len(names) % 16))
    start = 16 + 16 * (len(files) + 1) + len(names)
    start += -start % 512
    payload = bytearray()
    for name_offset, data in records:
        resource = data.startswith(b"RSC7")
        block = (start + len(payload)) // 512
        items.extend(struct.pack("<H", name_offset))
        items.extend((len(data) if resource else 0).to_bytes(3, "little"))
        items.extend((block | (0x800000 if resource else 0)).to_bytes(3, "little"))
        items.extend(data[8:16] if resource else struct.pack("<II", len(data), 0))
        payload.extend(data)
        payload.extend(bytes(-len(payload) % 512))
    header = struct.pack("<4sII4s", b"7FPR", len(files) + 1, len(names), b"OPEN")
    index = header + items + names
    return index + bytes(start - len(index)) + payload


def make_phone_pack(output):
    setup = f"""<?xml version="1.0" encoding="UTF-8"?>
<SSetupData>
  <deviceName>dlc_{PACK}</deviceName><datFile>content.xml</datFile>
  <timeStamp>06/12/2026 00:00:00</timeStamp><nameHash>{PACK}</nameHash>
  <contentChangeSetGroups><Item><NameHash>GROUP_STARTUP</NameHash><ContentChangeSets>
    <Item>CODEX_MEDIA_BOOT</Item>
  </ContentChangeSets></Item></contentChangeSetGroups>
  <type>EXTRACONTENT_COMPAT_PACK</type><order value="86"/>
</SSetupData>"""
    content = f"""<?xml version="1.0" encoding="UTF-8"?>
<CDataFileMgr__ContentsOfDataFileXml>
  <disabledFiles/><includedXmlFiles/><includedDataFiles/>
  <dataFiles><Item><filename>dlc_{PACK}:/textures.rpf</filename><fileType>RPF_FILE</fileType>
    <overlay value="false"/><disabled value="true"/><persistent value="true"/></Item></dataFiles>
  <contentChangeSets><Item><changeSetName>CODEX_MEDIA_BOOT</changeSetName><mapChangeSetData/>
    <filesToInvalidate/><filesToDisable/><filesToEnable><Item>dlc_{PACK}:/textures.rpf</Item></filesToEnable>
    <txdToLoad/><txdToUnload/><residentResources/><unregisterResources/>
  </Item></contentChangeSets><patchFiles/>
</CDataFileMgr__ContentsOfDataFileXml>"""
    output.write_bytes(rpf({"setup2.xml": setup.encode(), "content.xml": content.encode(),
                            "textures.rpf": rpf({"dd_phone_video.ytd": blank_texture()})}))

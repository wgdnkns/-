import io
import math
import os
import random
import struct
import sys
import wave
import zlib
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
MOD_DIR = os.path.dirname(HERE)
PKG = os.path.join(MOD_DIR, "package")
WORKSPACE = os.path.dirname(MOD_DIR)
GAME_DIR = r"C:\Users\15738\Desktop\[Windows]SurvivalcraftAPI_1.9.5.1"
VANILLA_BLOCKS = os.path.join(WORKSPACE, "Content（资源代码）", "Assets", "Textures", "Blocks.webp")

TEXTURE_DIR = os.path.join(PKG, "Assets", "Textures")
AUDIO_DIR = os.path.join(PKG, "Assets", "Audio")
UI_DIR = os.path.join(PKG, "Assets", "Textures", "UI")
IMAGE_DIR = os.path.join(WORKSPACE, "图片", "英雄集结")
HERO_IMAGE_DIR = IMAGE_DIR
RELIC_TEXTURE_SLOT = 139


def strip_light_background(img, brightness=190, saturation=18):
    """把接近白色的浅灰底色去掉，变成透明。"""
    img = img.convert("RGBA")
    px = img.load()
    w, h = img.size
    for y in range(h):
        for x in range(w):
            r, g, b, a = px[x, y]
            if a == 0:
                continue
            mx = max(r, g, b)
            mn = min(r, g, b)
            if mn >= brightness and (mx - mn) <= saturation:
                px[x, y] = (r, g, b, 0)
    return img


def make_ui_assets():
    os.makedirs(UI_DIR, exist_ok=True)

    portrait = Image.open(os.path.join(IMAGE_DIR, "镭射眼立绘.png"))
    portrait = strip_light_background(portrait)
    portrait = portrait.crop(portrait.getbbox())
    scale = 620.0 / portrait.height
    portrait = portrait.resize((max(1, int(portrait.width * scale)), 620), Image.LANCZOS)
    portrait.save(os.path.join(UI_DIR, "CyclopsPortrait.png"), "PNG")
    print("portrait written", portrait.size)

    icon = Image.open(os.path.join(IMAGE_DIR, "红宝石护目镜.png"))
    icon = strip_light_background(icon)
    icon = icon.crop(icon.getbbox())
    scale = 200.0 / icon.width
    icon = icon.resize((200, max(1, int(icon.height * scale))), Image.LANCZOS)
    icon.save(os.path.join(UI_DIR, "CyclopsVisorIcon.png"), "PNG")
    print("visor icon written", icon.size)



def make_mod_icon():
    """生成模组列表图标 package/icon.png（游戏从 scmod 根目录读取 icon.png / icon.webp）。"""
    src = os.path.join(HERO_IMAGE_DIR, "模组图标.png")
    if not os.path.exists(src):
        print("mod icon source not found, skipped:", src)
        return
    icon = Image.open(src).convert("RGBA")
    w, h = icon.size
    side = min(w, h)
    left = (w - side) // 2
    top = (h - side) // 2
    icon = icon.crop((left, top, left + side, top + side))
    icon = icon.resize((256, 256), Image.LANCZOS)
    out = os.path.join(PKG, "icon.png")
    icon.save(out, "PNG")
    print("mod icon written", icon.size)


def make_blocks_atlas():
    """复制原版 Blocks 图集为模组独立图集，把红宝石护目镜图标画进空闲槽位（16x16 网格，每格 32px）。
    不覆盖原版 Blocks.webp，避免与原版火焰/水等动态贴图重叠。"""
    os.makedirs(TEXTURE_DIR, exist_ok=True)
    atlas = Image.open(VANILLA_BLOCKS).convert("RGBA")
    if atlas.size != (512, 512):
        raise SystemExit("Blocks.webp 尺寸异常: " + str(atlas.size))

    cell = 32
    col = RELIC_TEXTURE_SLOT % 16
    row = RELIC_TEXTURE_SLOT // 16
    x0 = col * cell
    y0 = row * cell
    if atlas.crop((x0, y0, x0 + cell, y0 + cell)).getbbox() is not None:
        raise SystemExit("槽位 %d 不是空闲图块" % RELIC_TEXTURE_SLOT)

    icon = Image.open(os.path.join(IMAGE_DIR, "红宝石护目镜.png"))
    icon = strip_light_background(icon)
    icon = icon.crop(icon.getbbox())
    scale = 30.0 / max(icon.width, icon.height)
    icon = icon.resize((max(1, int(round(icon.width * scale))), max(1, int(round(icon.height * scale)))), Image.LANCZOS)

    ox = x0 + (cell - icon.width) // 2
    oy = y0 + (cell - icon.height) // 2
    atlas.alpha_composite(icon, (ox, oy))

    out = os.path.join(TEXTURE_DIR, "CyclopsRelicAtlas.webp")
    atlas.save(out, "WEBP", lossless=True, quality=100)
    print("relic atlas written, slot", RELIC_TEXTURE_SLOT, "cell", (x0, y0), "icon", icon.size)
    preview = os.path.join(os.environ.get("TEMP", "."), "cyclops_atlas_slot_preview.png")
    atlas.crop((x0, y0, x0 + cell, y0 + cell)).resize((128, 128), Image.NEAREST).save(preview, "PNG")
    print("preview:", preview)


def make_sound():
    os.makedirs(AUDIO_DIR, exist_ok=True)
    rate = 22050
    duration = 0.42
    total = int(rate * duration)
    rnd = random.Random(7)
    frames = bytearray()
    phase = 0.0
    for i in range(total):
        t = i / rate
        k = t / duration
        freq = 1700.0 * math.exp(-3.1 * k) + 180.0
        phase += 2.0 * math.pi * freq / rate
        env = math.exp(-6.5 * k) * (1.0 - k) ** 0.35
        tone = math.sin(phase) * 0.75 + math.sin(phase * 2.02) * 0.22 + math.sin(phase * 0.5) * 0.18
        noise = (rnd.random() * 2.0 - 1.0) * 0.16 * math.exp(-9.0 * k)
        sample = (tone * 0.85 + noise) * env
        sample = max(-1.0, min(1.0, sample))
        frames += struct.pack("<h", int(sample * 30000))

    path = os.path.join(AUDIO_DIR, "CyclopsBlast.wav")
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(rate)
        w.writeframes(bytes(frames))
    print("sound written")


def patch_utf8_flags(data):
    """把 zip 的所有条目通用标志位置为 UTF-8（bit 11），游戏要求文件名是 UTF-8。"""
    buf = bytearray(data)
    eocd = buf.rfind(b"PK\x05\x06")
    if eocd < 0:
        raise RuntimeError("no EOCD")
    count = struct.unpack_from("<H", buf, eocd + 10)[0]
    offset = struct.unpack_from("<I", buf, eocd + 16)[0]
    for _ in range(count):
        if buf[offset:offset + 4] != b"PK\x01\x02":
            raise RuntimeError("bad central directory")
        flags = struct.unpack_from("<H", buf, offset + 8)[0]
        struct.pack_into("<H", buf, offset + 8, flags | 0x800)
        local = struct.unpack_from("<I", buf, offset + 42)[0]
        lflags = struct.unpack_from("<H", buf, local + 6)[0]
        struct.pack_into("<H", buf, local + 6, lflags | 0x800)
        name_len = struct.unpack_from("<H", buf, offset + 28)[0]
        extra_len = struct.unpack_from("<H", buf, offset + 30)[0]
        comment_len = struct.unpack_from("<H", buf, offset + 32)[0]
        offset += 46 + name_len + extra_len + comment_len
    return bytes(buf)


def deflate_raw(payload):
    compressor = zlib.compressobj(9, zlib.DEFLATED, -15)
    return compressor.compress(payload) + compressor.flush()


def build_scmod():
    dll = os.path.join(MOD_DIR, "bin", "Release", "CyclopsVisorMod.dll")
    if not os.path.exists(dll):
        raise SystemExit("dll 未编译: " + dll)

    entries = []
    for root, _, files in os.walk(PKG):
        for name in files:
            full = os.path.join(root, name)
            rel = os.path.relpath(full, PKG).replace("\\", "/")
            entries.append((rel, open(full, "rb").read()))
    entries.append(("CyclopsVisorMod.dll", open(dll, "rb").read()))
    entries.sort(key=lambda e: (e[0] != "modinfo.json", e[0]))

    out = io.BytesIO()
    central = io.BytesIO()
    for name, payload in entries:
        data = deflate_raw(payload)
        crc = zlib.crc32(payload) & 0xFFFFFFFF
        name_bytes = name.encode("utf-8")
        local_offset = out.tell()
        out.write(struct.pack("<IHHHHHIIIHH", 0x04034B50, 20, 0x800, 8, 0, 0x21, crc,
                              len(data), len(payload), len(name_bytes), 0))
        out.write(name_bytes)
        out.write(data)
        central.write(struct.pack("<IHHHHHHIIIHHHHHII", 0x02014B50, 20, 20, 0x800, 8, 0, 0x21,
                                  crc, len(data), len(payload), len(name_bytes), 0, 0, 0, 0,
                                  0, local_offset))
        central.write(name_bytes)

    central_offset = out.tell()
    out.write(central.getvalue())
    size = out.tell()
    out.write(struct.pack("<IHHHHIIH", 0x06054B50, 0, 0, len(entries), len(entries),
                          size - central_offset, central_offset, 0))

    payload = patch_utf8_flags(out.getvalue())
    target = os.path.join(WORKSPACE, "英雄集结.scmod")
    with open(target, "wb") as f:
        f.write(payload)
    print("scmod written:", target, len(payload), "bytes")

    mods_dir = os.path.join(GAME_DIR, "Mods")
    installed = os.path.join(mods_dir, "英雄集结.scmod")
    with open(installed, "wb") as f:
        f.write(payload)
    print("installed:", installed)


if __name__ == "__main__":
    if "assets" in sys.argv or len(sys.argv) == 1:
        make_mod_icon()
        make_blocks_atlas()
        make_sound()
        make_ui_assets()
    if "pack" in sys.argv or len(sys.argv) == 1:
        build_scmod()

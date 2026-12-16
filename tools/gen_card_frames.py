# -*- coding: utf-8 -*-
"""生成卡框贴图 frame1.png / frame2.png（普通卡 / 堕落卡）。

用法: py -3.11 "Don Quixote/tools/gen_card_frames.py"

源: D:/sts2mod/资源/人物/卡面1.png（普通卡）、卡面2.png（堕落卡）
出: Don Quixote/assets/art/frame1.png、frame2.png，598x844（= 屏幕卡面 300x422 的 2 倍）

两件必须做的事：
1. 顶部彩带**保持原样，一个像素都不动**（「LA MANCHALAND」那行字必须留着）。
2. 把「插画窗口」抠成透明，位置比原版插画低 18（屏幕像素）。
   原版 scenes/cards/card.tscn：
     Frame    rect = 300x422（-150..150, -211..211）
     Portrait rect = 250x190（-125..125, -168..22）   → 贴图 y 86..466
     TitleLabel   = x -105..105、y -204..-150         → 贴图 y 14..122
   卡名的下沿 -150 比插画上沿 -168 还低 18px，所以卡名下半截一直压在插画上，
   看起来就像「卡图把上面的字遮了」。运行时把插画整体下移 18
   （src/DonQuixoteCardVisuals.cs 的 DonQuixoteCardPortraitShiftPatch），
   窗口这里同步下移 18 → 贴图 y 122..502，两边才对齐。
""" 
import os
from collections import deque

from PIL import Image, ImageDraw

MOD_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = r"D:\sts2mod\资源\人物"
ART = os.path.join(MOD_ROOT, "assets", "art")

CARD_FRAME_SIZE = (598, 844)

# 插画窗口：原版 86..466，跟着运行时插画下移 18（贴图是 2 倍尺度 → 36）。
CARD_FRAME_WINDOW = (50, 122, 548, 502)
CARD_FRAME_WINDOW_RADIUS = 12


def strip_white(img: Image.Image, threshold: int = 234) -> Image.Image:
    """把与图片边缘相连的近白色像素抠成透明。"""
    img = img.convert("RGBA")
    w, h = img.size
    px = img.load()
    seen = bytearray(w * h)

    def is_white(p):
        return p[0] >= threshold and p[1] >= threshold and p[2] >= threshold

    queue = deque()
    for x in range(w):
        queue.append((x, 0))
        queue.append((x, h - 1))
    for y in range(h):
        queue.append((0, y))
        queue.append((w - 1, y))

    while queue:
        x, y = queue.popleft()
        if x < 0 or y < 0 or x >= w or y >= h:
            continue
        idx = y * w + x
        if seen[idx]:
            continue
        if not is_white(px[x, y]):
            continue
        seen[idx] = 1
        px[x, y] = (0, 0, 0, 0)
        queue.append((x + 1, y))
        queue.append((x - 1, y))
        queue.append((x, y + 1))
        queue.append((x, y - 1))

    return img


def punch_portrait_window(img: Image.Image) -> Image.Image:
    """抠掉插画窗口。"""
    mask = Image.new("L", img.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle(
        CARD_FRAME_WINDOW, radius=CARD_FRAME_WINDOW_RADIUS, fill=255)
    alpha = img.getchannel("A")
    alpha = Image.composite(Image.new("L", img.size, 0), alpha, mask)
    img.putalpha(alpha)
    return img


def main():
    os.makedirs(ART, exist_ok=True)
    for key, name in (("frame1", "卡面1"), ("frame2", "卡面2")):
        src = Image.open(os.path.join(SRC, name + ".png"))
        img = strip_white(src)
        img = img.resize(CARD_FRAME_SIZE, Image.LANCZOS)
        img = punch_portrait_window(img)
        out = os.path.join(ART, key + ".png")
        img.save(out)
        print("%-10s %s  <- %s" % (key + ".png", img.size, name + ".png"))


if __name__ == "__main__":
    main()

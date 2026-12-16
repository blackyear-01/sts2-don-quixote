# -*- coding: utf-8 -*-
"""把「命定之战入场动画」mp4 导成精灵表（30fps、黑底原样保留）。

用法: py -3.11 Don Quixote/tools/gen_barry_intro.py

源: D:/BcutBilibili/素材/limbus-命定之战入场动画.mp4 (60fps, 213 帧, 3452x2160)
出: Don Quixote/assets/art/barry_intro_sheet.png
    每帧 1280x800（保持 1.6:1），8 列 × 14 行 = 10240x11200, 107 帧。
    （原 640x400 全屏拉伸太糊，从源视频 3452x2160 直接重采样到 1280x800。）
C# 按 30fps 逐帧切 AtlasTexture 区域播放，FRAME_W/FRAME_H 必须与此一致。
"""
import os

import cv2
import numpy as np
from PIL import Image

SOURCE = r"D:\BcutBilibili\素材\limbus-命定之战入场动画.mp4"
MOD_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(MOD_ROOT, "assets", "art", "barry_intro_sheet.png")

FRAME_W = 1280
FRAME_H = 800
COLS = 8
STEP = 2          # 60fps → 30fps
FPS = 30.0


def main():
    cap = cv2.VideoCapture(SOURCE)
    frames = []
    index = 0
    while True:
        ok, frame = cap.read()
        if not ok:
            break
        if index % STEP == 0:
            small = cv2.resize(frame, (FRAME_W, FRAME_H), interpolation=cv2.INTER_AREA)
            frames.append(cv2.cvtColor(small, cv2.COLOR_BGR2RGB))
        index += 1
    cap.release()

    rows = (len(frames) + COLS - 1) // COLS
    sheet = np.zeros((rows * FRAME_H, COLS * FRAME_W, 3), np.uint8)
    for i, frame in enumerate(frames):
        y = (i // COLS) * FRAME_H
        x = (i % COLS) * FRAME_W
        sheet[y:y + FRAME_H, x:x + FRAME_W] = frame

    Image.fromarray(sheet).save(OUT)
    print("frames=%d rows=%d size=%dx%d duration=%.2fs" % (
        len(frames), rows, sheet.shape[1], sheet.shape[0], len(frames) / FPS))
    print("saved", OUT)


if __name__ == "__main__":
    main()

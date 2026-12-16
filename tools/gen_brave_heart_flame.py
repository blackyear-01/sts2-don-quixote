# -*- coding: utf-8 -*-
"""把「心-勇敢的骑士」获得特效 mp4 导成精灵表：抠掉纯黑底，只留金色光焰。

用法: py -3.11 "Don Quixote/tools/gen_brave_heart_flame.py"

源: D:/sts2mod/资源/【边狱巴士】战斗小人[心]公用素材.mp4 (30fps, 152 帧, 1920x1080)
出: Don Quixote/assets/art/brave_heart_flame_sheet.png
    每帧 232x241，8 列 x 19 行 = 152 帧（全帧，不抽帧）。
    C# 用 15fps 逐帧切 AtlasTexture 区域播放（0.5 倍速、约 10s），并按 0..151..0 来回放，
    接缝天然无缝（首尾帧差 4.9，硬循环会看到一下跳）。

抠底做法：
  1. luma = 0.299R+0.587G+0.114B（黑底 luma≈0，金色主体 150~250）。
  2. alpha = smoothstep(lo=8, hi=96, luma) ** 0.9  —— 暗部直接归零，光晕段柔和过渡。
  3. 视频是「金色叠在黑底上」，像素值 = 金色 x alpha（预乘）；直接拿去当 straight alpha
     会整体发暗发灰。所以按 alpha 反预乘还原金色，再 clamp 回 255。
  4. 固定裁切框（机位不动，不用逐帧 bbox，避免火焰抖动），框外的零星散光点一并丢掉。
"""
import os

import cv2
import numpy as np
from PIL import Image

SOURCE = r"D:\sts2mod\资源\【边狱巴士】战斗小人[心]公用素材.mp4"
MOD_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(MOD_ROOT, "assets", "art", "brave_heart_flame_sheet.png")

# 固定裁切框（源 1920x1080 上量出来的主体范围，四周留了光晕余量）
CROP_X0, CROP_X1 = 600, 1320
CROP_Y0, CROP_Y1 = 150, 900

FRAME_W = 232
FRAME_H = 241
COLS = 8
STEP = 1          # 全帧：相邻帧差只有 0.28 灰度级，全帧播放才完全不抖
FPS = 15.0

ALPHA_LO = 8.0
ALPHA_HI = 96.0
ALPHA_GAMMA = 0.9


def frame_to_rgba(frame_bgr: np.ndarray) -> np.ndarray:
    b = frame_bgr[:, :, 0].astype(np.float32)
    g = frame_bgr[:, :, 1].astype(np.float32)
    r = frame_bgr[:, :, 2].astype(np.float32)
    luma = 0.299 * r + 0.587 * g + 0.114 * b

    t = np.clip((luma - ALPHA_LO) / (ALPHA_HI - ALPHA_LO), 0.0, 1.0)
    alpha = np.power(t, ALPHA_GAMMA)

    # 反预乘：色值 = 原色 / alpha（视频里是 golden*alpha 叠在黑上）
    safe = np.maximum(alpha, 0.18)[:, :, None]
    rgb = np.clip(np.dstack([r, g, b]) / safe, 0.0, 255.0)
    # 极弱 alpha 的像素没有信息量，直接丢掉颜色，避免噪点被放大
    rgb = np.where(alpha[:, :, None] < 0.02, 0.0, rgb)

    return np.dstack([rgb, alpha * 255.0]).astype(np.uint8)


def main():
    cap = cv2.VideoCapture(SOURCE)
    if not cap.isOpened():
        raise SystemExit("cannot open " + SOURCE)

    frames = []
    index = 0
    while True:
        ok, frame = cap.read()
        if not ok:
            break
        if index % STEP == 0:
            crop = frame[CROP_Y0:CROP_Y1, CROP_X0:CROP_X1]
            small = cv2.resize(
                crop, (FRAME_W, FRAME_H), interpolation=cv2.INTER_AREA)
            frames.append(frame_to_rgba(small))
        index += 1
    cap.release()

    rows = (len(frames) + COLS - 1) // COLS
    sheet = np.zeros((rows * FRAME_H, COLS * FRAME_W, 4), np.uint8)
    for i, rgba in enumerate(frames):
        y = (i // COLS) * FRAME_H
        x = (i % COLS) * FRAME_W
        sheet[y:y + FRAME_H, x:x + FRAME_W] = rgba

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    Image.fromarray(sheet, mode="RGBA").save(OUT, "PNG", optimize=True)
    print("frames=%d cols=%d rows=%d size=%dx%d duration=%.2fs" % (
        len(frames), COLS, rows, sheet.shape[1], sheet.shape[0], len(frames) / FPS))
    print("bytes=%.2fMB" % (os.path.getsize(OUT) / 1024.0 / 1024.0))
    print("saved", OUT)


if __name__ == "__main__":
    main()

# -*- coding: utf-8 -*-
"""折射轨道线那场 Boss 战新增的状态图标。

素材直接取 `资源\\效果` 里用户给的图：
  箭矢_红/白/黑/蓝、扎穿_箭矢_红/白/黑/蓝、精神裂痕 —— webp，自带透明
  情感等级1~3级 —— webp，自带透明
  情感等级4级 / 5级 —— 用户自己出的 png，纯白底、右下角有「豆包AI生成」水印，
                       这里先去水印、再把白底抠成透明，最后按 1~3 级的构图归一化。

输出到 `assets/art`，命名沿用现有的 power_<key>.png / power_<key>_big.png
（build_pck.py 的 TEXTURES 表再把它们映射到 res://DonQuixote/images/powers/...）。
"""
import os

import cv2
import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(os.path.dirname(ROOT), "资源", "效果")
OUT = os.path.join(ROOT, "assets", "art")

ICON = (64, 64)
BIG = (128, 128)

# 1~3 级原图是 125x128，内容（五边形+金边）占 x2..121 / y1..126。
# 4、5 级归一化时照这个来，五边形大小与位置才和前三张齐。
EMOTION_CANVAS = (125, 128)
EMOTION_CONTENT = (120, 126)
EMOTION_TOP = 1


def fit(image, box):
    """等比缩放到 box 内（不放大到超过原图太多，保持清晰）。"""
    copy = image.copy()
    copy.thumbnail(box, Image.LANCZOS)
    canvas = Image.new("RGBA", box, (0, 0, 0, 0))
    canvas.paste(copy, ((box[0] - copy.width) // 2, (box[1] - copy.height) // 2))
    return canvas


def save(key, image):
    fit(image, ICON).save(os.path.join(OUT, "power_" + key + ".png"))
    fit(image, BIG).save(os.path.join(OUT, "power_" + key + "_big.png"))


def source_path(name):
    """素材可能是 webp 也可能是 png，且有个文件名尾部带空格。"""
    for ext in (".webp", ".png", ".jpg"):
        for candidate in (name, name + " ", name + "  "):
            path = os.path.join(SRC, candidate + ext)
            if os.path.exists(path):
                return path
    raise SystemExit("missing source: " + os.path.join(SRC, name))


def load_source(name):
    return Image.open(source_path(name)).convert("RGBA")


def strip_doubao_watermark(image):
    """抹掉右下角「豆包AI生成」水印。

    水印是白底上的中性浅灰字（饱和度极低），底板金边偏黄、饱和度明显更高，
    所以用「暗 + 低饱和」两个条件只圈住文字，再直接填白 ——
    该区域经检查没有深色底板的像素，填白不会啃到五边形。
    """
    arr = np.asarray(image.convert("RGB")).copy()
    height, width = arr.shape[:2]
    top, left = int(height * 0.90), int(width * 0.78)
    patch = arr[top:, left:]

    low = patch.min(axis=2).astype(np.int16)
    high = patch.max(axis=2).astype(np.int16)
    mark = ((low < 249) & (high - low < 24)).astype(np.uint8)
    # 往外扩两像素，把抗锯齿的灰边一起吃干净。
    mark = cv2.dilate(mark, np.ones((3, 3), np.uint8), iterations=2).astype(bool)
    patch[mark] = 255
    arr[top:, left:] = patch
    return Image.fromarray(arr)


def cut_white_background(image, threshold=232):
    """白底抠成透明。

    只去掉「和画布边缘连通」的近白区域，五边形内部和金色描边都保持不透明；
    抠出来的硬边用一次很小的模糊羽化，再按 alpha 反解掉混进去的白色，
    免得缩小到 64px 后沿边一圈发白。
    """
    arr = np.asarray(image.convert("RGB")).astype(np.int16)
    near_white = (arr.min(axis=2) > threshold).astype(np.uint8)

    count, labels, _, _ = cv2.connectedComponentsWithStats(near_white, 4)
    border = (
        set(labels[0, :].tolist())
        | set(labels[-1, :].tolist())
        | set(labels[:, 0].tolist())
        | set(labels[:, -1].tolist())
    )
    border.discard(0)
    background = np.isin(labels, list(border)).astype(np.float32)

    alpha = np.clip(255 - cv2.GaussianBlur(background * 255, (0, 0), 1.2), 0, 255)
    rgb = arr.astype(np.float32)
    factor = (alpha / 255.0)[..., None]
    edge = (factor > 0.03) & (factor < 0.97)
    safe = np.where(factor < 0.03, 1.0, factor)
    recovered = (rgb - (1 - safe) * 255) / safe
    rgb = np.where(edge, np.clip(recovered, 0, 255), rgb)

    out = np.zeros((arr.shape[0], arr.shape[1], 4), np.uint8)
    out[:, :, :3] = np.clip(rgb, 0, 255).astype(np.uint8)
    out[:, :, 3] = alpha.astype(np.uint8)
    return Image.fromarray(out)


def add_outer_glow(image, radius=2, sigma=1.8, strength=0.34, color=(255, 226, 182)):
    """给抠底后的图标补一圈外发光。

    1~3 级原图自带一层淡金色柔光，白底抠掉之后 4、5 级就变成硬边，
    摆在一起看得出「不是一个批次」。这里按底板轮廓往外扩一点、高斯模糊、
    压到低 alpha，还原同样的柔边。
    """
    alpha = np.asarray(image)[:, :, 3]
    solid = (alpha > 120).astype(np.uint8)
    grown = cv2.dilate(
        solid, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (radius * 2 + 1, radius * 2 + 1))
    )
    glow = cv2.GaussianBlur(grown.astype(np.float32), (0, 0), sigma)
    glow = np.clip(glow * 255 * strength, 0, 255).astype(np.uint8)

    layer = Image.new("RGBA", image.size, color + (0,))
    layer.putalpha(Image.fromarray(glow))
    layer.alpha_composite(image)
    return layer


def normalize_icon(image):
    """把内容缩到和 1~3 级一样的占位（宽 120 / 高 126，画布 125x128）。"""
    alpha = np.asarray(image)[:, :, 3]
    ys, xs = np.nonzero(alpha > 8)
    box = image.crop((xs.min(), ys.min(), xs.max() + 1, ys.max() + 1))

    scale = min(EMOTION_CONTENT[0] / box.width, EMOTION_CONTENT[1] / box.height)
    box = box.resize(
        (max(1, round(box.width * scale)), max(1, round(box.height * scale))), Image.LANCZOS
    )

    canvas = Image.new("RGBA", EMOTION_CANVAS, (0, 0, 0, 0))
    canvas.alpha_composite(
        box, ((EMOTION_CANVAS[0] - box.width) // 2, EMOTION_TOP)
    )
    return canvas


PAIRS = [
    ("arrow_red", "箭矢_红"),
    ("arrow_white", "箭矢_白"),
    ("arrow_black", "箭矢_黑"),
    ("arrow_blue", "箭矢_蓝"),
    ("impaled_red", "扎穿_箭矢_红"),
    ("impaled_white", "扎穿_箭矢_白"),
    ("impaled_black", "扎穿_箭矢_黑"),
    ("impaled_blue", "扎穿_箭矢_蓝"),
    ("mind_scar", "精神裂痕"),
]

for key, name in PAIRS:
    image = load_source(name)
    save(key, image)
    print("ok", key, image.size)

# 情感等级：0~3 级是自带透明的原图，4、5 级是用户的白底 png。
# 0 级 = 战斗刚开始的初始等级（没有任何加成）。
for level in (0, 1, 2, 3):
    image = load_source("情感等级" + str(level) + "级")
    save("emotion_level_" + str(level), image)
    print("ok emotion_level_" + str(level), image.size)

for level in (4, 5):
    image = load_source("情感等级" + str(level) + "级")
    image = cut_white_background(strip_doubao_watermark(image))
    image = normalize_icon(image)
    image = add_outer_glow(image)
    save("emotion_level_" + str(level), image)
    print("ok emotion_level_" + str(level), "from user art", image.size)

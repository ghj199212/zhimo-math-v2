"""生成 MSIX 商店图标资产（CI 打包前运行，仓库不存二进制图）。

用法: python scripts/make-store-assets.py [输出目录]
默认输出到 packaging/msix/Assets。
复用 make-icons.py 的绘制逻辑，额外生成宽幅磁贴。
"""
import math
import os
import sys

from PIL import Image, ImageDraw

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
    os.path.dirname(__file__), "..", "packaging", "msix", "Assets")
os.makedirs(OUT, exist_ok=True)


def draw_icon(size):
    s = size * 4
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    r = int(s * 0.22)
    d.rounded_rectangle([0, 0, s - 1, s - 1], radius=r, fill=(28, 52, 110, 255))
    ax, ay = s * 0.24, s * 0.78
    w = max(2, int(s * 0.018))
    d.line([ax, s * 0.16, ax, ay], fill=(255, 255, 255, 200), width=w)
    d.line([ax, ay, s * 0.88, ay], fill=(255, 255, 255, 200), width=w)
    pts = [(ax + (i / 120) * s * 0.58, ay - (i / 120) ** 2 * s * 0.56) for i in range(121)]
    d.line(pts, fill=(255, 205, 60, 255), width=max(3, int(s * 0.035)), joint="curve")
    pts = [(ax + (i / 120) * s * 0.62,
            s * 0.52 - math.sin(i / 120 * math.pi * 2) * s * 0.10) for i in range(121)]
    d.line(pts, fill=(120, 200, 255, 255), width=max(3, int(s * 0.028)), joint="curve")
    return img.resize((size, size), Image.LANCZOS)


def draw_wide(w, h):
    """宽幅磁贴：深蓝底 + 坐标轴 + 抛物线/正弦。"""
    s = 4
    img = Image.new("RGBA", (w * s, h * s), (16, 32, 68, 255))
    d = ImageDraw.Draw(img)
    ax, ay = w * s * 0.14, h * s * 0.82
    lw = max(2, int(h * s * 0.012))
    d.line([ax, h * s * 0.14, ax, ay], fill=(255, 255, 255, 200), width=lw)
    d.line([ax, ay, w * s * 0.94, ay], fill=(255, 255, 255, 200), width=lw)
    pts = [(ax + (i / 160) * w * s * 0.72, ay - (i / 160) ** 2 * h * s * 0.62)
           for i in range(161)]
    d.line(pts, fill=(255, 205, 60, 255), width=max(3, int(h * s * 0.028)), joint="curve")
    pts = [(ax + (i / 160) * w * s * 0.76,
            h * s * 0.55 - math.sin(i / 160 * math.pi * 2) * h * s * 0.16)
           for i in range(161)]
    d.line(pts, fill=(120, 200, 255, 255), width=max(3, int(h * s * 0.022)), joint="curve")
    return img.resize((w, h), Image.LANCZOS)


# 商店/MSIX 必需与推荐资产（含缩放变体，makeappx 会按需选用）
for name, size in [
    ("StoreLogo.png", 50), ("StoreLogo.scale-200.png", 100),
    ("Square44x44Logo.png", 44), ("Square44x44Logo.scale-200.png", 88),
    ("Square44x44Logo.targetsize-24_altform-unplated.png", 24),
    ("Square44x44Logo.targetsize-48_altform-unplated.png", 48),
    ("Square44x44Logo.targetsize-256_altform-unplated.png", 256),
    ("Square150x150Logo.png", 150), ("Square150x150Logo.scale-200.png", 300),
    ("Square310x310Logo.png", 310),
]:
    draw_icon(size).save(os.path.join(OUT, name))
draw_wide(310, 150).save(os.path.join(OUT, "Wide310x150Logo.png"))
draw_wide(620, 300).save(os.path.join(OUT, "Wide310x150Logo.scale-200.png"))
print("store assets written to", OUT)

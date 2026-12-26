"""生成知墨数学图标（CI 打包前运行，仓库不存二进制图标）。"""
import math
import os
from PIL import Image, ImageDraw

OUT = os.path.join(os.path.dirname(__file__), "..", "src-tauri", "icons")
os.makedirs(OUT, exist_ok=True)


def draw(size):
    s = size * 4  # 超采样后缩小，边缘更平滑
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    r = int(s * 0.22)
    d.rounded_rectangle([0, 0, s - 1, s - 1], radius=r, fill=(28, 52, 110, 255))
    # 坐标轴
    ax, ay = s * 0.24, s * 0.78
    w = max(2, int(s * 0.018))
    d.line([ax, s * 0.16, ax, ay], fill=(255, 255, 255, 200), width=w)
    d.line([ax, ay, s * 0.88, ay], fill=(255, 255, 255, 200), width=w)
    # 抛物线 y=x^2
    pts = []
    for i in range(121):
        t = i / 120
        x = ax + t * s * 0.58
        y = ay - (t * t) * s * 0.56
        pts.append((x, y))
    d.line(pts, fill=(255, 205, 60, 255), width=max(3, int(s * 0.035)), joint="curve")
    # 正弦曲线
    pts = []
    for i in range(121):
        t = i / 120
        x = ax + t * s * 0.62
        y = s * 0.52 - math.sin(t * math.pi * 2) * s * 0.10
        pts.append((x, y))
    d.line(pts, fill=(120, 200, 255, 255), width=max(3, int(s * 0.028)), joint="curve")
    return img.resize((size, size), Image.LANCZOS)


for name, size in [("32x32.png", 32), ("128x128.png", 128), ("128x128@2x.png", 256), ("icon.png", 512)]:
    draw(size).save(os.path.join(OUT, name))
draw(256).save(
    os.path.join(OUT, "icon.ico"),
    sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)],
)
print("icons written to", OUT)

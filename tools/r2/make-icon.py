"""R2 包图标合成：256x256 icon.png for 机械黎明 / Mechanical Dawn.

素材只有 80x80 的物品图标（2711 黎明之光），所以靠构图、辉光与文字排版补足清晰度。
输出：C:\\XCM\\DSP MOD\\DSPMechanicalDawn\\icon.png
"""

from PIL import Image, ImageDraw, ImageFilter, ImageFont
import os

W = H = 256
MOD = r"C:\XCM\DSP MOD\DSPMechanicalDawn"
SRC = os.path.join(MOD, "Resources", "icons", "item_2711.png")
OUT = os.path.join(MOD, "icon.png")

FONT_CN = r"C:\Windows\Fonts\msyhbd.ttc"      # 微软雅黑 Bold
FONT_EN = r"C:\Windows\Fonts\seguisb.ttf"     # Segoe UI Semibold


def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))


def vertical_gradient(top, bottom):
    img = Image.new("RGBA", (W, H))
    d = ImageDraw.Draw(img)
    for y in range(H):
        d.line([(0, y), (W, y)], fill=lerp(top, bottom, y / (H - 1)) + (255,))
    return img


def radial_glow(center, radius, color, peak=140):
    """柔和的径向辉光，用多层同心圆 + 模糊模拟。"""
    layer = Image.new("L", (W, H), 0)
    d = ImageDraw.Draw(layer)
    steps = 24
    for i in range(steps, 0, -1):
        t = i / steps
        r = radius * t
        alpha = int(peak * (1 - t) ** 2.2)
        d.ellipse([center[0] - r, center[1] - r, center[0] + r, center[1] + r], fill=alpha)
    layer = layer.filter(ImageFilter.GaussianBlur(radius * 0.16))
    tint = Image.new("RGBA", (W, H), color + (255,))
    tint.putalpha(layer)
    return tint


def hexagon(cx, cy, r):
    """尖顶朝上的正六边形。"""
    import math
    return [(cx + r * math.sin(math.radians(60 * i)),
             cy - r * math.cos(math.radians(60 * i))) for i in range(6)]


def text_width(font, text, tracking=0):
    w = sum(font.getlength(ch) for ch in text) + tracking * max(len(text) - 1, 0)
    return w


def draw_tracked(draw, xy_center, text, font, fill, tracking=0):
    x = xy_center[0] - text_width(font, text, tracking) / 2
    for ch in text:
        draw.text((x, xy_center[1]), ch, font=font, fill=fill, anchor="lm")
        x += font.getlength(ch) + tracking


canvas = vertical_gradient((20, 30, 48), (4, 6, 11))

# 1) 黎明辉光：中心偏上，暖金色
canvas = Image.alpha_composite(canvas, radial_glow((128, 112), 132, (255, 168, 62), peak=96))
# 2) 冷色环境光：左下压角，避免整图发黄
canvas = Image.alpha_composite(canvas, radial_glow((36, 226), 118, (58, 128, 196), peak=52))

# 3) 同心弧（日轮）作为背景图形
arcs = Image.new("RGBA", (W, H), (0, 0, 0, 0))
ad = ImageDraw.Draw(arcs)
for r, a in ((112, 30), (94, 22), (74, 16)):
    ad.ellipse([128 - r, 118 - r, 128 + r, 118 + r], outline=(255, 198, 116, a), width=2)
arcs = arcs.filter(ImageFilter.GaussianBlur(1.1))
canvas = Image.alpha_composite(canvas, arcs)

# 4) 主体：2711 黎明之光，放大 + 锐化 + 金色外辉
sub = Image.open(SRC).convert("RGBA")
sub = sub.resize((168, 168), Image.LANCZOS)
sub = sub.filter(ImageFilter.UnsharpMask(radius=1.7, percent=155, threshold=2))

halo_src = Image.new("RGBA", (W, H), (0, 0, 0, 0))
halo_src.alpha_composite(sub, (128 - 84, 95 - 84))
halo = halo_src.split()[3].filter(ImageFilter.GaussianBlur(11))
halo = halo.point(lambda v: int(v * 0.85))
halo_tint = Image.new("RGBA", (W, H), (255, 172, 74, 255))
halo_tint.putalpha(halo)
canvas = Image.alpha_composite(canvas, halo_tint)

# 主体落地暗影，避免"飘"在背景上
shadow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
sd = ImageDraw.Draw(shadow)
sd.ellipse([64, 168, 192, 198], fill=(0, 0, 0, 140))
canvas = Image.alpha_composite(canvas, shadow.filter(ImageFilter.GaussianBlur(9)))

canvas = Image.alpha_composite(canvas, halo_src)

# 5) 标题区：金色细线 + 中文主标题 + 英文副标
title = Image.new("RGBA", (W, H), (0, 0, 0, 0))
td = ImageDraw.Draw(title)
td.line([(86, 200), (170, 200)], fill=(255, 200, 122, 120), width=1)

font_cn = ImageFont.truetype(FONT_CN, 30)
font_en = ImageFont.truetype(FONT_EN, 10)
draw_tracked(td, (128, 221), "机械黎明", font_cn, (245, 222, 170, 255), tracking=1)
draw_tracked(td, (128, 244), "MECHANICAL DAWN", font_en, (146, 166, 194, 235), tracking=2.2)
canvas = Image.alpha_composite(canvas, title)

# 6) 六边形细框（列表缩略图里的"产品感"）
frame = Image.new("RGBA", (W, H), (0, 0, 0, 0))
fd = ImageDraw.Draw(frame)
pts = hexagon(128, 128, 119)
fd.line(pts + [pts[0]], fill=(255, 202, 126, 70), width=2)
fd.line(pts + [pts[0]], fill=(255, 240, 210, 28), width=1)
canvas = Image.alpha_composite(canvas, frame)

canvas.convert("RGB").save(OUT, "PNG", optimize=True)
print("ICON OK", OUT, os.path.getsize(OUT), "bytes", canvas.size)

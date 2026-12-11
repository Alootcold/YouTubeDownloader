"""
根据用户提供的 SVG 重绘全部应用图标资源。

SVG 结构（viewBox 0 0 100 100）：
  - 圆角矩形背景 rx=20，填充 #FF0000
  - 播放三角 points="40,24 40,52 62,38"，白色
  - 竖线 (50,56)->(50,74)，白色，线宽 6，圆头
  - 折线 (42,66)->(50,74)->(58,66)，白色，线宽 6，圆头圆角

该 SVG 的图形位于画布上半部分（播放键 24~52，箭头 56~74），
整体重心偏上 —— 这正是用户要求的"位置是对的"。
"""

import math
import os
from PIL import Image, ImageDraw

ASSETS = r"D:\Users\Lenovo\Desktop\Project\YouTubeDownloader\Assets"

RED = (255, 0, 0, 255)
WHITE = (255, 255, 255, 255)

# 4x 超采样绘制再缩放，得到平滑边缘
SS = 4


def rounded_rect(draw, box, radius, fill):
    draw.rounded_rectangle(box, radius=radius, fill=fill)


def render_base(size, transparent=False, inset_ratio=0.0):
    """按 SVG 原始比例绘制图形。

    size          输出尺寸
    transparent   True 时透明背景（用于 altform-unplated 系列）
    inset_ratio   图形占画布比例，1.0 = 铺满
    """
    S = size * SS
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0) if transparent else RED)
    d = ImageDraw.Draw(img)

    if transparent:
        # 透明底：只有白色图形，需要红色圆角块作为承载？SVG 中背景是红色方块，
        # unplated 变体去掉红色底后白色图形不可见，因此保留红色圆角块但去掉圆角外的部分。
        # 这里直接沿用原 SVG 的完整绘制（红色块 + 白色图形），保持视觉一致。
        rounded_rect(d, [0, 0, S - 1, S - 1], radius=int(20 * S / 100), fill=RED)

    scale = S / 100.0
    inset = inset_ratio * scale
    ox = inset
    oy = inset

    def pt(x, y):
        return (ox + x * scale, oy + y * scale)

    # 播放三角
    d.polygon([pt(40, 24), pt(40, 52), pt(62, 38)], fill=WHITE)

    # 竖线 + 折线：使用圆头线段模拟 stroke-linecap=round / stroke-linejoin=round
    lw = 6 * scale

    def round_line(p1, p2, width):
        d.line([p1, p2], fill=WHITE, width=int(round(width)))
        r = width / 2.0
        for (x, y) in (p1, p2):
            d.ellipse([x - r, y - r, x + r, y + r], fill=WHITE)

    round_line(pt(50, 56), pt(50, 74), lw)
    round_line(pt(42, 66), pt(50, 74), lw)
    round_line(pt(50, 74), pt(58, 66), lw)

    return img.resize((size, size), Image.LANCZOS)


def render_wide(w, h):
    """宽磁贴：左侧放 logo，右侧留白（由系统在宽磁贴上绘制标题）。"""
    S = 4
    img = Image.new("RGBA", (w * S, h * S), (0, 0, 0, 0))
    logo_h = int(h * 0.72)
    logo = render_base(logo_h, inset_ratio=0.0)
    logo = logo.resize((logo_h, logo_h), Image.LANCZOS)
    img.paste(logo, (int(h * 0.14), int((h - logo_h) / 2)), logo)
    return img.resize((w, h), Image.LANCZOS)


def render_splash(w, h):
    """启动图：红色背景 + 居中 logo。"""
    S = 2
    img = Image.new("RGBA", (w * S, h * S), RED)
    size = int(h * 0.42)
    logo = render_base(size)
    logo = logo.resize((size, size), Image.LANCZOS)
    img.paste(logo, (int((w - size) / 2), int((h - size) / 2)), logo)
    return img.resize((w, h), Image.LANCZOS)


def main():
    os.makedirs(ASSETS, exist_ok=True)

    jobs = [
        # Windows 磁贴 / 任务栏（PNG 资产约定按 scale 命名）
        ("Square44x44Logo.scale-200.png", 88),
        ("Square150x150Logo.scale-200.png", 300),
        ("Wide310x150Logo.scale-200.png", 620, 300),
        ("SplashScreen.scale-200.png", 1240, 600),
        ("LockScreenLogo.scale-200.png", 48),
        ("StoreLogo.png", 50),

        # 任务栏各尺寸变体
        ("Square44x44Logo.targetsize-24_altform-unplated.png", 24),
        ("Square44x44Logo.targetsize-32_altform-unplated.png", 32),
        ("Square44x44Logo.targetsize-48_altform-unplated.png", 48),
        ("Square44x44Logo.targetsize-256_altform-unplated.png", 256),
    ]

    for job in jobs:
        name = job[0]
        if len(job) == 2:
            size = job[1]
            img = render_base(size)
        elif name.startswith("Wide"):
            img = render_wide(job[1], job[2])
        else:
            img = render_splash(job[1], job[2])

        path = os.path.join(ASSETS, name)
        img.save(path, "PNG")
        print(f"{name:58s} {img.size[0]}x{img.size[1]}")

    print("\n全部图标已生成")


if __name__ == "__main__":
    main()

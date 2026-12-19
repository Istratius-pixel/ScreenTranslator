"""Генерирует src/app.ico: скруглённый квадрат с рамкой выделения и буквами «AЯ».

Запуск: python build/make_icon.py
"""
import os
from PIL import Image, ImageDraw, ImageFont

SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "src", "app.ico")

TOP = (61, 113, 245)     # синий
BOTTOM = (150, 90, 246)  # фиолетовый
ACCENT = (30, 144, 255)  # цвет рамки выделения (совпадает с рамкой оверлея)


def lerp(a, b, t):
    return tuple(int(round(a[i] + (b[i] - a[i]) * t)) for i in range(3))


def font(size):
    for name in ("seguisb.ttf", "segoeuib.ttf", "segoeui.ttf", "arialbd.ttf"):
        path = os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Fonts", name)
        if os.path.exists(path):
            return ImageFont.truetype(path, size)
    return ImageFont.load_default()


def make(size):
    # Рисуем в 4x и уменьшаем — так края получаются ровными на любом размере.
    k = 4 if size <= 64 else 2
    s = size * k
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))

    gradient = Image.new("RGBA", (s, s))
    gd = ImageDraw.Draw(gradient)
    for y in range(s):
        gd.line([(0, y), (s, y)], fill=lerp(TOP, BOTTOM, y / max(1, s - 1)) + (255,))
    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, s - 1, s - 1], radius=int(s * 0.24), fill=255)
    img.paste(gradient, (0, 0), mask)

    d = ImageDraw.Draw(img)
    # рамка выделения с «уголками»
    inset = s * 0.18
    x0, y0, x1, y1 = inset, inset, s - inset, s - inset
    w = max(1, int(s * 0.055))
    d.rounded_rectangle([x0, y0, x1, y1], radius=int(s * 0.06), outline=(255, 255, 255, 255), width=w)
    arm = s * 0.12
    hw = max(1, int(s * 0.075))
    for (cx, cy, dx, dy) in ((x0, y0, 1, 1), (x1, y0, -1, 1), (x0, y1, 1, -1), (x1, y1, -1, -1)):
        d.rectangle([cx - hw / 2, cy - hw / 2, cx + hw / 2, cy + hw / 2], fill=ACCENT + (255,))
        d.line([(cx, cy), (cx + dx * arm, cy)], fill=ACCENT + (255,), width=hw)
        d.line([(cx, cy), (cx, cy + dy * arm)], fill=ACCENT + (255,), width=hw)

    f = font(int(s * 0.46))
    text = "AЯ"
    bbox = d.textbbox((0, 0), text, font=f)
    tw, th = bbox[2] - bbox[0], bbox[3] - bbox[1]
    d.text(((s - tw) / 2 - bbox[0], (s - th) / 2 - bbox[1] - s * 0.02), text, font=f, fill=(255, 255, 255, 255))

    return img.resize((size, size), Image.LANCZOS)


def main():
    images = [make(n) for n in SIZES]
    images[-1].save(OUT, format="ICO", sizes=[(n, n) for n in SIZES], append_images=images[:-1])
    check = Image.open(OUT)
    print("saved", OUT, "sizes", sorted(check.ico.sizes()))


if __name__ == "__main__":
    main()

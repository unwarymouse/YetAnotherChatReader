"""Draw the app logo: a chat bubble with sound bars on a dark tile.

Writes src/Yacr.App/Assets/app.ico (16-256 px) and app.png (512 px).
Needs Pillow:  python tools/make_icon.py
"""
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "src" / "Yacr.App" / "Assets"

SIZE = 1024                      # drawn large, then scaled down smoothly
BG_TOP = (36, 52, 92)
BG_BOTTOM = (16, 22, 42)
BUBBLE = (245, 247, 252)
BARS = [(56, 189, 248), (99, 102, 241), (168, 85, 247), (99, 102, 241), (56, 189, 248)]


def draw(size: int = SIZE) -> Image.Image:
    s = size / 1024
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))

    # Tile: rounded square with a vertical gradient.
    grad = Image.new("RGBA", (size, size))
    gd = ImageDraw.Draw(grad)
    for y in range(size):
        t = y / (size - 1)
        gd.line([(0, y), (size, y)], fill=tuple(int(a + (b - a) * t) for a, b in zip(BG_TOP, BG_BOTTOM)) + (255,))
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, size - 1, size - 1], radius=int(220 * s), fill=255)
    img.paste(grad, (0, 0), mask)

    d = ImageDraw.Draw(img)

    # Speech bubble with a tail at the lower left.
    left, top, right, bottom = 150 * s, 190 * s, 874 * s, 700 * s
    d.rounded_rectangle([left, top, right, bottom], radius=int(150 * s), fill=BUBBLE)
    d.polygon([(250 * s, 640 * s), (420 * s, 680 * s), (200 * s, 860 * s)], fill=BUBBLE)

    # Sound bars inside the bubble, tallest in the middle.
    heights = [150, 280, 380, 280, 150]
    bar_w, gap = 84 * s, 46 * s
    total = len(heights) * bar_w + (len(heights) - 1) * gap
    x = (left + right) / 2 - total / 2
    cy = (top + bottom) / 2
    for h, colour in zip(heights, BARS):
        hh = h * s / 2
        d.rounded_rectangle([x, cy - hh, x + bar_w, cy + hh], radius=int(bar_w / 2), fill=colour)
        x += bar_w + gap
    return img


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    big = draw()
    big.resize((512, 512), Image.LANCZOS).save(OUT / "app.png")
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [big.resize((n, n), Image.LANCZOS) for n in sizes]
    frames[-1].save(OUT / "app.ico", sizes=[(n, n) for n in sizes], append_images=frames[:-1])
    print(f"Wrote {OUT / 'app.ico'} and {OUT / 'app.png'}")


if __name__ == "__main__":
    main()

"""Generates the installer icon (multi-size .ico) and a 256 px PNG used by the header banner.

    python make_icon.py            -> app.ico (16..256 px) and app.png (256 px) next to this script

Design: near-black rounded tile, stylized pine tree (dark green, bone-white rim light) and a "double frame" mark
(two offset frames, amber + blood red) = frame generation. Drawn at 1024 px and downscaled per size.
"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

HERE = Path(__file__).resolve().parent
S = 1024
BG, BG2 = (11, 13, 11, 255), (22, 34, 26, 255)
PINE, PINE_DARK, RIM = (46, 94, 60, 255), (28, 58, 38, 255), (232, 226, 208, 255)
AMBER, RED = (217, 164, 65, 255), (179, 54, 44, 255)


def tile() -> Image.Image:
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle((24, 24, S - 24, S - 24), radius=180, fill=255)
    grad = Image.new("RGBA", (S, S), BG)
    g = ImageDraw.Draw(grad)
    for r in range(560, 0, -8):   # soft green glow behind the tree
        t = r / 560
        col = tuple(int(BG[i] * t + BG2[i] * (1 - t)) for i in range(3)) + (255,)
        g.ellipse((S * 0.42 - r, S * 0.45 - r, S * 0.42 + r, S * 0.45 + r), fill=col)
    im.paste(grad, (0, 0), mask)
    ImageDraw.Draw(im).rounded_rectangle((24, 24, S - 24, S - 24), radius=180, outline=(38, 48, 42, 255), width=10)
    return im


def pine(d: ImageDraw.ImageDraw, cx: float, top: float, h: float, w: float) -> None:
    tiers = [(0.00, 0.42, 0.45), (0.22, 0.66, 0.70), (0.45, 0.90, 1.00)]   # (top, bottom, width) fractions
    for t0, t1, wf in tiers:
        y0, y1, half = top + h * t0, top + h * t1, w * wf / 2
        d.polygon([(cx, y0), (cx + half, y1), (cx - half, y1)], fill=PINE_DARK)
        d.polygon([(cx, y0), (cx + half * 0.15, y1), (cx - half, y1)], fill=PINE)          # lit side
        d.line([(cx, y0), (cx - half, y1)], fill=RIM, width=10)                            # rim light
    d.rectangle((cx - w * 0.05, top + h * 0.90, cx + w * 0.05, top + h * 1.02), fill=(70, 52, 36, 255))


def frames(d: ImageDraw.ImageDraw) -> None:
    d.rounded_rectangle((560, 560, 860, 800), radius=28, outline=RED, width=34)
    d.rounded_rectangle((640, 640, 940, 880), radius=28, outline=AMBER, width=34)


def main() -> None:
    im = tile()
    d = ImageDraw.Draw(im)
    pine(d, cx=400, top=150, h=700, w=520)
    frames(d)
    im = im.filter(ImageFilter.SMOOTH)
    sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    im.resize((256, 256), Image.LANCZOS).save(HERE / "app.png")
    im.save(HERE / "app.ico", sizes=[(s, s) for s in sizes])
    print("written:", HERE / "app.ico", HERE / "app.png")


if __name__ == "__main__":
    main()

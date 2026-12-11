"""Builds mod/Data/thumbnail.png (960x540, the Workshop / mod.io image) in the Beaver mods' style:
a game scene, the title in Rockwell Extra Bold with a dark outline, a subtitle, and the panel itself.
Usage: python tools/make_thumbnail.py <background.png>"""
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageEnhance, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parent.parent
W, H = 960, 540
FONTS = Path("C:/Windows/Fonts")


def cover(img, w, h):
    scale = max(w / img.width, h / img.height)
    img = img.resize((round(img.width * scale), round(img.height * scale)), Image.LANCZOS)
    x, y = (img.width - w) // 2, (img.height - h) // 2
    return img.crop((x, y, x + w, y + h))


def shadowed(base, img, pos, blur=10, offset=(0, 6), alpha=170):
    shadow = Image.new("RGBA", base.size, (0, 0, 0, 0))
    mask = Image.new("L", img.size, alpha)
    shadow.paste((0, 0, 0, 255), (pos[0] + offset[0], pos[1] + offset[1]), mask)
    base.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(blur)))
    base.alpha_composite(img, pos)


def text(base, xy, s, font, fill, stroke, stroke_fill, shadow=6):
    layer = Image.new("RGBA", base.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    d.text((xy[0], xy[1] + shadow), s, font=font, fill=(0, 0, 0, 150), anchor="mt",
           stroke_width=stroke, stroke_fill=(0, 0, 0, 150))
    base.alpha_composite(layer.filter(ImageFilter.GaussianBlur(4)))
    ImageDraw.Draw(base).text(xy, s, font=font, fill=fill, anchor="mt", stroke_width=stroke, stroke_fill=stroke_fill)


def panel_of(path):
    """The panel inside a screenshot: the rows and columns that are mostly not the blue sky around it."""
    import numpy as np
    img = Image.open(path).convert("RGBA")
    a = np.asarray(img.convert("RGB")).astype(int)
    solid = ~(a[:, :, 2] > a[:, :, 0] + 40)
    cols = np.where(solid.mean(0) > 0.5)[0]
    rows = np.where(solid.mean(1) > 0.5)[0]
    return img.crop((cols.min(), rows.min(), cols.max() + 1, rows.max() + 1))


def scaled(img, height):
    return img.resize((round(img.width * height / img.height), height), Image.LANCZOS)


def main(background):
    bg = cover(Image.open(background).convert("RGB"), W, H)
    bg = ImageEnhance.Brightness(bg.filter(ImageFilter.GaussianBlur(1.5))).enhance(0.8)
    base = bg.convert("RGBA")
    # Darken the top for the title.
    fade = Image.new("L", (1, H))
    for y in range(H):
        fade.putpixel((0, y), max(0, int(150 * (1 - y / 230))))
    base.alpha_composite(Image.merge("RGBA", [Image.new("L", (W, H), 0)] * 3 + [fade.resize((W, H))]))

    steam = ROOT / "store" / "steam"
    panel = scaled(panel_of(steam / "02-summary.png"), 318)
    strip = scaled(panel_of(steam / "01-compact-strip.png"), 142)
    gap = 36
    left = (W - strip.width - gap - panel.width) // 2
    top = 196
    shadowed(base, strip, (left, top + (panel.height - strip.height) // 2))
    shadowed(base, panel, (left + strip.width + gap, top))

    title = ImageFont.truetype(str(FONTS / "ROCKEB.TTF"), 76)
    sub = ImageFont.truetype(str(FONTS / "segoeuib.ttf"), 30)
    text(base, (W // 2, 26), "Timber Profiler", title, (255, 255, 255), 5, (24, 34, 52))
    text(base, (W // 2, 120), "FPS  \u2022  Mod Performance", sub, (255, 255, 255), 3, (24, 34, 52), 3)

    out = ROOT / "mod" / "Data" / "thumbnail.png"
    base.convert("RGB").save(out, optimize=True)
    print(out)


if __name__ == "__main__":
    main(sys.argv[1])

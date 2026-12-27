#!/usr/bin/env python3
"""PC Agent logo assets dobara banao (v0.9.9).

Background remove, PNG jaisa: peeche kuch nahi (bahar
transparent), kaala/safed background bilkul nahi, sirf poora
gol NEELA daira kinare se kinare tak. Har halki glow/ring
alag layer par alpha-composite hoti hai taake neeche wali
opaque neeli satah ki alpha kabhi kam na ho.

Chalao: python3 docs/make-logo-assets.py
"""
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "src" / "PcAgent.App" / "Assets"
SS = 4  # supersample, kinara saaf gol


def gradient(size, box, c1, c2):
    """Forward-diagonal linear gradient, sirf box ke andar."""
    x0, y0, x1, y1 = [int(v) for v in box]
    w, h = max(1, x1 - x0), max(1, y1 - y0)
    img = Image.new("RGBA", (w, h))
    px = img.load()
    for y in range(h):
        for x in range(w):
            t = (x + y) / max(1, w + h - 2)
            px[x, y] = tuple(
                round(c1[i] + (c2[i] - c1[i]) * t) for i in range(3)
            ) + (255,)
    out = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    out.paste(img, (x0, y0))
    return out


def masked(size, box, fill_img):
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).ellipse(box, fill=255)
    out = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    out.paste(fill_img, (0, 0), mask)
    return out


def solid(size, box, color):
    layer = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    ImageDraw.Draw(layer).ellipse(box, fill=color)
    return layer


def orbit(size, angle, color, width):
    layer = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    u = size / 1024
    ImageDraw.Draw(layer).ellipse(
        [(512 - 430) * u, (512 - 165) * u,
         (512 + 430) * u, (512 + 165) * u],
        outline=color, width=max(1, round(width * u)))
    return layer.rotate(angle, resample=Image.BICUBIC,
                        center=(size / 2, size / 2))


def draw(size):
    s = size * SS
    u = s / 1024

    def B(x, y, w, h):
        return [x * u, y * u, (x + w) * u, (y + h) * u]

    # Poora gol NEELA daira: kinara bilkul box ko chhoota hai,
    # bahar sirf transparent (kaala/safed background nahi).
    img = masked(s, [0, 0, s - 1, s - 1],
                 gradient(s, [0, 0, s, s],
                          (56, 189, 248), (29, 78, 216)))
    # Andar ki har cheez circle clip mein.
    inner = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    inner.alpha_composite(solid(s, B(90, 60, 620, 520),
                                (186, 230, 253, 70)))
    inner.alpha_composite(solid(s, B(430, 500, 640, 560),
                                (30, 64, 175, 60)))
    inner.alpha_composite(orbit(s, 28, (224, 242, 254, 150), 7))
    inner.alpha_composite(solid(s, B(250, 210, 330, 210),
                                (224, 242, 254, 120)))
    inner.alpha_composite(solid(s, B(452, 452, 120, 120),
                                (255, 255, 255, 90)))
    inner.alpha_composite(solid(s, B(482, 482, 60, 60),
                                (255, 255, 255, 255)))
    inner.alpha_composite(orbit(s, -18, (255, 255, 255, 200), 8))
    rim = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    ImageDraw.Draw(rim).ellipse(
        [0, 0, s - 1, s - 1], outline=(186, 230, 253, 160),
        width=max(1, round(4 * u)))
    inner.alpha_composite(rim)
    clip = Image.new("L", (s, s), 0)
    ImageDraw.Draw(clip).ellipse([0, 0, s - 1, s - 1], fill=255)
    inner.putalpha(Image.composite(
        inner.getchannel("A"), Image.new("L", (s, s), 0), clip))
    img.alpha_composite(inner)
    # Orbit node, neelay daire ke andar.
    img.alpha_composite(solid(s, B(128, 588, 44, 44),
                              (255, 255, 255, 255)))
    img.alpha_composite(solid(s, B(852, 382, 40, 40),
                              (165, 243, 252, 255)))
    if size >= 48:
        img.alpha_composite(solid(s, B(788, 724, 26, 26),
                                  (255, 255, 255, 255)))
    return img.resize((size, size), Image.LANCZOS)


def main():
    ASSETS.mkdir(parents=True, exist_ok=True)
    master = draw(1024)
    master.save(ASSETS / "pc-agent-logo.png")
    icons = []
    for size in (16, 32, 48, 64, 128, 256, 512):
        im = master.resize((size, size), Image.LANCZOS)
        im.save(ASSETS / f"pc-agent-{size}.png")
        if size <= 256:
            icons.append(im)
    icons[-1].save(ASSETS / "pc-agent.ico",
                   format="ICO",
                   sizes=[(im.width, im.height) for im in icons],
                   append_images=icons[:-1])
    # Saboot: konay transparent, kinare/beech neela opaque,
    # kaala background kahin nahi.
    a = master.getchannel("A")
    for corner in ((0, 0), (1023, 0), (0, 1023), (1023, 1023)):
        assert a.getpixel(corner) == 0, corner
    assert a.getpixel((512, 512)) == 255
    for edge in ((512, 6), (6, 512), (1017, 512), (512, 1017)):
        r, g, b, alpha = master.getpixel(edge)
        assert alpha == 255 and b > r + 50 and b > 120, (edge, r, g, b)
    dark = sum(1 for r, g, b, alpha in master.getdata()
               if alpha > 200 and r < 40 and g < 40 and b < 90)
    assert dark == 0, f"kaale pixel {dark}"
    mid = sum(a.histogram()[1:255])
    print(f"logo assets tayyar: konay transparent, poora gol "
          f"neela daira, kaala 0 px, kinara mid-alpha {mid} px")


if __name__ == "__main__":
    main()

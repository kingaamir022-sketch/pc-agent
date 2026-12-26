"""v0.7.6 live health best design preview:
docs/mockups/health-v076.png (PIL preview, asal screenshot nahi).

Har cheez ka apna gol card (CPU/RAM/Disk/GPU/Temperature), bara
number, apna chhota graph, rang sirf halat par; band ki hui
cheezein saaf rows mein.
Chalao: python3 docs/make-health-v076-mockup.py
"""
from PIL import Image, ImageDraw, ImageFont
import math
import os

W, H = 1600, 1240
BG = (250, 249, 245)
CARD = (255, 254, 251)
BORD = (230, 225, 213)
INK = (31, 30, 27)
MUT = (107, 103, 94)
ACCENT = (193, 95, 60)
SOFT = (240, 238, 230)
GREEN = (21, 128, 61)
GREENBG = (220, 252, 231)
AMBER = (217, 119, 6)
AMBERBG = (254, 243, 199)
RED = (220, 38, 38)
REDBG = (254, 226, 226)
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, 'mockups', 'health-v076.png')


def F(sz, b=False):
    return ImageFont.truetype(
        '/usr/share/fonts/truetype/dejavu/DejaVuSans%s.ttf'
        % ('-Bold' if b else ''), sz)


img = Image.new('RGB', (W, H), BG)
d = ImageDraw.Draw(img, 'RGBA')


def rr(box, r, fill=None, outline=None, width=1):
    d.rounded_rectangle(box, r, fill=fill, outline=outline,
                        width=width)


def text(x, y, s, font, fill=INK, anchor='la'):
    d.text((x, y), s, font=font, fill=fill, anchor=anchor)


# Sidebar (Muse jaisa halka)
d.rectangle([0, 0, 300, H], fill=SOFT)
text(36, 34, 'PC Agent', F(28, 1))
text(36, 74, 'apne PC ka control', F(16), MUT)
rr([28, 112, 272, 162], 14, fill=CARD, outline=BORD)
text(52, 137, '+   New chat', F(18, 1), anchor='lm')
nav = ['Home', 'Pairing', 'Login', 'PC Health', 'Khyal', 'Ijazat',
       'Connectors', 'Chats', 'Security', 'Kaam', 'Settings',
       'Activity Log']
y = 196
for item in nav:
    if item == 'Home':
        rr([20, y - 8, 280, y + 34], 12, fill=(237, 233, 223))
    text(52, y + 13, item, F(18, item == 'Home'), anchor='lm')
    y += 52
rr([28, H - 150, 272, H - 88], 16, fill=RED)
text(150, H - 119, 'STOP', F(22, 1), (255, 255, 255), 'mm')
d.ellipse([36, H - 72, 76, H - 32], fill=ACCENT)
text(56, H - 52, 'A', F(18, 1), (255, 255, 255), 'mm')
text(88, H - 52, 'ki***@gmail.com', F(15), MUT, 'lm')

# Header
text(348, 36, 'Home', F(30, 1))
text(348, 80, 'PC ki halat, jaldi kaam aur haal hi ke kaam',
     F(16), MUT)
d.line([300, 122, W, 122], fill=BORD, width=1)

# Device hero
rr([348, 150, 1552, 268], 20, fill=CARD, outline=BORD)
d.ellipse([380, 176, 448, 244], fill=ACCENT)
text(414, 210, 'A', F(30, 1), (255, 255, 255), 'mm')
text(476, 182, 'DESKTOP-MUAVMPB', F(27, 1))
d.ellipse([478, 228, 494, 244], fill=GREEN)
text(506, 236, 'Online hai — Muse se jura hua', F(17, 1),
     GREEN, 'lm')

# Live health card
rr([348, 292, 1552, 880], 20, fill=CARD, outline=BORD)
rr([380, 320, 432, 372], 13, fill=GREENBG)
text(406, 346, '+', F(30, 1), GREEN, 'mm')
text(452, 318, 'PC ki live halat', F(24, 1))
text(452, 352, 'Har 3 second taaza — editing ke doran load '
     'zyada ho to be-fazool background cheezein band, '
     'phir wapas on', F(15), MUT)


def icon(kind, cx, cy, color):
    w = 3
    if kind == 'cpu':
        rr([cx - 13, cy - 13, cx + 13, cy + 13], 4,
           outline=color, width=w)
        rr([cx - 5, cy - 5, cx + 5, cy + 5], 2,
           outline=color, width=2)
        for dx in (-7, 7):
            d.line([cx + dx, cy - 20, cx + dx, cy - 13],
                   fill=color, width=w)
            d.line([cx + dx, cy + 13, cx + dx, cy + 20],
                   fill=color, width=w)
            d.line([cx - 20, cy + dx, cx - 13, cy + dx],
                   fill=color, width=w)
            d.line([cx + 13, cy + dx, cx + 20, cy + dx],
                   fill=color, width=w)
    elif kind == 'ram':
        rr([cx - 19, cy - 10, cx + 19, cy + 8], 4,
           outline=color, width=w)
        for dx in (-9, 0, 9):
            d.line([cx + dx, cy - 10, cx + dx, cy + 8],
                   fill=color, width=2)
            d.line([cx + dx - 2, cy + 8, cx + dx - 2, cy + 15],
                   fill=color, width=w)
    elif kind == 'disk':
        d.ellipse([cx - 16, cy - 16, cx + 16, cy + 16],
                  outline=color, width=w)
        d.ellipse([cx - 5, cy - 5, cx + 5, cy + 5],
                  outline=color, width=2)
        d.ellipse([cx - 2, cy - 2, cx + 2, cy + 2], fill=color)
    elif kind == 'gpu':
        rr([cx - 19, cy - 12, cx + 19, cy + 10], 4,
           outline=color, width=w)
        d.ellipse([cx - 14, cy - 7, cx - 1, cy + 6],
                  outline=color, width=2)
        d.ellipse([cx - 9, cy - 2, cx - 6, cy + 1], fill=color)
        d.line([cx + 6, cy - 4, cx + 14, cy - 4],
               fill=color, width=w)
        d.line([cx + 6, cy + 3, cx + 14, cy + 3],
               fill=color, width=w)
    elif kind == 'temp':
        rr([cx - 5, cy - 19, cx + 5, cy + 8], 5,
           outline=color, width=w)
        d.ellipse([cx - 8, cy + 5, cx + 8, cy + 21],
                  outline=color, width=w)
        d.ellipse([cx - 4, cy + 9, cx + 4, cy + 17], fill=color)
        d.line([cx, cy + 8, cx, cy - 8], fill=color, width=w)


metrics = [
    ('cpu', 'CPU', '92%', 'Editing chal rahi hai', RED, REDBG,
     lambda i: .62 + .30 * math.sin(i / 5.2) + i * .006),
    ('ram', 'RAM', '78%', '12.4 / 16.0 GB istemal', AMBER,
     AMBERBG, lambda i: .70 + .07 * math.sin(i / 6.0)),
    ('disk', 'DISK KHALI', '22%', 'Drive mein khali jagah',
     GREEN, GREENBG, lambda i: .24 - i * .0006),
    ('gpu', 'GPU', '64%', 'Graphics load', GREEN, GREENBG,
     lambda i: .45 + .22 * math.sin(i / 4.4 + 1)),
    ('temp', 'TEMPERATURE', '71°C', 'Processor garmi', GREEN,
     GREENBG, lambda i: .58 + .08 * math.sin(i / 7.0)),
]
x0, y0, cw, ch, gap = 380, 404, 221, 238, 15
for idx, (kind, label, value, detail, color, bg, fn) in \
        enumerate(metrics):
    x = x0 + idx * (cw + gap)
    rr([x, y0 + 4, x + cw, y0 + ch + 4], 18,
       fill=(31, 30, 27, 14))
    rr([x, y0, x + cw, y0 + ch], 18, fill=CARD, outline=BORD)
    rr([x + 20, y0 + 20, x + 64, y0 + 64], 12, fill=bg)
    icon(kind, x + 42, y0 + 42, color)
    text(x + 78, y0 + 42, label, F(13, 1), MUT, 'lm')
    d.ellipse([x + cw - 32, y0 + 36, x + cw - 20, y0 + 48],
              fill=color)
    text(x + 20, y0 + 78, value, F(40, 1))
    text(x + 20, y0 + 136, detail, F(14), MUT)
    gx, gy, gw, gh = x + 20, y0 + 168, cw - 40, 48
    pts = []
    for i in range(28):
        v = max(.04, min(.97, fn(i)))
        pts.append((gx + gw * i / 27, gy + gh * (1 - v)))
    d.polygon(pts + [(gx + gw, gy + gh), (gx, gy + gh)],
              fill=color + (34,))
    d.line(pts, fill=color, width=3, joint='curve')
    ex, ey = pts[-1]
    d.ellipse([ex - 4, ey - 4, ex + 4, ey + 4], fill=color)

# Editing halat + band rows
text(380, 676, 'Editing ke doran load 92% ho gaya, is liye '
     'be-fazool background cheezein band kar di hain.',
     F(16))
rows = [('GoogleUpdate',
         'Load zyada tha, is liye band ki'),
        ('AdobeARM', 'Load zyada tha, is liye band ki')]
ry = 712
for name, reason in rows:
    rr([380, ry, 1520, ry + 62], 14, fill=SOFT, outline=BORD)
    rr([396, ry + 11, 436, ry + 51], 11, fill=AMBERBG)
    d.line([409, ry + 21, 409, ry + 41], fill=AMBER, width=4)
    d.line([423, ry + 21, 423, ry + 41], fill=AMBER, width=4)
    text(452, ry + 10, name, F(18, 1))
    text(452, ry + 36, reason, F(14), MUT)
    rr([1404, ry + 16, 1500, ry + 46], 15, fill=AMBERBG)
    text(1452, ry + 31, 'band hai', F(14, 1), AMBER, 'mm')
    ry += 74

# Wapas on button
rr([348, 904, 900, 968], 16, fill=CARD, outline=BORD)
text(624, 936, 'Band ki hui cheezein wapas on karo',
     F(18, 1), INK, 'mm')

# Channel card jhalak
rr([348, 992, 1552, 1136], 20, fill=CARD, outline=BORD)
text(380, 1018, 'Maujooda channel', F(22, 1))
text(380, 1052, 'Kaam isi channel ke connectors se hoga',
     F(15), MUT)
d.ellipse([380, 1080, 424, 1124], fill=ACCENT)
text(402, 1102, 'H', F(20, 1), (255, 255, 255), 'mm')
text(440, 1102, 'History Channel', F(19, 1), INK, 'lm')

os.makedirs(os.path.dirname(OUT), exist_ok=True)
img.save(OUT)
print(OUT)

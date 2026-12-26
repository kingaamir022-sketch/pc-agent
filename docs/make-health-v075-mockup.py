"""v0.7.5 live health + Editing Mode preview:
docs/mockups/health-v075.png (PIL preview, asal screenshot nahi).

Home par live strip (CPU/RAM/disk/GPU/temperature, graph, rang),
Editing Mode halat, band ki hui cheezein wapas on button.
Chalao: python3 docs/make-health-v075-mockup.py
"""
from PIL import Image, ImageDraw, ImageFont
import math
import os

W, H = 1600, 1150
BG = (250, 249, 245)
CARD = (255, 254, 251)
BORD = (230, 225, 213)
INK = (31, 30, 27)
MUT = (107, 103, 94)
ACCENT = (193, 95, 60)
SOFT = (237, 233, 223)
GREEN = (22, 128, 61)
GREENBG = (220, 252, 231)
AMBER = (217, 119, 6)
RED = (220, 38, 38)
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, 'mockups', 'health-v075.png')


def F(sz, b=False):
    return ImageFont.truetype(
        '/usr/share/fonts/truetype/dejavu/DejaVuSans%s.ttf'
        % ('-Bold' if b else ''), sz)


img = Image.new('RGB', (W, H), BG)
d = ImageDraw.Draw(img, 'RGBA')

# Sidebar
d.rectangle([0, 0, 300, H], fill=(240, 238, 230))
d.text((36, 36), 'PC Agent', font=F(28, 1), fill=INK)
d.text((36, 76), 'apne PC ka control', font=F(16), fill=MUT)
d.rounded_rectangle([28, 118, 272, 172], 14, fill=CARD,
                    outline=BORD, width=2)
d.text((52, 133), '+  New chat', font=F(19, 1), fill=INK)
nav = ['Home', 'Pairing', 'Login', 'PC Health', 'Khyal',
       'Ijazat', 'Connectors', 'Chats', 'Security', 'Kaam',
       'Settings', 'Activity Log']
y = 196
for item in nav:
    if item == 'Home':
        d.rounded_rectangle([20, y - 6, 280, y + 40], 12, fill=SOFT)
    d.text((52, y), item, font=F(19, item == 'Home'), fill=INK)
    y += 52
d.rounded_rectangle([28, H - 150, 272, H - 92], 14, fill=RED)
d.text((150, H - 121), 'STOP', font=F(22, 1),
       fill=(255, 255, 255), anchor='mm')
d.ellipse([36, H - 72, 76, H - 32], fill=ACCENT)
d.text((56, H - 52), 'A', font=F(20, 1), fill=(255, 255, 255),
       anchor='mm')
d.text((90, H - 64), 'ki***@gmail.com', font=F(16), fill=MUT)

# Header
d.text((348, 40), 'Home', font=F(30, 1), fill=INK)
d.text((348, 86), 'PC ki halat, jaldi kaam aur haal hi mein '
       'kiye gaye kaam', font=F(17), fill=MUT)
d.line([300, 132, W, 132], fill=BORD, width=2)

# Hero card
d.rounded_rectangle([348, 164, 1552, 300], 18, fill=CARD,
                    outline=BORD, width=2)
d.ellipse([384, 196, 468, 280], fill=ACCENT)
d.text((426, 238), 'A', font=F(36, 1), fill=(255, 255, 255),
       anchor='mm')
d.text((500, 196), 'DESKTOP-MUAVMPB', font=F(30, 1), fill=INK)
d.ellipse([500, 248, 518, 266], fill=GREEN)
d.text((528, 244), 'Online hai — Muse se jura hua',
       font=F(19, 1), fill=GREEN)

# Live health card
d.rounded_rectangle([348, 332, 1552, 880], 18, fill=CARD,
                    outline=BORD, width=2)
d.rounded_rectangle([384, 364, 436, 416], 12, fill=GREENBG)
d.text((410, 390), '+', font=F(30, 1), fill=GREEN, anchor='mm')
d.text((456, 362), 'PC ki live halat', font=F(26, 1), fill=INK)
d.text((456, 398), 'CPU, RAM, disk, GPU aur temperature — '
       'har 3 second taaza', font=F(17), fill=MUT)
d.text((384, 452), 'CPU 92%   •   RAM 78% (12.4/16.0 GB)   •   '
       'Disk khali 22%   •   GPU 64%   •   Temperature 71°C',
       font=F(21, 1), fill=RED)

# Sparkline graph
gx, gy, gw, gh = 384, 512, 1132, 110
d.line([gx, gy + gh, gx + gw, gy + gh], fill=BORD, width=2)
for color, base, amp, phase in [
        (ACCENT, 0.72, 0.20, 0.0), (GREEN, 0.62, 0.10, 1.4),
        (AMBER, 0.45, 0.18, 2.8)]:
    pts = []
    for i in range(60):
        v = base + amp * math.sin(i / 6.0 + phase) + \
            (0.12 if i > 44 else 0)
        v = max(0.03, min(0.97, v))
        pts.append((gx + gw * i / 59, gy + gh * (1 - v)))
    d.line(pts, fill=color, width=4)
d.text((384, 640), 'CPU', font=F(16, 1), fill=ACCENT)
d.text((452, 640), 'RAM', font=F(16, 1), fill=GREEN)
d.text((532, 640), 'GPU', font=F(16, 1), fill=AMBER)
d.text((384, 680), 'Editing ke doran load 92% ho gaya, is liye '
       'be-fazool background cheezein', font=F(19), fill=INK)
d.text((384, 710), 'band kar di hain. Band: GoogleUpdate, '
       'AdobeARM — load normal ya editing', font=F(19), fill=INK)
d.text((384, 740 - 2), '', font=F(19), fill=INK)

# Button row
d.rounded_rectangle([384, 786, 900, 848], 14, fill=CARD,
                    outline=BORD, width=2)
d.text((642, 817), 'Band ki hui cheezein wapas on karo',
       font=F(19, 1), fill=INK, anchor='mm')

# Channel card jhalak
d.rounded_rectangle([348, 912, 1552, 1084], 18, fill=CARD,
                    outline=BORD, width=2)
d.text((384, 944), 'Maujooda channel', font=F(24, 1), fill=INK)
d.text((384, 988), 'Kaam isi channel ke connectors se hoga',
       font=F(17), fill=MUT)
d.ellipse([384, 1024, 436, 1076], fill=ACCENT)
d.text((410, 1050), 'H', font=F(24, 1), fill=(255, 255, 255),
       anchor='mm')
d.text((456, 1034), 'History Channel', font=F(21, 1), fill=INK)

os.makedirs(os.path.dirname(OUT), exist_ok=True)
img.save(OUT)
print(OUT)

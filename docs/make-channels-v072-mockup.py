"""v0.7.2 channel-wise connectors preview:
docs/mockups/channels-v072.png (PIL preview, asal screenshot nahi).

Connectors page: upar Channel card (naam likho, banao/chuno/
edit/delete), neeche usi channel ke connector cards halat +
account label ke saath, aur Drive/PC channel folder note.
Chalao: python3 docs/make-channels-v072-mockup.py
"""
from PIL import Image, ImageDraw, ImageFont
import os

W, H = 1600, 1210
BG = (250, 249, 245)
CARD = (255, 254, 251)
BORD = (230, 225, 213)
INK = (31, 30, 27)
MUT = (107, 103, 94)
ACCENT = (193, 95, 60)
SOFT = (237, 233, 223)
GREEN, GREENBG = (22, 128, 61), (220, 252, 231)
AMBER, AMBERBG = (180, 83, 9), (254, 243, 199)
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, 'mockups', 'channels-v072.png')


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
    if item == 'Connectors':
        d.rounded_rectangle([20, y - 6, 280, y + 40], 12, fill=SOFT)
    d.text((52, y), item, font=F(19, item == 'Connectors'),
           fill=INK)
    y += 52
d.rounded_rectangle([28, H - 150, 272, H - 92], 14,
                    fill=(220, 38, 38))
d.text((150, H - 121), 'STOP', font=F(22, 1), fill=(255, 255, 255),
       anchor='mm')
d.ellipse([36, H - 72, 76, H - 32], fill=ACCENT)
d.text((56, H - 52), 'A', font=F(20, 1), fill=(255, 255, 255),
       anchor='mm')
d.text((90, H - 64), 'ki***@gmail.com', font=F(16), fill=MUT)

# Header
d.text((348, 36), 'Connectors', font=F(30, 1), fill=INK)
d.text((348, 80), 'Har channel ke apne connectors, naam ke saath',
       font=F(17), fill=MUT)
d.line([(330, 118), (W - 40, 118)], fill=BORD, width=2)

x0, x1 = 348, W - 48


def card(y, h, title, sub):
    d.rounded_rectangle([x0, y, x1, y + h], 18, fill=CARD,
                        outline=BORD, width=2)
    d.rounded_rectangle([x0 + 24, y + 22, x0 + 76, y + 74], 14,
                        fill=SOFT)
    d.text((x0 + 50, y + 48), '◉', font=F(24, 1), fill=ACCENT,
           anchor='mm')
    d.text((x0 + 94, y + 24), title, font=F(23, 1), fill=INK)
    d.text((x0 + 94, y + 56), sub, font=F(16), fill=MUT)
    return y + 92


def button(x, y, w, text, primary=False, danger=False):
    fill = ACCENT if primary else CARD
    if danger:
        fill = (254, 226, 226)
    d.rounded_rectangle([x, y, x + w, y + 54], 14, fill=fill,
                        outline=BORD if not primary else ACCENT,
                        width=2)
    d.text((x + w // 2, y + 27), text, font=F(17, 1),
           fill=(255, 255, 255) if primary else
           ((220, 38, 38) if danger else INK), anchor='mm')


def field(x, y, w, text, muted=False):
    d.rounded_rectangle([x, y, x + w, y + 54], 12,
                        fill=(255, 255, 255), outline=BORD, width=2)
    d.text((x + 18, y + 27), text, font=F(17),
           fill=MUT if muted else INK, anchor='lm')


# Channel card
y = card(140, 330, 'Channel', 'Channel ka naam likhna lazmi hai')
d.text((x0 + 28, y), 'Chuna hua channel: "History Channel" — '
       'neeche sab connectors isi channel ke hain.',
       font=F(18, 1), fill=INK)
y += 44
d.text((x0 + 28, y + 27), 'Channel chunein', font=F(17, 1),
       fill=INK, anchor='lm')
field(x0 + 300, y, 560, 'History Channel')
d.text((x0 + 880, y + 27), '▾', font=F(18), fill=MUT, anchor='mm')
y += 72
d.text((x0 + 28, y + 27), 'Channel ka naam', font=F(17, 1),
       fill=INK, anchor='lm')
field(x0 + 300, y, 560, 'Channel ka naam likhein…', muted=True)
y += 76
button(x0 + 28, y, 430, 'Naya Channel Banao', primary=True)
button(x0 + 478, y, 430, 'Naam Badlo')
button(x0 + 928, y, 280, 'Channel Delete', danger=True)

# Connector cards
conns = [
    ('Claude (Cloud AI)', 'Script · Title · Description',
     '● Connect hai — channel "History Channel" (hi***@gmail.com)',
     GREEN, 'Connect Karo', 'Login Ho Gaya — Tasdeeq Karo'),
    ('ChatGPT', 'Thumbnail · Images · Script',
     '● Connect hai — channel "History Channel" (hi***@gmail.com)',
     GREEN, 'Connect Karo', 'Login Ho Gaya — Tasdeeq Karo'),
    ('YouTube', 'Upload · Research',
     '○ Connect nahi hai — channel "History Channel"',
     AMBER, 'Connect Karo', 'Login Ho Gaya — Tasdeeq Karo'),
]
y = 496
for name, sub, status, color, b1, b2 in conns:
    cy = card(y, 196, name, sub)
    d.text((x0 + 28, cy), status, font=F(18, 1), fill=color)
    button(x0 + 28, cy + 40, 430, b1, primary=True)
    button(x0 + 478, cy + 40, 560, b2)
    button(x0 + 1058, cy + 40, 150, 'Test')
    y += 212

# Folder note
d.rounded_rectangle([x0, y, x1, y + 64], 16, fill=GREENBG,
                    outline=BORD, width=2)
d.text((x0 + 28, y + 32),
       'Save Drive ho ya PC: "History Channel" naam ka folder '
       'auto banega, videos usi mein save hongi.',
       font=F(17, 1), fill=GREEN, anchor='lm')

img.save(OUT)
print(OUT)

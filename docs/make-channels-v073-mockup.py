"""v0.7.3 channel best + folder tartib + schedule preview:
docs/mockups/channels-v073.png (PIL preview, asal screenshot nahi).

Connectors page: channel search, avatar wale channel cards
(counts/aakhri kaam), upload calendar, folder tartib note, aur
floating assistant panel mein maujooda channel row.
Chalao: python3 docs/make-channels-v073-mockup.py
"""
from PIL import Image, ImageDraw, ImageFont
import os

W, H = 1600, 1400
BG = (250, 249, 245)
CARD = (255, 254, 251)
BORD = (230, 225, 213)
INK = (31, 30, 27)
MUT = (107, 103, 94)
ACCENT = (193, 95, 60)
SOFT = (237, 233, 223)
GREEN, GREENBG = (22, 128, 61), (220, 252, 231)
AMBER = (180, 83, 9)
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, 'mockups', 'channels-v073.png')


def F(sz, b=False):
    return ImageFont.truetype(
        '/usr/share/fonts/truetype/dejavu/DejaVuSans%s.ttf'
        % ('-Bold' if b else ''), sz)


img = Image.new('RGB', (W, H), BG)
d = ImageDraw.Draw(img, 'RGBA')

# Sidebar (Muse shell)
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


def avatar(x, y, size, initial, color):
    d.ellipse([x, y, x + size, y + size], fill=color)
    d.text((x + size // 2, y + size // 2), initial,
           font=F(int(size * 0.45), 1), fill=(255, 255, 255),
           anchor='mm')


def field(x, y, w, text, muted=False):
    d.rounded_rectangle([x, y, x + w, y + 54], 12,
                        fill=(255, 255, 255), outline=BORD, width=2)
    d.text((x + 18, y + 27), text, font=F(17),
           fill=MUT if muted else INK, anchor='lm')


def button(x, y, w, text, primary=False):
    fill = ACCENT if primary else CARD
    d.rounded_rectangle([x, y, x + w, y + 54], 14, fill=fill,
                        outline=BORD if not primary else ACCENT,
                        width=2)
    d.text((x + w // 2, y + 27), text, font=F(17, 1),
           fill=(255, 255, 255) if primary else INK, anchor='mm')


# Channel card: search + avatar cards
y = card(140, 500, 'Channel',
         'Channel ka naam likhna lazmi hai')
d.text((x0 + 28, y), 'Chuna hua channel: "History Channel" — '
       '2/16 connectors connect · 1 videos',
       font=F(18, 1), fill=INK)
y += 44
d.text((x0 + 28, y + 27), 'Channel search', font=F(17, 1),
       fill=INK, anchor='lm')
field(x0 + 300, y, 560, 'Channel search karein…', muted=True)
y += 72
channels = [
    ('C', (47, 111, 94), 'Cooking Channel',
     '0/16 connectors connect · 1 videos · Aakhri kaam: Cooking Video 1',
     False),
    ('H', (193, 95, 60), 'History Channel  (chuna hua channel)',
     '2/16 connectors connect · 1 videos · Aakhri kaam: History Video 1',
     True),
    ('Q', (62, 92, 154), 'Quiz Channel',
     '0/16 connectors connect · 2 videos · Aakhri kaam: Quiz Video 2',
     False),
]
for initial, color, name, counts, active in channels:
    if active:
        d.rounded_rectangle([x0 + 16, y - 6, x1 - 16, y + 84], 14,
                            fill=(247, 233, 226))
    avatar(x0 + 28, y + 6, 64, initial, color)
    d.text((x0 + 112, y + 6), name, font=F(20, 1), fill=INK)
    d.text((x0 + 112, y + 40), counts, font=F(16), fill=MUT)
    button(x1 - 300, y + 10, 272,
           'Chuna Hua Hai' if active else 'Yeh Channel Chunein',
           primary=not active)
    y += 96

# Calendar card
y = card(662, 300, 'Upload calendar',
         'Uploading aaj se 15 din baad; video upload se 10 din '
         'pehle banna start')
lines = [
    ('Aaj: 2026-12-26 · Pehli upload: 2027-01-10 '
     '(production 2026-12-31 se)', INK, True),
    ('Folder tartib: Channel Naam/tarikh — video + '
     'script/title/caption/thumbnail/clips usi mein', MUT, False),
    ('Upload 2027-01-10 (production 2026-12-31 se) — '
     'tayyar 0, baqi 4', INK, True),
    ('  [C] Cooking Channel: Cooking Video 1 — Ban rahi hai', MUT, False),
    ('  [H] History Channel: History Video 1 — Ban rahi hai', MUT, False),
    ('  [Q] Quiz Channel: Quiz Video 1 — Ban rahi hai', MUT, False),
    ('  [S] Sports Channel: Sports Video 1 — Ban rahi hai', MUT, False),
]
for text, color, bold in lines:
    d.text((x0 + 28, y), text, font=F(17, bold), fill=color)
    y += 30

# Folder tartib note
y = 982
d.rounded_rectangle([x0, y, x1, y + 64], 16, fill=GREENBG,
                    outline=BORD, width=2)
d.text((x0 + 28, y + 32),
       'Save Drive ho ya PC: "History Channel/2027-01-10/" '
       'tarikh folder mein video + saara material.',
       font=F(17, 1), fill=GREEN, anchor='lm')

# Floating assistant panel (neeche dayein) channel row ke saath
px, py, pw, ph = W - 470, H - 330, 420, 300
d.rounded_rectangle([px, py, px + pw, py + ph], 24, fill=CARD,
                    outline=BORD, width=2)
avatar(px + 20, py + 18, 44, 'H', ACCENT)
d.text((px + 78, py + 18), 'PC Agent', font=F(19, 1), fill=INK)
d.rounded_rectangle([px + 78, py + 46, px + 210, py + 74], 14,
                    fill=GREENBG)
d.text((px + 94, py + 60), 'Agent ON hai', font=F(14, 1),
       fill=GREEN, anchor='lm')
avatar(px + 20, py + 92, 44, 'H', ACCENT)
d.text((px + 78, py + 114), 'Channel:', font=F(16, 1), fill=INK,
       anchor='lm')
field(px + 168, py + 90, 232, 'History Channel')
d.rounded_rectangle([px + 20, py + 156, px + pw - 20, py + 216],
                    20, fill=(255, 255, 255), outline=BORD, width=2)
d.text((px + 38, py + 186), 'Yahan kaam likhein…', font=F(16),
       fill=MUT, anchor='lm')
d.ellipse([px + pw - 76, py + 164, px + pw - 32, py + 208],
          fill=ACCENT)
d.text((px + pw - 54, py + 186), '↑', font=F(20, 1),
       fill=(255, 255, 255), anchor='mm')
button(px + 20, py + 228, 170, 'App kholo')
d.rounded_rectangle([px + 204, py + 228, px + pw - 20, py + 272 - 0],
                    14, fill=(220, 38, 38))
d.text((px + 302, py + 250), 'STOP', font=F(17, 1),
       fill=(255, 255, 255), anchor='mm')

img.save(OUT)
print(OUT)

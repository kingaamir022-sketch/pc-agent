"""v0.7.1 floating assistant preview: docs/mockups/floating-v071.png
(PIL preview, asal app screenshot nahi).

Facebook chat-head jaisa gol button screen ke konay par hamesha
upar, click par chhoti Muse-jaisi chat panel (gol composer,
status chip, STOP button), right-click menu. User approve kare
to yahi design code mein hai (FloatingAssistant + Theme).
Chalao: python3 docs/make-floating-v071-mockup.py
"""
from PIL import Image, ImageDraw, ImageFont
import os

W, H = 1600, 1040
BG = (250, 249, 245)           # #FAF9F5 cream
CARD = (255, 254, 251)
BORD = (230, 225, 213)
INK = (31, 30, 27)
MUT = (107, 103, 94)
ACCENT = (193, 95, 60)         # terracotta
SOFT = (237, 233, 223)
GREEN, GREENBG = (22, 128, 61), (220, 252, 231)
RED, REDBG = (220, 38, 38), (254, 226, 226)
DESK1, DESK2 = (222, 216, 201), (196, 188, 168)
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, 'mockups', 'floating-v071.png')
LOGO = os.path.join(HERE, '..', 'src', 'PcAgent.App', 'Assets',
                    'pc-agent-256.png')


def F(sz, b=False):
    return ImageFont.truetype(
        '/usr/share/fonts/truetype/dejavu/DejaVuSans%s.ttf'
        % ('-Bold' if b else ''), sz)


img = Image.new('RGB', (W, H), DESK1)
d = ImageDraw.Draw(img, 'RGBA')
# Desktop jaisi halki gradient satah + peeche ek aam window
for y in range(H):
    t = y / H
    d.line([(0, y), (W, y)], fill=tuple(
        int(DESK1[i] + (DESK2[i] - DESK1[i]) * t) for i in range(3)))
d.rounded_rectangle([70, 80, 1010, 900], 18, fill=(246, 244, 238),
                    outline=BORD, width=2)
d.rounded_rectangle([70, 80, 1010, 140], 18, fill=SOFT)
d.rectangle([70, 122, 1010, 140], fill=SOFT)
for i, c in enumerate([(220, 38, 38), (217, 119, 6), (22, 163, 74)]):
    d.ellipse([100 + i * 34, 100, 118 + i * 34, 118], fill=c)
d.text((220, 98), 'Koi bhi app — assistant is ke upar rahega',
       font=F(19, 1), fill=MUT)
for i in range(6):
    y = 200 + i * 104
    d.rounded_rectangle([120, y, 960, y + 76], 16, fill=CARD,
                        outline=BORD, width=2)
    d.rounded_rectangle([148, y + 22, 148 + 420 - i * 46, y + 40],
                        9, fill=SOFT)
    d.rounded_rectangle([148, y + 50, 148 + 300 - i * 30, y + 64],
                        7, fill=(240, 238, 230))

logo = Image.open(LOGO).convert('RGBA')


def bubble(cx, cy, r, ring, dot, bang=False):
    d.ellipse([cx - r + 3, cy - r + 7, cx + r + 3, cy + r + 7],
              fill=(31, 30, 27, 46))
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=CARD)
    d.ellipse([cx - r + 2, cy - r + 2, cx + r - 2, cy + r - 2],
              outline=ring, width=5)
    s = int(r * 1.24)
    img.paste(logo.resize((s, s)), (cx - s // 2, cy - s // 2),
              logo.resize((s, s)))
    dr = int(r * 0.30)
    dx, dy = cx + r - dr - 2, cy + r - dr - 2
    d.ellipse([dx - dr - 4, dy - dr - 4, dx + dr + 4, dy + dr + 4],
              fill=(255, 255, 255))
    d.ellipse([dx - dr, dy - dr, dx + dr, dy + dr], fill=dot)
    if bang:
        d.text((dx, dy), '!', font=F(26, 1), fill=(255, 255, 255),
               anchor='mm')


# ---- chhoti chat panel (dayein, gol button ke upar) ----
px0, py0, px1, py1 = 1052, 64, 1552, 828
d.rounded_rectangle([px0, py0 + 6, px1, py1 + 6], 32,
                    fill=(31, 30, 27, 40))
d.rounded_rectangle([px0, py0, px1, py1], 32, fill=BG,
                    outline=BORD, width=2)
s = 56
img.paste(logo.resize((s, s)), (px0 + 24, py0 + 22),
          logo.resize((s, s)))
d.text((px0 + 96, py0 + 20), 'PC Agent', font=F(26, 1), fill=INK)
chip = 'Agent ON hai'
cw = int(d.textlength(chip, font=F(17, 1))) + 52
d.rounded_rectangle([px0 + 96, py0 + 58, px0 + 96 + cw, py0 + 96],
                    19, fill=GREENBG)
d.ellipse([px0 + 114, py0 + 71, px0 + 126, py0 + 83], fill=GREEN)
d.text((px0 + 136, py0 + 66), chip, font=F(17, 1), fill=GREEN)
d.text((px1 - 52, py0 + 44), '×', font=F(38, 1), fill=MUT,
       anchor='mm')
# bubbles
d.rounded_rectangle([px0 + 24, py0 + 128, px0 + 330, py0 + 216], 22,
                    fill=CARD, outline=BORD, width=2)
d.text((px0 + 46, py0 + 146), 'Assalam-o-Alaikum Aamir!',
       font=F(20), fill=INK)
d.text((px0 + 46, py0 + 178), 'Kaam likhein, main PC par',
       font=F(20), fill=INK)
d.text((px0 + 46, py0 + 204), '', font=F(20), fill=INK)
d.rounded_rectangle([px1 - 356, py0 + 240, px1 - 24, py0 + 328], 22,
                    fill=SOFT)
d.text((px1 - 330, py0 + 258), 'CapCut kholo aur kal wali',
       font=F(20), fill=INK)
d.text((px1 - 330, py0 + 290), 'video export kar do',
       font=F(20), fill=INK)
d.text((px0 + 24, py0 + 356),
       'Kaam likhein, Muse parh kar PC par karega.',
       font=F(18), fill=MUT)
# gol composer
cy0 = py1 - 196
d.rounded_rectangle([px0 + 24, cy0 + 4, px1 - 24, cy0 + 96], 30,
                    fill=(31, 30, 27, 26))
d.rounded_rectangle([px0 + 24, cy0, px1 - 24, cy0 + 92], 30,
                    fill=CARD, outline=BORD, width=2)
d.text((px0 + 52, cy0 + 30), 'Yahan kaam likhein...',
       font=F(21), fill=MUT)
d.ellipse([px1 - 104, cy0 + 16, px1 - 44, cy0 + 76], fill=ACCENT)
d.polygon([(px1 - 88, cy0 + 32), (px1 - 60, cy0 + 46),
           (px1 - 88, cy0 + 60)], fill=(255, 255, 255))
# neeche row: App kholo + STOP
by0 = py1 - 84
d.rounded_rectangle([px0 + 24, by0, px0 + 220, by0 + 60], 16,
                    fill=CARD, outline=BORD, width=2)
d.text((px0 + 122, by0 + 30), 'App kholo', font=F(20, 1), fill=INK,
       anchor='mm')
d.rounded_rectangle([px0 + 236, by0, px1 - 24, by0 + 60], 16,
                    fill=RED)
d.text(((px0 + 236 + px1 - 24) // 2, by0 + 30), 'STOP',
       font=F(24, 1), fill=(255, 255, 255), anchor='mm')

# ---- gol button neeche-dayein konay mein (tayyar halat) ----
bubble(1484, 924, 52, ACCENT, (22, 163, 74))

# ---- right-click menu ki chhoti misaal (bayein neeche) ----
mx0, my0 = 96, 912
d.rounded_rectangle([mx0, my0 + 4, mx0 + 330, my0 + 108], 14,
                    fill=(31, 30, 27, 36))
d.rounded_rectangle([mx0, my0, mx0 + 330, my0 + 104], 14,
                    fill=CARD, outline=BORD, width=2)
d.text((mx0 + 24, my0 + 12), 'Right-click menu:',
       font=F(17, 1), fill=MUT)
d.text((mx0 + 24, my0 + 42), 'App kholo  ·  Assistant chhupao',
       font=F(18), fill=INK)
d.text((mx0 + 24, my0 + 70), 'STOP', font=F(18, 1), fill=RED)

# ---- STOP halat wala chhota gol button (laal nishan) ----
bubble(560, 964, 40, RED, RED, bang=True)
d.text((620, 946), 'STOP par laal nishan', font=F(19, 1), fill=RED)
d.text((620, 976), 'login na ho to panel login page',
       font=F(18), fill=MUT)
d.text((620, 1002), 'ki taraf ishara karega', font=F(18), fill=MUT)

os.makedirs(os.path.dirname(OUT), exist_ok=True)
img.save(OUT)
print('saved', OUT)

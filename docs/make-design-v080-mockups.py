"""v0.8.0 same-to-same Muse previews: har page ki tasveer
docs/mockups/design-v080/ mein (PIL preview, asal app screenshot nahi).

Halki cream satah, halka sidebar saaf list icons ke saath, gol konay,
naram saaye, soft chips, chat bubbles, button hierarchy. User approve
kare to yahi design code mein hai (UiLayout palette + Theme).
Chalao: python3 docs/make-design-v080-mockups.py
"""
from PIL import Image, ImageDraw, ImageFont
import os

W, H = 1600, 1100
SIDEBAR = (240, 238, 230)      # #F0EEE6
SIDEBAR2 = (233, 230, 218)     # #E9E6DA
BG = (250, 249, 245)           # #FAF9F5
CARD = (255, 254, 251)         # #FFFEFB
BORD = (230, 225, 213)         # #E6E1D5
INK = (31, 30, 27)             # #1F1E1B
MUT = (107, 103, 94)           # #6B675E
ACCENT = (193, 95, 60)         # #C15F3C terracotta
ACCENT_BG = (246, 231, 222)
GREEN, GREENBG = (22, 128, 61), (220, 252, 231)
RED, REDBG = (220, 38, 38), (254, 226, 226)
AMBER, AMBERBG = (180, 110, 20), (254, 243, 199)
SOFT = (237, 233, 223)         # user bubble / selected tint
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, 'mockups', 'design-v080')
os.makedirs(OUT, exist_ok=True)

NAV = [('home', 'Home'), ('pairing', 'Pairing'), ('otp', 'Gmail Login'),
       ('health', 'PC Health'), ('khyal', 'Khyal'), ('ijazat', 'Ijazat'),
       ('connectors', 'Connectors'), ('security', 'Security'),
       ('kaam', 'Kaam / Workspaces'), ('chats', 'Chats / Goals'),
       ('settings', 'Settings'), ('log', 'Activity Log')]


def F(sz, b=False):
    return ImageFont.truetype(
        '/usr/share/fonts/truetype/dejavu/DejaVuSans%s.ttf'
        % ('-Bold' if b else ''), sz)


class Page:
    def __init__(self, selected, title, subtitle):
        self.img = Image.new('RGB', (W, H), BG)
        self.d = ImageDraw.Draw(self.img, 'RGBA')
        self.sidebar(selected)
        d = self.d
        d.text((372, 22), title, font=F(24, 1), fill=INK)
        d.text((374, 56), subtitle, font=F(15), fill=MUT)
        x = W - 44
        for label in ['Agent ON hai', 'Login hai', 'Relay online', 'Pair hai']:
            w = int(d.textlength(label, font=F(15, 1))) + 54
            x -= w
            self.rr([x, 24, x + w, 60], 18, fill=GREENBG)
            d.ellipse([x + 16, 38, x + 25, 47], fill=GREEN)
            d.text((x + 33, 33), label, font=F(14, 1), fill=GREEN)
            x -= 12
        self.y = 104
        d.line([(320, 88), (W, 88)], fill=BORD, width=2)

    def rr(self, box, r, fill=None, outline=None, w=1):
        self.d.rounded_rectangle(box, r, fill=fill, outline=outline, width=w)

    def shadow_card(self, box, r=22):
        x0, y0, x1, y1 = box
        self.rr([x0, y0 + 4, x1, y1 + 4], r, fill=(31, 30, 27, 18))
        self.rr(box, r, fill=CARD, outline=BORD, w=2)

    def icon(self, kind, cx, cy, col, s=1.25):
        d = self.d
        wdt = 3

        def P(x, y):
            return (cx + (x - 10) * s, cy + (y - 10) * s)

        def L(pts):
            d.line([P(*p) for p in pts], fill=col, width=wdt, joint='curve')

        def C(x, y, r):
            d.ellipse([P(x - r, y - r), P(x + r, y + r)], outline=col, width=wdt)

        if kind in ('home',):
            L([(3, 10), (10, 3.5), (17, 10)])
            L([(5, 8.5), (5, 16.5), (15, 16.5), (15, 8.5)])
        elif kind in ('security', 'khyal'):
            L([(10, 3), (16, 5.5), (16, 10), (10, 17), (4, 10), (4, 5.5), (10, 3)])
        elif kind in ('health',):
            L([(3, 10), (7, 10), (9, 5), (12, 15), (14, 10), (17, 10)])
        elif kind in ('chats',):
            self.rr([cx - 11 * s, cy - 8 * s, cx + 11 * s, cy + 6 * s],
                    6, outline=col, w=wdt)
            L([(6, 16), (6, 19), (12, 16)])
        elif kind in ('settings',):
            C(10, 10, 3.2)
            for a in range(0, 360, 60):
                import math
                x1 = 10 + 6.5 * math.cos(math.radians(a))
                y1 = 10 + 6.5 * math.sin(math.radians(a))
                x2 = 10 + 8.5 * math.cos(math.radians(a))
                y2 = 10 + 8.5 * math.sin(math.radians(a))
                L([(x1, y1), (x2, y2)])
        elif kind in ('log',):
            L([(6, 4), (6, 16)])
            for yy in (6, 10, 14):
                L([(9, yy), (16, yy)])
        elif kind in ('kaam',):
            self.rr([cx - 11 * s, cy - 7 * s, cx + 11 * s, cy + 8 * s],
                    5, outline=col, w=wdt)
            L([(6, 3), (6, 0), (14, 0), (14, 3)])
        elif kind in ('connectors',):
            L([(8, 3), (8, 8), (12, 8), (12, 3)])
            L([(6, 8), (14, 8), (14, 12), (10, 12), (10, 17)])
        elif kind in ('ijazat',):
            self.rr([cx - 11 * s, cy - 5 * s, cx + 11 * s, cy + 5 * s],
                    9, outline=col, w=wdt)
            d.ellipse([cx + 2 * s, cy - 3.5 * s, cx + 9 * s, cy + 3.5 * s],
                      fill=col)
        elif kind in ('otp',):
            C(10, 7, 3.5)
            L([(4, 17), (6, 12.5), (14, 12.5), (16, 17)])
        elif kind in ('pairing',):
            C(6.5, 6.5, 3); C(13.5, 13.5, 3); L([(8.5, 8.5), (11.5, 11.5)])
        else:
            C(10, 10, 6)

    def sidebar(self, selected):
        d = self.d
        for i in range(320):
            t = i / 320
            col = tuple(int(SIDEBAR[j] + (SIDEBAR2[j] - SIDEBAR[j]) * t)
                        for j in range(3))
            d.line([(i, 0), (i, H)], fill=col)
        d.line([(320, 0), (320, H)], fill=BORD, width=2)
        # brand: chhota logo + naam (Muse upar wali row)
        self.rr([24, 22, 66, 64], 13, fill=ACCENT)
        d.ellipse([35, 33, 55, 53], outline='white', width=3)
        d.ellipse([42, 40, 48, 46], fill='white')
        d.text((78, 24), 'PC Agent', font=F(22, 1), fill=INK)
        d.text((80, 52), 'apne PC ka control', font=F(13), fill=MUT)
        # New chat button
        self.rr([18, 84, 302, 130], 14, fill=CARD, outline=BORD, w=2)
        d.text((40, 94), '+   New chat', font=F(18, 1), fill=INK)
        # Chats search (Muse sidebar jaisi)
        self.rr([18, 140, 302, 184], 12, fill=CARD, outline=BORD, w=2)
        d.ellipse([36, 152, 54, 170], outline=MUT, width=3)
        d.line([(51, 167), (62, 178)], fill=MUT, width=3)
        d.text((74, 150), 'Chats search karo', font=F(16), fill=MUT)
        y = 196
        for kind, label in NAV:
            sel = kind == selected
            if sel:
                self.rr([18, y, 302, y + 38], 11, fill=SOFT)
            self.icon(kind, 50, y + 19, INK if sel else MUT, s=1.05)
            d.text((82, y + 8), label, font=F(16, 1 if sel else 0),
                   fill=INK if sel else (74, 70, 62))
            y += 40
        # Chats list tartib se (main pehle)
        y += 8
        d.text((32, y), 'Chats', font=F(14, 1), fill=MUT)
        y += 30
        for name, sel in [('Main Chat  (main)', selected == 'chats'),
                          ('Video wala kaam', False),
                          ('PC ki safai', False)]:
            if sel:
                self.rr([18, y, 302, y + 38], 11, fill=SOFT)
            self.icon('chats', 50, y + 19, ACCENT if sel else MUT, s=1.05)
            d.text((82, y + 8), name, font=F(16, 1 if sel else 0),
                   fill=INK if sel else (74, 70, 62))
            y += 41
        # STOP / ON / profile row (sab se neeche, Muse jaisa)
        self.rr([24, H - 252, 296, H - 192], 16, fill=RED)
        d.text((128, H - 236), 'STOP', font=F(24, 1), fill='white')
        self.rr([24, H - 180, 296, H - 128], 16, fill=CARD, outline=BORD, w=2)
        d.text((82, H - 166), 'Dobara ON Karo', font=F(18, 1), fill=GREEN)
        d.line([(18, H - 112), (302, H - 112)], fill=BORD, width=2)
        d.ellipse([24, H - 96, 72, H - 48], fill=ACCENT)
        d.text((40, H - 84), 'A', font=F(22, 1), fill='white')
        d.text((86, H - 94), 'ki***@gmail.com', font=F(17, 1), fill=INK)
        d.text((86, H - 68), 'Settings / Login', font=F(14), fill=MUT)
        d.text((24, H - 30), 'Ctrl+Alt+Shift+S \u00b7 v0.8.0 \u00b7 Kharcha: 0',
               font=F(13), fill=MUT)

    def hero(self, kind, title, subtitle):
        x0, x1 = 372, W - 44
        self.shadow_card([x0, self.y, x1, self.y + 112], 22)
        self.rr([x0 + 24, self.y + 24, x0 + 88, self.y + 88], 18,
                fill=ACCENT_BG)
        self.icon(kind, x0 + 56, self.y + 56, ACCENT, s=1.7)
        self.d.text((x0 + 112, self.y + 24), title, font=F(27, 1), fill=INK)
        self.d.text((x0 + 114, self.y + 64), subtitle, font=F(17), fill=MUT)
        self.y += 136

    def card(self, title, subtitle, height=210, kind='info'):
        x0, x1 = 372, W - 44
        self.shadow_card([x0, self.y, x1, self.y + height], 22)
        self.rr([x0 + 24, self.y + 22, x0 + 76, self.y + 74], 15,
                fill=ACCENT_BG)
        self.icon(kind, x0 + 50, self.y + 48, ACCENT, s=1.35)
        self.d.text((x0 + 94, self.y + 22), title, font=F(22, 1), fill=INK)
        self.d.text((x0 + 96, self.y + 54), subtitle, font=F(16), fill=MUT)
        top = self.y + 96
        self.y += height + 24
        return x0, top, x1

    def button(self, x, y, w, label, variant='primary'):
        fill, ink, bord = {
            'primary': (ACCENT, 'white', None),
            'dark': (INK, 'white', None),
            'secondary': (CARD, INK, BORD),
            'success': (GREEN, 'white', None),
            'danger': (CARD, RED, (252, 165, 165)),
        }[variant]
        self.rr([x, y, x + w, y + 54], 14, fill=fill, outline=bord, w=2)
        tw = self.d.textlength(label, font=F(18, 1))
        self.d.text((x + (w - tw) / 2, y + 13), label, font=F(18, 1),
                    fill=ink)

    def tiles(self, items):
        x0, x1 = 372, W - 44
        gap = 16
        w = (x1 - x0 - gap * (len(items) - 1)) // len(items)
        for i, (label, value, state) in enumerate(items):
            x = x0 + i * (w + gap)
            self.shadow_card([x, self.y, x + w, self.y + 118], 20)
            bg, ink = {'ok': (GREENBG, GREEN), 'bad': (REDBG, RED),
                       'warn': (AMBERBG, AMBER),
                       'neutral': (ACCENT_BG, ACCENT)}[state]
            self.rr([x + 18, self.y + 18, x + 64, self.y + 64], 13, fill=bg)
            self.icon('health', x + 41, self.y + 41, ink, s=1.1)
            self.d.text((x + 78, self.y + 20), label.upper(),
                        font=F(13, 1), fill=MUT)
            self.d.text((x + 78, self.y + 44), value, font=F(21, 1),
                        fill=INK)
            self.d.ellipse([x + 22, self.y + 90, x + 34, self.y + 102],
                           fill=ink)
        self.y += 142

    def save(self, name):
        self.img.save(os.path.join(OUT, name))
        print(name)


def home():
    p = Page('home', 'Home', 'PC ki halat, jaldi kaam aur abhi kya ho raha hai')
    x0, x1 = 372, W - 44
    p.shadow_card([x0, p.y, x1, p.y + 196], 24)
    p.rr([x0 + 28, p.y + 28, x0 + 112, p.y + 112], 24, fill=ACCENT)
    p.d.ellipse([x0 + 48, p.y + 48, x0 + 92, p.y + 92], outline='white',
                width=5)
    p.d.ellipse([x0 + 64, p.y + 64, x0 + 76, p.y + 76], fill='white')
    p.d.text((x0 + 140, p.y + 30), 'DESKTOP-MUAVMPB', font=F(34, 1), fill=INK)
    p.d.ellipse([x0 + 142, p.y + 84, x0 + 156, p.y + 98], fill=GREEN)
    p.d.text((x0 + 166, p.y + 78), 'Online hai — Muse se jura hua',
             font=F(19, 1), fill=GREEN)
    p.d.text((x0 + 142, p.y + 112), 'PC Agent v0.8.0 · Kharcha: 0 · Sirf aap ke PC ke liye',
             font=F(16), fill=MUT)
    cx = x0 + 140
    for label in ['Pair hai', 'Relay online', 'Login hai']:
        w = int(p.d.textlength(label, font=F(15, 1))) + 54
        p.rr([cx, p.y + 142, cx + w, p.y + 182], 20, fill=GREENBG)
        p.d.ellipse([cx + 16, p.y + 158, cx + 25, p.y + 167], fill=GREEN)
        p.d.text((cx + 33, p.y + 152), label, font=F(15, 1), fill=GREEN)
        cx += w + 12
    p.y += 220
    x0, top, x1 = p.card('Jaldi kaam', 'Ek click mein aam kaam', 190, 'kaam')
    bw = (x1 - x0 - 72) // 2
    for i, (t, s) in enumerate([('CapCut kholo', 'Video editor khul jayega'),
                                ('Chrome kholo', 'Browser khul jayega')]):
        x = x0 + 24 + i * (bw + 24)
        p.rr([x, top, x + bw, top + 76], 18, fill=CARD, outline=BORD, w=2)
        p.d.ellipse([x + 18, top + 14, x + 66, top + 62], fill=ACCENT_BG)
        p.icon('kaam', x + 42, top + 38, ACCENT, s=1.15)
        p.d.text((x + 84, top + 12), t, font=F(20, 1), fill=INK)
        p.d.text((x + 84, top + 42), s, font=F(15), fill=MUT)
    x0, top, x1 = p.card('Haal hi mein kiye gaye kaam',
                         'Aakhri kaam saade alfaaz mein', 220, 'log')
    for i, (t, tm) in enumerate([('CapCut khola', '23:41'),
                                 ('Screen ki tasveer li', '23:40'),
                                 ('PC ki maloomat lin', '23:38')]):
        yy = top + i * 40
        p.d.ellipse([x0 + 28, yy + 4, x0 + 56, yy + 32], fill=GREENBG)
        p.d.line([(x0 + 36, yy + 18), (x0 + 41, yy + 24), (x0 + 49, yy + 12)],
                 fill=GREEN, width=3)
        p.d.text((x0 + 72, yy + 4), t, font=F(18), fill=INK)
        p.d.text((x1 - 90, yy + 6), tm, font=F(15), fill=MUT)
    p.save('01-home.png')


def simple(sel, title, sub, kind, cards, fname, tiles=None):
    p = Page(sel, title, sub)
    p.hero(kind, title, sub)
    if tiles:
        p.tiles(tiles)
    for ctitle, csub, lines, btns in cards:
        h = 150 + len(lines) * 34 + (70 if btns else 10)
        x0, top, x1 = p.card(ctitle, csub, h, kind)
        yy = top
        for line in lines:
            p.d.text((x0 + 28, yy), line, font=F(17), fill=INK)
            yy += 34
        bx = x0 + 28
        for label, variant in btns:
            w = int(p.d.textlength(label, font=F(18, 1))) + 56
            p.button(bx, yy + 8, w, label, variant)
            bx += w + 16
    p.save(fname)


def chats():
    p = Page('chats', 'Chats / Goals', 'Har kaam ki apni chat, goals aur approvals')
    p.hero('chats', 'Chats / Goals', 'Har kaam ki apni chat')
    x0, x1 = 372, W - 44
    p.shadow_card([x0, p.y, x1, p.y + 500], 22)
    # assistant bubble (safed + border, bayein)
    p.rr([x0 + 28, p.y + 28, x0 + 640, p.y + 118], 20, fill=CARD,
         outline=BORD, w=2)
    p.d.text((x0 + 52, p.y + 48), 'Assalam-o-Alaikum Aamir, aaj kya kaam hai?',
             font=F(18), fill=INK)
    p.d.text((x0 + 52, p.y + 82), '09:41', font=F(13), fill=MUT)
    # user bubble (soft cream, dayein)
    p.rr([x1 - 560, p.y + 142, x1 - 28, p.y + 232], 20, fill=SOFT)
    p.d.text((x1 - 536, p.y + 162), 'CapCut mein 10 second ki video banao',
             font=F(18), fill=INK)
    p.d.text((x1 - 536, p.y + 196), '09:42', font=F(13), fill=MUT)
    for i, label in enumerate(['Edit', 'Copy']):
        bx = x1 - 28 - (i + 1) * 104
        p.rr([bx, p.y + 238, bx + 92, p.y + 270], 10,
             fill=CARD, outline=BORD, w=2)
        p.d.text((bx + 24, p.y + 245), label, font=F(15, 1), fill=MUT)
    p.rr([x0 + 28, p.y + 282, x0 + 700, p.y + 372], 20, fill=CARD,
         outline=BORD, w=2)
    p.d.text((x0 + 52, p.y + 302), 'Theek hai, images bana kar CapCut khol raha hoon.',
             font=F(18), fill=INK)
    p.d.text((x0 + 52, p.y + 336), '09:42', font=F(13), fill=MUT)
    # message button: Copy har message par, Edit apne par
    for bx, label in [(x0 + 28, 'Copy')]:
        p.rr([bx, p.y + 378, bx + 92, p.y + 410], 10,
             fill=CARD, outline=BORD, w=2)
        p.d.text((bx + 22, p.y + 385), label, font=F(15, 1),
                 fill=MUT)
    # composer: gol box, andar + aur gol send (Muse jaisa)
    p.rr([x0 + 28, p.y + 422, x1 - 28, p.y + 490], 30, fill=CARD,
         outline=BORD, w=2)
    p.d.text((x0 + 56, p.y + 438), '+', font=F(30), fill=MUT)
    p.d.text((x0 + 104, p.y + 444), 'Yahan kaam likhein\u2026',
             font=F(17), fill=MUT)
    p.d.ellipse([x1 - 92, p.y + 432, x1 - 44, p.y + 480], fill=ACCENT)
    p.d.line([(x1 - 68, p.y + 468), (x1 - 68, p.y + 446)], fill='white', width=4)
    p.d.line([(x1 - 78, p.y + 456), (x1 - 68, p.y + 444), (x1 - 58, p.y + 456)],
             fill='white', width=4, joint='curve')
    p.save('08-chats.png')


def settings():
    p = Page('settings', 'Settings', 'Connection, permission aur startup')
    p.hero('settings', 'Settings', 'Har setting ek saaf row mein')
    x0, x1 = 372, W - 44
    def group(title, rows):
        h = 96 + len(rows) * 84 + 16
        gx, top, gx1 = p.card(title, 'Muse-jaisi rows', h, 'settings')
        yy = top
        for name, detail, ctl in rows:
            p.d.text((gx + 28, yy + 4), name, font=F(18, 1), fill=INK)
            p.d.text((gx + 28, yy + 36), detail, font=F(15), fill=MUT)
            if ctl == 'toggle':
                p.rr([gx1 - 110, yy + 12, gx1 - 40, yy + 48], 18,
                     fill=ACCENT)
                p.d.ellipse([gx1 - 76, yy + 16, gx1 - 44, yy + 44],
                            fill='white')
            elif ctl == 'input':
                p.rr([gx1 - 430, yy + 6, gx1 - 28, yy + 56], 12,
                     fill=CARD, outline=BORD, w=2)
                p.d.text((gx1 - 410, yy + 18),
                         'pc-agent-relay...workers.dev',
                         font=F(15), fill=MUT)
            else:
                w = int(p.d.textlength(ctl, font=F(16, 1))) + 48
                p.rr([gx1 - 28 - w, yy + 4, gx1 - 28, yy + 58], 13,
                     fill=CARD, outline=BORD, w=2)
                p.d.text((gx1 - 28 - w + 24, yy + 17), ctl,
                         font=F(16, 1), fill=INK)
            yy += 84
            p.d.line([(gx + 28, yy - 10), (gx1 - 28, yy - 10)],
                     fill=BORD, width=2)
    group('Connection', [
        ('Relay URL', 'PC Agent ka rabta isi address se hota hai',
         'input'),
        ('Pairing', 'Sirf aap ka Muse is PC se jurega',
         'Pairing Kholo'),
        ('Gmail Login', 'Kaam login ke baad shuru hota hai',
         'Login Kholo')])
    group('General', [
        ('Windows ke saath start', 'PC on hote hi agent tayyar',
         'toggle'),
        ('Floating Assistant', 'Gol button screen ke konay par',
         'toggle'),
        ('PC Agent v0.8.0', 'Kharcha: 0', 'Update Check Karo')])
    p.save('11-settings.png')


home()
simple('pairing', 'Pairing', 'Sirf aap ka Muse is PC se jurega', 'pairing',
       [('Pairing code', 'Muse chat mein yah code likhein',
         ['Code:  4829 1735        Baqi waqt: 4 minute 32 second'],
         [('Naya Code Banao', 'primary'), ('Code Copy Karo', 'secondary')]),
        ('Hifazat', 'Code ek dafa chalta hai, 5 minute mein khatam',
         ['Ghalat code 5 dafa ho to code band ho jata hai.'], [])],
       '02-pairing.png',
       tiles=[('Pairing', 'Pair hai', 'ok'), ('Relay', 'Online', 'ok'),
              ('Code', '4:32 baqi', 'neutral'), ('Hifazat', 'Mazboot', 'ok')])
simple('otp', 'Gmail Login', 'Kaam login ke baad shuru hoga', 'otp',
       [('Login hai', 'ki***@gmail.com',
         ['Session baqi: 7 ghante 12 minute'],
         [('Logout', 'secondary'), ('Password Badlo', 'secondary')])],
       '03-login.png',
       tiles=[('Login session', 'Login hai', 'ok'), ('Gmail', 'ki***@gmail.com', 'neutral'),
              ('Baqi waqt', '7:12', 'neutral'), ('Hifazat', 'Mazboot', 'ok')])
simple('health', 'PC Health', 'Masla solve hoga, PC sirf bade khatray par band hoga',
       'health',
       [('Health check', 'Aakhri check: aaj subah',
         ['Defender aur Firewall ON hain. Disk mein jagah hai.'],
         [('Health Check Karo', 'primary'), ('Masla Solve Karo', 'success')])],
       '04-health.png',
       tiles=[('Halat', 'Achi', 'ok'), ('Blue screen', 'Koi nahi', 'ok'),
              ('Defender', 'ON', 'ok'), ('Firewall', 'ON', 'ok')])
simple('khyal', 'Khyal', 'Har cheez ka khyal — halat, backup, rozana report',
       'khyal',
       [('Kul halat: 82/100 — Achi halat', 'Rozana report subah 6 bajay',
         ['Theek hai: Defender, Disk, Internet, RAM / CPU.'],
         [('Poora Check Karo', 'primary'), ('Backup Set Karo', 'secondary')])],
       '05-khyal.png',
       tiles=[('Backup', 'Set hai', 'ok'), ('Disk', '33 GB khali', 'ok'),
              ('Internet', 'Online', 'ok'), ('Temperature', 'Maloom nahi', 'warn')])
simple('ijazat', 'Ijazat', 'Kaun sa kaam agent kar sakti hai — aap ki marzi',
       'ijazat',
       [('Apps kholna / band karna', 'PC ki apps jab aap kahein', [],
         [('ON', 'success')]),
        ('Video editing', 'CapCut mein video banana aur export', [],
         [('ON', 'success')]),
        ('Hamesha mana', 'Yah toggle se bhi ON nahi hota',
         ['Account login, password/OTP, payment, blackmail/ghalat kaam.'], [])],
       '06-ijazat.png')
simple('connectors', 'Connectors', 'Claude, ChatGPT, Canva aur video platforms',
       'connectors',
       [('Claude (Cloud AI)', 'Script, title, description, prompts — Free',
         ['Halat: Connect nahi'],
         [('Connect Karo', 'primary'), ('Test Karo', 'secondary')]),
        ('ChatGPT', 'Thumbnail — Free', ['Halat: Connect hai'],
         [('Test Karo', 'secondary'), ('Disconnect', 'danger')]),
        ('Canva', 'Design aur thumbnail — Free', ['Halat: Connect nahi'],
         [('Connect Karo', 'primary')])],
       '07-connectors.png')
chats()
simple('security', 'Security', 'Firewall, Defender aur hamlay ke saboot',
       'security',
       [('Protection', 'Sab ON hai', ['Aakhri scan: kal raat, koi khatra nahi mila.'],
         [('Security Check Karo', 'primary'), ('Saboot Export Karo', 'secondary')])],
       '09-security.png',
       tiles=[('Defender', 'ON', 'ok'), ('Firewall', 'ON', 'ok'),
              ('Real-time', 'ON', 'ok')])
simple('kaam', 'Kaam / Workspaces', 'Ruka kaam aur juri hui platforms', 'kaam',
       [('Video pipeline — Cracked Pot', 'Step 13/16 · clips save ho gaye',
         ['Progress: 81%'],
         [('Wahin Se Shuru Karo', 'primary'), ('Roko', 'secondary')]),
        ('Workspaces', 'Har kaam ki apni jagah', ['3 workspaces hain.'],
         [('Naya Workspace', 'secondary')])],
       '10-kaam.png')
settings()
simple('log', 'Activity Log', 'Har kaam ka record, saade alfaaz mein', 'log',
       [('Aaj ka record', 'Sab / Kaam / Security / Health',
         ['23:41  CapCut khola', '23:40  Screen ki tasveer li',
          '23:38  PC ki maloomat lin'], [])],
       '12-activity-log.png')
print('done:', OUT)

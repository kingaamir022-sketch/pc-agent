"""Har page ki alag mockup tasveer docs/mockups/ mein (PIL preview).

Sidebar same, content asal v0.5.0 design ke mutabiq (Login page,
Home par haal hi mein kiye gaye kaam, naya orb+A logo): rang-daar page hero
banner, icon-tile card headers, accent patti, status tiles, button
hierarchy. Icons shapes se draw hotay hain (koi font glyph/tofu nahi).
Chalao: python3 docs/make-mockups.py
"""
from PIL import Image, ImageDraw, ImageFont
import math, os

W, H = 1600, 1280
CX, CW = 460, 1000
INK, MUT, BORD = (20, 33, 61), (91, 107, 130), (226, 232, 240)
BLUE, GREEN, RED, AMBER = (37, 99, 235), (22, 163, 74), (220, 38, 38), (217, 119, 6)
BLUEBG, GREENBG, REDBG, AMBERBG = (219, 234, 254), (220, 252, 231), (254, 226, 226), (254, 243, 199)
SLATE, SLATEBG = (100, 116, 139), (226, 232, 240)  # maloom nahi
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, 'mockups')
os.makedirs(OUT, exist_ok=True)


def F(sz, b=False):
    return ImageFont.truetype(
        '/usr/share/fonts/truetype/dejavu/DejaVuSans%s.ttf' % ('-Bold' if b else ''), sz)


class Page:
    def __init__(self, selected, title, subtitle):
        self.img = Image.new('RGB', (W, H), (243, 245, 249))
        self.d = ImageDraw.Draw(self.img, 'RGBA')
        self.sidebar(selected)
        d = self.d
        d.rectangle([320, 0, W, 92], fill='white')
        d.line([(320, 92), (W, 92)], fill=BORD, width=2)
        d.text((358, 12), title, font=F(32, 1), fill=INK)
        d.text((360, 56), subtitle, font=F(16), fill=MUT)
        x = W - 38
        for label in ['Agent ON hai', 'Login hai', 'Relay online', 'Pair hai']:
            w = int(d.textlength(label, font=F(15, 1))) + 56
            x -= w
            self.rr([x, 27, x + w, 65], 19, fill=GREENBG)
            d.ellipse([x + 15, 42, x + 24, 51], fill=(22, 101, 52))
            d.text((x + 32, 36), label, font=F(15, 1), fill=(22, 101, 52))
            x -= 12
        self.y = 116

    def rr(self, box, r, fill=None, outline=None, w=1):
        if isinstance(box[0], (tuple, list)):
            (x0, y0), (x1, y1) = box[0], box[1]
        else:
            x0, y0, x1, y1 = box
        r = max(0, min(r, (x1 - x0) / 2, (y1 - y0) / 2))
        if min(x1 - x0, y1 - y0) < 2 * w + 2:
            self.d.rectangle([x0, y0, x1, y1], fill=fill, outline=outline, width=w)
        else:
            self.d.rounded_rectangle(box, r, fill=fill, outline=outline, width=w)

    def icon(self, kind, cx, cy, col, s=1.35):
        d = self.d
        wdt = max(2, round(3 * s / 1.35))

        def P(x, y):
            return (cx + (x - 10) * s, cy + (y - 10) * s)

        def L(pts):
            d.line([P(*p) for p in pts], fill=col, width=wdt, joint='curve')

        def C(x, y, r):
            d.ellipse([P(x - r, y - r), P(x + r, y + r)], outline=col, width=wdt)

        def Dot(x, y, r=1.0):
            d.ellipse([P(x - r, y - r), P(x + r, y + r)], fill=col)

        if kind == 'home':
            L([(3, 10), (10, 3.5), (17, 10)])
            L([(5, 8.5), (5, 16.5), (15, 16.5), (15, 8.5)])
            L([(8.5, 16.5), (8.5, 12.5), (11.5, 12.5), (11.5, 16.5)])
        elif kind == 'pairing':
            C(6, 6, 2.6); C(14, 14, 2.6); L([(8, 8), (12, 12)])
            L([(6, 12.5), (6, 16.5)]); L([(14, 3.5), (14, 7.5)])
        elif kind == 'login':  # person + andar aata teer
            C(7.5, 6.5, 3)
            L([(2.5, 16.5), (3.5, 12.5), (7.5, 11), (11.5, 12.5), (12.5, 16.5)])
            L([(12.5, 10), (17.5, 10)]); L([(15.2, 7.6), (17.6, 10), (15.2, 12.4)])
        elif kind == 'health':
            L([(10, 16.5), (6, 13.5), (4, 10.5), (4.5, 7), (7, 5), (10, 7.5),
               (13, 5), (15.5, 7), (16, 10.5), (14, 13.5), (10, 16.5)])
            L([(6.5, 10.5), (8.8, 10.5), (10, 8.4), (11.2, 12.4), (12.2, 10.5), (13.8, 10.5)])
        elif kind == 'security':
            L([(10, 3), (16, 5), (16, 10), (14, 14.5), (10, 17.5), (6, 14.5),
               (4, 10), (4, 5), (10, 3)])
            L([(7.4, 10.2), (9.3, 12.1), (12.8, 8.2)])
        elif kind == 'kaam':
            self.rr([P(3, 6.5), P(17, 16.5)], 4, outline=col, w=wdt)
            L([(7.5, 6.5), (7.5, 4.8), (12.5, 4.8), (12.5, 6.5)]); L([(3, 11), (17, 11)])
        elif kind == 'chats':
            self.rr([P(3.5, 4), P(16.5, 14)], 5, outline=col, w=wdt)
            L([(7, 14), (7, 17.5), (11, 14)])
            Dot(7.2, 9); Dot(10, 9); Dot(12.8, 9)
        elif kind == 'settings':
            C(10, 10, 2.8)
            for i in range(8):
                a = i * math.pi / 4
                L([(10 + 4.6 * math.cos(a), 10 + 4.6 * math.sin(a)),
                   (10 + 6.6 * math.cos(a), 10 + 6.6 * math.sin(a))])
        elif kind == 'log':
            for yy in (5.5, 10, 14.5):
                L([(7.5, yy), (16.5, yy)]); Dot(4.5, yy)
        elif kind == 'capcut':
            C(6, 6, 2.4); C(6, 14, 2.4)
            L([(8, 7.6), (16.5, 15.5)]); L([(8, 12.4), (16.5, 4.5)])
        elif kind == 'chrome':
            C(10, 10, 7); C(10, 10, 3)
            L([(10, 3), (16.2, 6.2)]); L([(3.4, 12.5), (7.2, 11.2)]); L([(12.8, 11.2), (14.5, 16)])
        elif kind == 'camera':
            self.rr([P(3, 6.5), P(17, 16.5)], 4, outline=col, w=wdt)
            L([(7, 6.5), (8.2, 4.2), (11.8, 4.2), (13, 6.5)]); C(10, 11.5, 3)
        elif kind == 'check':
            L([(4.5, 10.5), (8.5, 14.5), (15.5, 5.5)])
        elif kind == 'alert':
            L([(10, 3.5), (17, 16), (3, 16), (10, 3.5)])
            L([(10, 8.5), (10, 12)]); Dot(10, 14.2)
        elif kind == 'eye':
            L([(2.8, 10), (6, 6.2), (14, 6.2), (17.2, 10), (14, 13.8), (6, 13.8), (2.8, 10)])
            C(10, 10, 2.8)
        elif kind == 'power':
            C(10, 11, 6); L([(10, 3), (10, 9.5)])
        elif kind == 'save':
            L([(4.5, 3.5), (13.5, 3.5), (16.5, 6.5), (16.5, 16.5), (4.5, 16.5), (4.5, 3.5)])
            self.rr([P(7, 3.5), P(13, 8)], 2, outline=col, w=wdt)
            self.rr([P(6.5, 11.5), P(13.5, 16.5)], 2, outline=col, w=wdt)
        elif kind == 'mail':
            self.rr([P(3, 5), P(17, 15.5)], 3, outline=col, w=wdt)
            L([(3.5, 6), (10, 11), (16.5, 6)])
        elif kind == 'wifi':
            for r in (3.2, 5.6, 8):
                d.arc([P(10 - r, 13 - r), P(10 + r, 13 + r)], 215, 325, fill=col, width=wdt)
            Dot(10, 13.5, 1.2)
        elif kind == 'folder':
            L([(3, 6), (8, 6), (9.5, 8), (17, 8), (17, 16), (3, 16), (3, 6)])
        elif kind == 'refresh':
            d.arc([P(4, 4), P(16, 16)], 40, 320, fill=col, width=wdt)
            L([(16.2, 4.2), (16.2, 8), (12.6, 7.6)])
        elif kind == 'send':
            L([(3, 10), (17, 3.5), (12.5, 17), (9.5, 11.5), (3, 10)])
            L([(9.5, 11.5), (17, 3.5)])
        elif kind == 'clock':
            C(10, 10, 7); L([(10, 6.5), (10, 10), (13, 12)])
        elif kind == 'target':
            C(10, 10, 7); C(10, 10, 3.6); Dot(10, 10, 1.1)
        elif kind == 'calendar':
            self.rr([P(3.5, 5), P(16.5, 16.5)], 3, outline=col, w=wdt)
            L([(3.5, 8.5), (16.5, 8.5)]); L([(7, 3.5), (7, 6.5)]); L([(13, 3.5), (13, 6.5)])
        elif kind == 'bell':
            L([(10, 3.5), (13.5, 6), (14.5, 12), (16, 14.5), (4, 14.5), (5.5, 12), (6.5, 6), (10, 3.5)])
            C(10, 16.5, 1.4)
        elif kind == 'pause':
            L([(7.5, 4.5), (7.5, 15.5)]); L([(12.5, 4.5), (12.5, 15.5)])
        elif kind == 'file':
            L([(5.5, 3), (12, 3), (15.5, 6.5), (15.5, 17), (5.5, 17), (5.5, 3)])
            L([(12, 3), (12, 6.5), (15.5, 6.5)])
        elif kind == 'stop':
            pts = [(10 + 7 * math.cos(math.pi / 8 + i * math.pi / 4),
                    10 + 7 * math.sin(math.pi / 8 + i * math.pi / 4)) for i in range(8)]
            L(pts + [pts[0]]); L([(7.5, 10), (12.5, 10)])
        elif kind == 'khyal':  # shield + dil
            L([(10, 3), (16, 5), (16, 10), (14, 14.5), (10, 17.5), (6, 14.5),
               (4, 10), (4, 5), (10, 3)])
            L([(10, 13.8), (7.2, 11.2), (6.8, 8.8), (8.4, 7.5), (10, 8.9),
               (11.6, 7.5), (13.2, 8.8), (12.8, 11.2), (10, 13.8)])
        elif kind == 'ijazat':  # toggle switch + tick
            self.rr([P(2.5, 6.5), P(17.5, 14)], 3.7 * s, outline=col, w=wdt)
            C(13.2, 10.2, 2.3)
            L([(5.2, 10.4), (6.6, 11.8), (9.2, 8.8)])
        elif kind == 'plug':
            L([(7, 3.5), (7, 7.5)]); L([(13, 3.5), (13, 7.5)])
            L([(5, 7.5), (15, 7.5), (15, 10.5), (12, 13.5), (8, 13.5),
               (5, 10.5), (5, 7.5)])
            L([(10, 13.5), (10, 17)])
        elif kind == 'trash':
            L([(4, 5.5), (16, 5.5)])
            L([(6, 5.5), (6.8, 16.5), (13.2, 16.5), (14, 5.5)])
            L([(8, 5.5), (8.4, 3.8), (11.6, 3.8), (12, 5.5)])
            L([(10, 8.5), (10, 13.5)])
        else:  # info
            C(10, 10, 7); Dot(10, 6.5, 1.1); L([(10, 9.5), (10, 14)])

    def sidebar(self, selected):
        d = self.d
        for yy in range(H):
            t = yy / H
            c = tuple(int(a + (b - a) * t)
                      for a, b in zip((11, 31, 58), (14, 58, 93)))
            d.line([(0, yy), (320, yy)], fill=c)
        logo = Image.open(os.path.join(
            HERE, '..', 'src/PcAgent.App/Assets/pc-agent-logo.png')
        ).convert('RGBA').resize((70, 70))
        self.img.paste(logo, (27, 32), logo)
        d.text((114, 34), 'PC Agent', font=F(31, 1), fill='white')
        d.text((116, 76), 'apne PC ka control', font=F(17), fill=(143, 168, 200))
        nav = [('home', 'Home'), ('pairing', 'Pairing'), ('login', 'Login'),
               ('health', 'PC Health'), ('khyal', 'Khyal'),
               ('ijazat', 'Ijazat'), ('security', 'Security'), ('kaam', 'Kaam'),
               ('chats', 'Chats'), ('settings', 'Settings'), ('log', 'Activity Log')]
        y = 140
        for kind, label in nav:
            sel = kind == selected
            if sel:
                self.rr([16, y, 304, y + 60], 14, fill=BLUE)
                self.rr([16, y + 14, 22, y + 46], 3, fill=(56, 189, 248))
            col = 'white' if sel else (199, 214, 236)
            self.icon(kind, 52, y + 30, col)
            d.text((80, y + 15), label, font=F(21, 1), fill=col)
            y += 64
        self.rr([22, H - 196, 298, H - 116], 14, fill=RED)
        self.icon('stop', 104, H - 156, 'white')
        d.text((132, H - 174), 'STOP', font=F(30, 1), fill='white')
        self.rr([22, H - 104, 298, H - 48], 14, fill=GREEN)
        t = 'Dobara ON Karo'
        d.text(((320 - d.textlength(t, font=F(21, 1))) / 2, H - 88), t,
               font=F(21, 1), fill='white')
        for i, t in enumerate(['Sab band karo - Ctrl+Alt+Shift+S', 'v0.5.0 - Kharcha: 0']):
            d.text(((320 - d.textlength(t, font=F(15))) / 2, H - 44 + i * 19), t,
                   font=F(15), fill=(143, 168, 200))

    # ---- content helpers (asal app design jaisay) ----
    def wrap(self, text, font, maxw):
        lines, cur = [], ''
        for wd in text.split():
            if self.d.textlength(cur + ' ' + wd, font=font) > maxw:
                lines.append(cur); cur = wd
            else:
                cur = (cur + ' ' + wd).strip()
        lines.append(cur)
        return lines

    def gradient_card(self, y, h, c_from, c_to):
        """Gradient gol kinaron ke saath (mask se), sajawati gole andar."""
        layer = Image.new('RGB', (CW, h))
        ld = ImageDraw.Draw(layer, 'RGBA')
        for xx in range(CW):
            t = xx / CW
            c = tuple(int(a + (b - a) * t) for a, b in zip(c_from, c_to))
            ld.line([(xx, 0), (xx, h)], fill=c)
        ld.ellipse([CW - 190, -70, CW + 20, 140], fill=(255, 255, 255, 36))
        ld.ellipse([CW - 90, 46, CW + 40, 176], fill=(255, 255, 255, 36))
        mask = Image.new('L', (CW, h), 0)
        ImageDraw.Draw(mask).rounded_rectangle([0, 0, CW - 1, h - 1], 19, fill=255)
        self.img.paste(layer, (CX, y), mask)
        self.d = ImageDraw.Draw(self.img, 'RGBA')

    def hero(self, kind, c_from, c_to, title, subtitle):
        d, y = self.d, self.y
        self.gradient_card(y, 104, c_from, c_to)
        d = self.d
        self.rr([CX + 24, y + 24, CX + 80, y + 80], 16, fill=(255, 255, 255, 48))
        self.icon(kind, CX + 52, y + 52, 'white', s=1.9)
        d.text((CX + 98, y + 20), title, font=F(27, 1), fill='white')
        d.text((CX + 98, y + 60), subtitle, font=F(17), fill=(219, 234, 254))
        self.y += 104 + 16

    def card(self, h, accent=BLUE):
        y = self.y
        self.rr([CX + 2, y + 3, CX + CW + 2, y + h + 3], 19, fill=(15, 35, 66, 18))
        self.rr([CX, y, CX + CW, y + h], 19, fill='white', outline=BORD, w=2)
        self.d.rectangle([CX + 2, y + 14, CX + 7, y + h - 14], fill=accent)
        self.y += h + 16
        return y

    def card_head(self, y, kind, tile, ink, title, sub):
        self.rr([CX + 28, y + 24, CX + 82, y + 78], 14, fill=tile)
        self.icon(kind, CX + 55, y + 51, ink, s=1.5)
        self.d.text((CX + 100, y + 25), title, font=F(23, 1), fill=INK)
        self.d.text((CX + 100, y + 59), sub, font=F(16), fill=MUT)

    def body_text(self, y, text, x=CX + 32, maxw=CW - 64, size=18, col=INK, lh=26):
        for j, ln in enumerate(self.wrap(text, F(size), maxw)):
            self.d.text((x, y + j * lh), ln, font=F(size), fill=col)
        return y + len(self.wrap(text, F(size), maxw)) * lh

    def button(self, x, y, w, label, fill, ink='white', icon=None, outline=None, h=58):
        self.rr([x, y, x + w, y + h], 14, fill=fill, outline=outline,
                w=2 if outline else 1)
        tw = self.d.textlength(label, font=F(19, 1))
        tx = x + (w - tw) / 2 + (16 if icon else 0)
        if icon:
            self.icon(icon, tx - 22, y + h // 2, ink, s=1.25)
        self.d.text((tx, y + h // 2 - 13), label, font=F(19, 1), fill=ink)

    def input(self, x, y, w, value, h=52, center=False, mono=False, muted=False):
        self.rr([x, y, x + w, y + h], 11, fill='white',
                outline=(203, 213, 225), w=2)
        font = F(20 if mono else 18, mono)
        col = MUT if muted else INK
        tx = x + (w - self.d.textlength(value, font=font)) / 2 if center else x + 16
        self.d.text((tx, y + h // 2 - 13), value, font=font, fill=col)

    def form_row(self, y, label, value, w=300):
        self.d.text((CX + 32, y + 12), label, font=F(18, 1), fill=INK)
        self.input(CX + CW - 32 - w, y, w, value, h=48)

    def toggle(self, x, y, on=True):
        self.rr([x, y, x + 60, y + 32], 16, fill=GREEN if on else (148, 163, 184))
        kx = x + 32 if on else x + 4
        self.d.ellipse([kx, y + 4, kx + 24, y + 28], fill='white')

    def tiles(self, items):
        y = self.y
        n = len(items)
        tw = (CW - 12 * (n - 1)) // n
        for i, (kind, label, value, tile, ink) in enumerate(items):
            tx = CX + i * (tw + 12)
            self.rr([tx, y, tx + tw, y + 104], 18, fill='white', outline=BORD, w=2)
            self.rr([tx + 16, y + 16, tx + 66, y + 66], 13, fill=tile)
            self.icon(kind, tx + 41, y + 41, ink, s=1.4)
            self.d.text((tx + 78, y + 18), label, font=F(13, 1), fill=MUT)
            for j, ln in enumerate(self.wrap(value, F(18, 1), tw - 92)):
                self.d.text((tx + 78, y + 42 + j * 23), ln, font=F(18, 1), fill=INK)
            self.d.ellipse([tx + 18, y + 82, tx + 28, y + 92], fill=ink)
        self.y += 104 + 16

    def step(self, y, num, title, sub):
        self.d.ellipse([CX + 32, y, CX + 68, y + 36], fill=BLUE)
        t = str(num)
        self.d.text((CX + 50 - self.d.textlength(t, font=F(19, 1)) / 2, y + 5),
                    t, font=F(19, 1), fill='white')
        self.d.text((CX + 82, y - 2), title, font=F(20, 1), fill=INK)
        self.d.text((CX + 82, y + 26), sub, font=F(16), fill=MUT)

    def save(self, name):
        path = os.path.join(OUT, name + '.png')
        self.img.save(path)
        print('mockup', path)


def hexc(h):
    return tuple(int(h[i:i + 2], 16) for i in (1, 3, 5))


# ---------- 1. Home ----------
p = Page('home', 'Home', 'PC ki halat, jaldi kaam aur haal hi mein kiye gaye kaam')
y = p.card(196, accent=BLUE)
p.gradient_card(y, 196, (11, 31, 58), (14, 58, 93))
logo = Image.open(os.path.join(HERE, '..', 'src/PcAgent.App/Assets/pc-agent-logo.png')
                  ).convert('RGBA').resize((96, 96))
p.img.paste(logo, (CX + 36, y + 34), logo)
p.d.text((CX + 160, y + 32), 'DESKTOP-MUAVMPB', font=F(36, 1), fill='white')
p.d.ellipse([CX + 162, y + 92, CX + 176, y + 106], fill=(74, 222, 128))
p.d.text((CX + 186, y + 84), 'Online hai - Muse se jura hua', font=F(20, 1),
         fill=(134, 239, 172))
p.d.text((CX + 160, y + 120), 'PC Agent v0.5.0  |  Kharcha: 0  |  Sirf aap ke PC ke liye',
         font=F(17), fill=(168, 192, 220))
x = CX + 160
for label in ['Pair hai', 'Relay online', 'Login hai']:
    w = int(p.d.textlength(label, font=F(15, 1))) + 56
    p.rr([x, y + 148, x + w, y + 184], 18, fill=GREENBG)
    p.d.ellipse([x + 15, y + 162, x + 24, y + 171], fill=(22, 101, 52))
    p.d.text((x + 32, y + 157), label, font=F(15, 1), fill=(22, 101, 52))
    x += w + 12
y = p.card(286)
p.card_head(y, 'target', BLUEBG, BLUE, 'Jaldi kaam',
            'Ek click, asal kaam. Bara laal STOP button hamesha bayein taraf hai.')
actions = [('capcut', 'CapCut kholo', 'Video editor khul jayega'),
           ('chrome', 'Chrome kholo', 'Browser khul jayega'),
           ('health', 'PC health check', 'Masla ho to solve karega'),
           ('camera', 'Screenshot lo', 'Screen ki tasveer yahin dikhegi')]
for i, (kind, label, sub) in enumerate(actions):
    ax = CX + 32 + (i % 2) * ((CW - 76) // 2 + 12)
    ay = y + 100 + (i // 2) * 88
    aw = (CW - 76) // 2
    p.rr([ax, ay, ax + aw, ay + 76], 16, fill='white', outline=BORD, w=2)
    p.d.ellipse([ax + 16, ay + 14, ax + 64, ay + 62], fill=BLUEBG)
    p.icon(kind, ax + 40, ay + 38, BLUE, s=1.4)
    p.d.text((ax + 80, ay + 14), label, font=F(20, 1), fill=INK)
    p.d.text((ax + 80, ay + 42), sub, font=F(15), fill=MUT)
y = p.card(340, accent=GREEN)
p.card_head(y, 'clock', GREENBG, GREEN, 'Haal hi mein kiye gaye kaam',
            'Aakhri kaam saade alfaaz mein, waqt aur nateeje ke saath')
recent = [('App kholi', '17:12', True), ('Screen ki tasveer li', '17:10', True),
          ('PC health check ki', '17:08', True), ('Halat check ki', '17:05', True),
          ('Ek kaam nahi ho saka', '17:02', False), ('Files ka kaam kiya', '16:58', True)]
for i, (txt, tm, ok) in enumerate(recent):
    ry = y + 100 + i * 38
    p.d.ellipse([CX + 36, ry, CX + 62, ry + 26], fill=GREENBG if ok else REDBG)
    p.icon('check' if ok else 'alert', CX + 49, ry + 13,
           GREEN if ok else RED, s=0.95)
    if i < len(recent) - 1:
        p.d.line([(CX + 49, ry + 28), (CX + 49, ry + 38)], fill=BORD, width=3)
    p.d.text((CX + 78, ry + 1), txt, font=F(18), fill=INK)
    p.d.text((CX + CW - 90, ry + 1), tm, font=F(16), fill=MUT)
p.save('01-home')

# ---------- 2. Pairing ----------
p = Page('pairing', 'Pairing', 'Sirf aap ka Muse is PC se jurega')
p.hero('pairing', hexc('#1D4ED8'), hexc('#0E7490'), 'Pairing',
       'Sirf aap ka Muse is PC se jurega')
p.tiles([('pairing', 'PAIRING', 'Pair hai', GREENBG, GREEN),
         ('wifi', 'RELAY', 'Online hai', GREENBG, GREEN),
         ('security', 'HIFAZAT', 'Sirf aap', BLUEBG, BLUE),
         ('clock', 'CODE', '5 minute', AMBERBG, AMBER)])
y = p.card(330)
p.card_head(y, 'wifi', BLUEBG, BLUE, 'Relay code se jorain',
            'Code sirf ek dafa chalta hai, 5 minute mein khatam ho jata hai')
p.step(y + 104, 1, 'Muse se code lein', 'Chat mein kahein: pairing code do')
p.step(y + 162, 2, 'Code yahan likhein', '8 harf wala code, misal: ABCD-EFGH')
p.input(CX + 32, y + 226, 520, 'XXXX-XXXX', h=60, center=True, mono=True, muted=True)
p.button(CX + 568, y + 226, CW - 600, 'Pair Karo', BLUE, icon='pairing', h=60)
y = p.card(232)
p.card_head(y, 'login', BLUEBG, BLUE, 'Direct code (doosra tareeqa)',
            'Relay na chale to yah code Muse ko dein')
p.step(y + 104, 3, 'Direct code bana kar Muse ko dein',
       'Code screen par aayega, chat mein likh dein')
p.button(CX + 32, y + 164, 430, 'Direct Pairing Code Banao', 'white',
         ink=BLUE, outline=BORD, icon='login', h=54)
y = p.card(196, accent=RED)
p.card_head(y, 'alert', REDBG, RED, 'Rishta khatam karna',
            'Unpair karne se Muse is PC ko nahi chala sakega')
p.button(CX + 32, y + 104, 430, 'Unpair Karo (rishta khatam)', 'white',
         ink=RED, outline=(252, 165, 165), icon='alert', h=54)
p.save('02-pairing')

# ---------- 3. Login ----------
p = Page('login', 'Login', 'Gmail+password se login karein, phir chat ka kaam hoga')
p.hero('login', hexc('#6D28D9'), hexc('#1D4ED8'), 'Login',
       'Gmail+password se login karein, phir chat ka kaam hoga')
p.tiles([('login', 'LOGIN', 'Login hai', GREENBG, GREEN),
         ('clock', 'BAQI WAQT', '24 minute', BLUEBG, BLUE),
         ('mail', 'GMAIL', 'Set hai', GREENBG, GREEN),
         ('security', 'PASSWORD', 'Sirf app mein', AMBERBG, AMBER)])
y = p.card(170, accent=GREEN)
p.card_head(y, 'login', GREENBG, GREEN, 'Login halat',
            'Password sirf is PC par is app mein likha jata hai - chat mein kabhi nahi')
p.body_text(y + 104, 'Login hai: ki***@gmail.com  |  Baqi waqt: 24 minute')
y = p.card(356)
p.card_head(y, 'login', BLUEBG, BLUE, 'Login karein',
            'Setup na ho to yahin pehli dafa Gmail+password banayen')
p.form_row(y + 104, 'Gmail', 'aapki@gmail.com', w=430)
p.d.text((CX + 32, y + 178), 'Password', font=F(18, 1), fill=INK)
p.input(CX + CW - 462, y + 166, 300, '********', h=48)
p.rr([CX + CW - 146, y + 178, CX + CW - 122, y + 202], 6, fill='white',
     outline=(203, 213, 225), w=2)
p.d.text((CX + CW - 114, y + 178), 'Dikhayen', font=F(16), fill=MUT)
p.button(CX + 32, y + 240, CW - 64, 'Login Karo', GREEN, icon='login', h=60)
p.body_text(y + 314, 'Login ke baad Logout aur Password badlein yahin aayenge.',
            col=MUT, size=16)
y = p.card(246, accent=RED)
p.card_head(y, 'alert', REDBG, RED, 'Password bhool gaye?',
            'Reset sirf is PC par is app se hota hai - chat se reset kabhi nahi hota')
p.body_text(y + 100,
            'KHABARDAR: Reset se purana login khatam ho jayega, naya setup hoga.',
            col=RED)
p.rr([CX + 32, y + 140, CX + 56, y + 164], 6, fill='white',
     outline=(203, 213, 225), w=2)
p.d.text((CX + 68, y + 140),
         'Mein samajhta hoon: purana login khatam ho jayega', font=F(17), fill=INK)
p.button(CX + 32, y + 180, 470, 'Purana Login Khatam Karo (Reset)', 'white',
         ink=RED, outline=(252, 165, 165), icon='alert', h=54)
p.save('03-login')

# ---------- 4. Health ----------
p = Page('health', 'PC Health', 'Masla solve hoga, PC sirf bohat bade khatray par band hoga')
p.hero('health', hexc('#15803D'), hexc('#0E7490'), 'PC Health',
       'Masla solve hoga, band sirf bade khatray par')
p.tiles([('health', 'HALAT', 'Solve ho raha hai', AMBERBG, AMBER),
         ('alert', 'BLUE SCREEN', '2 dafa crash', AMBERBG, AMBER),
         ('security', 'DEFENDER', 'ON hai', GREENBG, GREEN),
         ('security', 'FIREWALL', 'ON hai', GREENBG, GREEN)])
y = p.card(316, accent=GREEN)
p.card_head(y, 'health', GREENBG, GREEN, 'Masla solve + sirf bade khatray par shutdown',
            'Baaki har masla agent solve karegi, PC band nahi hoga')
p.body_text(y + 104, 'PC health: PC do dafa crash (blue screen) ho chuka hai.')
bw = (CW - 76) // 2
p.button(CX + 32, y + 150, bw, 'Mein dekh raha hoon', BLUE, icon='eye', h=60)
p.button(CX + 44 + bw, y + 150, bw, 'Band mat karo', GREEN, icon='check', h=60)
p.button(CX + 32, y + 226, CW - 64, 'Abhi band karo (checkpoint karke)', 'white',
         ink=RED, outline=(252, 165, 165), icon='power', h=56)
y = p.card(372)
p.card_head(y, 'settings', BLUEBG, BLUE, 'Health settings',
            'Neeche walay Save button se save hongi')
p.toggle(CX + 32, y + 106)
p.d.text((CX + 108, y + 108),
         'Sirf bohat bade khatray par 3 alerts ke baad auto-shutdown',
         font=F(18), fill=INK)
p.form_row(y + 162, 'Alerts ke darmiyan waqt (minute)', '14', w=170)
p.form_row(y + 226, 'Aakhri countdown (second)', '105', w=170)
p.form_row(y + 290, 'Auto-shutdown kab hoga',
           'critical - sirf bohat bade khatray par', w=440)
p.save('04-health')

# ---------- 5. Security ----------
p = Page('security', 'Security', 'Firewall, Defender aur hamlay ke saboot')
p.hero('security', hexc('#0F766E'), hexc('#1E3A8A'), 'Security',
       'Firewall, Defender aur hamlay ke saboot')
p.tiles([('security', 'FIREWALL', 'ON hai', GREENBG, GREEN),
         ('security', 'DEFENDER', 'ON hai', GREENBG, GREEN),
         ('eye', 'REAL-TIME', 'ON hai', GREENBG, GREEN),
         ('alert', 'ALERTS', 'Koi naya nahi', BLUEBG, BLUE)])
y = p.card(262, accent=GREEN)
p.card_head(y, 'security', GREENBG, GREEN, 'Hifazat ki halat',
            'Check karne se asal halat yahin nazar aayegi')
p.body_text(y + 104, 'Firewall: ON  |  Defender: ON  |  Real-time protection: ON')
bw = (CW - 76) // 2
p.button(CX + 32, y + 152, bw, 'Security Check Karo', BLUE, icon='refresh', h=58)
p.button(CX + 44 + bw, y + 152, bw, 'Saboot (Evidence) Export Karo', 'white',
         ink=BLUE, outline=BORD, icon='file', h=58)
y = p.card(216, accent=AMBER)
p.card_head(y, 'bell', AMBERBG, AMBER, 'Recent security alerts',
            'Hamla ya shak wali harkat yahan likhi aayegi')
for i, txt in enumerate(['Koi naya alert nahi hai', 'Aakhri check: sab theek tha']):
    ry = y + 104 + i * 42
    p.d.ellipse([CX + 36, ry, CX + 62, ry + 26], fill=GREENBG)
    p.icon('check', CX + 49, ry + 13, GREEN, s=0.95)
    p.d.text((CX + 78, ry + 1), txt, font=F(18), fill=INK)
y = p.card(300)
p.card_head(y, 'file', BLUEBG, BLUE, 'Hamlay ke baad recovery checklist',
            'Agar kabhi hamla ho to yah steps ek ek karke karein')
steps = ['Internet band karke PC ko alag karein',
         'Saboot export karke mehfooz rakhein',
         'Passwords doosray mehfooz device se badlein',
         'FIA Cyber Crime Wing ko report karein']
for i, txt in enumerate(steps):
    ry = y + 104 + i * 46
    p.rr([CX + 36, ry, CX + 62, ry + 26], 7, fill='white', outline=(203, 213, 225), w=2)
    p.d.text((CX + 78, ry + 1), txt, font=F(18), fill=INK)
p.save('05-security')

# ---------- 6. Kaam ----------
p = Page('kaam', 'Kaam', 'Ruka kaam, workspaces aur juri hui platforms')
p.hero('kaam', hexc('#B45309'), hexc('#B91C1C'), 'Kaam',
       'Ruka kaam, workspaces aur juri hui platforms')
y = p.card(300, accent=AMBER)
p.card_head(y, 'pause', AMBERBG, AMBER, 'Ruka hua kaam',
            'Dobara login karne par kaam wahin se shuru hoga jahan ruka tha')
tasks = [('CapCut video edit', 'Step 5 / 8', 62), ('Folder banana aur files rakhna', 'Step 2 / 4', 50)]
for i, (name, sub, pct) in enumerate(tasks):
    ty = y + 104 + i * 92
    p.rr([CX + 32, ty, CX + CW - 32, ty + 80], 16, fill=(248, 250, 252), outline=BORD, w=2)
    p.d.text((CX + 56, ty + 12), name, font=F(19, 1), fill=INK)
    p.d.text((CX + CW - 150, ty + 12), str(pct) + '%', font=F(19, 1), fill=BLUE)
    p.d.text((CX + 56, ty + 42), sub, font=F(15), fill=MUT)
    p.rr([CX + 300, ty + 48, CX + CW - 56, ty + 58], 5, fill=(226, 232, 240))
    p.rr([CX + 300, ty + 48, CX + 300 + int((CW - 356) * pct / 100), ty + 58], 5, fill=BLUE)
y = p.card(330)
p.card_head(y, 'folder', BLUEBG, BLUE, 'Workspaces',
            'Har kaam ki apni jagah, files aur record alag')
p.input(CX + 32, y + 104, CW - 64, 'Naya workspace naam, misal: YouTube Channel 1',
        h=54, muted=True)
bw = (CW - 88) // 3
p.button(CX + 32, y + 174, bw, 'Workspace Banao', BLUE, icon='folder', h=56)
p.button(CX + 44 + bw, y + 174, bw, 'Chune hue par jao', 'white',
         ink=BLUE, outline=BORD, h=56)
p.button(CX + 56 + 2 * bw, y + 174, bw, 'Archive karo', 'white',
         ink=MUT, outline=BORD, h=56)
p.body_text(y + 252, 'Maujooda: YouTube Channel 1, PC Safai', col=MUT)
y = p.card(216, accent=GREEN)
p.card_head(y, 'pairing', GREENBG, GREEN, 'Connectors (juri hui platforms)',
            'Facebook, YouTube, CapCut waghera — sirf ijazat walay kaam ke liye')
for i, name in enumerate(['CapCut', 'Chrome', 'Facebook', 'YouTube']):
    cx0 = CX + 32 + i * 190
    p.rr([cx0, y + 110, cx0 + 172, y + 164], 27, fill=GREENBG)
    p.d.ellipse([cx0 + 20, y + 132, cx0 + 31, y + 143], fill=GREEN)
    p.d.text((cx0 + 42, y + 124), name, font=F(18, 1), fill=(22, 101, 52))
p.save('06-kaam')

# ---------- 7. Chats ----------
p = Page('chats', 'Chats', 'Har kaam ki apni chat, goals aur approvals')
p.hero('chats', hexc('#2563EB'), hexc('#6D28D9'), 'Chats',
       'Har kaam ki apni chat, goals aur approvals')
y = p.card(420)
p.card_head(y, 'chats', BLUEBG, BLUE, 'Chat',
            'Brain Muse mein hai, yahan likha kaam wahin jayega')
# bubbles
p.rr([CX + CW - 470, y + 104, CX + CW - 32, y + 168], 20, fill=BLUE)
p.d.text((CX + CW - 438, y + 118), 'CapCut kholo aur video banao',
         font=F(18), fill='white')
p.d.text((CX + CW - 438, y + 144), '17:12', font=F(13), fill=(191, 219, 254))
p.rr([CX + 32, y + 184, CX + 540, y + 262], 20, fill=(241, 245, 249), outline=BORD, w=2)
p.body_text(y + 198, 'CapCut khul gaya hai. Material kis folder mein hai?',
            x=CX + 56, maxw=460, size=18)
p.d.text((CX + 56, y + 234), '17:12', font=F(13), fill=MUT)
p.rr([CX + 32, y + 322, CX + CW - 190, y + 388], 20, fill='white',
     outline=(203, 213, 225), w=2)
p.d.text((CX + 56, y + 340), 'Yahan kaam likhein... (Enter = bhejo)',
         font=F(18), fill=MUT)
p.button(CX + CW - 172, y + 322, 140, 'Bhejo', BLUE, icon='send', h=66)
y = p.card(330, accent=GREEN)
p.card_head(y, 'target', GREENBG, GREEN, 'Chats, goals aur schedules',
            'Pending approval par exact action likha hota hai')
rows = [('Chats', 'PC Agent Commands, Video kaam'),
        ('Goals', 'PC Agent complete karna — progress chal rahi hai'),
        ('Schedules', 'Roz subah health check')]
for i, (label, val) in enumerate(rows):
    ry = y + 104 + i * 44
    p.d.text((CX + 32, ry), label, font=F(18, 1), fill=INK)
    p.d.text((CX + 220, ry), val, font=F(17), fill=MUT)
bw = (CW - 76) // 2
p.button(CX + 32, y + 246, bw, 'Approve Karo', GREEN, icon='check', h=56)
p.button(CX + 44 + bw, y + 246, bw, 'Deny Karo', 'white',
         ink=RED, outline=(252, 165, 165), icon='alert', h=56)
p.save('07-chats')

# ---------- 8. Settings ----------
p = Page('settings', 'Settings', 'Connection, permission aur startup')
p.hero('settings', hexc('#334155'), hexc('#0E7490'), 'Settings',
       'Connection, permission aur startup')
y = p.card(196)
p.card_head(y, 'wifi', BLUEBG, BLUE, 'Connection',
            'Relay ka address, jahan se Muse jorta hai')
p.form_row(y + 112, 'Relay URL', 'https://pc-agent-relay...workers.dev', w=470)
y = p.card(196, accent=AMBER)
p.card_head(y, 'security', AMBERBG, AMBER, 'Permission',
            'Sensitive kaam par pehle aap ki ijazat')
p.form_row(y + 112, 'Permission mode', 'ask - pehle approval', w=330)
y = p.card(190, accent=GREEN)
p.card_head(y, 'power', GREENBG, GREEN, 'Startup',
            'PC on hotay hi agent khud tayyar ho jaye')
p.toggle(CX + 32, y + 112)
p.d.text((CX + 108, y + 114), 'Windows ke saath khud start ho', font=F(18), fill=INK)
y = p.card(190, accent=GREEN)
p.card_head(y, 'save', GREENBG, GREEN, 'Save karein',
            'Saari settings ek saath save hongi')
p.button(CX + CW - 362, y + 104, 330, 'Settings Save Karo', BLUE,
         icon='save', h=56)
p.save('08-settings')

# ---------- 9. Activity Log ----------
p = Page('log', 'Activity Log', 'Har kaam ka record, saade alfaaz mein')
p.hero('log', hexc('#475569'), hexc('#1D4ED8'), 'Activity Log',
       'Har kaam ka record, saade alfaaz mein')
y = p.card(470)
p.card_head(y, 'log', BLUEBG, BLUE, 'Kya kya hua',
            'Har kaam, us ka waqt aur nateeja')
x = CX + 32
for i, label in enumerate(['Sab', 'Kaam', 'Security', 'Health']):
    w = int(p.d.textlength(label, font=F(16, 1))) + 44
    p.rr([x, y + 100, x + w, y + 142], 21,
         fill=BLUE if i == 0 else (241, 245, 249),
         outline=None if i == 0 else BORD, w=2)
    p.d.text((x + 22, y + 109), label, font=F(16, 1),
             fill='white' if i == 0 else MUT)
    x += w + 12
rows = [('App kholi', '17:12', True), ('Screen ki tasveer li', '17:10', True),
        ('PC health check ki', '17:08', True), ('Security check kiya', '17:06', True),
        ('Halat check ki', '17:05', True), ('Ek kaam nahi ho saka', '17:02', False)]
for i, (txt, tm, ok) in enumerate(rows):
    ry = y + 166 + i * 48
    p.d.ellipse([CX + 36, ry, CX + 64, ry + 28], fill=GREENBG if ok else AMBERBG)
    p.icon('check' if ok else 'alert', CX + 50, ry + 14, GREEN if ok else AMBER, s=0.95)
    if i < len(rows) - 1:
        p.d.line([(CX + 50, ry + 30), (CX + 50, ry + 48)], fill=BORD, width=3)
    p.d.text((CX + 80, ry + 2), txt, font=F(18), fill=INK)
    p.d.text((CX + CW - 100, ry + 2), tm, font=F(16), fill=MUT)
y = p.card(196, accent=AMBER)
p.card_head(y, 'file', AMBERBG, AMBER, 'Raw log (technical)',
            'Sirf masla dhoondne ke liye, aam tor par zaroorat nahi')
p.rr([CX + 32, y + 104, CX + CW - 32, y + 164], 12, fill=(15, 23, 42))
p.d.text((CX + 52, y + 122), '17:12  app.open  ok', font=F(16), fill=(148, 239, 172))
p.save('09-activity-log')

# ---------- 10. Khyal ----------
p = Page('khyal', 'Khyal', 'Har cheez ka khyal — halat, backup aur rozana report')
p.hero('khyal', hexc('#0F766E'), hexc('#15803D'), 'Khyal',
       'Har cheez ka khyal — halat, backup aur rozana report')
# Score card: maloom tiles se score (1 masla, 3 dhyan, 1 maloom nahi = 64)
y = p.card(140, accent=AMBER)
p.d.ellipse([CX + 32, y + 22, CX + 128, y + 118], fill=AMBERBG)
p.d.text((CX + 80 - p.d.textlength('64', font=F(40, 1)) / 2, y + 38),
         '64', font=F(40, 1), fill=AMBER)
p.d.text((CX + 80 - p.d.textlength('/ 100', font=F(15, 1)) / 2, y + 86),
         '/ 100', font=F(15, 1), fill=AMBER)
p.d.text((CX + 156, y + 26), 'Kul halat: theek thaak, kuch dhyan chahiye',
         font=F(23, 1), fill=INK)
p.d.text((CX + 156, y + 62),
         'Har ghante halka check, roz gehra check. Safe masla khud solve,',
         font=F(16), fill=MUT)
p.d.text((CX + 156, y + 86),
         'approval wala kaam queue mein. Aakhri check: aaj 07:12',
         font=F(16), fill=MUT)
p.button(CX + CW - 252, y + 24, 220, 'Abhi check karo', BLUE,
         icon='refresh', h=52)
p.button(CX + CW - 252, y + 86, 220, 'Gehra check', 'white',
         ink=BLUE, outline=BORD, h=44)
# Tiles grid 4x3, har status rang ke saath (ek maloom-nahi tile bhi)
care_tiles = [
    ('health', 'TEMPERATURE', 'Maloom nahi', 'Sensor nahi mila', SLATEBG, SLATE),
    ('folder', 'DISK', '38% jagah khali', 'Sehat (SMART) theek', GREENBG, GREEN),
    ('target', 'RAM / CPU', '54% / 22%', 'RAM/CPU bojh aam hai', GREENBG, GREEN),
    ('power', 'BATTERY', '82%', 'Battery theek hai', GREENBG, GREEN),
    ('security', 'DEFENDER / FIREWALL', 'ON hai', 'Scan 2 din pehle', GREENBG, GREEN),
    ('refresh', 'WINDOWS UPDATE', '2 update baqi', 'Approval queue mein', AMBERBG, AMBER),
    ('plug', 'DRIVERS', '1 driver masla', 'Approval queue mein', REDBG, RED),
    ('power', 'STARTUP BOJH', '18 programs', 'PC sust ho sakta hai', AMBERBG, AMBER),
    ('wifi', 'INTERNET', 'Chal raha hai', 'Rabta hai', GREENBG, GREEN),
    ('alert', 'CRASHES', 'Koi crash nahi', '24 ghante saaf', GREENBG, GREEN),
    ('trash', 'DISK SAFAI', '6.2 GB kachra', 'Temp khud saaf hoga', AMBERBG, AMBER),
    ('kaam', 'KAAM KI HIFAZAT', 'Sab mehfooz hai', 'Checkpoint chal raha', GREENBG, GREEN),
]
ty0 = p.y
tw = (CW - 36) // 4
for i, (kind, label, value, detail, tile, ink) in enumerate(care_tiles):
    tx = CX + (i % 4) * (tw + 12)
    ty = ty0 + (i // 4) * 116
    p.rr([tx, ty, tx + tw, ty + 104], 18, fill='white', outline=BORD, w=2)
    p.d.rectangle([tx + 2, ty + 14, tx + 7, ty + 90], fill=ink)
    p.rr([tx + 16, ty + 14, tx + 62, ty + 60], 13, fill=tile)
    p.icon(kind, tx + 39, ty + 37, ink, s=1.3)
    for j, ln in enumerate(p.wrap(label, F(12, 1), tw - 86)):
        p.d.text((tx + 74, ty + 15 + j * 16), ln, font=F(12, 1), fill=MUT)
    for j, ln in enumerate(p.wrap(value, F(16, 1), tw - 86)):
        p.d.text((tx + 74, ty + 48 + j * 20), ln, font=F(16, 1), fill=INK)
    p.d.ellipse([tx + 18, ty + 80, tx + 28, ty + 90], fill=ink)
    p.d.text((tx + 36, ty + 76), detail, font=F(13), fill=MUT)
p.y = ty0 + 3 * 116 + 4
# Backup card
y = p.card(196, accent=GREEN)
p.card_head(y, 'save', GREENBG, GREEN, 'Backup',
            'Sirf aap ki choice par — folder yahin chunein, chat/voice se kabhi nahi')
p.body_text(y + 100, 'Folders: Documents, Desktop  →  D:\\PC Backup   |   '
                     'Schedule: rozana   |   Aakhri backup: aaj 06:12, ho gaya',
            size=17)
bw = (CW - 76) // 2
p.button(CX + 32, y + 140, bw, 'Abhi backup chalao', GREEN, icon='save', h=48)
p.button(CX + 44 + bw, y + 140, bw, 'Folder / jagah chunein', 'white',
         ink=BLUE, outline=BORD, icon='folder', h=48)
# Rozana report card
y = p.card(222, accent=BLUE)
p.card_head(y, 'calendar', BLUEBG, BLUE, 'Rozana report — aaj subah 06:00',
            'Roz subah "PC ka khyal" report, saade alfaaz mein')
report = ['Kul halat 64/100. Theek hai: Disk, Battery, Defender/Firewall, Internet.',
          'Agent ne khud solve kiya: temp/cache saaf kiya (2.1 GB).',
          'Aap ko karna hai: Windows Update aur driver ki approval dein.',
          'Maloom nahi (andaza nahi lagaya): Temperature.']
for i, txt in enumerate(report):
    ry = y + 102 + i * 30
    p.d.ellipse([CX + 38, ry + 5, CX + 48, ry + 15], fill=BLUE)
    p.d.text((CX + 62, ry), txt, font=F(16), fill=INK)
p.save('10-khyal')

# ---------- 11. Ijazat (permission center) ----------
p = Page('ijazat', 'Ijazat', 'Kaun sa kaam agent kar sakti hai — aap ki marzi')
p.hero('ijazat', hexc('#7C3AED'), hexc('#2563EB'), 'Ijazat',
       'Kaun sa kaam agent kar sakti hai — aap ki marzi')
y = p.card(140, accent=BLUE)
p.card_head(y, 'ijazat', BLUEBG, BLUE, 'Aap ki ijazat, aap ki marzi',
            'Jo kaam ON hai wohi agent karegi, jab aap kahein')
p.body_text(y + 92, 'Sab pehle se ON hain. OFF kar dein to woh kaam saaf mana hoga. '
                    'Sensitive kaam par fresh login + approval phir bhi lazmi hai.',
            size=15, lh=22)
# Categories 2 column toggle rows
cats = [
    ('Video editing', 'CapCut waghera, export tak', True),
    ('Profiles / Pages dekhna', 'Sirf dekhna, access nahi', True),
    ('Comments ka reply', 'Policy rules, spam nahi', True),
    ('PC settings badalna', 'Display, sound, startup', True),
    ('PC shutdown / restart', 'Sirf jab aap kahein', True),
    ('Files / folders ka kaam', 'Copy, move, zip', True),
    ('Apps kholna / band karna', 'Jab aap kahein', True),
    ('Chrome / web ka kaam', 'Login aap khud karenge', True),
    ('Downloads / uploads', 'Aap ke kahe par', True),
    ('System repair', 'Safe tareeqay se solve', True),
]
y = p.card(392, accent=GREEN)
p.card_head(y, 'check', GREENBG, GREEN, 'Kaam ki ijazat',
            'Toggle badalte hi save ho jata hai')
for i, (label, desc, on) in enumerate(cats):
    col_x = CX + 32 + (i % 2) * 484
    row_y = y + 96 + (i // 2) * 58
    p.toggle(col_x, row_y, on)
    p.d.text((col_x + 76, row_y - 4), label, font=F(17, 1), fill=INK)
    p.d.text((col_x + 76, row_y + 22), desc, font=F(13), fill=MUT)
# Custom add cards
y = p.card(150, accent=BLUE)
p.card_head(y, 'check', BLUEBG, BLUE, 'Meri apni ijazatein',
            'Nayi ijazat yahin se add, edit ya delete karein')
p.input(CX + 32, y + 92, 440, 'Nayi ijazat ka naam', h=44, muted=True)
p.button(CX + 492, y + 92, 300, 'Nayi Ijazat Add Karo', BLUE, h=44)
p.toggle(CX + 824, y + 98, True)
y = p.card(150, accent=AMBER)
p.card_head(y, 'alert', AMBERBG, AMBER, 'Mere apne mana-kaam',
            'Jo kaam yahan likhenge, agent woh kabhi nahi karegi')
p.input(CX + 32, y + 92, 440, 'Mana-kaam ka naam', h=44, muted=True)
p.button(CX + 492, y + 92, 330, 'Naya Mana-Kaam Add Karo', RED, h=44)
# Hamesha mana
y = p.card(150, accent=RED)
p.card_head(y, 'alert', REDBG, RED, 'Hamesha mana — toggle se bhi ON nahi',
            'Account login, Page access, password/OTP, payment, blackmail')
p.body_text(y + 94, 'Comment reply policy rules ke mutabik: original reply, '
                    'spam/link/ghalat dawa nahi, ek jaisa reply bar bar nahi, rate limit ke andar.',
            size=15, lh=22)
p.save('11-ijazat')

print('done: 11 mockups in', OUT)

"""Regenerate docs/design-v0.2.0-mockup.png (PIL preview, icons drawn as shapes)."""
from PIL import Image, ImageDraw, ImageFont
import math, os
W, H = 1600, 1056
img = Image.new('RGB', (W, H), (243, 245, 249)); d = ImageDraw.Draw(img, 'RGBA')
def F(sz, b=False):
    return ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans%s.ttf' % ('-Bold' if b else ''), sz)
def rr(box, r, fill=None, outline=None, w=1):
    d.rounded_rectangle(box, r, fill=fill, outline=outline, width=w)
for y in range(H):
    t = y / H; c = tuple(int(a + (b - a) * t) for a, b in zip((11, 31, 58), (14, 58, 93)))
    d.line([(0, y), (320, y)], fill=c)
logo = Image.open(os.path.join(os.path.dirname(__file__), '..', 'src/PcAgent.App/Assets/pc-agent-logo.png')).convert('RGBA').resize((70, 70))
img.paste(logo, (27, 32), logo)
d.text((114, 34), 'PC Agent', font=F(31, 1), fill='white')
d.text((116, 76), 'apne PC ka control', font=F(17), fill=(143, 168, 200))
def icon(kind, cx, cy, col):
    s, w = 1.35, 3
    def P(x, y): return (cx + (x - 10) * s, cy + (y - 10) * s)
    def L(pts): d.line([P(*p) for p in pts], fill=col, width=w, joint='curve')
    def C(x, y, r): d.ellipse([P(x - r, y - r), P(x + r, y + r)], outline=col, width=w)
    def Dot(x, y, r=1): d.ellipse([P(x - r, y - r), P(x + r, y + r)], fill=col)
    if kind == 'home':
        L([(3, 10), (10, 3.5), (17, 10)]); L([(5, 8.5), (5, 16.5), (15, 16.5), (15, 8.5)])
        L([(8.5, 16.5), (8.5, 12.5), (11.5, 12.5), (11.5, 16.5)])
    elif kind == 'pairing':
        C(6, 6, 2.6); C(14, 14, 2.6); L([(8, 8), (12, 12)]); L([(6, 12.5), (6, 16.5)]); L([(14, 3.5), (14, 7.5)])
    elif kind == 'otp':
        C(7, 13, 3.4); L([(9.6, 10.4), (16.5, 3.5)]); L([(13.5, 6.5), (16, 9)]); L([(11, 9), (13, 11)])
    elif kind == 'health':
        L([(10, 16.5), (6, 13.5), (4, 10.5), (4.5, 7), (7, 5), (10, 7.5), (13, 5), (15.5, 7), (16, 10.5), (14, 13.5), (10, 16.5)])
        L([(6.5, 10.5), (8.8, 10.5), (10, 8.4), (11.2, 12.4), (12.2, 10.5), (13.8, 10.5)])
    elif kind == 'security':
        L([(10, 3), (16, 5), (16, 10), (14, 14.5), (10, 17.5), (6, 14.5), (4, 10), (4, 5), (10, 3)])
        L([(7.4, 10.2), (9.3, 12.1), (12.8, 8.2)])
    elif kind == 'kaam':
        rr([P(3, 6.5), P(17, 16.5)], 4, outline=col, w=w)
        L([(7.5, 6.5), (7.5, 4.8), (12.5, 4.8), (12.5, 6.5)]); L([(3, 11), (17, 11)])
    elif kind == 'chats':
        rr([P(3.5, 4), P(16.5, 14)], 5, outline=col, w=w); L([(7, 14), (7, 17.5), (11, 14)])
        Dot(7.2, 9); Dot(10, 9); Dot(12.8, 9)
    elif kind == 'settings':
        C(10, 10, 2.8)
        for i in range(8):
            a = i * math.pi / 4
            L([(10 + 4.6 * math.cos(a), 10 + 4.6 * math.sin(a)), (10 + 6.6 * math.cos(a), 10 + 6.6 * math.sin(a))])
    elif kind == 'log':
        for yy in (5.5, 10, 14.5): L([(7.5, yy), (16.5, yy)]); Dot(4.5, yy)
    elif kind == 'capcut':
        C(6, 6, 2.4); C(6, 14, 2.4); L([(8, 7.6), (16.5, 15.5)]); L([(8, 12.4), (16.5, 4.5)])
    elif kind == 'chrome':
        C(10, 10, 7); C(10, 10, 3); L([(10, 3), (16.2, 6.2)]); L([(3.4, 12.5), (7.2, 11.2)]); L([(12.8, 11.2), (14.5, 16)])
    elif kind == 'camera':
        rr([P(3, 6.5), P(17, 16.5)], 4, outline=col, w=w); L([(7, 6.5), (8.2, 4.2), (11.8, 4.2), (13, 6.5)]); C(10, 11.5, 3)
    elif kind == 'check':
        L([(4.5, 10.5), (8.5, 14.5), (15.5, 5.5)])
    elif kind == 'alert':
        L([(10, 3.5), (17, 16), (3, 16), (10, 3.5)]); L([(10, 8.5), (10, 12)]); Dot(10, 14.2)
    elif kind == 'eye':
        L([(2.8, 10), (6, 6.2), (14, 6.2), (17.2, 10), (14, 13.8), (6, 13.8), (2.8, 10)]); C(10, 10, 2.8)
    elif kind == 'power':
        C(10, 11, 6); L([(10, 3), (10, 9.5)])
    elif kind == 'save':
        L([(4.5, 3.5), (13.5, 3.5), (16.5, 6.5), (16.5, 16.5), (4.5, 16.5), (4.5, 3.5)])
        rr([P(7, 3.5), P(13, 8)], 2, outline=col, w=w); rr([P(6.5, 11.5), P(13.5, 16.5)], 2, outline=col, w=w)
    elif kind == 'settings2':
        C(10, 10, 2.8)
        for i in range(8):
            a = i * math.pi / 4
            L([(10 + 4.6 * math.cos(a), 10 + 4.6 * math.sin(a)), (10 + 6.6 * math.cos(a), 10 + 6.6 * math.sin(a))])
    elif kind == 'stop':
        pts = [(10 + 7 * math.cos(math.pi / 8 + i * math.pi / 4), 10 + 7 * math.sin(math.pi / 8 + i * math.pi / 4)) for i in range(8)]
        L(pts + [pts[0]]); L([(7.5, 10), (12.5, 10)])
nav = [('home', 'Home'), ('pairing', 'Pairing'), ('otp', 'OTP Session'), ('health', 'PC Health'),
       ('security', 'Security'), ('kaam', 'Kaam'), ('chats', 'Chats'), ('settings', 'Settings'), ('log', 'Activity Log')]
y = 140
for kind, label in nav:
    sel = kind == 'health'
    if sel:
        rr([16, y, 304, y + 60], 14, fill=(37, 99, 235)); rr([16, y + 14, 22, y + 46], 3, fill=(56, 189, 248))
    col = 'white' if sel else (199, 214, 236)
    icon(kind, 52, y + 30, col); d.text((80, y + 15), label, font=F(21, 1), fill=col); y += 64
rr([22, H - 196, 298, H - 116], 14, fill=(220, 38, 38))
icon('stop', 104, H - 156, 'white'); d.text((132, H - 174), 'STOP', font=F(30, 1), fill='white')
rr([22, H - 104, 298, H - 48], 14, fill=(22, 163, 74))
t = 'Dobara ON Karo'; d.text(((320 - d.textlength(t, font=F(21, 1))) / 2, H - 88), t, font=F(21, 1), fill='white')
for i, t in enumerate(['Sab band karo - Ctrl+Alt+Shift+S', 'v0.2.0 - Kharcha: 0']):
    d.text(((320 - d.textlength(t, font=F(15))) / 2, H - 44 + i * 19), t, font=F(15), fill=(143, 168, 200))
d.rectangle([320, 0, W, 92], fill='white'); d.line([(320, 92), (W, 92)], fill=(226, 232, 240), width=2)
d.text((358, 14), 'PC Health', font=F(34, 1), fill=(20, 33, 61))
d.text((360, 58), 'Masla solve hoga, band sirf bade khatray par', font=F(17), fill=(91, 107, 130))
x = W - 38
for label in ['Agent ON hai', 'OTP session khula', 'Relay online', 'Pair hai']:
    w = int(d.textlength(label, font=F(16, 1))) + 58; x -= w
    rr([x, 27, x + w, 65], 19, fill=(220, 252, 231))
    d.ellipse([x + 15, 42, x + 24, 51], fill=(22, 101, 52))
    d.text((x + 32, 35), label, font=F(16, 1), fill=(22, 101, 52)); x -= 12
def card(y0, h):
    rr([360, y0 + 3, 1562, y0 + h + 3], 19, fill=(15, 35, 66, 18))
    rr([358, y0, 1560, y0 + h], 19, fill='white', outline=(226, 232, 240), w=2)
def wrap(text, font, maxw):
    lines, cur = [], ''
    for wd in text.split():
        if d.textlength(cur + ' ' + wd, font=font) > maxw: lines.append(cur); cur = wd
        else: cur = (cur + ' ' + wd).strip()
    lines.append(cur); return lines
# Content column centered max-width (880-ish at mockup scale)
CX, CW = 460, 1000
INK, MUT, BORD = (20, 33, 61), (91, 107, 130), (226, 232, 240)
def card2(y0, h):
    rr([CX + 2, y0 + 3, CX + CW + 2, y0 + h + 3], 19, fill=(15, 35, 66, 18))
    rr([CX, y0, CX + CW, y0 + h], 19, fill='white', outline=BORD, w=2)
def card_head(y0, kind, tile, ink, title, sub):
    rr([CX + 26, y0 + 24, CX + 80, y0 + 78], 14, fill=tile)
    icon(kind, CX + 53, y0 + 51, ink)
    d.text((CX + 98, y0 + 26), title, font=F(24, 1), fill=INK)
    d.text((CX + 98, y0 + 60), sub, font=F(17), fill=MUT)
# Status tiles row
tiles = [('health', 'HALAT', 'Solve ho raha hai', (254, 243, 199), (217, 119, 6)),
         ('alert', 'BLUE SCREEN', '2 dafa crash', (254, 243, 199), (217, 119, 6)),
         ('security', 'DEFENDER', 'ON hai', (220, 252, 231), (22, 163, 74)),
         ('security', 'FIREWALL', 'ON hai', (220, 252, 231), (22, 163, 74))]
tw = (CW - 36) // 4
for i, (kind, label, value, tile, ink) in enumerate(tiles):
    tx = CX + i * (tw + 12)
    rr([tx, 122, tx + tw, 226], 18, fill='white', outline=BORD, w=2)
    rr([tx + 16, 138, tx + 66, 188], 13, fill=tile)
    icon(kind, tx + 41, 163, ink)
    d.text((tx + 78, 140), label, font=F(14, 1), fill=MUT)
    for j, ln in enumerate(wrap(value, F(19, 1), tw - 92)):
        d.text((tx + 78, 164 + j * 24), ln, font=F(19, 1), fill=INK)
    d.ellipse([tx + 18, 202, tx + 28, 212], fill=ink)
# Action card
card2(250, 300)
card_head(250, 'health', (220, 252, 231), (22, 163, 74),
          'Masla solve + sirf bade khatray par shutdown',
          'Baaki har masla agent solve karegi, PC band nahi hoga')
for j, ln in enumerate(wrap('PC health: PC do dafa crash (blue screen) ho chuka hai.', F(19), CW - 64)):
    d.text((CX + 32, 356 + j * 26), ln, font=F(19), fill=INK)
bw = (CW - 76) // 2
rr([CX + 32, 404, CX + 32 + bw, 464], 14, fill=(37, 99, 235))
icon('eye', CX + 32 + bw // 2 - 128, 434, 'white')
d.text((CX + 32 + bw // 2 - 100, 419), 'Mein dekh raha hoon', font=F(20, 1), fill='white')
rr([CX + 44 + bw, 404, CX + CW - 32, 464], 14, fill=(22, 163, 74))
icon('check', CX + 44 + bw + bw // 2 - 88, 434, 'white')
d.text((CX + 44 + bw + bw // 2 - 60, 419), 'Band mat karo', font=F(20, 1), fill='white')
rr([CX + 32, 478, CX + CW - 32, 532], 14, fill='white', outline=(252, 165, 165), w=2)
icon('power', CX + CW // 2 - 168, 505, (220, 38, 38))
d.text((CX + CW // 2 - 140, 491), 'Abhi band karo (checkpoint karke)', font=F(19, 1), fill=(220, 38, 38))
# Settings card
card2(574, 452)
card_head(574, 'settings2', (219, 234, 254), (37, 99, 235),
          'Health settings', 'Neeche walay Save button se save hongi')
# toggle switch row
rr([CX + 32, 682, CX + 92, 714], 16, fill=(22, 163, 74))
d.ellipse([CX + 62, 686, CX + 88, 712], fill='white')
d.text((CX + 108, 684), 'Sirf bohat bade khatray par 3 alerts ke baad auto-shutdown', font=F(19), fill=INK)
def form_row(y0, label, value, w=170):
    d.text((CX + 32, y0 + 10), label, font=F(19, 1), fill=INK)
    rr([CX + CW - 32 - w, y0, CX + CW - 32, y0 + 46], 10, fill='white', outline=(203, 213, 225), w=2)
    d.text((CX + CW - 32 - w + 16, y0 + 10), value, font=F(19), fill=INK)
form_row(738, 'Alerts ke darmiyan waqt (minute)', '14')
form_row(802, 'Aakhri countdown (second)', '105')
form_row(866, 'Auto-shutdown kab hoga', 'critical - sirf bohat bade khatray par', w=430)
rr([CX + CW - 32 - 330, 928, CX + CW - 32, 928], 1, fill='white')
rr([CX + CW - 362, 944, CX + CW - 32, 1004], 14, fill=(37, 99, 235))
icon('save', CX + CW - 340, 974, 'white')
t = 'Health Settings Save Karo'
d.text((CX + CW - 32 - 330 + (330 - d.textlength(t, font=F(19, 1))) / 2 + 18, 959), t, font=F(19, 1), fill='white')
out = os.path.join(os.path.dirname(__file__), 'design-v0.2.0-mockup.png')
img.save(out); print('mockup saved', out)

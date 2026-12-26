"""Connectors page mockup (v0.6.7) docs/mockups/12-connectors.png.
Chalao: python3 docs/make-connectors-mockup.py
"""
from PIL import Image, ImageDraw, ImageFont
import os

W, H = 1600, 1420
INK, MUT, BORD = (20, 33, 61), (91, 107, 130), (226, 232, 240)
BLUE, GREEN, AMBER = (37, 99, 235), (22, 163, 74), (217, 119, 6)
GREENBG, AMBERBG = (220, 252, 231), (254, 243, 199)
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "mockups", "12-connectors.png")


def F(sz, b=False):
    return ImageFont.truetype(
        "/usr/share/fonts/truetype/dejavu/DejaVuSans%s.ttf"
        % ("-Bold" if b else ""), sz)


img = Image.new("RGB", (W, H), (243, 245, 249))
d = ImageDraw.Draw(img, "RGBA")


def rr(box, r, fill=None, outline=None, w=1):
    d.rounded_rectangle(box, r, fill=fill, outline=outline, width=w)


# Sidebar (dark navy, Connectors selected)
for y in range(H):
    t = y / H
    d.line([(0, y), (320, y)],
           fill=(int(11 + 3 * t), int(31 + 27 * t), int(58 + 35 * t)))
d.ellipse([28, 26, 84, 82], fill=(56, 120, 220))
d.ellipse([40, 38, 72, 70], outline=(190, 220, 255), width=3)
d.text((98, 30), "PC Agent", font=F(30, 1), fill="white")
d.text((100, 68), "apne PC ka control", font=F(15),
       fill=(150, 180, 220))
nav = ["Home", "Pairing", "Login", "PC Health", "Khyal", "Ijazat",
       "Connectors", "Security", "Kaam", "Chats", "Settings",
       "Activity Log"]
y = 118
for item in nav:
    if item == "Connectors":
        rr([16, y, 304, y + 46], 12, fill=BLUE)
        d.text((58, y + 11), item, font=F(19, 1), fill="white")
    else:
        d.text((58, y + 11), item, font=F(19), fill=(199, 214, 236))
    d.ellipse([30, y + 16, 44, y + 30], outline=(160, 190, 230),
              width=2)
    y += 54
rr([20, H - 150, 300, H - 92], 14, fill=(220, 38, 38))
d.text((118, H - 136), "STOP", font=F(26, 1), fill="white")
rr([20, H - 80, 300, H - 28], 14, fill=(226, 232, 240))
d.text((78, H - 66), "Dobara ON Karo", font=F(19, 1), fill=MUT)

# Header
d.rectangle([320, 0, W, 92], fill="white")
d.line([(320, 92), (W, 92)], fill=BORD, width=2)
d.text((358, 12), "Connectors", font=F(32, 1), fill=INK)
d.text((360, 56), "Claude, ChatGPT, Canva aur video wali platforms",
       font=F(16), fill=MUT)
x = W - 38
for label in ["Agent ON hai", "Login hai", "Relay online", "Pair hai"]:
    w = int(d.textlength(label, font=F(15, 1))) + 56
    x -= w
    rr([x, 27, x + w, 65], 19, fill=GREENBG)
    d.ellipse([x + 15, 42, x + 24, 51], fill=(22, 101, 52))
    d.text((x + 32, 36), label, font=F(15, 1), fill=(22, 101, 52))
    x -= 12

# Hero banner
rr([356, 116, 1564, 216], 18, fill=(14, 116, 144))
d.text((392, 140), "Video ke connectors", font=F(28, 1), fill="white")
d.text((392, 182),
       "Jo cheez jis kaam ke liye connect ho, woh kaam wahi se — "
       "login aap khud, agent password kabhi nahi dalegi",
       font=F(17), fill=(210, 240, 250))

cards = [
    ("Canva", "Thumbnail · Design · Images", "Free", GREEN,
     "Connect nahi hai", False),
    ("CapCut", "Video edit · Clips", "Free", GREEN,
     "Connect hai", True),
    ("ChatGPT", "Thumbnail · Images · Script", "Free", GREEN,
     "Connect hai", True),
    ("Claude (Cloud AI)", "Script · Title · Description", "Free",
     GREEN, "Connect hai", True),
    ("ElevenLabs", "Voice", "Paid / credits", AMBER,
     "Connect nahi hai", False),
    ("Facebook", "Upload", "Free", GREEN, "Connect nahi hai", False),
    ("Gemini", "Script · Images · Research", "Free", GREEN,
     "Connect nahi hai", False),
    ("Google Drive", "Save / backup", "Free", GREEN,
     "Connect hai", True),
    ("Ideogram", "Thumbnail · Images", "Paid / credits", AMBER,
     "Connect nahi hai", False),
    ("Leonardo", "Thumbnail · Images", "Paid / credits", AMBER,
     "Connect nahi hai", False),
    ("Pexels", "Stock video/photo", "Free", GREEN,
     "Connect nahi hai", False),
    ("Pixabay", "Stock · Music", "Free", GREEN,
     "Connect nahi hai", False),
    ("Suno", "Music", "Paid / credits", AMBER,
     "Connect nahi hai", False),
    ("Udio", "Music", "Paid / credits", AMBER,
     "Connect nahi hai", False),
    ("YouTube", "Upload · Research", "Free", GREEN,
     "Connect hai", True),
]
cols, cw, ch, gap = 3, 392, 196, 16
x0, y0 = 356, 240
for i, (name, purpose, cost, cost_col, state, connected) in \
        enumerate(cards):
    cx = x0 + (i % cols) * (cw + gap)
    cy = y0 + (i // cols) * (ch + gap)
    rr([cx, cy, cx + cw, cy + ch], 16, fill="white", outline=BORD,
       w=2)
    d.rectangle([cx, cy + 14, cx + 6, cy + ch - 14],
                fill=cost_col)
    d.text((cx + 24, cy + 16), name, font=F(21, 1), fill=INK)
    d.text((cx + 24, cy + 48), purpose, font=F(15), fill=MUT)
    bg = GREENBG if cost_col == GREEN else AMBERBG
    w = int(d.textlength(cost, font=F(14, 1))) + 28
    rr([cx + 24, cy + 78, cx + 24 + w, cy + 106], 14, fill=bg)
    d.text((cx + 38, cy + 83), cost, font=F(14, 1), fill=cost_col)
    d.ellipse([cx + 24, cy + 120, cx + 36, cy + 132],
              fill=GREEN if connected else (180, 190, 205))
    d.text((cx + 44, cy + 116), state, font=F(16, 1),
           fill=GREEN if connected else MUT)
    rr([cx + 24, cy + 146, cx + 196, cy + 182], 10, fill=BLUE)
    d.text((cx + 52, cy + 155), "Connect Karo", font=F(15, 1),
           fill="white")
    rr([cx + 208, cy + 146, cx + cw - 24, cy + 182], 10,
       fill=(241, 245, 249), outline=BORD, w=2)
    d.text((cx + 252, cy + 155), "Test Karo", font=F(15, 1),
           fill=INK)

img.save(OUT)
print(OUT)

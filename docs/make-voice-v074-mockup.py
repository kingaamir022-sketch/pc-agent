"""v0.7.4 direct voice preview: docs/mockups/voice-v074.png
(PIL preview, asal screenshot nahi).

Connectors page channel card: script box, characters/hisse/
duration label, "Voice Banao — Direct Page" button, channel
Gmail note, clips-bina-voice + CapCut tartib.
Chalao: python3 docs/make-voice-v074-mockup.py
"""
from PIL import Image, ImageDraw, ImageFont
import os

W, H = 1600, 1250
BG = (250, 249, 245)
CARD = (255, 254, 251)
BORD = (230, 225, 213)
INK = (31, 30, 27)
MUT = (107, 103, 94)
ACCENT = (193, 95, 60)
SOFT = (237, 233, 223)
GREEN, GREENBG = (22, 128, 61), (220, 252, 231)
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, 'mockups', 'voice-v074.png')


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
d.text((150, H - 121), 'STOP', font=F(22, 1),
       fill=(255, 255, 255), anchor='mm')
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

# Channel card
d.rounded_rectangle([x0, 146, x1, 146 + 560], 18, fill=CARD,
                    outline=BORD, width=2)
d.rounded_rectangle([x0 + 24, 168, x0 + 76, 220], 14, fill=SOFT)
d.text((x0 + 50, 194), 'Q', font=F(24, 1), fill=ACCENT,
       anchor='mm')
d.text((x0 + 94, 170), 'Quiz Channel (chuna hua channel)',
       font=F(23, 1), fill=INK)
d.text((x0 + 94, 202),
       'Voice: AnyVoiceLab (free) — "Quiz Voice"  ·  '
       'Gmail: qu***@gmail.com', font=F(16), fill=MUT)

# Script box
d.text((x0 + 24, 248), 'Script (voice ke liye)', font=F(17, 1),
       fill=INK)
d.rounded_rectangle([x0 + 24, 282, x1 - 24, 442], 14,
                    fill=(255, 255, 255), outline=BORD, width=2)
lines = ['Aaj ki video mein hum seekhenge ke...',
         '(poori script yahan paste — voice isi script ke',
         'mutabiq banegi, video bhi utni hi bari hogi)']
ly = 302
for line in lines:
    d.text((x0 + 44, ly), line, font=F(17), fill=MUT)
    ly += 34
d.text((x1 - 44, 412), 'Characters: 48250/50000', font=F(15),
       fill=MUT, anchor='ra')
d.text((x0 + 24, 458),
       'Script: 48250 characters, 1 hissa, takreeban 57.9 '
       'minute voice', font=F(16), fill=MUT)

# Direct voice button
d.rounded_rectangle([x0 + 24, 500, x0 + 524, 568], 14,
                    fill=ACCENT)
d.text((x0 + 274, 534), 'Voice Banao — Direct Page',
       font=F(20, 1), fill=(255, 255, 255), anchor='mm')
d.rounded_rectangle([x0 + 544, 500, x0 + 844, 568], 14,
                    fill=CARD, outline=BORD, width=2)
d.text((x0 + 694, 534), 'Voice Save Karo', font=F(19, 1),
       fill=INK, anchor='mm')
d.text((x0 + 24, 588),
       'Button direct page kholega + script clipboard mein '
       'copy — page par paste karein.', font=F(16), fill=MUT)
d.text((x0 + 24, 618),
       '50,000 se zyada ho to hisso mein: har click agla hissa.',
       font=F(16), fill=MUT)
d.text((x0 + 24, 648),
       'Login aap khud karein — agent password/OTP kabhi '
       'nahi dalegi.', font=F(16), fill=MUT)

# Tartib card
ty = 736
d.rounded_rectangle([x0, ty, x1, ty + 470], 18, fill=CARD,
                    outline=BORD, width=2)
d.text((x0 + 24, ty + 22), 'Voice + clips tartib', font=F(23, 1),
       fill=INK)
steps = [
    '1. Clips mein voice NAHI — clips sirf visuals (bina awaz).',
    '2. Voice download karke Quiz Channel/2027-01-10/voice.mp3',
    '    save + verify.',
    '3. CapCut: voice track pehle — video duration voice jitni,',
    '    script ke mutabiq.',
    '4. Clips voice ke hisaab se trim/sync, clips ki audio mute,',
    '    animation/effects sab.',
    '5. Export verify: duration voice ke barabar, voice saaf.',
]
ly = ty + 76
for line in steps:
    d.text((x0 + 24, ly), line, font=F(18), fill=INK)
    ly += 40
d.rounded_rectangle([x0 + 24, ly + 6, x1 - 24, ly + 58], 12,
                    fill=GREENBG)
d.text((x0 + 44, ly + 20),
       'Dhyan: AnyVoiceLab free plan par commercial use mana — '
       'monetization ke liye Premium.',
       font=F(15, 1), fill=GREEN)

os.makedirs(os.path.dirname(OUT), exist_ok=True)
img.save(OUT)
print(OUT)

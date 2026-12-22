"""Builds the images of the in-game login screen (embedded in HmmReborn.dll, see HmmReborn.csproj).

Sources: logo-hmm-reborn.png and your own wallpaper.webp at the repository root, RussoOne-Regular.ttf (the site's title font, OFL)
here. Unity 2018 can't load a .ttf at runtime, so all texts use glyph atlases of Russo One made here (font-*.png/json,
read by GameFont.cs); the loading ring (spinner.png) is drawn here too.

    python game/mod/assets/make-login-assets.py
"""
import os
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..', '..'))
OUT = os.path.join(HERE, 'login')
os.makedirs(OUT, exist_ok=True)

wall = Image.open(os.path.join(ROOT, 'wallpaper.webp')).convert('RGB')
wall.thumbnail((1920, 1080))
wall.save(os.path.join(OUT, 'wallpaper.jpg'), quality=86)

logo = Image.open(os.path.join(ROOT, 'logo-hmm-reborn.png')).convert('RGBA')
logo.thumbnail((720, 720))
logo.save(os.path.join(OUT, 'logo.png'), optimize=True)

font_file = os.path.join(HERE, 'RussoOne-Regular.ttf')
for old in os.listdir(OUT):  # the fixed text images of older versions (now drawn with the font atlas)
    if old.startswith('text-'):
        os.remove(os.path.join(OUT, old))

# Russo One (the lobby's font: titles in its oblique cut) as glyph atlases: Unity 2018 can't load a .ttf at runtime,
# so GameFont.cs draws text glyph by glyph from these. 'oblique' is Russo One slanted like the game's RussoOne-Oblique.
CHARS = ''.join(chr(c) for c in range(32, 127)) + 'ÁÀÂÃÄÉÈÊËÍÌÎÏÓÒÔÕÖÚÙÛÜÇÑáàâãäéèêëíìîïóòôõöúùûüçñ•…ºª°«»¡¿–—'
SIZE, PAD, SHEAR, ATLAS_W = 64, 4, 0.2, 1024


def atlas(name, shear):
    font = ImageFont.truetype(font_file, SIZE)
    ascent, descent = font.getmetrics()
    cap_top = font.getbbox('H')[1]
    glyphs, imgs = [], []
    for ch in CHARS:
        l, t, r, b = font.getbbox(ch)
        adv = font.getlength(ch)
        if r <= l or b <= t:
            glyphs.append(dict(c=ord(ch), x=0, y=0, w=0, h=0, ox=0, oy=0, a=adv)); imgs.append(None); continue
        w, h = r - l + PAD * 2, b - t + PAD * 2
        g = Image.new('L', (w, h), 0)
        ImageDraw.Draw(g).text((PAD - l, PAD - t), ch, font=font, fill=255)
        ox, oy = l - PAD, t - PAD
        if shear:
            yb = PAD - t + ascent              # baseline row in the glyph image
            left = max(0.0, shear * (h - yb))
            nw = int(round(w + shear * h)) + 1
            g = g.transform((nw, h), Image.AFFINE, (1, shear, -(left + shear * yb), 0, 1, 0), resample=Image.BICUBIC)
            ox -= left
        glyphs.append(dict(c=ord(ch), x=0, y=0, w=g.width, h=g.height, ox=round(ox, 2), oy=oy, a=round(adv, 2)))
        imgs.append(g)
    # shelf packing
    x = y = row = 0
    for gl, g in zip(glyphs, imgs):
        if g is None: continue
        if x + g.width > ATLAS_W: x, y, row = 0, y + row + 2, 0
        gl['x'], gl['y'] = x, y
        x += g.width + 2; row = max(row, g.height)
    hgt = 1
    while hgt < y + row: hgt *= 2
    out = Image.new('RGBA', (ATLAS_W, hgt), (255, 255, 255, 0))
    for gl, g in zip(glyphs, imgs):
        if g is None: continue
        white = Image.new('RGBA', g.size, (255, 255, 255, 0)); white.putalpha(g)
        out.paste(white, (gl['x'], gl['y']))
    out.save(os.path.join(OUT, 'font-' + name + '.png'), optimize=True)
    import json
    json.dump(dict(size=SIZE, ascent=ascent, descent=descent, cap=cap_top, w=ATLAS_W, h=hgt, glyphs=glyphs),
              open(os.path.join(OUT, 'font-' + name + '.json'), 'w', encoding='utf-8'), separators=(',', ':'))


atlas('regular', 0)
atlas('oblique', SHEAR)

# the loading ring of the game's "Aguardando servidor..." screen: an arc with a fading tail
import math
N = 256
ring = Image.new('RGBA', (N, N), (255, 255, 255, 0))
px = ring.load()
r_out, r_in = N / 2 - 6, N / 2 - 22
for yy in range(N):
    for xx in range(N):
        dx, dy = xx + 0.5 - N / 2, yy + 0.5 - N / 2
        d = math.hypot(dx, dy)
        edge = min(d - r_in, r_out - d)
        if edge <= -1: continue
        cover = max(0.0, min(1.0, edge + 0.5))
        ang = (math.degrees(math.atan2(dy, dx)) + 360) % 360   # 0 = right, clockwise on screen
        frac = ang / 300.0                                    # 300 degree arc, brightest at its head
        if frac > 1: continue
        px[xx, yy] = (255, 255, 255, int(255 * cover * (0.15 + 0.85 * frac ** 1.6)))
ring.save(os.path.join(OUT, 'spinner.png'), optimize=True)
print('ok:', sorted(os.listdir(OUT)))

"""Builds the default main-menu banners served by the API (wwwroot/banners, see Endpoints/NewsEndpoints.cs).

The game's "News" panel: the 1st banner is the lower-left card, the 2nd the lower-center card (both about 6:7), the rest
rotate in the tall card on the right (about 5:7). As in the original banners, the button text is part of the image
(the whole card is the button); the small cards get it in the dark bar the game draws at their bottom.

Sources: banner-*-art.jpg (in this folder), the site's car art (SITE HMMREBORN/public/game/cars), Russo One
(game/mod/assets, OFL).

    python server/HmmReborn.Api/assets/make-banners.py
"""
import os
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..', '..'))
OUT = os.path.join(HERE, '..', 'wwwroot', 'banners')
FONT = os.path.join(ROOT, 'game', 'mod', 'assets', 'RussoOne-Regular.ttf')
os.makedirs(OUT, exist_ok=True)

W, H = 640, 900          # tall card (carousel)
SW, SH = 600, 700        # small cards
CARS = os.path.join(ROOT, 'SITE HMMREBORN', 'public', 'game', 'cars')
ORANGE = (255, 140, 26)
ORANGE_BRIGHT = (255, 162, 48)
WHITE = (245, 245, 248)
MUTED = (185, 192, 204)
DARK_BG = (10, 10, 16)


def cover(img, w, h, focus_x=0.5, focus_y=0.4):
    """Scales img to fill w x h, cropping (not stretching)."""
    s = max(w / img.width, h / img.height)
    img = img.resize((round(img.width * s), round(img.height * s)), Image.LANCZOS)
    x = round((img.width - w) * focus_x)
    y = round((img.height - h) * focus_y)
    return img.crop((x, y, x + w, y + h))


def shade(img, H=H):
    """Smooth dark vignette at the bottom for text legibility and subtle top edge darkening."""
    g = Image.new('L', (1, H))
    for y in range(H):
        t = y / H
        if t < 0.12:
            alpha = int(255 * 0.22 * (1.0 - t / 0.12))
        elif t < 0.42:
            alpha = 0
        else:
            p = (t - 0.42) / 0.58
            alpha = int(255 * min(0.92, 0.92 * (p ** 1.25)))
        g.putpixel((0, y), alpha)
    mask = g.resize(img.size)
    return Image.composite(Image.new('RGB', img.size, DARK_BG), img, mask)


def draw_italic_title(canvas, x, y, text, size, fill):
    """Draws a bold forward-sheared (italicized) title with a soft dark drop shadow."""
    font = ImageFont.truetype(FONT, size)
    l, t, r, b = font.getbbox(text)
    tw, th = r - l, b - t
    shear = 0.22
    pad_x = int(th * shear) + 28
    pad_y = 24
    layer = Image.new('RGBA', (tw + pad_x * 2, th + pad_y * 2), (0, 0, 0, 0))
    ld = ImageDraw.Draw(layer)
    ld.text((pad_x - l, pad_y - t), text, font=font, fill=fill + (255,))
    # Shear horizontally to the right at the top (italic slant)
    skewed = layer.transform(
        layer.size,
        Image.AFFINE,
        (1, shear, -shear * (pad_y + th * 0.5), 0, 1, 0),
        resample=Image.BICUBIC,
    )
    # Soft drop shadow
    shadow = Image.new('RGBA', skewed.size, (0, 0, 0, 0))
    alpha = skewed.split()[3]
    shadow.paste((0, 0, 0, 210), (0, 0), alpha)
    shadow = shadow.filter(ImageFilter.GaussianBlur(8))
    canvas.alpha_composite(shadow, (x - pad_x + 4, y - pad_y + 6))
    canvas.alpha_composite(skewed, (x - pad_x, y - pad_y))
    return y + th


def draw_text_shadow(canvas, x, y, text, size, fill, shadow_alpha=190):
    """Draws crisp text with a soft dark drop shadow."""
    font = ImageFont.truetype(FONT, size)
    l, t, r, b = font.getbbox(text)
    tw, th = r - l, b - t
    pad = 16
    layer = Image.new('RGBA', (tw + pad * 2, th + pad * 2), (0, 0, 0, 0))
    ld = ImageDraw.Draw(layer)
    ld.text((pad - l, pad - t), text, font=font, fill=fill + (255,))
    shadow = Image.new('RGBA', layer.size, (0, 0, 0, 0))
    shadow.paste((0, 0, 0, shadow_alpha), (0, 0), layer.split()[3])
    shadow = shadow.filter(ImageFilter.GaussianBlur(5))
    canvas.alpha_composite(shadow, (x - pad + 2, y - pad + 4))
    canvas.alpha_composite(layer, (x - pad, y - pad))
    return y + th


def draw_hazard_stripes(draw, y_start, height, W=W):
    """Draws diagonal orange/black industrial hazard stripes across the bottom edge."""
    draw.rectangle((0, y_start - 2, W, y_start), fill=(25, 25, 32))
    draw.rectangle((0, y_start, W, y_start + height), fill=(16, 16, 22))
    stripe_w = 18
    step = stripe_w * 2
    for x in range(-height - step, W + step, step):
        pts = [
            (x, y_start + height),
            (x + stripe_w, y_start + height),
            (x + stripe_w + height, y_start),
            (x + height, y_start),
        ]
        draw.polygon(pts, fill=ORANGE)


def text_size(text, size):
    l, t, r, b = ImageFont.truetype(FONT, size).getbbox(text)
    return r - l, b - t


def small_button_label(img, text):
    """The small cards' button: centered text in the bottom bar (the game darkens it; a band keeps it legible)."""
    w, h = img.size
    band = Image.new('L', (1, h))
    for y in range(h):
        t = y / h
        band.putpixel((0, y), 0 if t < 0.78 else int(255 * min(0.85, (t - 0.78) / 0.04 * 0.85)))
    img.paste(Image.composite(Image.new('RGB', img.size, DARK_BG), img.convert('RGB'), band.resize(img.size)).convert('RGBA'))
    size = 40
    tw, th = text_size(text, size)
    draw_text_shadow(img, (w - tw) // 2, int(h * 0.885) - th // 2, text, size, WHITE)


def tall_button(img, text):
    """The tall card's button, drawn as in the original (filled, framed, centered near the bottom)."""
    w, h = img.size
    d = ImageDraw.Draw(img)
    x0, x1, y0, y1 = 56, w - 56, int(h * 0.83), int(h * 0.905)
    d.rounded_rectangle((x0, y0, x1, y1), radius=10, fill=(92, 78, 18, 235), outline=(214, 186, 64), width=3)
    size = 34
    tw, th = text_size(text, size)
    draw_text_shadow(img, (w - tw) // 2, (y0 + y1) // 2 - th // 2, text, size, WHITE)


def ribbon(img, text, y=34, size=50):
    """Orange title ribbon from the left edge, slanted at its end (the original's "COMPRE CASH")."""
    tw, th = text_size(text, size)
    d = ImageDraw.Draw(img)
    x1 = 40 + tw + 40
    d.polygon([(0, y), (x1 + 28, y), (x1, y + th + 34), (0, y + th + 34)], fill=ORANGE)
    draw_text_shadow(img, 40, y + 17, text, size, WHITE, shadow_alpha=120)
    return y + th + 34


def save(img, name):
    img.convert('RGB').save(os.path.join(OUT, name), quality=92)


def cash_card():
    art = Image.open(os.path.join(HERE, 'banner-cash-art.jpg')).convert('RGB')
    img = cover(art, SW, SH, 0.5, 0.3).convert('RGBA')
    y = ribbon(img, 'COMPRE CASH')
    for line in ('E garanta itens', 'exclusivos!'):
        tw, th = text_size(line, 30)
        y = draw_text_shadow(img, SW - 36 - tw, y + 16, line, 30, WHITE) + 2
    small_button_label(img, 'COMPRE AGORA')
    save(img, 'cash.jpg')


def car_offer_card(car, name, subtitle):
    """A car of the store on a dark teal grid, its name at the top, "COMPRAR" at the bottom."""
    img = Image.new('RGBA', (SW, SH), (14, 40, 46, 255))
    d = ImageDraw.Draw(img)
    for i in range(0, SW + SH, 34):
        d.line([(i, 0), (i - SH, SH)], fill=(20, 54, 60), width=2)
    glow = Image.new('RGBA', (SW, SH), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse((60, 190, SW - 60, 520), fill=(60, 170, 170, 90))
    img.alpha_composite(glow.filter(ImageFilter.GaussianBlur(60)))
    pic = Image.open(os.path.join(CARS, car + '-car.webp')).convert('RGBA')
    s = (SW - 70) / pic.width
    pic = pic.resize((round(pic.width * s), round(pic.height * s)), Image.LANCZOS)
    img.alpha_composite(pic, ((SW - pic.width) // 2, 345 - pic.height // 2))
    y = draw_italic_title(img, 36, 34, name, 50, WHITE) + 10
    draw_text_shadow(img, 38, y, subtitle, 24, MUTED)
    small_button_label(img, 'COMPRAR')
    save(img, 'offer.jpg')


def tall_card(name, art_file, title, subtitle, tagline, button, focus_x=0.5, focus_y=0.35, art_dir=HERE):
    art = Image.open(os.path.join(art_dir, art_file)).convert('RGB')
    img = shade(cover(art, W, H, focus_x, focus_y)).convert('RGBA')
    margin_x = 44
    y = 470
    y = draw_italic_title(img, margin_x, y, title, 92, ORANGE_BRIGHT) + 12
    y = draw_text_shadow(img, margin_x, y, subtitle, 40, WHITE) + 16
    draw_text_shadow(img, margin_x, y, tagline, 21, MUTED)
    tall_button(img, button)
    d = ImageDraw.Draw(img)
    d.rectangle((0, 0, W, 4), fill=ORANGE)
    draw_hazard_stripes(d, H - 14, 14)
    save(img, name)


cash_card()
car_offer_card('blacklotus', 'Black Lotus', 'Novo na loja')
tall_card('hmmreborn.jpg', 'banner-hmmreborn-art.jpg', 'HMM', 'REBORN', 'Ranking, perfil e novidades', 'IR PARA O SITE')
tall_card('pass.jpg', 'photon-pilot.webp', 'METAL', 'PASS', 'Missões semanais e recompensas', 'VER METAL PASS',
          focus_y=0.2, art_dir=CARS)
print('ok:', sorted(os.listdir(OUT)))

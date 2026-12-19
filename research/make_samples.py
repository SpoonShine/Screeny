"""Generate test input images / text files for Screeny FFmpeg research."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
import random

ROOT = Path(__file__).resolve().parent
SAMPLES = ROOT / "samples"
TMP = ROOT / "tmp"
SAMPLES.mkdir(exist_ok=True)
TMP.mkdir(exist_ok=True)

W, H = 640, 360
FONT = r"C:\Windows\Fonts\segoeuib.ttf"

# --- base test card: gradient + shapes + text, with alpha variant ---
img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
px = img.load()
for y in range(H):
    for x in range(W):
        r = int(255 * x / (W - 1))
        g = int(255 * y / (H - 1))
        b = int(255 * (1 - (x + y) / (W + H - 2)))
        px[x, y] = (r, g, b, 255)
d = ImageDraw.Draw(img)
d.rectangle([30, 30, 150, 120], fill=(255, 255, 255, 255), outline=(0, 0, 0, 255), width=4)
d.ellipse([480, 220, 610, 340], fill=(255, 200, 0, 255), outline=(120, 0, 0, 255), width=5)
d.polygon([(320, 40), (400, 160), (240, 160)], fill=(0, 80, 200, 255), outline=(255, 255, 255, 255))
try:
    f = ImageFont.truetype(FONT, 34)
    d.text((40, 150), "Screeny 640x360", font=f, fill=(255, 255, 255, 255),
           stroke_width=3, stroke_fill=(0, 0, 0, 255))
    f2 = ImageFont.truetype(FONT, 20)
    d.text((40, 200), "PNG / JPG / WebP / AVIF test", font=f2, fill=(255, 255, 255, 255),
           stroke_width=2, stroke_fill=(0, 0, 0, 255))
except Exception as e:  # pragma: no cover
    print("font error", e)

img.save(SAMPLES / "testcard.png")

# opaque RGB version for formats that dislike alpha
rgb = img.convert("RGB")
rgb.save(SAMPLES / "testcard.jpg", quality=92, subsampling=0)
rgb.save(SAMPLES / "testcard.webp", quality=90)
rgb.save(SAMPLES / "testcard.bmp")
rgb.save(SAMPLES / "testcard.tif")
rgb.save(SAMPLES / "testcard.ppm")
img.convert("RGBA").save(SAMPLES / "testcard.tga")  # uncompressed TGA
rgb.save(SAMPLES / "testcard.ico", sizes=[(256, 256), (64, 64), (32, 32), (16, 16)])
try:
    rgb.save(SAMPLES / "testcard.avif", quality=80)
    print("avif written")
except Exception as e:
    print("avif write failed:", e)

# transparent 320x200 badge: circles over transparent background
alpha = Image.new("RGBA", (320, 200), (0, 0, 0, 0))
ad = ImageDraw.Draw(alpha)
ad.ellipse([10, 10, 130, 130], fill=(255, 60, 60, 255))
ad.ellipse([60, 60, 180, 180], fill=(60, 120, 255, 230))
ad.ellipse([140, 40, 260, 160], fill=(40, 200, 90, 200))
ad.rounded_rectangle([200, 130, 310, 190], radius=12, fill=(0, 0, 0, 180))
ad.text((20, 20), "ALPHA", font=ImageFont.truetype(FONT, 28), fill=(255, 255, 255, 255))
alpha.save(SAMPLES / "alpha.png")
alpha.save(SAMPLES / "alpha.webp", lossless=True)

# small solid / gradient 64x64 for icon-ish tests
small = img.resize((64, 64), Image.LANCZOS)
small.save(SAMPLES / "small.png")

# --- text files (UTF-8, NO BOM, newline \n) ---
texts = {
    "text_short.txt": "Привет, мир!",
    "text_medium.txt": "Screeny — запись экрана\nи создание GIF",
    "text_long.txt": (
        "Экранная запись с наложенным текстом\n"
        "Вторая строка: 640×360, 20 кадров/с\n"
        "Третья строка: проверка кириллицы и переносов"
    ),
    "text_latin.txt": "Screeny 1.0\nCapture. Annotate. Share.",
}
for name, body in texts.items():
    (SAMPLES / name).write_text(body, encoding="utf-8", newline="\n")
    print(name, len(body.encode("utf-8")), "bytes")

print("done")

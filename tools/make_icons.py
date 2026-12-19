from PIL import Image, ImageDraw, ImageFilter
import os, math

OUT = os.path.join(os.path.dirname(__file__), '..', 'src', 'Screeny', 'Assets')
os.makedirs(OUT, exist_ok=True)

def lerp(a, b, t):
    return tuple(int(round(a[i] + (b[i]-a[i])*t)) for i in range(3))

def gradient(size, c1, c2, c3=None):
    w, h = size
    img = Image.new('RGB', size)
    px = img.load()
    for y in range(h):
        for x in range(w):
            t = (x/w*0.58 + y/h*0.42)
            if c3:
                col = lerp(c1, c2, min(1, t*2)) if t < 0.5 else lerp(c2, c3, min(1, (t-0.5)*2))
            else:
                col = lerp(c1, c2, t)
            px[x, y] = col
    return img

def rounded_mask(size, radius, scale=4):
    w, h = size
    big = Image.new('L', (w*scale, h*scale), 0)
    d = ImageDraw.Draw(big)
    d.rounded_rectangle((0, 0, w*scale-1, h*scale-1), radius=radius*scale, fill=255)
    return big.resize(size, Image.Resampling.LANCZOS)

def make_icon(path, colors, dot=(255, 92, 122), frame=(255, 255, 255), variant='app'):
    S = 1024
    img = Image.new('RGBA', (S, S), (0, 0, 0, 0))
    bg = gradient((S, S), *colors).convert('RGBA')
    # soft light bloom top-left
    bloom = Image.new('RGBA', (S, S), (0, 0, 0, 0))
    bd = ImageDraw.Draw(bloom)
    bd.ellipse((-S*0.25, -S*0.45, S*0.75, S*0.6), fill=(255, 255, 255, 56))
    bloom = bloom.filter(ImageFilter.GaussianBlur(S*0.09))
    bg.alpha_composite(bloom)
    mask = rounded_mask((S, S), int(S*0.24))
    img.paste(bg, (0, 0), mask)
    d = ImageDraw.Draw(img)
    # inner hairline
    d.rounded_rectangle((10, 10, S-11, S-11), radius=int(S*0.235), outline=(255, 255, 255, 46), width=8)
    if variant == 'recording':
        # white ring + dot
        cx, cy = S//2, S//2
        d.ellipse((cx-170, cy-170, cx+170, cy+170), outline=(255,255,255,235), width=54)
        d.ellipse((cx-78, cy-78, cx+78, cy+78), fill=(255,255,255,255))
    else:
        # viewfinder frame: four rounded corners, thick white strokes, coral rec dot in center
        m = int(S*0.255)
        r = int(S*0.115)
        wdt = int(S*0.062)
        col = frame + (255,)
        # draw rounded rectangle outline then mask corners? simpler: rounded rectangle outline with wide stroke
        d.rounded_rectangle((m, int(S*0.29), S-m, int(S*0.71)), radius=r, outline=col, width=wdt)
        # corner ticks are already in rounded rect; add center record dot
        cx, cy = S//2, S//2
        rr = int(S*0.092)
        # soft glow
        glow = Image.new('RGBA', (S, S), (0,0,0,0))
        gd = ImageDraw.Draw(glow)
        gd.ellipse((cx-rr*1.7, cy-rr*1.7, cx+rr*1.7, cy+rr*1.7), fill=dot+(90,))
        glow = glow.filter(ImageFilter.GaussianBlur(S*0.025))
        img.alpha_composite(glow)
        d = ImageDraw.Draw(img)
        d.ellipse((cx-rr, cy-rr, cx+rr, cy+rr), fill=dot+(255,))
        # tiny highlight
        d.ellipse((cx-rr*0.45, cy-rr*0.55, cx-rr*0.05, cy-rr*0.15), fill=(255,255,255,90))
    img.resize((256, 256), Image.Resampling.LANCZOS).save(os.path.join(OUT, path.replace('.ico', '.png')))
    sizes = [(16,16),(20,20),(24,24),(32,32),(40,40),(48,48),(64,64),(128,128),(256,256)]
    img.save(os.path.join(OUT, path), format='ICO', sizes=sizes)

make_icon('app.ico', ((124, 92, 255), (79, 70, 229), (34, 211, 238)))
make_icon('recording.ico', ((255, 107, 129), (244, 63, 94), (190, 24, 93)), variant='recording')
print('icons written to', OUT)

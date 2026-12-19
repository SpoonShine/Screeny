"""drawtext on GIF: 9 anchors, 3 text lengths, animation timing preservation, metric measurements."""
import subprocess, json, sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
sys.stdout.reconfigure(encoding="utf-8")

ROOT = Path(__file__).resolve().parent
SAMPLES = ROOT / "samples"
TMP = ROOT / "tmp"
FF = str(ROOT.parent / "ffmpeg.exe")
OUT = TMP / "text"
OUT.mkdir(parents=True, exist_ok=True)
IMG = str(SAMPLES / "testcard.png")
FONT_ESC = r"C\\:/Windows/Fonts/segoeuib.ttf"          # arg text: C\\:/Windows/...
FONT_RAW = r"C:\Windows\Fonts\segoeuib.ttf"            # OS path for Pillow

def esc_textfile(name):
    return "C\\\\:/deepseek-harness/Screeny/research/samples/" + name

def run(args, timeout=30):
    try:
        p = subprocess.run([FF, "-hide_banner", "-y", "-nostdin"] + args, capture_output=True, text=True,
                           encoding="utf-8", errors="replace", timeout=timeout)
        return p.returncode, p.stderr
    except subprocess.TimeoutExpired:
        return "TIMEOUT", ""

def inspect(path):
    with Image.open(path) as im:
        n = getattr(im, "n_frames", 1)
        durs = []
        for i in range(n):
            im.seek(i)
            durs.append(im.info.get("duration"))
        return {"bytes": path.stat().st_size, "wh": im.size, "n": n,
                "loop": im.info.get("loop"), "durations": durs,
                "transparency": im.info.get("transparency")}

def drawtext(textfile, x, y, fontsize=40, borderw=3, shadow=2, line_spacing=8,
             stats_mode="full", extra=""):
    return (f"drawtext=fontfile={FONT_ESC}:textfile={esc_textfile(textfile)}"
            f":fontcolor=white:fontsize={fontsize}:borderw={borderw}:bordercolor=black"
            f":shadowx={shadow}:shadowy={shadow}:shadowcolor=black@0.7:line_spacing={line_spacing}"
            f":x={x}:y={y}{extra}")

def static_gif(out, textfile, x, y, fontsize=40, **kw):
    graph = ("[0:v]" + drawtext(textfile, x, y, fontsize, **kw) +
             ",split[a][b];[a]palettegen=stats_mode=full:reserve_transparent=1[p];"
             "[b][p]paletteuse=alpha_threshold=128")
    rc, se = run(["-loglevel", "error", "-loop", "1", "-framerate", "1", "-t", "2", "-i", IMG,
                  "-filter_complex", graph, "-frames:v", "2", "-loop", "0", str(out)])
    errs = [l.strip() for l in se.strip().splitlines() if l.strip()]
    return rc, (errs[-1][:200] if errs else "")

# ---------------- 1. nine anchors, short text ----------------
M = 20
ANCHORS = [
    ("top-left",       f"{M}",                 f"{M}"),
    ("top-center",     "(w-text_w)/2",         f"{M}"),
    ("top-right",      f"w-text_w-{M}",        f"{M}"),
    ("middle-left",    f"{M}",                 "(h-text_h)/2"),
    ("center",         "(w-text_w)/2",         "(h-text_h)/2"),
    ("middle-right",   f"w-text_w-{M}",        "(h-text_h)/2"),
    ("bottom-left",    f"{M}",                 f"h-text_h-{M}"),
    ("bottom-center",  "(w-text_w)/2",         f"h-text_h-{M}"),
    ("bottom-right",   f"w-text_w-{M}",        f"h-text_h-{M}"),
]
print("== 9 anchors (text_short, fontsize=40, margin=20) ==")
ad = OUT / "anchors"
ad.mkdir(exist_ok=True)
frames = []
for name, x, y in ANCHORS:
    g = ad / f"anchor_{name}.gif"
    rc, err = static_gif(g, "text_short.txt", x, y, fontsize=40)
    info = inspect(g) if g.exists() else {}
    print(f"{name:15s} rc={rc} {info.get('bytes')}B n={info.get('n')} durs={info.get('durations')} err={err}")
    if g.exists():
        with Image.open(g) as im:
            frames.append((name, im.convert("RGB").copy()))

# 3x3 contact sheet, 640x360 -> 426x240 cells
CW, CH = 426, 240
sheet = Image.new("RGB", (CW * 3, CH * 3), "black")
sd = ImageDraw.Draw(sheet)
lf = ImageFont.truetype(FONT_RAW, 18)
for i, (name, fr) in enumerate(frames):
    cx, cy = (i % 3) * CW, (i // 3) * CH
    sheet.paste(fr.resize((CW, CH), Image.LANCZOS), (cx, cy))
    sd.rectangle([cx, cy, cx + 110, cy + 24], fill="black")
    sd.text((cx + 5, cy + 3), name, font=lf, fill=(0, 255, 120))
sheet.save(SAMPLES / "gif_text_anchors_contact.png")
print("contact sheet ->", SAMPLES / "gif_text_anchors_contact.png")

# ---------------- 2. three text lengths ----------------
print("\n== text lengths (centered, 2-frame static GIF) ==")
LENGTHS = [
    ("short", "text_short.txt", 46, 8),
    ("medium", "text_medium.txt", 38, 10),
    ("long", "text_long.txt", 24, 10),  # 30px overflows (3rd line 733px > 600px available); 24px fits (~586px)
]
for name, tf, fs, ls in LENGTHS:
    out = SAMPLES / f"gif_text_{name}.gif"
    rc, err = static_gif(out, tf, "(w-text_w)/2", "(h-text_h)/2", fontsize=fs, line_spacing=ls)
    info = inspect(out) if out.exists() else {}
    print(f"{name:7s} fontsize={fs} line_spacing={ls} rc={rc} {info}")
    if out.exists():
        with Image.open(out) as im:
            im.convert("RGB").save(SAMPLES / f"gif_text_{name}_frame0.png")

# ---------------- 3. variable-timing GIF: preserve delays through drawtext+palette ----------------
print("\n== variable-delay GIF: drawtext + palettegen/paletteuse, timing preservation ==")
base = Image.open(SAMPLES / "testcard.png").convert("RGB")
f2 = base.copy()
d = ImageDraw.Draw(f2)
d.rectangle([200, 200, 480, 340], fill=(255, 255, 255))
d.text((220, 230), "frame 2", font=ImageFont.truetype(FONT_RAW, 48), fill=(0, 0, 0))
f3 = base.copy()
d = ImageDraw.Draw(f3)
d.rectangle([40, 240, 300, 340], fill=(0, 0, 0))
d.text((60, 265), "frame 3", font=ImageFont.truetype(FONT_RAW, 48), fill=(0, 255, 0))
var = SAMPLES / "gif_variable_delays.gif"
f1 = base.copy()
f1.save(var, save_all=True, append_images=[f2, f3], duration=[100, 450, 250], loop=0, disposal=2)
with Image.open(var) as im:
    print("source:", inspect(var))

# A) no fps filter, drawtext before palettegen/paletteuse, stats_mode=diff + diff_mode=rectangle
graph = ("[0:v]" + drawtext("text_medium.txt", "(w-text_w)/2", "(h-text_h)/2", fontsize=38, line_spacing=10) +
         ",split[a][b];[a]palettegen=stats_mode=diff:reserve_transparent=1[p];"
         "[b][p]paletteuse=alpha_threshold=128:diff_mode=rectangle")
outA = SAMPLES / "gif_variable_delays_text.gif"
rc, se = run(["-loglevel", "error", "-i", str(var), "-filter_complex", graph,
              "-enc_time_base", "1/100", "-loop", "0", str(outA)])
print("A) drawtext+gif input, stats_mode=diff, diff_mode=rectangle, -enc_time_base 1/100: rc=", rc,
      inspect(outA) if outA.exists() else se[-300:])

# B) same but default stats_mode=full, no diff_mode
graphB = ("[0:v]" + drawtext("text_medium.txt", "(w-text_w)/2", "(h-text_h)/2", fontsize=38, line_spacing=10) +
          ",split[a][b];[a]palettegen=stats_mode=full:reserve_transparent=1[p];"
          "[b][p]paletteuse=alpha_threshold=128")
outB = TMP / "text" / "var_full.gif"
rc, se = run(["-loglevel", "error", "-i", str(var), "-filter_complex", graphB,
              "-enc_time_base", "1/100", "-loop", "0", str(outB)])
print("B) stats_mode=full, -enc_time_base 1/100: rc=", rc, inspect(outB) if outB.exists() else se[-300:])

# A0) same as A but WITHOUT -enc_time_base -> shows the delay-quantization pitfall
outA0 = TMP / "text" / "var_no_enc_tb.gif"
rc, se = run(["-loglevel", "error", "-i", str(var), "-filter_complex", graph, "-loop", "0", str(outA0)])
print("A0) same WITHOUT -enc_time_base: rc=", rc, inspect(outA0) if outA0.exists() else se[-300:])

# C) re-encode only (no text), default ffmpeg settings, to see baseline timing
outC = TMP / "text" / "var_reencode.gif"
rc, se = run(["-loglevel", "error", "-i", str(var), "-loop", "0", str(outC)])
print("C) plain re-encode (no filters): rc=", rc, inspect(outC) if outC.exists() else se[-300:])

# D) verbose log to see auto-inserted filters for GIF input
outD = TMP / "text" / "var_verbose.gif"
rc, se = run(["-loglevel", "verbose", "-i", str(var), "-filter_complex", graphB, "-loop", "0", "-y", str(outD)])
auto = [l.strip() for l in se.splitlines() if "auto" in l.lower() or "fps" in l.lower() and "filter" in l.lower()]
print("D) auto-inserted filter log lines:")
for l in auto[:10]:
    print("   ", l[:180])

# ---------------- 4. measurements: fontsize vs rendered pixels ----------------
print("\n== metrics: drawtext fontsize -> rendered text_w/text_h (measured from white pixels) ==")
import numpy as np
MIMG = TMP / "text" / "measure.png"
def measure(fontsize, nlines, line_spacing=8, borderw=0, shadow=0):
    out = TMP / "text" / f"m_{fontsize}_{nlines}_{line_spacing}.png"
    tf = TMP / "text" / "measure.txt"
    tf.write_text("\n".join(["Wg"] * nlines), encoding="utf-8", newline="\n")
    tf_esc = "C\\\\:/deepseek-harness/Screeny/research/tmp/text/measure.txt"
    graph = (f"drawtext=fontfile={FONT_ESC}:textfile={tf_esc}"
             f":fontcolor=white:fontsize={fontsize}:line_spacing={line_spacing}:borderw={borderw}"
             f":shadowx={shadow}:shadowy={shadow}:shadowcolor=black:x=100:y=100")
    rc, se = run(["-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:s=1200x500:r=1:d=1",
                  "-vf", graph, "-frames:v", "1", str(out)])
    if not out.exists():
        return None
    a = np.asarray(Image.open(out).convert("L"))
    ys, xs = np.where(a > 40)
    if len(xs) == 0:
        return None
    # per-line bbox via row projection
    rows = sorted(set(ys.tolist()))
    bands, start, prev = [], rows[0], rows[0]
    for r in rows[1:]:
        if r - prev > 1:
            bands.append((start, prev))
            start = r
        prev = r
    bands.append((start, prev))
    return {"fontsize": fontsize, "lines": nlines, "line_spacing": line_spacing,
            "text_w": int(xs.max() - xs.min() + 1), "text_h": int(ys.max() - ys.min() + 1),
            "line_bands": [(b[0] - 100, b[1] - 100) for b in bands],
            "line_advance": (bands[1][0] - bands[0][0]) if len(bands) > 1 else None,
            "first_line_baseline_bottom_y": None}

# Pillow comparison for reference string
for fs in (20, 28, 36, 40, 46):
    r = measure(fs, 1)
    pf = ImageFont.truetype(FONT_RAW, fs)
    pb = pf.getbbox("Wg")
    print(f"fontsize={fs:2d}  drawtext bbox={r['text_w']}x{r['text_h']}  Pillow getbbox('Wg')={pb[2]-pb[0]}x{pb[3]-pb[1]}  Pillow advance={pf.getlength('Wg'):.1f}")
print()
for fs in (30, 38, 44):
    for nl in (1, 2, 3):
        r = measure(fs, nl, line_spacing=8)
        print(f"fontsize={fs} lines={nl}: text_h={r['text_h']} line_bands={r['line_bands']} advance={r['line_advance']}")
print()
for fs in (38, 44):
    for ls in (0, 8, 16):
        r = measure(fs, 2, line_spacing=ls)
        print(f"fontsize={fs} line_spacing={ls}: text_h={r['text_h']} bands={r['line_bands']} advance={r['line_advance']}")

# Pillow widths of the 3 real text files at chosen sizes (for auto-fit estimate)
print("\n== Pillow text widths of sample texts at chosen font sizes (same Segoe UI Bold TTF) ==")
for name, tf, fs, ls in LENGTHS:
    body = (SAMPLES / tf).read_text(encoding="utf-8")
    pf = ImageFont.truetype(FONT_RAW, fs)
    for line in body.splitlines():
        print(f"{name:6s} fs={fs}: width('{line[:28]}...')={pf.getlength(line):.1f}px  (avail 640-2*20=600)")

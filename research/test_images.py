"""Generate exotic image samples with ffmpeg, then verify decode -> PNG for every sample."""
import subprocess, sys, shutil
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent
SAMPLES = ROOT / "samples"
TMP = ROOT / "tmp"
FF = str(ROOT.parent / "ffmpeg.exe")
TMP.mkdir(exist_ok=True)

def run(args, timeout=120, cwd=None):
    p = subprocess.run([FF, "-hide_banner", "-y"] + args, capture_output=True, text=True,
                       encoding="utf-8", errors="replace", timeout=timeout, cwd=cwd)
    return p.returncode, p.stdout, p.stderr

# --- 1. create exotic formats from PNG ---
exotic = {
    "testcard.jxl": ["-frames:v", "1", "-c:v", "libjxl", "-distance", "1", "testcard.jxl"],
    "testcard.exr": ["-frames:v", "1", "-pix_fmt", "gbrpf32le", "testcard.exr"],
    "testcard.qoi": ["-frames:v", "1", "-c:v", "qoi", "testcard.qoi"],
    # no PSD encoder in this build -> PSD is decode-only (no sample generated here)
    "testcard.hdr": ["-frames:v", "1", "testcard.hdr"],
    "testcard.pcx": ["-frames:v", "1", "testcard.pcx"],
    "testcard.sgi": ["-frames:v", "1", "testcard.sgi"],
    "testcard_avif_ffmpeg.avif": ["-frames:v", "1", "-c:v", "libaom-av1", "-still-picture", "1",
                                   "-crf", "30", "testcard_avif_ffmpeg.avif"],
}
print("== create exotic ==")
for name, args in exotic.items():
    out = SAMPLES / name
    if out.exists():
        out.unlink()
    # run with cwd=SAMPLES so bare output names land in samples/, never repo root
    rc, so, se = run(["-loglevel", "error", "-i", str(SAMPLES / "testcard.png")] + args, cwd=str(SAMPLES))
    lines = [l for l in se.strip().splitlines() if l.strip()]
    print(f"{name}: rc={rc} size={out.stat().st_size if out.exists() else 'MISSING'}"
          + (f" err={lines[-1][:160]}" if lines else ""))

# --- 2. decode -> png for every image sample ---
print("\n== decode each sample -> PNG ==")
samples = sorted([p for p in SAMPLES.iterdir() if p.suffix.lower() in
                  {".png", ".jpg", ".jpeg", ".webp", ".bmp", ".tif", ".tiff", ".ico", ".tga",
                   ".ppm", ".avif", ".jxl", ".exr", ".qoi", ".psd", ".hdr", ".pcx", ".sgi"}])
results = []
for src in samples:
    out = TMP / ("dec_" + src.stem + ".png")
    if out.exists():
        out.unlink()
    rc, so, se = run(["-loglevel", "error", "-i", str(src), "-frames:v", "1", "-pix_fmt", "rgba", str(out)])
    err = " | ".join([l.strip() for l in se.strip().splitlines() if l.strip()][-2:])
    if out.exists():
        with Image.open(out) as im:
            im.load()
            w, h, mode = im.width, im.height, im.mode
        results.append((src.name, "OK", f"{w}x{h} {mode} -> {out.stat().st_size}B"))
        print(f"{src.name:28s} OK  {w}x{h} {mode}  png={out.stat().st_size}B")
    else:
        results.append((src.name, "FAIL", err[:200]))
        print(f"{src.name:28s} FAIL rc={rc}  {err[:200]}")

# --- 3. raw ffmpeg probe output for a couple of formats (what the app sees) ---
print("\n== ffmpeg -i probe (stderr) ==")
for name in ["testcard.png", "testcard.jpg", "testcard.webp", "testcard.avif", "testcard_avif_ffmpeg.avif",
             "testcard.jxl", "testcard.tif", "testcard.ico", "testcard.tga", "alpha.webp", "alpha.png"]:
    p = SAMPLES / name
    if not p.exists():
        continue
    rc, so, se = run(["-i", str(p)])
    keep = [l.strip() for l in se.splitlines() if ("Input #0" in l or "Stream #0" in l)]
    print(f"{name:28s} " + " || ".join(keep))

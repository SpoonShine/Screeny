"""Static image -> 2-frame looping GIF: compare input-loop vs loop-filter approaches."""
import subprocess, struct, json
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent
SAMPLES = ROOT / "samples"
TMP = ROOT / "tmp"
FF = str(ROOT.parent / "ffmpeg.exe")
TMP.mkdir(exist_ok=True)

def run(args, timeout=10):
    try:
        p = subprocess.run([FF, "-hide_banner", "-y", "-nostdin"] + args, capture_output=True, text=True,
                           encoding="utf-8", errors="replace", timeout=timeout)
    except subprocess.TimeoutExpired as e:
        return "TIMEOUT", "", (e.stderr or b"").decode("utf-8", "replace") if isinstance(e.stderr, bytes) else (e.stderr or "")
    return p.returncode, p.stdout, p.stderr

def inspect(path):
    """Return dict: size, n_frames, loop, durations, dims, transp, first-frame checksum."""
    if not path.exists():
        return None
    info = {"bytes": path.stat().st_size}
    if info["bytes"] == 0:
        return info
    try:
        im = Image.open(path)
    except Exception as e:
        info["open_error"] = str(e)
        return info
    with im:
        info["format"] = im.format
        info["size_wh"] = im.size
        info["n_frames"] = getattr(im, "n_frames", 1)
        info["is_animated"] = getattr(im, "is_animated", False)
        info["loop"] = im.info.get("loop")
        info["background"] = im.info.get("background")
        info["transparency"] = im.info.get("transparency")
        durs, hashes = [], []
        for i in range(info["n_frames"]):
            im.seek(i)
            im.load()
            durs.append(im.info.get("duration"))
            hashes.append(hash(im.convert("RGBA").tobytes()))
        info["durations_ms"] = durs
        info["identical_frames"] = len(set(hashes)) == 1
        info["frame0_sha"] = abs(hashes[0]) % 0xFFFFFFFF
    data = path.read_bytes()
    # NETSCAPE2.0 application extension = loop forever marker
    info["netscape_ext"] = b"NETSCAPE2.0" in data
    idx = data.find(b"NETSCAPE2.0")
    if idx >= 0:
        # bytes after: 03 01 <loops:2> 00
        info["netscape_loop_count"] = struct.unpack("<H", data[idx + 14:idx + 16])[0]
    return info

def test(name, args, out):
    out = TMP / out
    if out.exists():
        out.unlink()
    rc, so, se = run(args + [str(out)])
    errs = [l.strip() for l in se.strip().splitlines() if l.strip()]
    info = inspect(out)
    print(f"\n--- {name} ---", flush=True)
    print("args:", " ".join(args + ["<out>"]), flush=True)
    print("rc:", rc, "| err:", (errs[-1][:200] if errs else ""), flush=True)
    print(json.dumps(info, ensure_ascii=False) if info else "NO OUTPUT", flush=True)
    if info and "frames" in name.lower() or (info and info["n_frames"] != 2):
        pass
    return info

IMG = str(SAMPLES / "testcard.png")
ALPHA = str(SAMPLES / "alpha.png")
OUT = TMP / "gif"
OUT.mkdir(exist_ok=True)

base = lambda out: ["-loglevel", "error", "-loop", "0"]

# V1: -loop 1 -framerate 1 -t 2 (2 frames, 1 s each), palettegen over both
test("V1 image2 loop 1 -framerate 1 -t 2",
     ["-loglevel", "error", "-loop", "1", "-framerate", "1", "-t", "2", "-i", IMG,
      "-filter_complex", "[0:v]split[a][b];[a]palettegen=stats_mode=full[p];[b][p]paletteuse",
      "-loop", "0"], OUT / "v1_loop1_fr1_t2.gif")

# V2: loop filter, 25fps, -frames:v 2
test("V2 loop filter fps25 -frames:v 2",
     ["-loglevel", "error", "-framerate", "25", "-i", IMG,
      "-filter_complex",
      "[0:v]loop=loop=1:size=1:start=0,split[a][b];[a]palettegen=stats_mode=full[p];[b][p]paletteuse",
      "-frames:v", "2", "-loop", "0"], OUT / "v2_loopfilter_fps25.gif")

# V3: loop filter, palettegen before loop (single frame palette), -frames:v 2
test("V3 loop filter, palettegen before loop, fps25",
     ["-loglevel", "error", "-framerate", "25", "-i", IMG,
      "-filter_complex",
      "[0:v]split[a][b];[a]palettegen=stats_mode=full[p];[b]loop=loop=1:size=1:start=0[l];[l][p]paletteuse",
      "-frames:v", "2", "-loop", "0"], OUT / "v3_pal_before_loop.gif")

# V3b: same but 1 fps so frames are 1s each
test("V3b palettegen before loop, fps1, 2 frames",
     ["-loglevel", "error", "-framerate", "1", "-i", IMG,
      "-filter_complex",
      "[0:v]split[a][b];[a]palettegen=stats_mode=full[p];[b]loop=loop=1:size=1:start=0[l];[l][p]paletteuse",
      "-frames:v", "2", "-loop", "0"], OUT / "v3b_pal_before_loop_fps1.gif")

# V4: image2 -loop 1 -framerate 1, -frames:v 2, no -t
test("V4 image2 -loop 1 -framerate 1 -frames:v 2 (no -t)",
     ["-loglevel", "error", "-loop", "1", "-framerate", "1", "-i", IMG,
      "-filter_complex", "[0:v]split[a][b];[a]palettegen=stats_mode=full[p];[b][p]paletteuse",
      "-frames:v", "2", "-loop", "0"], OUT / "v4_loop1_fr1_frames2.gif")

# V5: single image input, -frames:v 2, no loop (image2 single frame behavior)
test("V5 single image, -frames:v 2 (no loop) -> expect 1 frame",
     ["-loglevel", "error", "-framerate", "1", "-i", IMG,
      "-filter_complex", "[0:v]split[a][b];[a]palettegen=stats_mode=full[p];[b][p]paletteuse",
      "-frames:v", "2", "-loop", "0"], OUT / "v5_single_image_frames2.gif")

# V6: image2 -loop 1 -framerate 2 -t 1 -> 2 frames, 500ms each
test("V6 image2 -loop 1 -framerate 2 -t 1",
     ["-loglevel", "error", "-loop", "1", "-framerate", "2", "-t", "1", "-i", IMG,
      "-filter_complex", "[0:v]split[a][b];[a]palettegen=stats_mode=full[p];[b][p]paletteuse",
      "-loop", "0"], OUT / "v6_loop1_fr2_t1.gif")

# V7: -loop 1 -framerate 25 -t 0.08 -> 2 frames, 40 ms each
test("V7 image2 -loop 1 -framerate 25 -t 0.08",
     ["-loglevel", "error", "-loop", "1", "-framerate", "25", "-t", "0.08", "-i", IMG,
      "-filter_complex", "[0:v]split[a][b];[a]palettegen=stats_mode=full[p];[b][p]paletteuse",
      "-loop", "0"], OUT / "v7_loop1_fr25_t008.gif")

# V8: -loop 1 -framerate 1 -t 2 WITHOUT palette (direct gif encoder) for size/quality compare
test("V8 direct gif encoder (no palette), -loop 1 fr1 t2",
     ["-loglevel", "error", "-loop", "1", "-framerate", "1", "-t", "2", "-i", IMG,
      "-loop", "0"], OUT / "v8_direct.gif")

# V8b: direct gif encoder, -loop 1 -framerate 1 -frames:v 2, NO palette (does -frames:v stop it?)
test("V8b direct gif, image2 -loop 1 -frames:v 2, no palette",
     ["-loglevel", "error", "-loop", "1", "-framerate", "1", "-i", IMG,
      "-frames:v", "2", "-loop", "0"], OUT / "v8b_direct_frames2.gif")

# V9: 1-frame static GIF (for reference)
test("V9 one frame only (ref)",
     ["-loglevel", "error", "-framerate", "1", "-i", IMG,
      "-filter_complex", "[0:v]split[a][b];[a]palettegen=stats_mode=full[p];[b][p]paletteuse",
      "-frames:v", "1", "-loop", "0"], OUT / "v9_oneframe.gif")

# V10: 2 frames via loop filter but paletteuse diff_mode=rectangle + gifflags transdiff
test("V10 loop filter + diff_mode=rectangle",
     ["-loglevel", "error", "-framerate", "25", "-i", IMG,
      "-filter_complex",
      "[0:v]loop=loop=1:size=1:start=0,split[a][b];[a]palettegen=stats_mode=full[p];[b][p]paletteuse=diff_mode=rectangle",
      "-frames:v", "2", "-loop", "0"], OUT / "v10_loopfilter_diffrect.gif")

# V11: alpha image, 2 frames, reserve_transparent
test("V11 alpha image loop filter, reserve_transparent=1",
     ["-loglevel", "error", "-framerate", "25", "-i", ALPHA,
      "-filter_complex",
      "[0:v]format=rgba,loop=loop=1:size=1:start=0,split[a][b];"
      "[a]palettegen=stats_mode=full:reserve_transparent=1[p];"
      "[b][p]paletteuse=alpha_threshold=128",
      "-frames:v", "2", "-loop", "0"], OUT / "v11_alpha_2frame.gif")

# V12: alpha with diff_mode=rectangle (transparent second frame)
test("V12 alpha loop filter + diff_mode=rectangle",
     ["-loglevel", "error", "-framerate", "25", "-i", ALPHA,
      "-filter_complex",
      "[0:v]format=rgba,loop=loop=1:size=1:start=0,split[a][b];"
      "[a]palettegen=stats_mode=full:reserve_transparent=1[p];"
      "[b][p]paletteuse=alpha_threshold=128:diff_mode=rectangle",
      "-frames:v", "2", "-loop", "0"], OUT / "v12_alpha_diffrect.gif")

"""MKV (gdigrab recording) -> GIF: fps handling, timing, sizes; 10s capture size matrix; -fs; trim; -progress."""
import subprocess, time, sys, re, json, os
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent
SAMPLES = ROOT / "samples"
TMP = ROOT / "tmp" / "gifvid"
TMP.mkdir(parents=True, exist_ok=True)
FF = str(ROOT.parent / "ffmpeg.exe")
sys.stdout.reconfigure(encoding="utf-8")

def run(args, timeout=300, capture_stdout=False):
    t0 = time.time()
    p = subprocess.run([FF, "-hide_banner", "-nostdin", "-y"] + args, capture_output=True, text=True,
                       encoding="utf-8", errors="replace", timeout=timeout)
    return p.returncode, p.stdout, p.stderr, time.time() - t0

def inspect(path):
    if not path.exists() or path.stat().st_size == 0:
        return {"missing": True}
    with Image.open(path) as im:
        n = getattr(im, "n_frames", 1)
        durs = []
        for i in range(n):
            im.seek(i)
            durs.append(im.info.get("duration"))
        tot = sum(d or 0 for d in durs)
        # count distinct durations
        uniq = sorted(set(durs))
        return {"bytes": path.stat().st_size, "wh": im.size, "n": n, "loop": im.info.get("loop"),
                "dur_ms": tot, "uniq_dur": uniq[:8], "n_uniq": len(uniq),
                "transparency": im.info.get("transparency")}

def gif_encode(src, out, fps=None, colors=256, stats="diff", diff_rect=True, dither=None,
               bayer_scale=None, scale=None, gifflags=None, extra_out=(), extra_in=(), t=None,
               enc_tb=True):
    vf = []
    if fps:
        vf.append(f"fps={fps}")
    if scale:
        vf.append(f"scale={scale[0]}:{scale[1]}:flags=lanczos")
    chain = ",".join(vf)
    if chain:
        chain += ","
    dt = ""
    if dither:
        dt += f":dither={dither}"
    if bayer_scale is not None:
        dt += f":bayer_scale={bayer_scale}"
    pu_extra = ":diff_mode=rectangle" if diff_rect else ""
    graph = (f"[0:v]{chain}split[a][b];"
             f"[a]palettegen=stats_mode={stats}:reserve_transparent=1:max_colors={colors}[p];"
             f"[b][p]paletteuse=alpha_threshold=128{dt}{pu_extra}")
    args = ["-loglevel", "error"]
    if t is not None:
        args += ["-t", str(t)]
    args += list(extra_in) + ["-i", str(src), "-filter_complex", graph]
    if enc_tb:
        args += ["-enc_time_base", "1/100"]
    if gifflags:
        args += ["-gifflags", gifflags]
    args += list(extra_out) + ["-loop", "0", str(out)]
    rc, so, se, ell = run(args)
    errs = [l.strip() for l in se.strip().splitlines() if l.strip()]
    return rc, (errs[-1][:200] if errs else ""), ell

REC = SAMPLES / "rec_primary_640x360_20fps.mkv"
REC2 = ROOT / "tmp" / "rec" / "rec_second_1920.mkv"

print("== 1. MKV -> GIF, timing / fps ==", flush=True)
for label, kw in [
    ("no fps filter (src 20fps)", dict()),
    ("fps=20", dict(fps=20)),
    ("fps=15", dict(fps=15)),
    ("fps=10", dict(fps=10)),
    ("fps=25", dict(fps=25)),
    ("fps=12", dict(fps=12)),
    ("fps=20, no enc_time_base", dict(fps=20, enc_tb=False)),
    ("no fps, no enc_time_base", dict(enc_tb=False)),
]:
    out = TMP / ("rec_" + re.sub(r"[^a-z0-9]+", "_", label.lower()) + ".gif")
    rc, err, ell = gif_encode(REC, out, **kw)
    print(f"{label:28s} rc={rc} t={ell:.2f}s {inspect(out)} err={err}", flush=True)

# extract frame for sample
rc, so, se, _ = run(["-loglevel", "error", "-ss", "1", "-i", str(TMP / "rec_no_fps_filter_src_20fps.gif"), "-frames:v", "1", "-y", str(SAMPLES / "gif_from_recording_frame1.png")])
print("frame extracted:", (SAMPLES / "gif_from_recording_frame1.png").exists(), flush=True)

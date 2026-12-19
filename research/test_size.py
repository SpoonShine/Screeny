"""10s GIF size matrix, -fs, adaptive size-limiting prototype, -t trim on GIF input, -progress."""
import subprocess, time, sys, re, shutil, json, ctypes
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent
SAMPLES = ROOT / "samples"
TMP = ROOT / "tmp" / "gifvid"
TMP.mkdir(parents=True, exist_ok=True)
FF = str(ROOT.parent / "ffmpeg.exe")
sys.stdout.reconfigure(encoding="utf-8")

def run(args, timeout=600):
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
        return {"bytes": path.stat().st_size, "wh": im.size, "n": n, "loop": im.info.get("loop"),
                "dur_ms": tot, "uniq_dur": sorted(set(durs))[:6], "n_uniq": len(set(durs)),
                "transparency": im.info.get("transparency")}

def gif_encode(src, out, fps=None, colors=256, stats="diff", diff_rect=True, dither=None,
               bayer_scale=None, scale=None, gifflags=None, extra_out=(), t=None, enc_tb=True):
    vf = []
    if fps:
        vf.append(f"fps={fps}")
    if scale:
        vf.append(f"scale={scale[0]}:{scale[1]}:flags=lanczos")
    chain = (",".join(vf) + ",") if vf else ""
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
    args += ["-i", str(src), "-filter_complex", graph]
    if enc_tb:
        args += ["-enc_time_base", "1/100"]
    if gifflags:
        args += ["-gifflags", gifflags]
    args += list(extra_out) + ["-loop", "0", str(out)]
    rc, so, se, ell = run(args)
    errs = [l.strip() for l in se.strip().splitlines() if l.strip()]
    return rc, (errs[-1][:200] if errs else ""), ell

def capture(out, duration, offset=(0, 0), size=(640, 360), fps=20, draw_mouse=0):
    out = Path(out)
    if out.exists():
        out.unlink()
    args = [FF, "-y", "-hide_banner", "-loglevel", "error", "-nostats",
            "-f", "gdigrab", "-framerate", str(fps), "-draw_mouse", str(draw_mouse),
            "-offset_x", str(offset[0]), "-offset_y", str(offset[1]),
            "-video_size", f"{size[0]}x{size[1]}", "-i", "desktop",
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "12", "-pix_fmt", "yuv420p", str(out)]
    t0 = time.time()
    p = subprocess.Popen(args, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    time.sleep(duration)
    p.stdin.write(b"q\n"); p.stdin.flush()
    so, se = p.communicate(timeout=30)
    return {"rc": p.returncode, "bytes": out.stat().st_size if out.exists() else 0, "wall": round(time.time() - t0, 2)}

# ---------- 0. 10s captures ----------
REC_P = TMP / "rec_primary_10s.mkv"
REC_G = TMP / "rec_game_10s.mkv"
if not REC_P.exists():
    print("capturing 10s primary region...", capture(REC_P, 10.0, offset=(0, 0)), flush=True)
if not REC_G.exists():
    print("capturing 10s second-monitor (game) region...", capture(REC_G, 10.0, offset=(1920, 0)), flush=True)
for p in (REC_P, REC_G):
    print(p.name, p.stat().st_size, "bytes", flush=True)

# ---------- 1. matrix ----------
CASES = [
    ("base c256 diff rect 20fps 640x360", dict()),
    ("c128", dict(colors=128)),
    ("c64", dict(colors=64)),
    ("c32", dict(colors=32)),
    ("c16", dict(colors=16)),
    ("stats full c256", dict(stats="full")),
    ("diff_mode none c256", dict(diff_rect=False)),
    ("dither none", dict(dither="none")),
    ("dither bayer scale5", dict(dither="bayer", bayer_scale=5)),
    ("dither floyd_steinberg", dict(dither="floyd_steinberg")),
    ("dither sierra2", dict(dither="sierra2")),
    ("gifflags -transdiff", dict(gifflags="-transdiff")),
    ("gifflags -offsetting", dict(gifflags="-offsetting")),
    ("gifflags -offsetting-transdiff", dict(gifflags="-offsetting-transdiff")),
    ("fps15", dict(fps=15)),
    ("fps12", dict(fps=12)),
    ("fps10", dict(fps=10)),
    ("scale 480x270", dict(scale=(480, 270))),
    ("scale 320x180", dict(scale=(320, 180))),
]
report = {}
for src_name, src in [("primary", REC_P), ("game", REC_G)]:
    print(f"\n== size matrix: {src_name} 10s 640x360 20fps ==", flush=True)
    report[src_name] = {}
    for label, kw in CASES:
        out = TMP / f"mat_{src_name}_{re.sub(r'[^a-z0-9]+', '_', label.lower())}.gif"
        rc, err, ell = gif_encode(src, out, **kw)
        info = inspect(out)
        report[src_name][label] = {"bytes": info.get("bytes"), "n": info.get("n"), "dur": info.get("dur_ms"),
                                   "wh": info.get("wh"), "t": round(ell, 2), "rc": rc}
        print(f"{label:34s} {info.get('bytes', 0):9d}B  n={info.get('n')} dur={info.get('dur_ms')}ms wh={info.get('wh')} t={ell:.2f}s {('ERR ' + err) if err else ''}", flush=True)

# keep representative samples
for label, name in [("base c256 diff rect 20fps 640x360", "gif_game_10s_c256.gif"),
                    ("c128", "gif_game_10s_c128.gif"),
                    ("c64", "gif_game_10s_c64.gif"),
                    ("c32", "gif_game_10s_c32.gif")]:
    out = TMP / f"mat_game_{re.sub(r'[^a-z0-9]+', '_', label.lower())}.gif"
    if out.exists():
        shutil.copyfile(out, SAMPLES / name)
print("\nsamples copied", flush=True)

# ---------- 2. -fs behavior ----------
print("\n== -fs on GIF output (game 10s base) ==", flush=True)
base_args = ["-loglevel", "error", "-i", str(REC_G), "-filter_complex",
             "[0:v]split[a][b];[a]palettegen=stats_mode=diff:reserve_transparent=1:max_colors=256[p];[b][p]paletteuse=alpha_threshold=128:diff_mode=rectangle",
             "-enc_time_base", "1/100"]
for lim in (500_000, 1_000_000, 2_000_000, 5_000_000):
    out = TMP / f"fs_{lim}.gif"
    rc, so, se, ell = run(base_args + ["-fs", str(lim), "-loop", "0", str(out)])
    info = inspect(out)
    errs = [l.strip() for l in se.strip().splitlines() if l.strip()]
    print(f"-fs {lim:8d}: rc={rc} bytes={info.get('bytes')} n={info.get('n')} dur={info.get('dur_ms')}ms t={ell:.2f}s err={errs[-1][:120] if errs else ''}", flush=True)
# -fs on MKV output too
out = TMP / "fs_mkv.mkv"
rc, so, se, ell = run(["-loglevel", "error", "-f", "gdigrab", "-framerate", "20", "-draw_mouse", "0",
                       "-offset_x", "1920", "-offset_y", "0", "-video_size", "640x360", "-i", "desktop",
                       "-t", "6", "-c:v", "libx264", "-preset", "ultrafast", "-crf", "12", "-pix_fmt", "yuv420p",
                       "-fs", "500000", str(out)])
print(f"-fs 500000 on MKV capture(6s): rc={rc} bytes={out.stat().st_size if out.exists() else 0} err={[l.strip() for l in se.strip().splitlines() if l.strip()][-1][:120] if se.strip() else ''}", flush=True)

# ---------- 3. -t trim on GIF input ----------
print("\n== -t trim on GIF input ==", flush=True)
gamegif = SAMPLES / "gif_game_10s_c256.gif"
def trim_case(label, args, out):
    if out.exists():
        out.unlink()
    rc, so, se, ell = run(args)
    info = inspect(out)
    errs = [l.strip() for l in se.strip().splitlines() if l.strip()]
    print(f"{label:46s} rc={rc} {info} t={ell:.2f}s err={errs[-1][:150] if errs else ''}", flush=True)
    return info
trim_case("-t 5 -c copy (output opt, after -i)", ["-loglevel", "error", "-i", str(gamegif), "-t", "5", "-c", "copy", "-loop", "0", str(TMP / "trim_copy_t5.gif")], TMP / "trim_copy_t5.gif")
trim_case("-t 5 before -i, -c copy", ["-loglevel", "error", "-t", "5", "-i", str(gamegif), "-c", "copy", "-loop", "0", str(TMP / "trim_copy_t5_pre.gif")], TMP / "trim_copy_t5_pre.gif")
trim_case("-ss 2 -t 3 -c copy", ["-loglevel", "error", "-ss", "2", "-i", str(gamegif), "-t", "3", "-c", "copy", "-loop", "0", str(TMP / "trim_copy_ss2_t3.gif")], TMP / "trim_copy_ss2_t3.gif")
trim_case("-t 5 re-encode palette", ["-loglevel", "error", "-i", str(gamegif), "-t", "5", "-filter_complex",
          "[0:v]split[a][b];[a]palettegen=stats_mode=diff:reserve_transparent=1:max_colors=256[p];[b][p]paletteuse=alpha_threshold=128:diff_mode=rectangle",
          "-enc_time_base", "1/100", "-loop", "0", str(TMP / "trim_re_t5.gif")], TMP / "trim_re_t5.gif")
# verify trimmed copy decodes fully
for f in ("trim_copy_t5.gif", "trim_copy_ss2_t3.gif"):
    rc, so, se, _ = run(["-loglevel", "error", "-i", str(TMP / f), "-f", "null", "-"])
    print(f"decode-all {f}: rc={rc} err={se.strip()[-100:]}", flush=True)

# ---------- 4. adaptive size ladder prototype ----------
print("\n== adaptive ladder (game 10s, source 640x360@20) ==", flush=True)
LADDER = [
    ("c256 640x360 20fps", dict(colors=256)),
    ("c128 640x360 20fps", dict(colors=128)),
    ("c64  640x360 20fps", dict(colors=64)),
    ("c128 480x270 20fps", dict(colors=128, scale=(480, 270))),
    ("c64  480x270 20fps", dict(colors=64, scale=(480, 270))),
    ("c64  480x270 15fps", dict(colors=64, scale=(480, 270), fps=15)),
    ("c64  320x180 15fps", dict(colors=64, scale=(320, 180), fps=15)),
    ("c64  320x180 10fps", dict(colors=64, scale=(320, 180), fps=10)),
    ("c32  320x180 10fps", dict(colors=32, scale=(320, 180), fps=10)),
    ("c16  256x144 10fps", dict(colors=16, scale=(256, 144), fps=10)),
]
rows = []
for label, kw in LADDER:
    out = TMP / ("lad_" + re.sub(r"[^a-z0-9]+", "_", label.lower()) + ".gif")
    rc, err, ell = gif_encode(REC_G, out, **kw)
    info = inspect(out)
    rows.append((label, info.get("bytes"), info.get("n"), info.get("dur_ms"), round(ell, 2)))
    print(f"{label:22s} {info.get('bytes', 0):9d}B n={info.get('n')} dur={info.get('dur_ms')}ms t={ell:.2f}s", flush=True)

def adaptive(limit, rows=rows, src=REC_G):
    """Pick first ladder rung <= limit; if none, trim duration at the last rung until it fits."""
    for label, b, n, dur, t in rows:
        if b <= limit:
            return {"limit": limit, "rung": label, "bytes": b, "trim_s": None, "ms": dur}
    # trim fallback: proportionally from last rung, with -t; re-check actual size
    last_label, last_b, last_n, last_dur, last_t = rows[-1]
    n = min(last_n, 8)
    for frac in (0.8, 0.7, 0.6, 0.5, 0.4, 0.3, 0.2, 0.1, 0.06):
        t_cut = round(last_dur * frac / 1000.0, 2)
        out = TMP / f"adapt_{limit}_{int(frac*100)}.gif"
        rc, err, ell = gif_encode(src, out, t=t_cut, colors=16, scale=(256, 144), fps=10)
        info = inspect(out)
        if info.get("bytes", 0) <= limit:
            return {"limit": limit, "rung": last_label + " + trim", "bytes": info.get("bytes"),
                    "trim_s": t_cut, "ms": info.get("dur_ms")}
    return {"limit": limit, "rung": "FAILED", "bytes": None}

print("\n== adaptive target results (game 10s) ==", flush=True)
for lim in (2_000_000, 1_000_000, 500_000, 300_000, 150_000):
    r = adaptive(lim)
    print(json.dumps(r, ensure_ascii=False), flush=True)

# ---------- 5. -progress pipe:1 -nostats ----------
print("\n== -progress pipe:1 -nostats (GIF encode of 10s game) ==", flush=True)
out = TMP / "progress_test.gif"
rc, so, se, ell = run(["-loglevel", "error", "-i", str(REC_G), "-filter_complex",
                       "[0:v]split[a][b];[a]palettegen=stats_mode=diff:reserve_transparent=1:max_colors=256[p];[b][p]paletteuse=alpha_threshold=128:diff_mode=rectangle",
                       "-enc_time_base", "1/100", "-loop", "0", "-progress", "pipe:1", "-nostats", str(out)])
print("rc:", rc, "stdout lines:", len(so.splitlines()), "stderr:", repr(se.strip()[:120]))
print("--- first 12 stdout lines ---")
print("\n".join(so.splitlines()[:12]))
print("--- last 10 stdout lines ---")
print("\n".join(so.splitlines()[-10:]))

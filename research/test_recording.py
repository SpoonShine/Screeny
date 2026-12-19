"""gdigrab region capture -> MKV (stdin 'q' stop), offset/draw_mouse checks, CPU/size measurements, MKV->GIF."""
import subprocess, time, ctypes, sys, re, shutil
from ctypes import wintypes
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent
SAMPLES = ROOT / "samples"
TMP = ROOT / "tmp" / "rec"
TMP.mkdir(parents=True, exist_ok=True)
FF = str(ROOT.parent / "ffmpeg.exe")
sys.stdout.reconfigure(encoding="utf-8")

k32 = ctypes.windll.kernel32
class FILETIME(ctypes.Structure):
    _fields_ = [("lo", wintypes.DWORD), ("hi", wintypes.DWORD)]

def ft_sec(ft):
    return ((ft.hi << 32) | ft.lo) / 1e7

def proc_cpu_sec(pid):
    h = k32.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
    if not h:
        return None
    c, e, k, u = FILETIME(), FILETIME(), FILETIME(), FILETIME()
    ok = k32.GetProcessTimes(ctypes.c_void_p(h), ctypes.byref(c), ctypes.byref(e), ctypes.byref(k), ctypes.byref(u))
    k32.CloseHandle(ctypes.c_void_p(h))
    if not ok:
        return None
    return ft_sec(k) + ft_sec(u)

def run(args, timeout=120, cwd=None):
    p = subprocess.run([FF, "-hide_banner", "-nostdin"] + args, capture_output=True, text=True,
                       encoding="utf-8", errors="replace", timeout=timeout, cwd=cwd)
    return p.returncode, p.stderr

def capture(out, duration, offset=(0, 0), size=(640, 360), fps=20, draw_mouse=0,
            enc=("-c:v", "libx264", "-preset", "ultrafast", "-crf", "12", "-pix_fmt", "yuv420p"),
            extra_in=(), extra_out=()):
    out = Path(out)
    if out.exists():
        out.unlink()
    args = [FF, "-y", "-hide_banner", "-loglevel", "info", "-stats",
            "-f", "gdigrab", "-framerate", str(fps), "-draw_mouse", str(draw_mouse),
            "-offset_x", str(offset[0]), "-offset_y", str(offset[1]),
            "-video_size", f"{size[0]}x{size[1]}", *extra_in, "-i", "desktop",
            *enc, *extra_out, str(out)]
    t0 = time.time()
    p = subprocess.Popen(args, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    cpu0 = proc_cpu_sec(p.pid) or 0.0
    time.sleep(duration)
    cpu1 = proc_cpu_sec(p.pid)
    p.stdin.write(b"q\n")
    p.stdin.flush()
    try:
        so, se = p.communicate(timeout=20)
    except subprocess.TimeoutExpired:
        p.kill()
        so, se = p.communicate()
    wall = time.time() - t0
    err = se.decode("utf-8", "replace")
    lines = [l.strip() for l in err.strip().splitlines() if l.strip()]
    info = {"rc": p.returncode, "wall_s": round(wall, 2), "bytes": out.stat().st_size if out.exists() else 0,
            "q_ack": "[q] command received" in err,
            "cpu_used_s": round((cpu1 - cpu0), 2) if cpu1 is not None else None}
    # progress uses \r; take the LAST frame=... occurrence in the whole stderr
    prog = re.findall(r"frame=\s*(\d+)\s+fps=\s*([\d.]+).*?speed=\s*([\d.]+)x(?:\s+elapsed=(\S+))?", err)
    if prog:
        f, fps_, spd, el = prog[-1]
        info["frames"] = int(f)
        info["enc_fps"] = float(fps_)
        info["speed"] = float(spd)
        info["elapsed"] = el
        info["progress_line"] = f"frame={f} fps={fps_} speed={spd}x elapsed={el}"
    return info

def probe(path):
    rc, se = run(["-i", str(path)])
    out = {}
    for l in se.splitlines():
        if "Duration:" in l:
            m = re.search(r"Duration: (\S+)", l)
            if m:
                out["duration"] = m.group(1)
        if "Stream #0:0" in l and "Video:" in l:
            out["stream"] = l.split("Video:", 1)[1].strip()[:150]
    return out

def extract_frame(mkv, t, png):
    rc, se = run(["-loglevel", "error", "-ss", str(t), "-i", str(mkv), "-frames:v", "1", "-y", str(png)])
    return png.exists() and png.stat().st_size > 0

def verify(path):
    rc, se = run(["-loglevel", "error", "-i", str(path), "-f", "null", "-"])
    return rc, [l.strip() for l in se.strip().splitlines() if l.strip()][-2:]

# ---------- 1. primary region capture 640x360@20, 5 s, draw_mouse=0 ----------
print("== 1. gdigrab primary region (0,0) 640x360 @20, 5s, draw_mouse=0 ==", flush=True)
rec1 = SAMPLES / "rec_primary_640x360_20fps.mkv"
i1 = capture(rec1, 5.0, offset=(0, 0), size=(640, 360), fps=20, draw_mouse=0)
print("capture:", i1)
print("probe:", probe(rec1))
print("verify decode-all:", verify(rec1))
extract_frame(rec1, 1.0, SAMPLES / "rec_primary_frame.png")

# ---------- 2. second monitor region (offset_x=1920) ----------
print("\n== 2. gdigrab second monitor (offset 1920,0) 640x360 @20, 3s ==", flush=True)
rec2 = TMP / "rec_second_1920.mkv"
i2 = capture(rec2, 3.0, offset=(1920, 0), size=(640, 360), fps=20, draw_mouse=0)
print("capture:", i2)
print("probe:", probe(rec2))
extract_frame(rec2, 1.0, TMP / "rec_second_frame.png")

# ---------- 3. draw_mouse 0 vs 1 with cursor parked inside region ----------
print("\n== 3. draw_mouse test: cursor at (320,180), 640x360 region at 0,0, 2s ==", flush=True)
u32 = ctypes.windll.user32
old = wintypes.POINT(); u32.GetCursorPos(ctypes.byref(old))
u32.SetCursorPos(320, 180)
time.sleep(0.3)
for dm in (0, 1):
    p = TMP / f"mouse_{dm}.mkv"
    info = capture(p, 2.0, offset=(0, 0), size=(640, 360), fps=20, draw_mouse=dm)
    extract_frame(p, 1.0, TMP / f"mouse_{dm}.png")
    print(f"draw_mouse={dm}:", info)
u32.SetCursorPos(old.x, old.y)

# ---------- 4. CPU/size: 1080p@30 vs 640x360@20, intermediate presets ----------
print("\n== 4. recording cost: 1920x1080@30 5s and codec presets 640x360@20 3s ==", flush=True)
p1080 = TMP / "rec_1080p30.mkv"
i1080 = capture(p1080, 5.0, offset=(0, 0), size=(1920, 1080), fps=30, draw_mouse=0)
print("1080p@30 ultrafast crf12:", i1080, "size_MB=", round(i1080["bytes"] / 1e6, 2))
for label, enc in [
    ("ultrafast crf12", ("-c:v", "libx264", "-preset", "ultrafast", "-crf", "12", "-pix_fmt", "yuv420p")),
    ("superfast crf12", ("-c:v", "libx264", "-preset", "superfast", "-crf", "12", "-pix_fmt", "yuv420p")),
    ("veryfast crf12", ("-c:v", "libx264", "-preset", "veryfast", "-crf", "12", "-pix_fmt", "yuv420p")),
    ("ultrafast crf18", ("-c:v", "libx264", "-preset", "ultrafast", "-crf", "18", "-pix_fmt", "yuv420p")),
    ("ultrafast crf12 yuv444p", ("-c:v", "libx264", "-preset", "ultrafast", "-crf", "12", "-pix_fmt", "yuv444p")),
]:
    p = TMP / ("codec_" + label.replace(" ", "_") + ".mkv")
    info = capture(p, 3.0, offset=(0, 0), size=(640, 360), fps=20, draw_mouse=0, enc=enc)
    print(f"{label:26s} bytes={info['bytes']:7d} cpu={info['cpu_used_s']}s wall={info['wall_s']}s speed={info.get('speed')} frames={info.get('frames')}")

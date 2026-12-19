"""Find exactly which Windows-path escaping forms work for drawtext via -filter_complex and -filter_complex_script."""
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parent
SAMPLES = ROOT / "samples"
TMP = ROOT / "tmp"
FF = str(ROOT.parent / "ffmpeg.exe")
TMP.mkdir(exist_ok=True)
OUT = TMP / "text"
OUT.mkdir(exist_ok=True)
IMG = str(SAMPLES / "testcard.png")
FONT = r"C:\Windows\Fonts\segoeuib.ttf"
TEXT = str(SAMPLES / "text_short.txt")

def run(args, timeout=20, cwd=None):
    try:
        p = subprocess.run([FF, "-hide_banner", "-y", "-nostdin"] + args, capture_output=True, text=True,
                           encoding="utf-8", errors="replace", timeout=timeout, cwd=cwd)
        return p.returncode, p.stderr
    except subprocess.TimeoutExpired:
        return "TIMEOUT", ""

def attempt(name, fontval, textval, use_script=False, cwd=None):
    out = OUT / f"esc_{name}.gif"
    if out.exists():
        out.unlink()
    common = ("drawtext=fontfile=" + fontval + ":textfile=" + textval +
              ":fontcolor=white:fontsize=44:borderw=3:bordercolor=black:shadowx=3:shadowy=3:shadowcolor=black@0.7"
              ":x=(w-text_w)/2:y=(h-text_h)/2,split[a][b];[a]palettegen=stats_mode=full:reserve_transparent=1[p];[b][p]paletteuse")
    graph = "[0:v]" + common
    pre = ["-loglevel", "error", "-loop", "1", "-framerate", "1", "-t", "2", "-i", IMG]
    if use_script:
        # FFmpeg 9.1: -filter_complex_script is GONE; the replacement is -/filter_complex <file>
        script = OUT / f"esc_{name}.filter"
        script.write_text(graph, encoding="utf-8", newline="\n")
        args = pre + ["-/filter_complex", str(script), "-frames:v", "2", "-loop", "0", str(out)]
    else:
        args = pre + ["-filter_complex", graph, "-frames:v", "2", "-loop", "0", str(out)]
    rc, se = run(args, cwd=cwd)
    ok = out.exists() and out.stat().st_size > 0
    errs = [l.strip() for l in se.strip().splitlines() if l.strip()]
    print(f"{name:42s} {'OK  ' if ok else 'FAIL'} rc={rc} size={out.stat().st_size if out.exists() else 0}  err={errs[-1][:170] if errs else ''}")
    return ok

print("== -filter_complex (argument passed directly; backslashes literal) ==")
attempt("fc_C_backslash_colon_single", r"C\:/Windows/Fonts/segoeuib.ttf", r"C\:/deepseek-harness/Screeny/research/samples/text_short.txt")
attempt("fc_C_backslash_colon_double", r"C\\:/Windows/Fonts/segoeuib.ttf", r"C\\:/deepseek-harness/Screeny/research/samples/text_short.txt")
attempt("fc_C_singlequote_escaped", r"'C\:/Windows/Fonts/segoeuib.ttf'", r"'C\:/deepseek-harness/Screeny/research/samples/text_short.txt'")
attempt("fc_C_singlequote_raw", "'C:/Windows/Fonts/segoeuib.ttf'", "'C:/deepseek-harness/Screeny/research/samples/text_short.txt'")
attempt("fc_C_unquoted_raw", "C:/Windows/Fonts/segoeuib.ttf", "C:/deepseek-harness/Screeny/research/samples/text_short.txt")
attempt("fc_backslash_double", r"C\\Windows\\Fonts\\segoeuib.ttf", r"C:\\deepseek-harness\\Screeny\\research\\samples\\text_short.txt")
attempt("fc_backslash_single", r"C\Windows\Fonts\segoeuib.ttf", r"C:\deepseek-harness\Screeny\research\samples\text_short.txt")
attempt("fc_relative_text", r"C\:/Windows/Fonts/segoeuib.ttf", "research/samples/text_short.txt")
attempt("fc_fwd_relative_both", "C\\:/Windows/Fonts/segoeuib.ttf", "research/samples/text_short.txt")

print("\n== -/filter_complex <file> (FFmpeg 9.1 replacement for -filter_complex_script; file is UTF-8 no BOM) ==")
attempt("script_C_backslash_colon_single", r"C\:/Windows/Fonts/segoeuib.ttf", r"C\:/deepseek-harness/Screeny/research/samples/text_short.txt", use_script=True)
attempt("script_C_backslash_colon_double", r"C\\:/Windows/Fonts/segoeuib.ttf", r"C\\:/deepseek-harness/Screeny/research/samples/text_short.txt", use_script=True)
attempt("script_C_singlequote_escaped", r"'C\:/Windows/Fonts/segoeuib.ttf'", r"'C\:/deepseek-harness/Screeny/research/samples/text_short.txt'", use_script=True)
attempt("script_C_unquoted_raw", "C:/Windows/Fonts/segoeuib.ttf", "C:/deepseek-harness/Screeny/research/samples/text_short.txt", use_script=True)
attempt("script_C_singlequote_raw", "'C:/Windows/Fonts/segoeuib.ttf'", "'C:/deepseek-harness/Screeny/research/samples/text_short.txt'", use_script=True)
attempt("script_C_backslash_colon_single_cwd", r"C\:/Windows/Fonts/segoeuib.ttf", r"C\:/deepseek-harness/Screeny/research/samples/text_short.txt", use_script=True, cwd=str(ROOT.parent))

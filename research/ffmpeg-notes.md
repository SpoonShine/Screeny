# Screeny — FFmpeg 9.1 research notes (empirically validated)

Author: `ffmpeg-lab` (research teammate). Everything below was run against
`C:\deepseek-harness\Screeny\ffmpeg.exe` on this machine; nothing here is from memory alone.
Sample artifacts are in `research/samples/`; the scripts that produced the numbers are in `research/`
(see §12). `research/tmp/` was scratch space and has been deleted.

## 0. TL;DR (the choices I recommend)

1. **Image preview (any input):** `ffmpeg -i <file> -frames:v 1 -vf scale=480:-2:flags=lanczos -c:v png -pix_fmt rgba -f image2pipe -`
   and read the PNG from stdout (or write a `.png` and load with WPF). Verified on PNG/JPG/WebP/AVIF/JXL/TGA/ICO/EXR/QOI/BMP/TIFF/GIF. **A stdout pipe works and preserves alpha.**
2. **Static image → 2-frame looping GIF:** single image input + `loop=loop=1:size=1:start=0` + `drawtext` (optional) + `palettegen`/`paletteuse` + `-frames:v 2 -loop 0`; `-framerate 1` → two 1000 ms frames. Verified 2 frames, loop=0, pixel-identical, second frame only 1×1 transparent diff (≈50 bytes). Do **not** use `-loop 1` + palettegen + `-frames:v 2` without `-t` — it **hangs**.
3. **Recording:** gdigrab region → MKV with `libx264 -preset ultrafast -crf 12 -pix_fmt yuv420p`; stop by writing `q\n` to stdin (do **not** pass `-nostdin`). Works on primary and second monitor (`-offset_x 1920`), `-draw_mouse 0|1` works. 640×360@20 ≈ 0.13 core; 1080p@30 ≈ 0.84 core on this i5-10400F.
4. **MKV → GIF:** `fps=<target>` (omit if already target), `scale` to GIF size, optional `drawtext`, split → `palettegen=stats_mode=diff:reserve_transparent=1` → `paletteuse=alpha_threshold=128:diff_mode=rectangle`, `-enc_time_base 1/100 -loop 0`. 20 fps → 50 ms frames; 15 fps → 60/70 ms alternating; 10 fps → 100 ms. `-enc_time_base 1/100` is required when re-encoding a variable-delay GIF with drawtext.
5. **Text:** write the text file as UTF-8 **LF-only** (`\r\n` inserts a blank line; a UTF-8 BOM is ignored). `drawtext=fontfile=C\\:/Windows/Fonts/segoeuib.ttf:textfile=C\\:/.../text.txt:fontcolor=white:fontsize=38:borderw=3:bordercolor=black:shadowx=2:shadowy=2:shadowcolor=black@0.7:line_spacing=10:x=(w-text_w)/2:y=(h-text_h)/2`. **Two backslashes before the drive colon** (`C\\:/...`); `C\:/` and `C:/` fail. `-filter_complex_script` no longer exists in 9.1 → use `-/filter_complex <file>`.
6. **Size cap:** `-fs` is **not** usable for GIF (300 KB/400 KB/500 KB limits all produced 544,152 B; 600 KB+ produced the full 680 KB; it truncates the animation). Use adaptive re-encode (ladder in §8) and stat the result; if still over at the floor rung, re-encode with `-t` to shorten (works on GIF and MKV input). `-ss` + `-c copy` on GIF is silently ignored; `-t` works.
7. **Quality:** defaults `stats_mode=diff`, `max_colors=256`, `dither=sierra2_4a`, `diff_mode=rectangle`, `reserve_transparent=1`, `alpha_threshold=128`, default `-gifflags` (`+offsetting+transdiff`). **Never disable `transdiff`** (7–15× larger). For 10 s 640×360 20 fps: primary-monitor browser content = 159 KB, dynamic game region = 680 KB, busy synthetic `testsrc2` = 4.0 MB at 256 colors. Always downscale GIF output to ≈640 px wide; 1080p GIF output is 168–243 MB and takes 49–70 s.
8. **Detection:** WPF `GifBitmapDecoder` gives frame count + per-frame delay (`/grctlext/Delay`, UInt16 centiseconds); loop metadata is **not** exposed (parse NETSCAPE2.0 at byte offset 13). WPF's `Frames[0]` is the frame rectangle, not the logical canvas (alpha GIF 320×200 → 301×181). WPF on this Win10 box decoded WebP (WIC codec installed) but failed AVIF/TGA/QOI/JXL and our Pillow ICO; don't rely on WPF for anything except PNG/JPG/BMP/TIFF/GIF.
9. `-progress pipe:1 -nostats` works for both recording and GIF encode; stdout is `key=value` blocks ending `progress=continue` / `progress=end`.

---

## 1. Environment & conventions

- **ffmpeg:** `ffmpeg.exe` in repo root, `ffmpeg version 9.1-full_build-www.gyan.dev`, full build (libx264, libwebp, libjxl, libaom, libdav1d, libfreetype, libharfbuzz, libass, …). **No `ffprobe.exe`** — all probing below uses `ffmpeg -i`, Pillow, WPF, or raw header parsing.
- **OS/CPU:** Windows 10 Pro 19045, Intel Core i5-10400F (6 C / 12 T). Python 3.14 + Pillow 12.3.0 (WebP + AVIF encode support). `C:\Windows\Fonts\segoeuib.ttf` exists.
- **Display:** two 1920×1080 monitors; virtual desktop 3840×1080; monitor rects `(0,0)-(1920,1080)` and `(1920,0)-(3840,1080)`; primary is at (0,0). DPI scaling was 100 % (not separately tested at other scales).
- **Conventions in this file**
  - Commands are **argument arrays** (as for `ProcessStartInfo.ArgumentList` / `CreateProcess`, no shell, no quote processing). One element may contain spaces. Never build one command-line string and hope shell quoting works.
  - Inside **filtergraph** strings, Windows paths use forward slashes and the drive colon is escaped. The literal argument text must contain **two backslash characters** before the colon:
    `C\\:/Windows/Fonts/segoeuib.ttf`. In C# that is the verbatim string `@"C\\:/Windows/Fonts/segoeuib.ttf"`. In Markdown/Python raw strings below, `\\` is two literal backslashes.
  - `-hide_banner -nostdin` are used for every non-interactive run. **Do not pass `-nostdin` when you need to stop a gdigrab capture with `q`.**
  - `-y` overwrites. Exit code 0 = success. Invalid filtergraph → exit code `-22` (shows as `4294967274` in unsigned/PowerShell contexts) and stderr `Error : Invalid argument`; capture stderr and treat nonzero as failure.
  - When FFmpeg is used to generate GIFs, **the exit code is 0 even when the size is over a target** — always `stat` the output file yourself.

---

## 2. Image inputs

### 2.1 What this build has

Relevant decoders (`ffmpeg -decoders`): `png`, `apng`, `mjpeg`, `webp`, `webp_anim`, `avif` (via generic AV1 decoders: `libdav1d`, `libaom-av1`, `av1`), `hevc`, `bmp`, `tiff`, `targa`, `ppm`, `ico` (demuxer), `gif`, `qoi`, `psd`, `exr`, `hdr`, `pcx`, `sgi`, `jpeg2000`, `libjxl`, `libjxl_anim`.

Relevant demuxers: `image2`, `image2pipe`, `png_pipe`, `webp_pipe`, `tiff_pipe`, `jpegxl_pipe`, `gif`, `gif_pipe`, `ico`, `apng`, `mov,mp4,m4a,3gp,3g2,mj2` (handles **AVIF**), `matroska,webm`, `gdigrab`, `lavfi`.

Not present: no HEIF/HEIC demuxer; `svg_pipe` exists but there is **no SVG decoder** (fails: `Decoding requested, but no decoder found for: svg`); there is no PSD encoder (PSD is decode-only; no PSD sample could be generated here — decoder listed, untested).

### 2.2 Supported user-facing extensions (tested decode → PNG/`image2pipe`)

All of these were decoded by ffmpeg to a 640×360 (or native) PNG/RGBA and opened successfully:

| Extension | Codec/demuxer | Tested sample | Notes |
|---|---|---|---|
| `.png` | png_pipe | `testcard.png`, `alpha.png`, `anim.png` | RGBA + alpha preserved; APNG decodes (first frame verified) |
| `.jpg`, `.jpeg` | image2 / mjpeg | `testcard.jpg` | |
| `.webp` | webp_pipe | `testcard.webp`, `alpha.webp`, `anim.webp` | lossy, lossless alpha, animated first frame all decode |
| `.avif` | mov demuxer + av1 | `testcard.avif`, `testcard_avif_ffmpeg.avif` | Pillow-encoded and libaom-encoded both decode; 1 fps still image |
| `.gif` | gif | all GIF samples | first frame and full decode |
| `.bmp` | image2 | `testcard.bmp` | |
| `.tif`, `.tiff` | tiff_pipe | `testcard.tif` | |
| `.ico` | ico demuxer | `testcard.ico` | multi-size: has 16×9, 32×18, 64×36, 256×144 streams; default decode picks the **largest** (256×144) |
| `.tga` | image2 / targa | `testcard.tga` | |
| `.ppm` (and by extension `.pnm`, `.pgm`, `.pbm`) | image2 | `testcard.ppm` | only `.ppm` tested |
| `.qoi` | image2 / qoi | `testcard.qoi` | |
| `.jxl` | jpegxl_pipe / libjxl | `testcard.jxl` | |
| `.exr` | image2 / exr | `testcard.exr` | 32-bit float EXR decoded to RGBA PNG |
| `.hdr` | image2 / hdr | `testcard.hdr` | Radiance RGBE |
| `.pcx` | image2 / pcx | `testcard.pcx` | |
| `.sgi` | image2 / sgi | `testcard.sgi` | |
| `.jp2`, `.j2k` | image2 / jpeg2000 | `testcard_extra_jp2.jp2`, `.j2k` | |
| `.psd` | image2 / psd | — | decoder present, **untested** (no sample; no encoder) |

**Do not list / reject as unsupported:** `.svg` (fails), `.heic`/`.heif` (no demuxer; attempts to mux HEVC into AVIF fail; treat as unsupported unless you test a real sample), `.dds`, `.raw`, `.dpx` (not in this build).
For an open dialog filter I suggest:
`Images (*.png;*.jpg;*.jpeg;*.webp;*.avif;*.gif;*.bmp;*.tif;*.tiff;*.ico;*.tga;*.ppm;*.qoi;*.jxl;*.exr;*.hdr;*.pcx;*.sgi;*.jp2;*.j2k;*.psd)` plus `All files`.
(`.gif` is also an image input; an animated GIF used as a static image gives its first frame.)

### 2.3 Preview path (works for every listed format)

First frame → PNG RGBA on **stdout** (tested with `-vf scale=480:-2:flags=lanczos`; omit scale to keep native size):

```
ffmpeg.exe
  -hide_banner -nostdin -loglevel error
  -i <input-file>
  -frames:v 1
  -vf scale=480:-2:flags=lanczos
  -c:v png -pix_fmt rgba
  -f image2pipe -
```
Or write a temp PNG (`... -pix_fmt rgba -frames:v 1 <out.png>`). Both tested: `-frames:v 1` emits one PNG; alpha preserved (`alpha.webp` → RGBA, corner alpha 0). Pipe output starts with the PNG signature; read stdout binary. This also gives you the **true canvas dimensions** (see alpha-GIF caveat in §9).

### 2.4 What WPF itself decodes (empirical, this machine)

Tested in Windows PowerShell 5.1 with `PresentationCore`:

| Format | WPF result |
|---|---|
| PNG, JPG, BMP, TIFF | OK |
| GIF | OK via `GifBitmapDecoder` (frames, delay metadata; see §9) |
| WebP (lossy, alpha) | **OK on this machine** (`BitmapDecoder` → Bgr32) — a WIC WebP codec is installed; do **not** rely on this across machines |
| AVIF | FAIL (`No suitable transform was found…` / no imaging component) |
| TGA, QOI, JXL | FAIL |
| ICO (Pillow-generated, multi-size, both 16:9 and square) | FAIL (`image decoder cannot decode the image`); `IconBitmapDecoder` also failed; **ffmpeg decodes these ICOs fine** |

So the "WPF cannot decode WebP" premise is not true on this install, but the "WPF cannot decode AVIF" part is. Recommendation: use ffmpeg for **all** previews (or at least for anything that is not PNG/JPG/BMP/TIFF/GIF and for ICO), and use ffmpeg's PNG result as the single code path. A user-facing note like "AVIF/WebP preview uses FFmpeg" is accurate.

---

## 3. Static image → 2-frame looping GIF

Goal: exactly 2 identical frames, infinite loop, palette quality, alpha handled.

### 3.1 Recommended canonical command (tested)

Input: one image. `-framerate 1` + `loop` filter duplicates the single frame; `-frames:v 2` stops after two. The `loop` is applied before drawtext/scale so text is burned into both frames; palette is generated from the final RGB frames.

```
FF      = C:\deepseek-harness\Screeny\ffmpeg.exe
IMG     = C:\deepseek-harness\Screeny\research\samples\testcard.png
TXT_ESC = C\\:/deepseek-harness/Screeny/research/samples/text_medium.txt
OUT     = <out.gif>

args = [
  "-y", "-hide_banner", "-nostdin", "-loglevel", "error",
  "-framerate", "1",
  "-i", IMG,
  "-filter_complex",
  "[0:v]loop=loop=1:size=1:start=0,scale=640:360:flags=lanczos,"
  "drawtext=fontfile=C\\:/Windows/Fonts/segoeuib.ttf:textfile=" + TXT_ESC +
  ":fontcolor=white:fontsize=38:borderw=3:bordercolor=black:"
  "shadowx=2:shadowy=2:shadowcolor=black@0.7:line_spacing=10:"
  "x=(w-text_w)/2:y=(h-text_h)/2,"
  "split[a][b];[a]palettegen=stats_mode=full:reserve_transparent=1[p];"
  "[b][p]paletteuse=alpha_threshold=128",
  "-frames:v", "2",
  "-enc_time_base", "1/100",
  "-loop", "0",
  OUT
]
```
(The filtergraph must be **one** argv element; the line breaks above are only for readability. For a plain image with no text, remove `drawtext=...`; remove `scale=...` to keep native size. For no text and no scaling the filter is just `loop=... ,split...`.)

Verified with `testcard.jpg` + `text_medium.txt`:
`research/samples/gif_image_text_2frame.gif` — 640×360, **2 frames**, both 1000 ms, `loop=0`, 83,257 B; frame 0 PNG `gif_image_text_2frame_frame0.png`; visually checked (Cyrillic correct).
Also verified: `testcard.png` + no text → 2×1000 ms; 480×270 downscaled + short text bottom-right → 480×270, 2×1000 ms, 50,883 B; `alpha.png` + text → 320×200, 2×1000 ms, 45.6 % transparent, 9,517 B (`gif_alpha_text_2frame_on_checker.png`).
The 2nd frame of an opaque static GIF is encoded as a **1×1 transparent diff** at (639,359) — `n_frames == 2` in Pillow and WPF, visually identical; total cost ≈ 50 bytes.

Without text/no loop filter, the minimal filter is:
`[0:v]loop=loop=1:size=1:start=0,split[a][b];[a]palettegen=stats_mode=full:reserve_transparent=1[p];[b][p]paletteuse=alpha_threshold=128`

### 3.2 All tested variants (image = testcard.png, 640×360)

| # | Approach (argv) | Frames | Delays | Size | Result |
|---|---|---|---|---|---|
| V1 | `-loop 1 -framerate 1 -t 2 -i img -filter_complex "[0:v]split…palettegen…paletteuse" -loop 0` | 2 | 1000, 1000 ms | 75,591 B | ✅ loop=0, identical, NETSCAPE ext |
| V2 | `-framerate 25 -i img -filter_complex "[0:v]loop=loop=1:size=1:start=0,split…palette…" -frames:v 2 -loop 0` | 2 | 40, 40 ms | 75,591 B | ✅ |
| V3 | palettegen **before** loop: `"[0:v]split[a][b];[a]palettegen…[p];[b]loop=loop=1:size=1:start=0[l];[l][p]paletteuse" -frames:v 2` | 2 | 40, 40 ms | 75,564 B | ✅ palette from single frame; slightly smaller |
| V3b | same as V3 with `-framerate 1` | 2 | 1000, 1000 ms | 75,564 B | ✅ (best of the loop-filter variants) |
| V4 | `-loop 1 -framerate 1 -i img` + palettegen/paletteuse + `-frames:v 2` **without `-t`** | — | — | 0 B | ❌ **hangs forever** (palettegen waits for EOF on infinite image2 loop); had to kill after 120 s |
| V5 | single image, `-frames:v 2`, no loop | **1** | 1000 ms | 75,539 B | ✅ but 1 frame only — `-frames:v` cannot duplicate |
| V6 | `-loop 1 -framerate 2 -t 1 -i img` | 2 | 500, 500 ms | 75,591 B | ✅ |
| V7 | `-loop 1 -framerate 25 -t 0.08 -i img` | 2 | 40, 40 ms | 75,591 B | ✅ |
| V8 | direct GIF encoder (no palette), `-loop 1 -framerate 1 -t 2` | 2 | 1000, 1000 ms | 191,319 B | worse quality/size; raw frames also differed pixel-wise (do not use) |
| V8b | direct encoder, `-loop 1 -frames:v 2` (no `-t`, no palette) | 2 | 1000, 1000 ms | 191,319 B | ✅ stops (limiter works without palettegen), but 2.5× larger than palette route |
| V9 | 1 frame only (`-frames:v 1`) | 1 | 1000 ms | 75,539 B | 1-frame GIF also has loop ext when `-loop 0`; 2 frames requested by spec |
| V10 | V2 + `paletteuse=diff_mode=rectangle` | 2 | 40 ms | 75,591 B | same size for identical frames (transdiff already makes frame 2 a 1×1 diff) |
| V11 | alpha.png, loop filter, `format=rgba`, `reserve_transparent=1`, `alpha_threshold=128` | 2 | 40 ms | 5,087 B | ✅ transparent index 255, 46.6 % transparent, corner alpha 0 |
| V12 | V11 + `diff_mode=rectangle` | 2 | 40 ms | 5,087 B | same |

**Choice:** the `loop` filter + `palettegen`/`paletteuse` + `-frames:v 2` (canonical above). It needs no `-t`, works with text, and produces exactly 2 frames. The `-loop 1 -framerate 1 -t 2` input-loop variant is equally valid (V1) — just **never** combine `-loop 1` input with `palettegen` and rely on `-frames:v` alone (V4 hang). `-loop 1` is an **image2 demuxer** option (before `-i`); place it before `-i` only. Putting `-loop 0` before `-i` made image2 play a single frame → output had 1 frame (another reason to keep input loop and output loop straight).

### 3.3 Loop extension

- `-loop 0` (output option, after `-i`/filter; default for the gif muxer is already 0) → NETSCAPE2.0 extension with count 0 = **infinite**. Omitting `-loop` gave the same loop=0 file.
- `-loop -1` → **no** NETSCAPE2.0 extension (plays once; Pillow `loop=None`).
- `-loop 1` → count 1 (repeat once); `-loop 3` → 3; `-loop 65535` → 65535.
- Raw layout: bytes `NETSCAPE2.0` followed by `03 01 <uint16 LE loop> 00`; the count starts **13 bytes after** the start of `NETSCAPE2.0` (verified: 1→`01 00`, 3→`03 00`, 65535→`FF FF`). Pillow `info["loop"]` and WPF both report 0 for infinite.
- Pillow verification of our static outputs: `n_frames=2`, `loop=0`, `durations=[1000,1000]`, `is_animated=True`, `NETSCAPE2.0` present.

### 3.4 Alpha handling

- `palettegen=reserve_transparent=1` (default true) + `paletteuse=alpha_threshold=128` (default 128) gives 1-bit GIF transparency; pixels with alpha < 128 become transparent. Verified with `alpha.png`/`alpha.webp`; also works with text (text remains opaque, background transparent).
- Semi-transparent pixels are thresholded (no partial alpha in GIF). `alpha_threshold` can be raised/lowered if fringes matter.
- Alpha canvas pitfall: transparent borders are cropped from the **frame rectangle** by default `-gifflags +offsetting` (canvas stays 320×200; frame 0 rect became `[10,10,301,181]`). External viewers/Pillow/ffmpeg honor the canvas; WPF `Frames[0]` returns 301×181 (see §9). If the app previews its own GIF with WPF, render via ffmpeg first frame (canvas size) instead of `GifBitmapDecoder.Frames[0]`.

---

## 4. Text on GIF / video (`drawtext`)

### 4.1 Escaping Windows paths — tested matrix

Filtergraph parser worked only with these forms (the values below are literal characters inside the filtergraph element):

| Form | Result |
|---|---|
| `fontfile=C\\:/Windows/Fonts/segoeuib.ttf` + `textfile=C\\:/.../text_short.txt` | ✅ |
| `fontfile='C\:/Windows/Fonts/segoeuib.ttf'` + `textfile='C\:/.../text_short.txt'` (single-quoted, one backslash) | ✅ |
| `fontfile=C\:/Windows/Fonts/segoeuib.ttf` | ❌ `Error : Invalid argument` (-22) |
| `fontfile=C:/Windows/Fonts/segoeuib.ttf` (unquoted) | ❌ -22 |
| `fontfile='C:/Windows/Fonts/segoeuib.ttf'` | ❌ -22 |
| `C\\Windows\\Fonts\\segoeuib.ttf`, `C\Windows\Fonts\...` | ❌ -22 |
| relative `research/samples/text_short.txt` (with CWD = repo root) | ❌ -22 |
| path with spaces: `C\\:/.../tmp/text/space file.txt` (unquoted) | ✅ |
| `-filter_complex_script <file>` | ❌ `Unrecognized option 'filter_complex_script'` — **option removed in 9.1** |
| `-/filter_complex <file>` | ✅ — replacement; file contains the same filtergraph, same escaping (`C\\:` works, `C\:` unquoted fails, `'C\:/…'` works); file must be UTF-8, no BOM (tested no BOM) |

**Rule:** use `C\\:/` (two backslashes) or `'C\:/'`; forward slashes after the drive; in C# write `@"C\\:/..."`. In `-filter_complex_script`-style file (`-/filter_complex`), write the same literal `C\\:/...` (do not "unescape"). Most robust for the app: use `C\\:/...` in both forms. Don't pass the text via `text=` (escaping of `,`, `:`, `%`, `\` would be another layer); use `textfile=`.

The complete tested working drawtext fragment:
```
drawtext=fontfile=C\\:/Windows/Fonts/segoeuib.ttf:textfile=C\\:/deepseek-harness/Screeny/research/samples/text_medium.txt:fontcolor=white:fontsize=38:borderw=3:bordercolor=black:shadowx=2:shadowy=2:shadowcolor=black@0.7:line_spacing=10:x=(w-text_w)/2:y=(h-text_h)/2
```
All option separators are `:`; values contain no unescaped `:` or `,` (the `x`/`y` expressions used here don't need quoting; if you ever use `if(...)`/`min(...)` with commas, escape them as `\,` or wrap the expression in single quotes).

### 4.2 Nine anchors (tested; margin = 20; with borderw=3, shadow=2)

Use `x`/`y` expressions directly (no escaping needed for these):

| Anchor | x | y |
|---|---|---|
| top-left | `20` | `20` |
| top-center | `(w-text_w)/2` | `20` |
| top-right | `w-text_w-20` | `20` |
| middle-left | `20` | `(h-text_h)/2` |
| center | `(w-text_w)/2` | `(h-text_h)/2` |
| middle-right | `w-text_w-20` | `(h-text_h)/2` |
| bottom-left | `20` | `h-text_h-20` |
| bottom-center | `(w-text_w)/2` | `h-text_h-20` |
| bottom-right | `w-text_w-20` | `h-text_h-20` |

All nine rendered correctly (contact sheet `research/samples/gif_text_anchors_contact.png`, short text, fontsize 40). Verified pixel bounds on a mid-gray background to understand margins:

- `text_w`/`text_h` **do not include** `borderw`/shadow. `borderw=3` + `shadowx=2,shadowy=2` extends the visible ink by ~3 px left/top and ~5 px right/bottom.
- With nominal margin 20: top-left visual bbox was `(20,17)-(279,62)` (top -3); bottom-right visual bbox ended at `(620,344)` → visual margins right 19, bottom 15. Long 3-line text at bottom-right with nominal 20 reached right margin 17, bottom 15 (still inside frame, no clipping).
- **Recommendation:** use nominal margin ≥ `20 + borderw + shadow` (e.g. 25–28) for right/bottom anchors if you want a guaranteed ≥20 px visual margin; 24 is a good default. Left/top: visual margin is about nominal (left) minus up to `borderw` (top), so `24` gives ≥21 px everywhere.
- Centering is based on the glyph advance box, so the border/shadow shift the visual bbox ~2–3 px up/left: at 640×360, fs=40, 1 line centered → visual margins L191/R189/T158/B156. Acceptable; if you need perfect optical centering add +2 px to x and y.
- Text longer than the frame is **clipped** on both sides (no auto-wrap/shrink). E.g. `text_long.txt` at fs=30 → 3rd line 732.9 px wide vs 600 px available → clipped. At fs=24, widest line 586.3 px → fits (`gif_text_long_frame0.png`). At 480×270, short text fs=30 fits bottom-right.

### 4.3 Font size → output pixels (measured, Segoe UI Bold `segoeuib.ttf`)

`fontsize` is in **output pixels** (FreeType pixel size; 1 px = 1 px of the GIF/canvas). It is applied at the filter's position in the chain: if you `scale` after `drawtext`, text is resampled (avoid); put `scale` **before** `drawtext` so the same fontsize is in final output pixels. Pillow `ImageFont.truetype(font, size)` matches ffmpeg's widths within ~1–3 px, so Pillow-like metrics (or WPF `FormattedText`) are usable for auto-fit.

Measured with "Wg" lines on black (borderw=0):

| fontsize | glyph bbox (`Wg`) | Pillow getbbox | Pillow advance | Pillow metrics (ascent, descent) |
|---|---|---|---|---|
| 20 | 31×19 | 32×19 | 32.0 | — |
| 28 | 43×26 | 45×26 | 44.7 | — |
| 36 | 55×34 | 58×34 | 57.5 | — |
| 40 | 62×38 | 64×38 | 63.9 | — |
| 46 | 71×44 | 73×44 | 73.5 | — |
| 24 | — | — | — | (26, 7) = 33 |
| 30 | — | — | — | (33, 8) = 41 |
| 38 | — | — | — | (41, 10) = 51 |
| 44 | — | — | — | (48, 12) = 60 |
| 46 | — | — | — | (50, 12) = 62 |

Line layout (measured with 1/2/3 lines "Wg"):

- **Line advance = round(1.34 × fontsize) + line_spacing** px. Measured advances: fs=30 → 40+ls (48 at ls=8); fs=38 → 51+ls (59 at ls=8, 67 at ls=16); fs=44 → 59+ls (67 at ls=8, 75 at ls=16). This matches Pillow's `ascent+descent` (51 at 38, 60 at 44, 41 at 30) within 1 px.
- **Ink height of a line** ≈ 0.93 × fontsize (fs38: 36 px; fs44: 41 px; fs30: 28 px). So a block's `text_h` ≈ advance×(lines−1) + ink height:
  - fs=38, ls=8: 1 line 36, 2 lines 95, 3 lines 154
  - fs=44, ls=8: 1 line 41, 2 lines 108, 3 lines 175
  - fs=30, ls=8: 1 line 28, 2 lines 76, 3 lines 124
  - fs=38, ls=0/8/16: 2 lines 87 / 95 / 103
- Text **width** (Pillow, same TTF): short `"Привет, мир!"` at 46 px = 297.3 px; medium lines at 38 px = 460.6 / 275.0 px; long lines at 24 px = 477.9 / 434.0 / 586.3 px (at 30 px the 3rd line = 732.9 px, too wide for 640).
- Rigid **text_w/text_h** expressions are available in `x`/`y`; there is no auto-fit/auto-wrap.

**Sizes that worked on 640×360 (choice used in samples):** short `"Привет, мир!"` 46 px; medium 2-line 38 px / line_spacing 10; long 3-line 24 px / line_spacing 10. At 480×270, short text 30 px. General starting point: `fontsize ≈ 0.065 × width` (42 px at 640, 31 px at 480) then shrink to fit.

**Auto-fit recipe** (recommended for the app): pick desired fontsize `fs0`; measure each line's advance at `fs0` (GDI `GetTextExtentPoint32` with Segoe UI Bold, or WPF `FormattedText`, or Pillow for a quick estimate); `maxLineW`, `n` lines; `advance = round(1.34*fs0) + line_spacing`; `blockH = advance*(n-1) + round(0.93*fs0)`; available `availW = W − 2*(margin + borderw + shadow)`, `availH = H − 2*(margin + borderw + shadow)`; `fs = floor(fs0 * min(availW/maxLineW, availH/blockH) * 0.97)`, clamp to e.g. 10..72; re-measure once and decrement 1 px if still over. For a quick estimate without text measurement: Cyrillic bold ≈ 0.56 × fontsize per character, Latin bold ≈ 0.45 × (from samples: long Cyrillic line 44 chars → 733 px at 30 px = 16.7 px/char; medium Cyrillic 35 chars → 597 px at 30 = 17.1; "Screeny — запись экрана" 22 chars → 460.6 px at 38 = 20.9? includes spaces; treat as rough). Measuring is safer than character-count heuristics.

### 4.4 Text file quirks (tested)

| Content | Result |
|---|---|
| UTF-8 no BOM, `\n` newlines, Cyrillic | ✅ renders correctly (visually verified: "Привет, мир!", "Screeny — запись экрана / и создание GIF", long 3-line text) |
| UTF-8 **with BOM** (`EF BB BF`) | ✅ BOM ignored, identical output to no-BOM |
| blank line (`A\n\nB`) | ✅ renders A, empty line, B |
| **CRLF** (`A\r\nB`) | ⚠ `\r` adds a line break → renders A, **blank line**, B (3 lines). **Write LF only** (or strip `\r`) |
| Path with space | ✅ works when using `C\\:/.../space file.txt` unquoted |
| `-`/`%`/`:` etc. in text | Literal text is fine (we used `—`, `×`, `!`, `/`, `:`, digits); `%{...}` sequences would be interpreted as drawtext expansion. Avoid `%` if not intended; no user input in our tests contained `%`. |

Text content is UTF-8; drawtext + libfreetype/libharfbuzz renders Cyrillic correctly with Segoe UI Bold. Font file `C:\Windows\Fonts\segoeuib.ttf` verified present.

### 4.5 Animation timing through drawtext + palettegen/paletteuse

- `palettegen`/`paletteuse` do **not** change timestamps. For a 20 fps MKV, MKV→GIF with no `fps` filter produced 50 ms frames (see §5). Do not add `-r`/`fps` unless you actually want to change fps.
- **Variable-delay GIF pitfall:** GIF→GIF re-encode (with drawtext/palette) can change delays because the GIF encoder's timebase can be derived from the demuxer's guessed `r_frame_rate` (e.g. 6.67 fps for a 3-frame 100/450/250 ms GIF). Measured: source `[100,450,250]` → output `[150,450,300]` (no option), but with **`-enc_time_base 1/100`** → exactly `[100,450,250]`. Verified on 8 variable-delay patterns (e.g. `[450,100,250]`, `[250,450,100]`, `[100,450,240]`, `[250,250,300]`, `[100,450,250,100]`): all preserved with `-enc_time_base 1/100`; several were wrong without it. `-enc_time_base 1/100` is harmless for normal/constant-fps outputs; include it on every GIF encode.
- Source `gif_variable_delays.gif` → `gif_variable_delays_text.gif` (drawtext + `stats_mode=diff` + `diff_mode=rectangle`, `-enc_time_base 1/100`): 3 frames, delays 100/450/250 ms, loop=0, 155,327 B. Without the option: 150/450/300 ms (same size). Palette route also cut size vs plain re-encode: 155 KB (diff) / 165 KB (full) vs 268 KB plain (GIF source here is 77 KB).
- For the app's main pipeline (constant-fps recording → GIF), timing is exact: 20 fps → 50 ms; frames/duration preserved (see §5.2).

Note: `-filter_complex_script` is gone; the `-/filter_complex <file>` form reads the graph from a UTF-8 file, but the escaping rules are identical, so it buys nothing unless the graph gets huge. I recommend passing the graph as one argv element (or `-/filter_complex` if you prefer a file).

---

## 5. Recording with gdigrab

### 5.1 Capture command (tested, primary and second monitor)

```
FF      = C:\deepseek-harness\Screeny\ffmpeg.exe
REC_MKV = C:\deepseek-harness\Screeny\research\samples\rec_primary_640x360_20fps.mkv

args = [
  "-y", "-hide_banner", "-loglevel", "error", "-nostats",
  "-f", "gdigrab",
  "-framerate", "20",
  "-draw_mouse", "0",
  "-offset_x", "0", "-offset_y", "0",
  "-video_size", "640x360",
  "-i", "desktop",
  "-c:v", "libx264", "-preset", "ultrafast", "-crf", "12", "-pix_fmt", "yuv420p",
  "-progress", "pipe:1",
  REC_MKV
]
```
- All gdigrab options (`-framerate`, `-draw_mouse`, `-offset_x`, `-offset_y`, `-video_size`) go **before** `-i desktop`.
- **No `-nostdin`** — you need stdin to stop it.
- **Stop:** write the two bytes `q\n` (ASCII) to the process's stdin pipe, flush, close stdin, wait. FFmpeg prints `[q] command received. Exiting.`, finalizes the MKV, exit code 0. Measured stop latency: `time.sleep(5.0)` → 107 frames / 5.35 s media, wall 5.44 s (startup + stop lag ≈ 0.35 s). If you need exact duration, stop earlier or trim with `-t` when converting (see §8.5).
- If you pass `-nostdin`, `q` is ignored (don't); a forced kill leaves a possibly unfinalized MKV. MKV is more crash-tolerant than MP4; keep MKV as intermediate.
- `-t <seconds>` before `-i` also works for fixed-duration capture if you don't want interactive stop.
- `-progress pipe:1` is optional and works during capture (see §10).

**Offset semantics:** `-offset_x/-offset_y` are in **virtual-desktop pixels**, origin at the top-left of the primary monitor. On this machine:
- `(0,0) 640x360` → primary monitor browser content (verified frame: `rec_primary_frame.png`, YouTube page).
- `(1920,0) 640x360` → content of the **second monitor** (verified frame: game screen); 3 s capture: 66 frames / 3.30 s, 1,366,596 B, CPU 0.5 s.
- Negative offsets (monitor left/above primary) were not testable here; expect virtual-desktop coordinates (may be negative) — verify on target hardware. If the user's monitors have different DPI scaling, gdigrab uses physical pixels; the app must convert WPF DIPs to physical pixels (not tested at non-100 % scaling).
- Default `-draw_mouse` is 1. Tested with cursor parked at (300,600) over browser chrome: `draw_mouse=1` showed the arrow + blue spinner; `draw_mouse=0` did not (frames differ around cursor). With cursor over a playing YouTube video at (320,180), neither capture showed the pointer — the page/mouse idle-hide likely removed it, so `draw_mouse=1` cannot guarantee a pointer everywhere. Recommend explicit `-draw_mouse 0` for clean GIFs, or expose a toggle.

### 5.2 Validity, timing, observed numbers

- `rec_primary_640x360_20fps.mkv`: `ffmpeg -i` → `Duration: 00:00:05.35`, `h264 (Constrained Baseline), yuv420p, 640x360, 20 fps, 20 tbr`; full decode (`-f null -`) exit 0; 68,097 B. Valid, finalized.
- Media duration = frames / fps; stopping with `q` can add ~0.2–0.4 s of frames after the last sleep boundary (107 frames for a 5.0 s sleep). Plan for trimming if exact length matters.
- CPU measured via `GetProcessTimes` (kernel+user) on the ffmpeg child:
  - 640×360 @20, 5 s: CPU 0.69 s / wall 5.44 s ≈ **0.13 core**; `speed=1.05x`.
  - 1920×1080 @30, 5 s: CPU 4.34 s / wall 5.16 s ≈ **0.84 core**; 151 frames, 5.03 s media, 7.57 MB; `speed=0.992x` (just keeps up). 1080p@20 would be comfortably real-time.
  - 10 s captures: 640×360 browser 101,927 B; 640×360 game region 483,685 B; 1920×1080 game 45,039,967 B (full-motion content; ~36 Mbps). Content dominates size.
- Intermediate codec comparison (3 s, 640×360@20, static browser region): `ultrafast crf12` 58,427 B / CPU 0.52 s; `superfast crf12` 37,658 B / 0.42 s; `veryfast crf12` 20,771 B / 0.36 s; `ultrafast crf18` 39,703 B / 0.50 s; `ultrafast crf12 yuv444p` 83,884 B / 0.42 s. **Keep `-preset ultrafast -crf 12 -pix_fmt yuv420p`**: lowest encode cost, visually clean, small intermediate, no compatibility issues. `yuv420p` loses a little chroma but is fine for GIF.
- No audio is captured (video only). GIF has no audio, so irrelevant for this pipeline.

---

## 6. MKV → GIF

### 6.1 Canonical command (tested)

```
REC_MKV = C:\deepseek-harness\Screeny\research\samples\rec_primary_640x360_20fps.mkv
OUT     = <out.gif>

FG = "[0:v]fps=20,scale=640:360:flags=lanczos,"
     "drawtext=fontfile=C\\:/Windows/Fonts/segoeuib.ttf:textfile=C\\:/.../text_medium.txt:"
     "fontcolor=white:fontsize=38:borderw=3:bordercolor=black:shadowx=2:shadowy=2:shadowcolor=black@0.7:"
     "line_spacing=10:x=(w-text_w)/2:y=(h-text_h)/2,"
     "split[a][b];[a]palettegen=stats_mode=diff:reserve_transparent=1:max_colors=256[p];"
     "[b][p]paletteuse=alpha_threshold=128:diff_mode=rectangle"

args = [
  "-y", "-hide_banner", "-nostdin", "-loglevel", "error",
  "-i", REC_MKV,
  "-filter_complex", FG,
  "-enc_time_base", "1/100",
  "-loop", "0",
  "-progress", "pipe:1", "-nostats",
  OUT
]
```
- Omit `drawtext=...` when no text. Omit `fps=20` if the recording is already 20 fps and you want no conversion (identical output; tested). `fps=15`/`fps=10`/`fps=25`/`fps=12` all work. `scale` before `drawtext` (text sized in output pixels). For no scaling, drop `scale=...`. `stats_mode=diff` for video; `full` if you prefer (slightly different sizes).
- `-enc_time_base 1/100` is safe; needed for GIF-input re-encodes (variable delays) and harmless for MKV sources.
- When the GIF input is a *video* with a different fps, `fps=N` sets the output cadence; don't use `-r` (same effect, less explicit).

### 6.2 Timing results (5.35 s, 20 fps source → GIF)

| Filter fps | Frames | Delays | Total | Size |
|---|---|---|---|---|
| none (source 20 fps) | 107 | 50 ms | 5350 ms | 104,550 B |
| `fps=20` | 107 | 50 ms | 5350 ms | 104,550 B |
| `fps=25` | 134 | 40 ms | 5360 ms | 105,225 B |
| `fps=15` | 80 | 60/70 ms alternating | 5340 ms | 86,522 B |
| `fps=12` | 64 | 80/90 ms alternating | 5330 ms | 81,426 B |
| `fps=10` | 54 | 100 ms | 5400 ms | 78,509 B |
| `fps=20`, no `-enc_time_base` | 107 | 50 ms | 5350 ms | 104,550 B (same) |

So GIF timing preserves overall duration very well. Framerates whose frame time is not a whole number of centiseconds (15, 12) alternate 60/70 or 80/90 ms; **prefer 20, 25, 10, 50 fps** when exact per-frame delays matter. 20 fps = 50 ms is ideal for 10 s screen recordings (200 frames).

### 6.3 10 s GIF size matrix (source: 640×360 @20 fps, 10.3 s; primary = static browser, game = dynamic second monitor)

Default filter = `stats_mode=diff`, `diff_mode=rectangle`, dither default `sierra2_4a`, `-gifflags` default, 256 colors unless stated.

| Setting | Primary | Game |
|---|---|---|
| base: 256 colors, 640×360, 20 fps | **159,452 B** | **679,806 B** |
| 128 colors | 154,211 B | 680,936 B |
| 64 colors | 157,930 B | 589,608 B |
| 32 colors | 129,389 B | 464,943 B |
| 16 colors | 177,508 B | 426,715 B |
| `stats_mode=full` | 157,599 B | 659,182 B |
| `diff_mode=none` | 153,037 B | 668,842 B |
| `dither=none` | 121,024 B | 437,601 B |
| `dither=bayer:bayer_scale=5` | 124,814 B | 449,893 B |
| `dither=floyd_steinberg` | 145,705 B | 586,772 B |
| `dither=sierra2` | 131,926 B | 515,255 B |
| `-gifflags -transdiff` | 1,595,107 B | 6,170,624 B |
| `-gifflags -offsetting` | 258,081 B | 724,830 B |
| `-gifflags -offsetting-transdiff` | 3,911,584 B | 10,004,032 B |
| `fps=15` (256 colors) | 128,629 B | 564,163 B |
| `fps=12` | 115,425 B | 496,135 B |
| `fps=10` | 108,898 B | 471,096 B |
| `scale=480:270` (256 colors) | 228,110 B | 531,785 B |
| `scale=320:180` (256 colors) | 71,267 B | 274,115 B |

Encode times (10 s, 640×360): primary base ≈ 1.0 s, game base ≈ 2.0–2.4 s, busy synth ≈ 2.9 s. 10 s 1080p GIF: 49–70 s (avoid).

Busy synthetic `testsrc2` 10 s 640×360@20 (upper bound for full-motion content): 256 colors 4,014,707 B; 128 → 3,537,246; 64 → 2,673,821; 64 @480×270/20 → 2,329,584; 64 @480×270/15 → 1,692,209; 64 @320×180/15 → 869,154; 64 @320×180/10 → 566,087; 32 @320×180/10 → 486,666.

**Takeaways / ratios**
- `-gifflags` default (`+offsetting+transdiff`) is essential: disabling `transdiff` alone multiplies size 7–15×; disabling both 25×.
- Colors: 256→128 saves ~0–12 % (can be **larger**, e.g. 680,936 vs 679,806, or 154,211 vs 159,452); 128→64 saves ~13–33 %; 64→32 saves ~20 %; 32→16 saves ~8 % on game, but on dithered static content **16 colors grew** (177,508 vs 129,389) because error diffusion adds noise. Use `dither=none` if going very low in colors.
- Scale: 640×360→480×270 at 64 colors saves ~13–16 % on dynamic content (2.67→2.33 MB, 590→494 KB), but on near-static dithered UI it can **grow** (primary 256 colors: 159→228 KB). 480×270→320×180 saves 55–63 %. 0.75 linear is a weak lever; 0.5 linear is strong.
- FPS: 20→15 saves 17–27 %; 20→10 saves ~20–32 % (plus scale effects above).
- `dither=none` saves ~24–26 % on the two real captures; visually it can band gradients; it is a last-resort lever.
- `stats_mode=full` vs `diff`: within ±3 % here; `diff` is the right default for screen recordings.
- `diff_mode=rectangle` vs none: within ±4 % here; keep rectangle (it makes unchanged regions transparent; helps more when large areas are static).
- On the 640×360 game capture, 1 MB is already met by 256 colors (680 KB). For extreme content (full-screen game/video), even 16 colors at 256×144/8 fps was 1,015,403 B for 10 s → needs trimming or lower still.

### 6.4 Extreme full-motion content (1080p game capture → GIF), to show why you must downscale

Source: 1920×1080 @20 fps game, 10 s, 45 MB MKV.

| GIF setting | Size | Encode time |
|---|---|---|
| 256 colors 1920×1080 20 fps | 243,053,727 B | 48.7 s |
| 64 colors 1920×1080 20 fps | 167,899,168 B | 70.0 s |
| 256 colors 1280×720 | 119,166,860 B | 27.6 s |
| 64 colors 1280×720 | 80,133,362 B | 32.7 s |
| 64 colors 960×540 | 46,788,482 B | 18.3 s |
| 64 colors 640×360 | 22,345,379 B | 10.5 s |
| 256 colors 640×360 | 32,501,426 B | 9.6 s |
| 64 colors 640×360 15 fps | 17,098,056 B | 7.4 s |
| 64 colors 480×270 15 fps | 9,978,734 B | 4.6 s |
| 64 colors 320×180 15 fps | 4,595,049 B | 2.9 s |
| 64 colors 320×180 10 fps | 3,382,530 B | 1.9 s |
| 32 colors 320×180 10 fps | 2,593,621 B | 2.0 s |
| 32 colors 256×144 10 fps | 1,679,198 B | 1.6 s |
| 16 colors 256×144 8 fps | 1,015,403 B | 1.5 s |
| 32 colors 320×180 10 fps + `-t 4` | 888,148 B | 1.0 s |
| 32 colors 320×180 10 fps + `-t 2` | 446,892 B | 0.5 s |

**Design rule:** cap GIF output width at **640 px** (or 720 for a 2 MB limit); never feed 1080p/720p into palettegen. 1080p GIF output is both huge and slow. Even at 640×360, full-motion game content is ~22–32 MB at 256 colors — the size limiter must be able to go to 320×180/10 fps/32–16 colors, and trimming may be the only way to reach 1 MB for such content. Typical desktop/UI/browser content is 0.1–1 MB at 640×360/256 colors, so a 1 MB default is very reasonable.

---

## 7. `-fs` and trimming (for the size limiter)

### 7.1 `-fs` on GIF output — do not use

10 s game GIF (full = 679,806 B, 206 frames, 10,300 ms), `-fs` as an output option with the normal palette pipeline:

| `-fs` limit | Output | Frames / duration | Over limit |
|---|---|---|---|
| 300,000 | 544,152 B | 89 / 4,450 ms | **+244,152 B (+81 %)** |
| 400,000 | 544,152 B | 89 / 4,450 ms | +144,152 B |
| 500,000 | 544,152 B | 89 / 4,450 ms | +44,152 B (+8.8 %) |
| 600,000 | 679,806 B | 206 / 10,300 ms | +79,806 B (limit ignored) |
| 700,000 | 679,806 B | 206 / 10,300 ms | under |
| 1,000,000 / 2,000,000 / 5,000,000 | 679,806 B | 206 / 10,300 ms | under / no effect |

Observations: results are **not monotonic** (300 K, 400 K, 500 K all give the same 544,152 B; 600 K gives the whole file); it can overshoot by up to +81 %; it cuts the animation short at an arbitrary frame (4.45 s of 10.3 s). Outputs were valid GIFs (`decode-all` rc 0, loop=0), but this is not a usable size guarantee. `-fs 500000` on a 6 s MKV capture was under the limit anyway (404,167 B), so that test is inconclusive for MKV — don't rely on `-fs` there either.

### 7.2 Trimming with `-t` on GIF input — works

Source `gif_game_10s_c256.gif` (206 frames, 10.3 s, 679,806 B):

| Command | Result |
|---|---|
| `-i in.gif -t 5 -c copy -loop 0 out.gif` | ✅ 100 frames, 5000 ms, 579,063 B, loop=0, valid |
| `-t 5 -i in.gif -c copy -loop 0 out.gif` | ✅ identical (100 frames / 5000 ms) |
| `-i in.gif -t 3 -c copy …` | ✅ 60 frames, 3000 ms, 480,954 B |
| `-i in.gif -t 3 -filter_complex …palette… -enc_time_base 1/100` | ✅ 60 frames, 3000 ms, 480,954 B |
| `-t 3 -i in.gif -filter_complex …` (t before `-i`) | ✅ 60 frames, 3000 ms |
| `-ss 2 -t 3 -c copy …` | ❌ **`-ss` silently ignored** with stream copy → 100 frames / 5000 ms (and `-t` effectively became 5 s) |
| `-ss 2 -t 3 -i in.gif -filter_complex …palette…` (re-encode) | ✅ 60 frames, 3000 ms; starts at t≈2 s (first-frame hash differs from frame 0) |

So: **trim from the start with `-t`** (works in copy mode and re-encode; `-t` before or after `-i` both work for copy). Do **not** use `-ss` with `-c copy` on GIF; if you need mid-stream trimming, re-encode with `-ss` before `-i`. Our size-limit fallback only needs `-t`.

Trimming a recording (MKV) with `-t` before `-i` also works: adaptive fallback `-t 2.06 -i rec.mkv …` → 2100 ms, 42,655 B.

---

## 8. Adaptive max-size strategy (recommended)

There is no single FFmpeg option that guarantees a GIF size. Encode, `stat`, and re-encode; use a fixed ladder and a trim fallback.

### 8.1 Recommended ladder (all tested on 10.3 s 640×360 game recording)

```
rung  colors  scale (WxH)   fps   measured game size   time
0     256     native        20    679,806 B            2.0 s
1     128     native        20    680,936 B            1.9 s
2      64     native        20    589,608 B            2.0 s
3     128     480x270       20    514,444 B            1.5 s
4      64     480x270       20    493,912 B            1.7 s
5      64     480x270       15    366,911 B            1.5 s
6      64     320x180       15    220,111 B            0.7 s
7      64     320x180       10    182,939 B            0.5 s
8      32     320x180       10    138,882 B            0.5 s
9      16     256x144       10     84,891 B            0.3 s
```
(Scale columns mean `scale=<w>:<h>:flags=lanczos`; use `fps=<f>` only when changing fps. Keep the layout's aspect ratio; `scale=480:-2` also works, e.g. 480×270 for 16:9.)

Fallback: at rung 9, add `-t <seconds>` and re-encode until under the limit.

### 8.2 Tested adaptive results (game 10 s, target from the game MKV)

| Target | First rung that fit | Size | Duration | Attempts | Total encode time |
|---|---|---|---|---|---|
| 1,000,000 | rung 0 (256/native/20) | 679,806 | 10.3 s | 1 | 2.2 s |
| 500,000 | rung 4 (64/480×270/20) | 493,912 | 10.3 s | 5 | 9.6 s |
| 300,000 | rung 6 (64/320×180/15) | 220,111 | 10.3 s | 7 | 11.6 s |
| 150,000 | rung 8 (32/320×180/10) | 138,882 | 10.3 s | 9 | 12.6 s |
| 60,000 | rung 9 + `-t 2.06` | 42,655 | 2.1 s | 18 | 15.0 s |
| 30,000 | rung 9 + `-t 1.03` | 23,015 | 1.1 s | 20 | 15.4 s |

(That run used the full 10-rung ladder. For 60 KB/30 KB, trimming only started at 2.06 s / 1.03 s; 18–20 attempts and 15 s are acceptable only as a rare fallback.)

### 8.3 Recommended algorithm (clean, with prediction to cut attempts)

```
limit = user limit (default 1,000,000 bytes; minimum sensible 1 MB)
base = encode(colors=256, scale=to_gif_size(region, maxW=640), fps=target, stats=diff)
if size(base) <= limit: done
r = limit / size(base)

# optional prediction: skip rungs whose expected size is clearly still > limit
rungs = [
  (64, 1.00, target_fps),      # ~0.70-1.0 x base (can be equal; rarely useful to try 128)
  (64, 0.75, target_fps),      # ~0.55-0.75 x
  (64, 0.75, min(fps,15)),     # ~0.42-0.65 x
  (64, 0.50, min(fps,15)),     # ~0.20-0.40 x
  (32, 0.50, min(fps,10)),     # ~0.12-0.30 x
  (16, 0.40, 8),               # ~0.03-0.12 x (256x144)
]
# expected ratios (conservative lower bounds): 0.85, 0.65, 0.50, 0.30, 0.20, 0.08
# start at the first rung whose expected ratio <= r * 0.95; if r < 0.08 go straight to last rung.
for each rung chosen or subsequent:
    encode; stat
    if size <= limit: done
    update r = limit/size; optionally jump ahead if r is far below the next rung's expected ratio
# at the last rung, still over:
cur = last encoded; t = cur.duration
for attempt in 1..4:
    t = t * (limit / size(cur)) * 0.92        # proportional trim, with 8% safety
    t = max(t, 1.0)                            # or 0.5 s floor
    cur = encode(last_rung, -t t)
    if size(cur) <= limit: done
    if t <= 1.0 and size(cur) > limit: fail / accept smallest
```
Notes:
- Use **actual sizes** for the trim factor; content is non-uniform (game clip: `-t 4.12` → 72 KB, `-t 3.09` → 68.6 KB, `-t 2.06` → 42.6 KB; a 0.9→0.8 step did almost nothing). The proportional jump above is much faster than 0.9/0.8/… steps; verify by stat each time.
- For the 60 KB test with proportional trim: from 84,891 B / 10.3 s, `t = 10.3 × 60,000/84,891 × 0.92 ≈ 6.7 s` → likely still over (game is busier at the end), next iteration `t *= (limit/size)*0.92`, converges in 2–3 attempts instead of 8.
- `-fs` is not part of this algorithm.
- Always `stat` the final file and only report success if `size <= limit`.
- For 1 MB default and 640×360 output: rung 0 is under 1 MB for real screen content (160 KB static, 680 KB dynamic game); busy synthetic 4 MB needs rungs 5–9; full-motion 1080p game needs rung 9 + trim. So 1 MB is a reasonable default; don't promise 1 MB at native 1080p — downscale first.
- If the user's region is large (e.g. 1920×1080), compute GIF dimensions as `targetW = min(regionW, 640)` and `targetH = round(regionH * targetW / regionW / 2) * 2` (or `scale=640:-2`). Apply this in the base encode too; it prevents the 24–243 MB / 50–70 s cases.

### 8.4 GIF→GIF re-encode caution

If the size limiter is applied to an **existing GIF** (e.g. user adds text to an imported GIF, then re-encodes for size), palette re-generation can amplify dither noise: re-encoding `gif_game_10s_c256.gif` gave c256 679,806 B, c128 **728,809 B**, c64 **701,113 B** (bigger than 256). The ladder still works but sizes are less predictable; keep `stats_mode=diff`, consider `dither=none` or fewer colors, and expect rungs 1–3 to be no better than the source. Better: keep the MKV/original as source and do text+scale+palette in one pass, as in §6.1.

---

## 9. Detection without ffprobe

### 9.1 ffmpeg `-i` probe (stderr)

`ffmpeg -hide_banner -nostdin -i <file>` prints input info to stderr and exits (no output). Regexes that worked:

- dimensions: first `Stream #0:0: Video: ... , (\d+)x(\d+)` — **caveat ICO**: ffmpeg lists ICO's smallest stream as `#0:0` (16×9) and default mapping picks the largest (256×144); don't use the first stream's dims for ICO. Decoding first frame to PNG is safer for all formats.
- duration: `Duration: (\d+):(\d+):(\d+\.\d+)`; images show `Duration: N/A` (PNG/WebP/ICO/AVIF) or `00:00:00.04` (JPEG); GIF/MKV show real durations.
- fps: `..., (\d+) fps,` in the stream line; MKV shows `20 fps, 20 tbr`.
- For GIF: `Duration: 00:00:02.00, ... Stream #0:0: Video: gif, bgra, 640x360, 1 fps, 100 tbr`.
- For MKV: `Duration: 00:00:05.35, ... Stream #0:0: Video: h264 (Constrained Baseline), yuv420p(tv, progressive), 640x360, 20 fps, 20 tbr`.

Examples (actual): `testcard.png` → `Duration: N/A` + `640x360`; `testcard.jpg` → `00:00:00.04`; `gif_text_short.gif` → `00:00:02.00`; `rec_primary_640x360_20fps.mkv` → `00:00:05.35`.

### 9.2 Raw headers (no ffmpeg, no WPF) — verified

- **PNG:** bytes 16..24 big-endian `width, height` (after 8-byte signature + 4 len + `IHDR` + 4 len). `testcard.png` → (640, 360). Also checks `\x89PNG\r\n\x1a\n` signature.
- **JPEG:** scan markers for SOF0/SOF1/SOF2/SOF3 (`FF C0`..`FF C3`): height = BE16 at +5, width = BE16 at +7. `testcard.jpg` → h=360, w=640.
- **GIF:** logical screen `width = LE16 at 6`, `height = LE16 at 8`; frames by scanning image descriptors `0x2C`; delays from Graphic Control Extension: after `21 F9 04`, byte +1 = packed (bit0 transparency flag, bits2–4 disposal), delay = LE16 at +2, transparent index = +4; loop count = LE16 at `NETSCAPE2.0` start + 13; loop extension present if `NETSCAPE2.0` is found.
- **WebP/AVIF/JXL/etc.:** don't bother writing parsers; let ffmpeg decode → PNG and read PNG dims (or WPF for WebP on machines where it works).

### 9.3 GIF frame count / duration / loop

- **Pillow (research only):** `n_frames`, per-frame `info["duration"]` (ms), `info["loop"]`, `info["transparency"]`. Matches our raw parser and WPF.
- **WPF `GifBitmapDecoder`** (tested via Windows PowerShell 5.1; usable in the app):
  - `GifBitmapDecoder.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)`
  - `Frames.Count` → frame count. `Frames[i].PixelWidth/PixelHeight` → **frame rectangle**, not necessarily the canvas (see below).
  - `Frames[i].Metadata.GetQuery("/grctlext/Delay")` → `UInt16`, **centiseconds** per frame (verified: 1000 ms → 100; 50 ms → 5; 40 ms → 4; variable 100/450/250 ms → 10/45/25). Sum × 10 ms = duration (206 × 5 cs = 10.3 s; 2 × 100 = 2.0 s).
  - Loop: `/appext/Application` and `/appext/Data` returned **null** on this machine/version — loop extension is not exposed via metadata. If you need loop, parse `NETSCAPE2.0` from the file bytes (offset +13 for uint16; 0 = infinite) or just assume loop forever for app-generated GIFs.
  - **Frame crop pitfall:** alpha GIF with logical canvas 320×200 and `-gifflags +offsetting`: frame 0 rect is `[10,10,301,181]`; `Frames[0].PixelWidth/Height` = **301×181**. Opaque static GIFs have full-canvas frame 0 (640×360) and frame 1 = 1×1 at (639,359). If the app previews a GIF in WPF, render the first frame through ffmpeg (canvas size) rather than using `Frames[0]` directly; if you animate, honor offsets/disposal.
- **ffmpeg:** `-i` duration + stream; `-frames:v 1` first frame at canvas size. For frame counting without ffprobe: WPF `Frames.Count` or raw GIF scan.

---

## 10. `-progress pipe:1 -nostats`

Works for both recording and GIF encode. Put `-progress pipe:1 -nostats` as global/output options; progress goes to **stdout** as `key=value` lines, stderr stays clean with `-loglevel error` (measured: stderr empty on success). Do **not** combine with `-stats` (keeps stderr spinner) unless you want it.

Recording example (2.6 s gdigrab, 640×360@20, MKV; 56 frames, 2.80 s, 1.5 MB video content), first/last lines (12-line blocks):

```
frame=3
fps=0.00
stream_0_0_q=13.0
bitrate=  31.4kbits/s
total_size=588
out_time_us=150000
out_time_ms=150000
out_time=00:00:00.150000
dup_frames=0
drop_frames=0
speed= 0.3x
progress=continue
...
frame=56
fps=21.91
stream_0_0_q=-1.0
bitrate=4444.4kbits/s
total_size=1555524
out_time_us=2800000
out_time_ms=2800000
out_time=00:00:02.800000
dup_frames=0
drop_frames=0
speed= 1.1x
progress=end
```

GIF encode example (10 s game → 679,806 B): 60 stdout lines; first block `frame=7`, `out_time_ms=350000`, `total_size=81930`, `speed=0.699x`, `progress=continue`; last block `frame=206`, `out_time_ms=10300000`, `total_size=679806`, `speed= 4.8x`, `progress=end`; stderr empty; rc 0.

Parsing notes: blocks are separated by `progress=continue|end`; `frame`, `out_time_ms`/`out_time_us`, `total_size`, `speed`, `fps` are the useful fields. Cadence is not a fixed timer (roughly sub-second to ~2 s; depends on encode speed / packet writes); use it for UI progress, not for exact duration. On stop (`q`), the last block ends `progress=end` (recording still showed 56 frames / 2.80 s). `speed` can be <1 at startup or >1 for fast GIF encodes.

---

## 11. Pitfalls checklist

1. **`-loop` is overloaded:** before `-i` = image2 input loop (image2 default 0 = play once); after `-i`/filters = GIF muxer loop count (default 0 = infinite). `-loop 0` before `-i` silently gives a 1-frame output.
2. **`-loop 1` + palettegen + `-frames:v 2` without `-t` hangs forever.** Use the `loop` filter (single image input) or add `-t 2` before `-i`.
3. Single image input without loop gives **1 frame** even with `-frames:v 2`.
4. `-filter_complex_script` **removed** in 9.1; use `-/filter_complex <file>` or pass the graph as one argv element.
5. Windows path in filtergraph: `C\\:/...` (two backslashes), not `C:/` or `C\:/`, unless single-quoted `'C\:/...'`. Quoting `'C:/...'` is not enough.
6. `textfile`: LF only. CRLF → extra blank line. BOM is tolerated. No auto-wrap/shrink; overflow is clipped.
7. `text_w`/`text_h` exclude border/shadow; use margin ≥ 20 + borderw + shadow for right/bottom.
8. Variable-delay GIF → GIF encode can change delays; add `-enc_time_base 1/100` (verified fix). Don't add `-r`/`fps` if you don't want CFR.
9. GIF input + `-ss` with `-c copy`: seek ignored. Use `-t` from start, or re-encode for `-ss`.
10. `-fs` is unreliable for GIF (ignored or overshoots; truncates animation). Use the ladder + stat.
11. `-gifflags` default (`+offsetting+transdiff`) must be kept; disabling transdiff blows size up 7–15×.
12. Don't disable `-draw_mouse` by accident: default is 1; explicit `0` for clean capture. Cursor may be hidden by the captured UI even with `1`.
13. Don't pass `-nostdin` while recording if you stop with `q`. Don't pass `q` on stdin to non-recording encodes either (harmless with `-nostdin`; omit stdin or add `-nostdin`).
14. Stop latency: 5.0 s sleep → 5.35 s media; trim with `-t` if exact duration matters.
15. High-resolution GIF output is huge and slow: downscale before palettegen (640 px wide max recommended). 1080p GIF = 168–243 MB, 49–70 s.
16. Re-encoding GIF→GIF amplifies dither noise; 128 colors can be larger than 256. Prefer single-pass from the source.
17. WPF: `GifBitmapDecoder.Frames[0]` is a frame rect (alpha GIF cropped); loop metadata not exposed; WPF WebP works on this box but not guaranteed; AVIF/TGA/QOI/JXL/our-ICO fail → ffmpeg fallback.
18. `-i` on ICO: stream 0 is the smallest; default mapping selects the largest. Don't regex stream 0 for dimensions.
19. FFmpeg exit code 0 does not mean the size target was met; stat the output. Invalid filtergraph → -22 / 4294967274.
20. Windows `%` in drawtext text is expanded (e.g. `%{...}`); avoid `%` in user text or escape; our samples had none.

---

## 12. Samples and scripts

`research/samples/` (representative artifacts; all produced by the scripts below):

- Images: `testcard.{png,jpg,webp,avif,bmp,tif,ico,tga,ppm,jxl,exr,qoi,hdr,pcx,sgi}`, `testcard_avif_ffmpeg.avif`, `testcard_extra_jp2.jp2`, `testcard_extra_j2k.j2k`, `alpha.png`, `alpha.webp`, `small.png`, `anim.webp`, `anim.png`; texts `text_{short,medium,long,latin}.txt`.
- Static/image GIFs: `gif_image_text_2frame.gif` (JPG + Cyrillic text + loop filter + palette; 2×1000 ms), its frame `gif_image_text_2frame_frame0.png`; `gif_image_text_short_2frame.gif`; `gif_text_{short,medium,long}.gif` + `_frame0.png`; `gif_text_anchors_contact.png` (3×3 anchors); `text_quirks_contact.png` (BOM / CRLF / blank / Cyrillic / space path); `gif_alpha_2frame.gif`, `gif_alpha_frame0_on_checker.png`, `gif_alpha_text_2frame_on_checker.png`.
- Animation: `gif_variable_delays.gif` (3 frames 100/450/250 ms), `gif_variable_delays_text.gif` (drawtext + palette, `-enc_time_base 1/100`, timing preserved).
- Recording: `rec_primary_640x360_20fps.mkv`, `rec_primary_frame.png`, `gif_from_recording_frame1.png`.
- Size/quality: `gif_game_10s_{c256,c128,c64,c32}.gif` (10 s 640×360 20 fps dynamic second-monitor capture), `gif_game_10s_trimmed_3s.gif`, `gif_busy_testsrc2_10s_320x180_15fps_c64.gif` (busy synthetic upper bound).

Scripts in `research/` (run from repo root; they use `..\ffmpeg.exe` and write under `research/tmp/`):
1. `make_samples.py` — creates test images/texts with Pillow.
2. `test_images.py` — generates exotic formats with ffmpeg and decodes every image to PNG; probes.
3. `test_gif_static.py` — all static-GIF variants V1–V12 + inspection.
4. `test_text_escape.py` — Windows-path escaping matrix for `-filter_complex` / `-/filter_complex`.
5. `test_text.py` — 9 anchors, 3 text lengths, timing preservation, font metrics.
6. `test_recording.py` — gdigrab primary/second monitor, mouse, CPU, codec comparison (needs interactive desktop).
7. `test_gif_video.py` — MKV→GIF fps/timing (expects `research/tmp/rec/rec_second_1920.mkv` from step 6).
8. `test_size.py` — 10 s captures, 64/128/256-color matrix, `-fs`, trim, adaptive ladder, `-progress`.

(The ad-hoc probes that produced the 1080p/extreme tables and WPF results were run from `research/tmp/` and are summarized above; that scratch directory was deleted to keep the workspace clean.)

---

## 13. Compact summary

- **Preview:** ffmpeg → one PNG (stdout `image2pipe` or temp file), RGBA; works for PNG/JPG/WebP/AVIF/GIF/BMP/TIFF/ICO/TGA/PPM/QOI/JXL/EXR/HDR/PCX/SGI/JP2/J2K. Not SVG/HEIC. WPF alone covers PNG/JPG/BMP/TIFF/GIF (+WebP on this box), not AVIF/TGA/QOI/JXL.
- **Static GIF:** single image + `loop=loop=1:size=1:start=0[,scale][,drawtext]` + `palettegen=stats_mode=full:reserve_transparent=1` + `paletteuse=alpha_threshold=128` + `-frames:v 2 -enc_time_base 1/100 -loop 0`; `-framerate 1` ⇒ 2 × 1000 ms. Second frame is a 1×1 transparent diff (≈50 B). `-loop 1`+palettegen+`-frames:v` without `-t` hangs.
- **Recording:** `-f gdigrab -framerate 20 -draw_mouse 0 -offset_x X -offset_y Y -video_size WxH -i desktop -c:v libx264 -preset ultrafast -crf 12 -pix_fmt yuv420p rec.mkv`; stop with `q\n` on stdin (no `-nostdin`); offsets are virtual-desktop px (second monitor at x=1920 here); MKV valid; 640×360@20 ≈ 0.13 core, 1080p@30 ≈ 0.84 core; 5 s sleep gives ~5.35 s media.
- **MKV→GIF:** `[0:v]fps=20,scale=640:360:flags=lanczos[,drawtext=...],split[a][b];[a]palettegen=stats_mode=diff:reserve_transparent=1:max_colors=256[p];[b][p]paletteuse=alpha_threshold=128:diff_mode=rectangle` + `-enc_time_base 1/100 -loop 0`. 20 fps = 50 ms frames; 15 fps = 60/70 ms; 10 fps = 100 ms. 10 s 640×360: 159 KB (static browser) / 680 KB (game) / 4.0 MB (busy testsrc2) at 256 colors.
- **Text:** `drawtext=fontfile=C\\:/Windows/Fonts/segoeuib.ttf:textfile=C\\:/.../x.txt:fontcolor=white:fontsize=38:borderw=3:bordercolor=black:shadowx=2:shadowy=2:shadowcolor=black@0.7:line_spacing=10:x=...:y=...`; LF-only UTF-8; `C\\:/` two backslashes; `-filter_complex_script` gone → `-/filter_complex`; line advance ≈ 1.34×fs+line_spacing; text_w/h exclude border/shadow; margin 24–28; no auto-fit.
- **Size:** don't use `-fs`; ladder (256→64→64+480p→15fps→320p→10fps→32/16 colors) + `-t` trim; 1 MB default is under rung 0 for normal 640×360 screen content; extreme content needs rung 9 + trim; stat always; scale GIFs to ≤640 px.
- **Detection:** WPF `GifBitmapDecoder` (count + `/grctlext/Delay` cs; loop not exposed; `Frames[0]` = frame rect not canvas); ffmpeg `-i` regex for dims/duration (ICO caveat); raw PNG/JPEG/GIF header parsing verified.
- **Progress:** `-progress pipe:1 -nostats` → stdout key=value blocks (`frame`, `out_time_ms`, `total_size`, `speed`, `progress=continue|end`), stderr clean with `-loglevel error`; works for recording and GIF encoding.

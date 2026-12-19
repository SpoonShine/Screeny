from pathlib import Path
import subprocess
from PIL import Image
import numpy as np
root = Path(r'C:\deepseek-harness\Screeny')
ff = str(root/'ffmpeg.exe')
tmp = root/'research'/'lead-tests'
tmp.mkdir(exist_ok=True)
tf = tmp/'measure.txt'; tf.write_text('Wg\nWg\nWg', encoding='utf-8', newline='\n')
def esc(p): return str(p).replace('\\','/').replace(':','\\:')
for fs in (24, 38, 46):
  for ls in (0,8,10,16):
    out = tmp/f'm_{fs}_{ls}.png'
    graph = f"drawtext=fontfile='{esc(Path(r'C:\Windows\Fonts\segoeuib.ttf'))}':textfile='{esc(tf)}':expansion=none:fontcolor=white:fontsize={fs}:line_spacing={ls}:borderw=0:shadowx=0:shadowy=0:x=100:y=100"
    r = subprocess.run([ff,'-y','-hide_banner','-loglevel','error','-f','lavfi','-i','color=c=black:s=1200x500:r=1:d=1','-vf',graph,'-frames:v','1',str(out)], capture_output=True, text=True)
    if r.returncode != 0:
      print(fs, ls, 'ERR', r.stderr[-100:]); continue
    a = np.asarray(Image.open(out).convert('L'))
    ys, xs = np.where(a > 40)
    rows = sorted(set(ys.tolist()))
    bands=[]; start=prev=rows[0]
    for y in rows[1:]:
      if y-prev>1: bands.append((start,prev)); start=y
      prev=y
    bands.append((start,prev))
    print(f'fs={fs} ls={ls}: text {xs.max()-xs.min()+1}x{ys.max()-ys.min()+1}, bands={[(b[0]-100,b[1]-100) for b in bands]}')

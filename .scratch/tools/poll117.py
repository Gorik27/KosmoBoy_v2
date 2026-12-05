import subprocess, time, hashlib
from PIL import Image

ROOT = r'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
OUT = ROOT + r'\.scratch\kosmo-boy\issues\frames\117'
TMP = OUT + r'\poll.png'
CROP = (975, 588, 1250, 606)

def snap():
    subprocess.run(['powershell', '-NoProfile', '-ExecutionPolicy', 'Bypass',
                    '-File', ROOT + r'\.scratch\tools\live117_snap.ps1', 'poll.png'],
                   capture_output=True)

def sig():
    return hashlib.sha256(Image.open(TMP).crop(CROP).tobytes()).hexdigest()[:8]

base = None
for i in range(30):
    snap()
    s = sig()
    if base is None:
        base = s
        print('base', s, flush=True)
    else:
        print(i, s, flush=True)
        if s != base:
            print('CHANGED', flush=True)
            break
    time.sleep(2)

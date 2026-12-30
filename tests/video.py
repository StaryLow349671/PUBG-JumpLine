"""Stream two zoom sequences from the supplied clip to our local WPF checks, without saving frames."""
from pathlib import Path
import struct
import subprocess
import sys

import av

test = Path(__file__).resolve().parents[1] / "local" / "build" / "Checks.exe"
lobby = "--lobby" in sys.argv
with av.open(sys.argv[1]) as video, subprocess.Popen([str(test), "--lobby-video" if lobby else "--video"], stdin=subprocess.PIPE) as proc:
    stream = video.streams.video[0]
    side = min(stream.width, stream.height)
    left, top = (stream.width - side) // 2, (stream.height - side) // 2
    proc.stdin.write(struct.pack("<i", side))
    next_t = 0.0
    for frame in video.decode(stream):
        t = frame.time
        if (not lobby and not (6.8 <= t <= 14.75 or 18 <= t <= 22.86)) or t < next_t:
            continue
        next_t = t + (0.22 if lobby else 0.08)
        square = frame.to_ndarray(format="bgra")[top:top+side, left:left+side]
        proc.stdin.write(struct.pack("<d", t))
        proc.stdin.write(square.tobytes())
    proc.stdin.write(struct.pack("<d", -1))
    proc.stdin.close()
    sys.exit(proc.wait())

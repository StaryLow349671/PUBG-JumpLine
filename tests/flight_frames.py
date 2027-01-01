"""Extract only the map regions needed by the optional local flight replay."""
from pathlib import Path
import sys
import av

root = Path(sys.argv[1])
videos = Path(sys.argv[2])
for name, windows in {
    '62332': [('big', 0, 5.5), ('big', 8.25, 9.5), ('mini', 10.5, 20.5)],
    '61758': [('mini', 16.875, 23.125)],
    '61758-alt': [('mini', 17.0, 23.25)],
    '6624': [('big', 5.25, 8), ('mini', 8.625, 10.625)],
}.items():
    folder = root / name
    folder.mkdir(parents=True, exist_ok=True)
    with av.open(str(videos / ('QQ20261231-' + name.split('-')[0] + '-HD.mp4'))) as video:
        stream = video.streams.video[0]
        stream.thread_type = 'AUTO'
        w, h = stream.width, stream.height
        for kind, start, end in windows:
            size = int(h * .48)
            rect = ((w-h)//2, 0, (w+h)//2, h) if kind == 'big' else (w-size, h-size, w, h)
            video.seek(round(start * 1e6))
            t = start
            for frame in video.decode(video=0):
                if frame.time < t:
                    continue
                dest = folder / ('%05d-%s.png' % (round(frame.time * 1000), kind))
                if not dest.exists():
                    frame.to_image().crop(rect).save(dest, compress_level=1)
                t += .25
                if t > end:
                    break
            if t <= end:
                raise RuntimeError('Short recording ' + name)

"""Create timestamped contact sheets locally; source frames stay in ignored work/.

python3 scripts/inspect_recordings.py ../Video_DO_NOT_COMMIT work/recordings [interval_seconds]
"""
import json
import os
import sys

import cv2
import numpy as np

source, out = sys.argv[1:3]
interval = float(sys.argv[3]) if len(sys.argv) > 3 else 20
os.makedirs(out, exist_ok=True)
index = []
for filename in sorted(os.listdir(source)):
    if not filename.lower().endswith(".mp4"):
        continue
    capture = cv2.VideoCapture(os.path.join(source, filename))
    fps = capture.get(cv2.CAP_PROP_FPS)
    duration = capture.get(cv2.CAP_PROP_FRAME_COUNT) / fps
    times = list(np.arange(0, duration, interval))
    tiles = []
    for second in times:
        capture.set(cv2.CAP_PROP_POS_MSEC, second * 1000)
        ok, frame = capture.read()
        if not ok:
            continue
        tile = cv2.resize(frame, (480, 270))
        cv2.rectangle(tile, (0, 0), (480, 26), (0, 0, 0), -1)
        cv2.putText(tile, f"{filename}  {int(second)//60}:{int(second)%60:02}", (7, 18),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.43, (255, 255, 255), 1, cv2.LINE_AA)
        tiles.append(tile)
    sheet = np.full((((len(tiles) + 3) // 4) * 270, 1920, 3), 20, dtype=np.uint8)
    for i, tile in enumerate(tiles):
        sheet[(i//4)*270:(i//4+1)*270, (i%4)*480:(i%4+1)*480] = tile
    path = os.path.join(out, os.path.splitext(filename)[0] + "_contact.jpg")
    cv2.imwrite(path, sheet)
    index.append({"file": filename, "seconds": duration, "fps": fps, "contact_sheet": path})
    capture.release()
    print(json.dumps(index[-1]))
with open(os.path.join(out, "index.json"), "w") as stream:
    json.dump(index, stream, indent=2)

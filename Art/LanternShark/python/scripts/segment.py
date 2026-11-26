"""Segment the dark shark from light sand in ROV frames; write masks + overlays."""
import sys, glob, os
import cv2, numpy as np

src, out = sys.argv[1], sys.argv[2]
THR = int(sys.argv[3]) if len(sys.argv) > 3 else 60
os.makedirs(out, exist_ok=True)
for p in sorted(glob.glob(os.path.join(src, "*.jpg"))):
    img = cv2.imread(p)
    lab = cv2.cvtColor(img, cv2.COLOR_BGR2LAB)
    L = cv2.GaussianBlur(lab[:, :, 0], (5, 5), 0)
    # local background brightness -> relative darkness map
    bg = cv2.morphologyEx(L, cv2.MORPH_CLOSE, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (151, 151)))
    bg = cv2.GaussianBlur(bg, (0, 0), 25)
    dark = bg.astype(np.int16) - L.astype(np.int16)
    m = (dark > THR).astype(np.uint8) * 255
    m[:60] = 0; m[-90:] = 0; m[:, -120:] = 0   # strip HUD overlays
    m = cv2.morphologyEx(m, cv2.MORPH_CLOSE, np.ones((7, 7), np.uint8))
    m = cv2.morphologyEx(m, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
    n, lbl, st, _ = cv2.connectedComponentsWithStats(m)
    if n < 2:
        continue
    k = 1 + np.argmax(st[1:, cv2.CC_STAT_AREA])
    mask = (lbl == k).astype(np.uint8) * 255
    # fill holes
    cnts, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)
    mask = np.zeros_like(mask); cv2.drawContours(mask, cnts, -1, 255, -1)
    name = os.path.basename(p)
    cv2.imwrite(os.path.join(out, name.replace(".jpg", ".png")), mask)
    ov = img.copy(); ov[mask > 0] = (0.5 * ov[mask > 0] + [0, 0, 127]).astype(np.uint8)
    cv2.imwrite(os.path.join(out, "ov_" + name), ov)

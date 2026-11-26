"""Measure a normalized lateral profile (top/bottom edge vs. body length) from shark masks.

Usage: measure_profile.py <mask_dir> <out_json> <debug_png> [mask names...]
"""
import sys, os, json
import cv2, numpy as np

mask_dir, out_json, dbg = sys.argv[1:4]
names = sys.argv[4:] or sorted(f for f in os.listdir(mask_dir) if f.endswith(".png"))
N = 200
xs = np.linspace(0, 1, N)
tops, bots = [], []
for n in names:
    m = cv2.imread(os.path.join(mask_dir, n), 0)
    ys, xs_ = np.nonzero(m)
    pts = np.c_[xs_, ys].astype(float)
    c = pts.mean(0)
    _, _, vt = np.linalg.svd(pts - c, full_matrices=False)
    ax = vt[0]
    if ax[0] < 0: ax = -ax                       # point roughly +x
    perp = np.array([-ax[1], ax[0]])
    if perp[1] < 0: perp = -perp                 # +perp points image-down
    u = (pts - c) @ ax; v = (pts - c) @ perp
    # the caudal fin makes the tail end look taller in profile than the head
    lo, hi = u.min(), u.max(); L = hi - lo
    t = (u - lo) / L
    th = lambda a, b: np.ptp(v[(t > a) & (t < b)]) if np.any((t > a) & (t < b)) else 0
    if th(0.05, 0.2) > th(0.8, 0.95):
        t = 1 - t
    bins = np.clip((t * (N - 1)).round().astype(int), 0, N - 1)
    top = np.full(N, np.nan); bot = np.full(N, np.nan)
    for b in range(N):
        sel = v[bins == b]
        if sel.size: top[b] = -sel.min() / L; bot[b] = -sel.max() / L   # +up
    tops.append(top); bots.append(bot)
    print(f"{n}: length {L:.0f}px")

T = np.nanmedian(tops, 0); B = np.nanmedian(bots, 0)
mid = (T + B) / 2
# re-centre so the body axis (from mid-trunk) is y=0
T -= np.nanmedian(mid[30:120]); B -= np.nanmedian(mid[30:120])
json.dump({"x": xs.tolist(), "top": T.tolist(), "bottom": B.tolist(), "frames": names}, open(out_json, "w"), indent=1)

W, H = 1600, 400
img = np.full((H, W, 3), 255, np.uint8)
to = lambda x, y: (int(40 + x * (W - 80)), int(H / 2 - y * (W - 80)))
for tp, bt in zip(tops, bots):
    for a, b in ((tp, bt),):
        for i in range(N - 1):
            for arr in (a, b):
                if not np.isnan(arr[i]) and not np.isnan(arr[i + 1]):
                    cv2.line(img, to(xs[i], arr[i] - np.nanmedian(((a + b) / 2)[30:120])), to(xs[i + 1], arr[i + 1] - np.nanmedian(((a + b) / 2)[30:120])), (200, 200, 200), 1)
for arr in (T, B):
    for i in range(N - 1):
        cv2.line(img, to(xs[i], arr[i]), to(xs[i + 1], arr[i + 1]), (0, 0, 0), 2)
for k in range(11):
    x = to(k / 10, 0)[0]; cv2.line(img, (x, H - 20), (x, H - 10), (0, 0, 255), 1)
    cv2.putText(img, f"{k*10}%", (x - 12, H - 25), cv2.FONT_HERSHEY_SIMPLEX, 0.4, (0, 0, 255), 1)
cv2.imwrite(dbg, img)

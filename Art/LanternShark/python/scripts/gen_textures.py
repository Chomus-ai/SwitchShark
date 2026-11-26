"""Paint the lantern shark texture maps (base colour, photophore emission, fins).

Body UV layout (must match build_shark.py):
  u = s      position along the body, 0 = snout, 1 = tail tip
  v = theta / 2pi, theta = ring angle measured from the ventral midline
      (0 = belly, pi/2 = right flank, pi = dorsal midline, 3pi/2 = left flank)
Fin UV layout: u = s, v = 0 at the fin root .. 1 at the fin margin.

Usage: gen_textures.py <out_dir> [seed]
"""
import sys, os
import cv2, numpy as np

out = sys.argv[1]
rng = np.random.default_rng(int(sys.argv[2]) if len(sys.argv) > 2 else 7)
os.makedirs(out, exist_ok=True)

W, H = 2048, 1024
SUPER_N = 2.15  # superellipse exponent of the body cross-section (build_shark.py)

u = (np.arange(W) + 0.5) / W
v = (np.arange(H) + 0.5) / H
S, V = np.meshgrid(u, v)                       # S: along body, V: around body
TH = 2 * np.pi * V
THs = np.minimum(TH, 2 * np.pi - TH)           # bilateral: 0 belly .. pi back


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def theta_at_height(h):
    """Ring angle on the right flank at relative height h in [-1, 1] (+1 = top)."""
    return np.arccos(-np.sign(h) * abs(h) ** (SUPER_N / 2))


def blob(s0, th0, rs, rth, soft=0.35):
    d = np.sqrt(((S - s0) / rs) ** 2 + ((THs - th0) / rth) ** 2)
    return 1 - smooth(1 - soft, 1, d)


def noise(scale_px, octaves=4):
    acc = np.zeros((H, W), np.float32); amp = 1.0; tot = 0
    for o in range(octaves):
        sx = max(2, int(W / (scale_px / 2 ** o))); sy = max(2, int(H / (scale_px / 2 ** o)))
        n = rng.standard_normal((sy, sx)).astype(np.float32)
        acc += amp * cv2.resize(n, (W, H), interpolation=cv2.INTER_CUBIC); tot += amp; amp *= 0.5
    return acc / tot


# ---------------------------------------------------------------- base colour
dorsal = np.array([33, 31, 31], np.float32)    # restrained charcoal/brown under the lander light (sRGB)
ventral = np.array([14, 14, 15], np.float32)   # near-black belly
dark_mark = np.array([11, 11, 12], np.float32)

ventral_w = 1 - smooth(1.00, 1.50, THs)
# lighter toward the dorsal midline is barely noticeable; add slight countershading
dorsal_shade = 1 - 0.12 * smooth(1.5, np.pi, THs)
col = (dorsal * dorsal_shade[..., None]) * (1 - ventral_w[..., None]) + ventral * ventral_w[..., None]

# black flank marks typical of Etmopterus: above/behind pelvic fins, and caudal base
marks = np.clip(
    blob(0.60, 1.30, 0.055, 0.30)
    + blob(0.665, 1.42, 0.045, 0.18)          # posterior branch
    + blob(0.56, 1.55, 0.030, 0.16)           # anterior-dorsal branch
    + blob(0.80, 1.45, 0.040, 0.28)           # caudal base mark
    + blob(0.88, 1.35, 0.035, 0.22), 0, 1)
col = col * (1 - marks[..., None]) + dark_mark * marks[..., None]

# eye socket, spiracle, nostrils, gill slits, mouth (cosmetic dark details)
eye_th = theta_at_height(0.30)
col *= (1 - 0.20 * blob(0.087, eye_th, 0.020, 0.23, 0.6))[..., None]
col *= (1 - 0.45 * blob(0.118, theta_at_height(0.55), 0.004, 0.06))[..., None]
col *= (1 - 0.8 * blob(0.024, 0.62, 0.004, 0.10))[..., None]
gill = np.zeros((H, W), np.float32)
for k in range(5):
    sk = .150 + .0115 * k + .006 * (THs - 1.45) ** 2
    gate = np.exp(-((THs - 1.45) / (.24 - .008 * k)) ** 6)
    gill = np.maximum(gill, np.exp(-((S - sk) / .0009) ** 2) * gate)
col *= (1 - 0.45 * gill)[..., None]
mouth_s = .084 + .040 * (np.minimum(THs, 1.30) / 1.30) ** 2
mouth = np.exp(-((S - mouth_s) / .0012) ** 2) * (1 - smooth(1.20, 1.35, THs))
col *= (1 - 0.65 * mouth)[..., None]

# Small sensory pores on the rostrum; the exact species-specific arrangement
# is provisional, so keep these low contrast and below the main silhouette.
for row in (1.23, 1.60, 2.18):
    for sk in np.linspace(.022, .072, 12):
        pore = np.exp(-((S - sk) / .00065) ** 2 - ((THs - row - .025 * np.sin(sk * 160)) / .009) ** 2)
        col *= (1 - .28 * pore)[..., None]

# fine mottling + denticle grain
col *= (1 + 0.035 * noise(160) + 0.015 * noise(12, 2))[..., None]

# ----------------------------------------------------------------- photophores
# dense on the belly, inside the flank marks, sparse elsewhere on the lower flank
p_density = np.clip(ventral_w * 1.0 + marks * 0.9 + 0.08 * (1 - smooth(1.4, 1.9, THs)), 0, 1)
p_density *= smooth(0.03, 0.08, S) * (1 - smooth(0.93, 0.98, S))     # none on snout tip / tail tip
p_density *= (1 - mouth) * (1 - gill)
n_cand = 60000
cs = rng.random(n_cand); cv = rng.random(n_cand)
ix = np.clip((cs * W).astype(int), 0, W - 1); iy = np.clip((cv * H).astype(int), 0, H - 1)
keep = rng.random(n_cand) < p_density[iy, ix] * 0.45
dots = np.zeros((H, W), np.float32)
np.add.at(dots, (iy[keep], ix[keep]), rng.uniform(0.6, 1.0, keep.sum()))
dots = cv2.GaussianBlur(dots, (0, 0), sigmaX=1.0, sigmaY=1.3)
dots /= dots.max()
glow = np.clip(dots * 1.6 + 0.10 * cv2.GaussianBlur(dots, (0, 0), 6) * 8, 0, 1)
emit_col = np.array([255, 170, 70], np.float32)        # BGR of blue-cyan (~485 nm)
emission = glow[..., None] * emit_col
print(f"photophores: {keep.sum()}")

# photophores read as tiny pale specks in daylight
col = col + dots[..., None] * 4

col_bgr = np.clip(col[..., ::-1], 0, 255).astype(np.uint8)
cv2.imwrite(os.path.join(out, "shark_body_basecolor.png"), col_bgr)
cv2.imwrite(os.path.join(out, "shark_body_emission.png"), np.clip(emission, 0, 255).astype(np.uint8))

# ----------------------------------------------------------------------- fins
FW, FH = 1024, 256
fu = (np.arange(FW) + 0.5) / FW; fv = (np.arange(FH) + 0.5) / FH
FS, FV = np.meshgrid(fu, fv)
fin = np.array([30, 28, 29], np.float32) * (1 - FV[..., None] * 0.12)
margin = smooth(0.82, 0.99, FV)                                  # restrained thin membrane edge
fin = fin * (1 - margin[..., None]) + np.array([36, 34, 35], np.float32) * margin[..., None]
fn = cv2.resize(rng.standard_normal((32, 128)).astype(np.float32), (FW, FH), interpolation=cv2.INTER_CUBIC)
fin *= (1 + 0.02 * fn)[..., None]
# faint ray striations
fin *= (1 + 0.008 * np.sin(FS * 900))[..., None]
alpha = 255 - (margin * 70).astype(np.uint8)
fin_bgra = np.dstack([np.clip(fin[..., ::-1], 0, 255).astype(np.uint8), alpha])
cv2.imwrite(os.path.join(out, "shark_fin_basecolor.png"), fin_bgra)

# A dark pupil surrounded by a subdued, irregular iris. The curved eye geometry
# supplies the corneal highlight; eyeshine is controlled by the observation lamp.
ey, ex = np.mgrid[:512, :512].astype(np.float32)
ex = (ex + .5 - 256) / 256
ey = (ey + .5 - 256) / 256
radius = np.sqrt(ex * ex + ey * ey)
angle = np.arctan2(ey, ex)
iris = smooth(.80, .87, radius) * (1 - smooth(.92, .98, radius))
fibres = .65 + .06 * np.sin(angle * 81 + radius * 18) + .04 * np.sin(angle * 137 - radius * 9)
eye = np.full((512, 512, 3), [8, 9, 10], np.float32)
eye += iris[..., None] * fibres[..., None] * np.array([10, 11, 9])
eye *= (1 - .20 * smooth(.85, 1, radius))[..., None]
cv2.imwrite(os.path.join(out, "shark_eye_basecolor.png"), np.uint8(np.clip(eye[..., ::-1], 0, 255)))
print("wrote textures to", out)

"""Author deterministic PBR detail maps for the Unity animals and filmed seabed.

These are procedural approximations, not recovered anatomical scans. The shark's
footage-calibrated base colour and photophore map are preserved.
Run: python3 python/scripts/gen_pbr_textures.py --root .
"""
import argparse
from pathlib import Path
import cv2
import numpy as np


def noise(rng, shape, cell):
    h, w = shape
    grid = rng.normal(0, 1, (max(3, h // cell + 1), max(3, w // cell + 1))).astype(np.float32)
    # Periodic padding makes repeating rock/sediment maps join cleanly.
    grid[-1, :] = grid[0, :]
    grid[:, -1] = grid[:, 0]
    field = cv2.resize(grid, (w, h), interpolation=cv2.INTER_CUBIC)
    return field / max(float(field.std()), 0.001)


def save(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    data = np.uint8(np.clip(data, 0, 1) * 255 + 0.5)
    if data.ndim == 3:
        data = cv2.cvtColor(data, cv2.COLOR_RGBA2BGRA if data.shape[2] == 4 else cv2.COLOR_RGB2BGR)
    assert cv2.imwrite(str(path), data), path


def normal_map(height, strength=1):
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * strength
    dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * strength
    normal = np.stack((-dx, dy, np.ones_like(height)), axis=-1)
    normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
    return normal * 0.5 + 0.5


def maps(folder, name, height, smoothness, strength=1, occlusion=None):
    save(folder / f"{name}_Normal.png", normal_map(height, strength))
    packed = np.zeros((*height.shape, 4), np.float32)
    packed[..., 3] = np.clip(smoothness, 0.04, 0.8)  # RGB metalness=0, alpha smoothness.
    save(folder / f"{name}_Surface.png", packed)
    save(folder / f"{name}_Occlusion.png", np.clip(occlusion if occlusion is not None else 0.96 + height * 0.025, 0.75, 1))


def main(root):
    assets = root / "unity/LanternShark/Assets"
    marine = assets / "MarineLife/Textures"
    shark = assets / "LanternShark/Textures"
    rng = np.random.default_rng(10901800)
    shape = (1024, 2048)
    h, w = shape
    v, u = np.mgrid[:h, :w].astype(np.float32)
    u /= w
    v /= h
    broad = noise(rng, shape, 170)
    medium = noise(rng, shape, 28)
    grain = noise(rng, shape, 3)

    # Preserve the original red shell albedo from build_marine_life.py. Only add
    # cuticle relief/smoothness; the pale replacement washed out its pigment.
    # Consume the same noise sample so the other deterministic maps stay unchanged.
    noise(rng, shape, 8)
    shell_height = grain * 0.055 + medium * 0.025
    maps(marine, "PrawnShell", shell_height, 0.39 + broad * 0.065 + medium * 0.035, 1.1)

    # Eel: subdued dark chocolate/purple with irregular chromatophore mottling.
    eel = np.array([0.17, 0.135, 0.16]) + (broad * 0.011 + medium * 0.006)[..., None]
    eel += (0.012 * np.sin(v * np.pi) ** 2)[..., None]
    save(marine / "EelSkin.png", eel)
    maps(marine, "EelSkin", grain * 0.035 + medium * 0.018,
         0.49 + broad * 0.045 + medium * 0.035, 0.8)

    # Fine directional denticle relief; no invented large fish scales on the shark.
    denticles = grain * 0.018 + noise(rng, shape, 6) * 0.006
    micro_rng = np.random.default_rng(485)
    denticles += micro_rng.normal(0, .004, shape)
    # Match relief to the five folds in the rebuilt mesh. This helps retain
    # their small shadows at the gameplay distance after geometry is minified.
    theta = 2 * np.pi * np.minimum(v, 1 - v)
    folds = np.zeros(shape, np.float32)
    for k in range(5):
        gate = np.exp(-((theta - 1.45) / (.24 - .008 * k)) ** 6)
        gill_s = .150 + .0115 * k + .006 * (theta - 1.45) ** 2
        folds = np.maximum(folds, np.exp(-((u - gill_s) / .0011) ** 2) * gate)
    denticles -= folds * .12
    maps(shark, "SharkSkin", denticles, 0.44 + broad * 0.012 + medium * 0.012, 1.0)

    # Original authored tile, not an anatomical scan. Remove broad illumination
    # and use a weak, neutral detail layer rather than baking bright grains into
    # the shark's dark albedo. Unity tiles this at a much smaller physical scale.
    source = cv2.imread(str(root / "python/data/shark_skin_microdetail.png"), cv2.IMREAD_GRAYSCALE)
    if source is None:
        raise FileNotFoundError("Missing authored shark skin microdetail source")
    tile = cv2.resize(source.astype(np.float32) / 255, (1024, 1024), interpolation=cv2.INTER_AREA)
    detail = tile - cv2.GaussianBlur(tile, (0, 0), 24)
    detail /= max(float(detail.std()), .001)
    # Cross-fade opposite halves into a periodic tile to avoid UV repeat seams.
    wy = np.sin(np.linspace(0, np.pi, 1024, endpoint=False)) ** 2
    wx = wy.copy()
    detail = detail * wy[:, None] + np.roll(detail, 512, axis=0) * (1 - wy[:, None])
    detail = detail * wx[None, :] + np.roll(detail, 512, axis=1) * (1 - wx[None, :])
    detail = np.clip(detail, -2, 2).astype(np.float32)
    save(shark / "SharkMicroDetail_Albedo.png", .5 + detail * .008)
    save(shark / "SharkMicroDetail_Normal.png", normal_map(detail, .25))

    # Fin rays remain low-contrast, with small breaks in the otherwise uniform sheen.
    fin_shape = (512, 1024)
    fv, fu = np.mgrid[:fin_shape[0], :fin_shape[1]].astype(np.float32)
    rays = np.sin((fu / fin_shape[1] + fv / fin_shape[0] * 0.16) * np.pi * 56)
    fin_height = rays * 0.004 + noise(rng, fin_shape, 3) * 0.006
    maps(shark, "FinDetail", fin_height, 0.43 + noise(rng, fin_shape, 24) * 0.015, 0.65)

    environment = assets / "MarineLife/Environment"
    ground_shape = (1024, 1024)
    coarse = noise(rng, ground_shape, 145)
    meso = noise(rng, ground_shape, 30)
    micro = noise(rng, ground_shape, 3)
    cracks = np.exp(-np.abs(noise(rng, ground_shape, 80)) * 22)
    stone_height = coarse * 0.20 + meso * 0.20 + micro * 0.07 - cracks * 0.22
    stone = np.array([0.32, 0.30, 0.255]) + (coarse * 0.035 + meso * 0.022 + micro * 0.012)[..., None]
    stone -= cracks[..., None] * 0.045
    save(environment / "StoneSurface.png", stone)
    maps(environment, "Stone", stone_height, 0.12 + meso * 0.025,
         2.0, 0.96 - cracks * 0.14)

    # Mixed grain sizes and silt, avoiding uniform decorative sand-wave stripes.
    sediment = np.array([0.40, 0.385, 0.35]) + (coarse * 0.012 + meso * 0.009 + micro * 0.018)[..., None]
    grains = np.clip(noise(rng, ground_shape, 2) - 1.2, 0, 2)
    sediment += grains[..., None] * 0.025
    save(shark / "sediment_basecolor.png", sediment)
    maps(shark, "Sediment", micro * 0.13 + grains * 0.08 + meso * 0.025,
         0.10 + micro * 0.02, 1.2)
    print("PBR: prawn, eel, shark denticles, fins, stone and sediment maps written.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    main(parser.parse_args().root.resolve())

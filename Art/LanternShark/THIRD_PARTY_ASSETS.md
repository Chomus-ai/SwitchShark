# Exhibit asset sources

The added models are free for commercial museum use under the licences below.
Keep the credits with distributed builds. **C / Asset credits** opens the attribution
panel inside the level; its text is bundled in `Assets/Resources/MarineAssetCredits.txt`.
The original shark, eel-like fish and red prawn remain project-authored assets.

| Asset | Creator / source | Licence | Exhibit use |
|---|---|---|---|
| [Coast Rocks 02](https://polyhaven.com/a/coast_rocks_02) | Rob Tuytel, Rico Cilliers / Poly Haven | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | Scanned outcrops, seabed rocks and shallow ledge |
| [Porifera: Spongia officinalis](https://sketchfab.com/3d-models/3780c9260b7e49f0ab4582dc3f8f73dd) | Digital Atlas of Ancient Life; model by Emily Hauf | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | Preserved specimen scan, shallow ledge only |
| [Barramundi Fish](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/BarramundiFish) | Microsoft / Khronos sample assets | [CC0 1.0](https://github.com/KhronosGroup/glTF-Sample-Assets/blob/main/Models/BarramundiFish/LICENSE.md) for model and textures | Five swimming fish in sunlight zone |
| [Crystal Jellyfish (Leptomedusae)](https://sketchfab.com/3d-models/38ac0d91213d447eb3366f615298ce8f) | n- | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | Three pulsing, current-driven animals in midwater / deeper water |
| [Deep Water Coral](https://sketchfab.com/3d-models/f5aa69dbc26d493ba8090ac1c8f5c4c1) | komashenn | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | Small colonies on the deep rocky seabed |
| [Squid With Procedural Texturing](https://www.blendkit.com/asset-gallery-detail/a1f3d3fa-c3d6-43d6-a450-c3b9bcec8937/) | Joachim Bornemann / Blendkit | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | Two animated, illustrative squid prey candidates in twilight |

CC0 permits commercial reuse and redistribution without mandatory attribution.
CC BY 4.0 permits commercial reuse with creator credit, a licence link and an
indication of changes. These are supplied in the in-level credits and manifest.
Do not remove the CC BY attribution or apply restrictions to those assets that
conflict with their licences. Individual model terms were checked on 2026-10-21.
The squid's CC0 listing and anonymous download permission were checked on
2026-10-22 using the official Blendkit asset API. Asset base ID:
`a1f3d3fa-c3d6-43d6-a450-c3b9bcec8937`; source version:
`e8878567-4151-4a71-b6f5-a34b1a4b850b`.

Three public GLB copies came from [Allen AI's Objaverse dataset](https://huggingface.co/datasets/allenai/objaverse):
**Objaverse: A Universe of Annotated 3D Objects**, Deitke et al. (2022).
The dataset uses [ODC-By 1.0](https://opendatacommons.org/licenses/by/1-0/);
individual objects retain the licences in the table, verified against their creators' records.
**Powered by Poly Haven** — <https://polyhaven.com>.

## Changes and reproducibility

`unity/LanternShark/Assets/MarineLife/ThirdParty/AssetSources.json` records source
URLs, download URLs, original SHA-256 hashes, authors, licence links and modifications.
Only optimised FBX files, required textures, materials and prefabs are committed.

Rocks, coral and sponge were decimated to approximately 22k, 18k and 14k triangles.
The jellyfish retains its original 78-bone rig and pulse animation. The helper sphere
was removed and the original unlit look replaced with a lamp-lit translucent shader.
The static barramundi received an authored four-bone swim animation. Texture channels
were repacked for Unity Standard. Those assets use 1K texture limits; the squid's
body atlas uses 2K to retain its fine skin detail.

From the repository root in WSL/Linux:

```bash
python3 python/scripts/fetch_exhibit_assets.py
"$BLENDER" -b --python-exit-code 1 -P python/scripts/prepare_exhibit_assets.py -- \
  --cache python/work/asset_search \
  --out unity/LanternShark/Assets/MarineLife/ThirdParty
```

In Unity, run **Lantern Shark → Marine Life → Import Licensed Exhibit Assets**.
Repeated runs update imports while preserving existing scene placements.

## Squid preparation

The source squid is an artist's detailed model with procedural materials and a
pose library. Its saved poses are not a swim cycle. The preparation script reduces
the body and retains the eyes (43,918 triangles total), unwraps and bakes the
procedural skin to albedo, tangent normal and nonmetallic smoothness maps, and
exports the 126-bone rig using ordinary deform bones. A new three-second in-place
swim loop adds fin waves, small mantle contractions and trailing-arm motion.
The body uses a 2K atlas; eyes use 256-pixel atlases. Unity materials are opaque
approximations of the source, without its complete Cycles shading response.

Rebuild the squid separately after fetching the sources:

```bash
"$BLENDER" -b --disable-autoexec --python-exit-code 1 -P python/scripts/prepare_squid_asset.py -- \
  --cache python/work/asset_search \
  --out unity/LanternShark/Assets/MarineLife/ThirdParty
```

Apply **Lantern Shark > Apply Deep Water and Camera Setup** to add the missing
squid group without replacing existing placements. Two provisional 24 cm/20 cm
animals swim mantle-first in twilight; these are regional prey illustrations,
with their species and exact predator-prey relationship unconfirmed.

Reference clips downloaded for study:
[NOAA Pacific squid close-ups](https://oceanexplorer.noaa.gov/multimedia/video-shorts-ex1703-twosquids/)
and [NOAA bobtail swimming/landing](https://oceanexplorer.noaa.gov/multimedia/okeanos-explorations-ex1903-dailyupdates-july7-media-bobtail/).
The latter is Atlantic footage, used as a movement reference rather than an
Indo-Pacific species record. The source videos stay in the ignored work cache.

## Habitat interpretation

The additions illustrate habitats across a compressed 1.8 m exhibit representing
1800 m of ocean. They are not claims that these species were identified in the
original footage. The sponge scan is a preserved teaching specimen, not a scan of
a living deep-sea sponge. The barramundi and sponge are placed at a shallow coastal
ledge. Deep-water coral is an artist's model, not a scientifically identified colony.
Jellyfish depth ranges and final species labels need curator review before exhibition.
No photosynthetic seaweed has been placed on the dark deep seabed.

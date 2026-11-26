# Student model and animation handoff

Source: [tedngmt/Lantern-Shark-3D-Mesh](https://github.com/tedngmt/Lantern-Shark-3D-Mesh),
commit `874eb799f4a2d0cf17135405c4cdc0851ec807b2`.

![Source model animation poses](animation_poses.png)

This folder contains the source repository's editable Blender rigs, portable glTF
exports, and marine animal reference metadata under `models/`. glTF exports and
marine Blender files include packed textures. The shark Blender file loads its
eight texture maps from `python/work/tex/`, retaining the source's relative paths
and Blender file version. The matching FBX files and Unity materials already existed in
SwitchShark and remain at:

- `Assets/Creatures/HDSharkAssets/lantern_shark.fbx`
- `Assets/Creatures/HDMarineLifeAssets/`

All four existing FBX files were byte-identical to the source commit. Their GUIDs,
material assignments, import scales, and scene placement are retained.

| Model | Available animations |
| --- | --- |
| Lantern shark | Swim, Glide, SwimFast, TurnLeft, TurnRight, Eat |
| Eel-like fish | Swim, Glide, TurnLeft, TurnRight |
| Deep-sea prawn | Idle, Swim, Feed, TailFlip |
| Lanternfish | Swim |

The models are procedural reconstructions with authored animation timing and
provisional species/size assumptions, not scientifically validated scans. The
marine JSON files retain the reference recording timestamps and modelling notes.
The original 16 procedural builders, texture tools, renderers, and validators are
included in `python/scripts/`. See `SOURCE_README.md` for modelling assumptions,
source measurements, dependencies, and rebuild commands, and
`THIRD_PARTY_ASSETS.md` for texture and third-party asset provenance. The scripts
retain their original paths relative to this folder. Source recordings are not
included.

## Unity setup

Open this SwitchShark checkout with Unity **6000.6.4f1**. The existing URP materials,
gameplay scene, Arduino controls, and keyboard controls are used.

**SwitchShark > Student Models > Import Animations** rebuilds the imported clips,
controllers, and animation bindings on the existing HD prefabs. It preserves their
GUIDs and material remaps. **Validate Animations** checks the imported handoff and
controller playback in an isolated scene without opening the Arduino serial port.

`SharkSwimAnimator` sends movement speed and yaw into `SharkAnimationController`.
Resting selects Glide, cruising selects Swim, boosting blends toward SwimFast, and
left/right turns bend the body and fins. `SharkEater.FishEaten` triggers Eat, which
returns to locomotion automatically. Feeding keeps its own playback rate while
the shark is stationary; animation does not drive the shark's world movement.

The eel and prawn HD prefabs expose `MarineAnimalAnimator.Play("TurnLeft")` and
`Play("Feed")`, respectively. Only actions listed in `availableClips` are accepted.
Prawn TailFlip returns to Idle; its other clips and all eel clips loop. Swimming
remains their initial state to match the game's moving prey.

Batch setup and validation, with the Editor closed:

```sh
Unity -batchmode -nographics -projectPath "$PWD" \
  -executeMethod StudentModelAnimationSetup.Build -quit
Unity -batchmode -nographics -projectPath "$PWD" \
  -executeMethod StudentModelAnimationValidation.Run
```

Validation exits Unity with status 0 on success or 1 on failure. Do not add `-quit`
to the validation command; it waits for Play-mode playback checks to finish.

After cloning this branch, run `git lfs pull` to download the model files.

Verified with Unity 6000.6.4f1: gameplay scene references, imported clip sets and
looping, all five shark locomotion blend positions, turning fin and gill motion,
stationary feeding and recovery, the actual prey-consumption event, eel/prawn
skin deformation, and prawn TailFlip recovery. Blender 5.3 opened all four source
rigs and verified their action sets, finite geometry, normalized skin weights,
and external texture paths. Source Blender files retain their original bytes.

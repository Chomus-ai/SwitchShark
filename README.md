# SwitchShark / reSURFACE

A Unity lantern-shark game with Arduino and keyboard/mouse controls.
Open the project with **Unity 6000.6.4f1**.

## Development stages

The branches identify these rounds of work, in this order:

| Stage | Branch | Contents |
| --- | --- | --- |
| 1 | [`help-student-1`](https://github.com/tedngmt/SwitchShark/tree/help-student-1) | First round of help: Python model builders, Blender sources, textures, rigs and animal animations. |
| 2 | [`help-student-2`](https://github.com/tedngmt/SwitchShark/tree/help-student-2) | Second round of help, formerly `ted`: the coral reef pack, environment assets, underwater effects and free-roam prototype. |
| 3 | [`student-final`](https://github.com/tedngmt/SwitchShark/tree/student-final) | The student's submitted game, preserved at commit `b0bdd66d7bfc6c0a945d29e8c3f12eb9e3db7046`. |
| 4 | [`main`](https://github.com/tedngmt/SwitchShark/tree/main) | Current integration and improvements built on the submission, including assets from both rounds and selectable controls. |

These branches preserve their original development histories. Later maintenance
commits can give an earlier-stage branch a more recent update date on GitHub.
Keep the submitted `student-final` snapshot unchanged; continue new work on `main`.

## Play

Open [SwitchShark.unity](Assets/Scenes/SwitchShark.unity) and press **Play**.
Choose **Arduino** or **Keyboard & Mouse** on the title screen. Each option shows
its matching opening guide. Arduino mode waits for a connected controller and
shows a connection message when none is detected.

For keyboard and mouse:

| Input | Action |
| --- | --- |
| W / S or up / down arrows | Climb / dive |
| A / D or left / right arrows | Turn |
| Hold right mouse and point away from screen centre | Steer and pitch |
| Space, Enter or left click | Boost while swimming |
| 1 / 2 on the title screen | Select Arduino / Keyboard & Mouse |

Use the **Start** button, Space or Enter to begin in keyboard/mouse mode.
The shark swims forward automatically.

## Assets and source files

- [Art/LanternShark](Art/LanternShark/README.md) contains the editable model
  sources, textures and the original 16 [Python scripts](Art/LanternShark/python/scripts).
  Build commands and dependencies are in [SOURCE_README.md](Art/LanternShark/SOURCE_README.md).
- [Coral Reef Decor Pack](Assets/Coral%20Reef%20Decor%20Pack) and
  [Assets/Environment](Assets/Environment) contain the environment assets from
  the second round of help.
- **SwitchShark > Paint Seabed (Coral Reef pack)** repaints the reef decorations.
  It keeps the terrain heights, terrain textures, and existing non-pack painting,
  and leaves the shark's starting area and initial swimming route clear.
- Imported assets retain their attribution files. See
  [MarineAssetCredits.txt](Assets/MarineAssetCredits.txt) and the model handoff's
  [THIRD_PARTY_ASSETS.md](Art/LanternShark/THIRD_PARTY_ASSETS.md).

After cloning, run `git lfs pull` to download the large assets.

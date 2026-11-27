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
The main menu has **Start Game (Arduino)**, **Start Game (Keyboard & Mouse)**,
**High Score**, **Credits** and **Exit**. Arduino players use only the controller:
tilt up / down to move the highlight and squeeze to choose. A squeeze on either
Start button starts the Arduino game. Arduino mode needs a connected controller
and shows a connection message when none is detected.

For the museum exhibit, tick **Museum Mode** on the `ControlModeMenu` component:
it hides Start Game (Keyboard & Mouse) and Exit, so visitors only see Start Game
(Arduino), High Score and Credits. The credits text is in
[GameCredits.txt](Assets/Resources/GameCredits.txt) and can be edited without code.

Nothing forces the shark home at dawn. Sight-hunting predators patrol the
twilight and sunlit water: by day they see far and chase fast, at night they are
nearly blind, and they never follow the shark into the dark deep. That is why lantern
sharks feed at night. Each day is harder, each for a real reason: the shark grows and
needs more prey, warming seas and fishing leave fewer prey, and moonlit nights help the
hunters see. The Saltwater Fish pack supplies the hunters (swordfish, tuna, mako...) and
the harmless life of the sunlit zone and shallow reefs (see `MarineLifeCatalog`).
After GAME OVER, a run that makes the top 10 opens an on-screen
keyboard (tilt to move, squeeze to pick a letter) to enter a name for the High Score board.

The shark swims forward automatically. Boosting uses **stamina**, the shark's
breath: hold the squeeze (Arduino) or Left Shift to dash, and let go to breathe
in and refill it. At zero the shark is out of breath and can't boost until it recovers.

For keyboard and mouse:

| Input | Action |
| --- | --- |
| W / S or up / down arrows | Climb / dive |
| A / D or left / right arrows | Turn |
| Hold right mouse and point away from screen centre | Steer and pitch |
| Hold Left Shift | Boost while swimming (uses stamina) |
| Up / down, Enter or click on the main menu | Choose an option |
| 1 / 2 on the main menu | Start with Arduino / Keyboard & Mouse |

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

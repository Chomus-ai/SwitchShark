# SwitchShark / reSURFACE

**reSURFACE: A Lantern Shark's Night** is a Unity 6 underwater game about diel vertical migration and the ocean's biological carbon pump, built for both a custom **Arduino shark controller** and **mouse** controls.

Open the project with **Unity 6000.6.4f1**.

## Development stages

The branches identify these rounds of work, in this order:

| Stage | Branch | Contents |
| --- | --- | --- |
| 1 | [`help-student-1`](https://github.com/tedngmt/SwitchShark/tree/help-student-1) | First round of help: Python model builders, Blender sources, textures, rigs and animal animations. |
| 2 | [`help-student-2`](https://github.com/tedngmt/SwitchShark/tree/help-student-2) | Second round of help, formerly `ted`: the coral reef pack, environment assets, underwater effects and free-roam prototype. |
| 3 | [`student-final`](https://github.com/tedngmt/SwitchShark/tree/student-final) | The student's submitted game, preserved at commit `b0bdd66d7bfc6c0a945d29e8c3f12eb9e3db7046`. |
| 4 | [`main`](https://github.com/tedngmt/SwitchShark/tree/main) | Current integration and improvements: ocean-themed UI & `reSURFACE` branding, mouse controls matching Arduino, smart circadian food-web AI, solid creature collisions, pre-loaded ocean life, and difficulty balance. |

These branches preserve their original development histories. Keep the submitted `student-final` snapshot unchanged; continue new work on `main`.

## Play

Open [SwitchShark.unity](Assets/Scenes/SwitchShark.unity) and press **Play**.

### Main Menu

The ocean-themed main menu includes **START** (Arduino), **START (MOUSE)**, **HIGH SCORE**, and **CREDITS** (press **Esc** at any time to quit the game).

- **Arduino:** Tilt up / down to move the highlight and squeeze to choose. A squeeze on either Start button starts Arduino mode (shows a connection warning if no controller is detected).
- **Museum Mode:** Tick **Museum Mode** on the `ControlModeMenu` component to hide **START (MOUSE)** so exhibit visitors only see **START**, **HIGH SCORE**, and **CREDITS**.
- **Credits:** Editable directly in [GameCredits.txt](Assets/Resources/GameCredits.txt) with no code changes.
- **High Score & Virtual Keyboard:** After **GAME OVER**, any run that makes the Top 10 opens an ocean-themed virtual on-screen keyboard (`A–Z`, `SPACE`, `DEL`, `DONE`) usable via Arduino tilt + squeeze, mouse clicks, arrow keys, or typing on a keyboard.

### Controls

The lantern shark **swims forward automatically** in both Arduino and Mouse modes so desktop testing mirrors the physical exhibit controller. Holding boost doubles your speed (**2× cruise**) using **stamina** (save stamina for chasing fleeing prey or escaping predators; release to recover).

#### Arduino Controller
See [Lantern Shark Controller.png](Lantern%20Shark%20Controller.png) for controller hardware design concepts.

| Input | Action |
| --- | --- |
| Tilt left / right | Turn |
| Tilt up / down | Climb / dive |
| Hold squeeze | Boost (`2×` speed, uses stamina) |
| Tilt up / down + squeeze (menus / keyboard) | Navigate and select |

#### Mouse & Keyboard (`START (MOUSE)`)

| Input | Action |
| --- | --- |
| Move mouse | Steer and pitch (auto-swim forward) |
| Hold Left Mouse | Boost (`2×` speed, uses stamina) |
| Mouse scroll wheel | Zoom camera in / out |
| Up / Down (or W / S), Enter / Space, or Mouse Click | Navigate menus and virtual keyboard |
| Backspace | Go back from High Score / Credits |
| `1` / `2` on Main Menu | Quick-start Arduino / Mouse mode |
| Esc | Quit the game from anywhere |

### Gameplay & Living Ocean Ecosystem

- **Diel Vertical Migration & Carbon Pump:** Rise from the dark deep at dusk (`19:00`), hunt edible prey (marked with a subtle green Fresnel edge highlight) in the twilight zone at night, and return to the midnight deep before daylight to digest your catch and store carbon.
- **Companion HUD:** Displays Health, Stamina, daily **`FOOD current/required`** progress (you can keep eating past the daily target for bonus carbon, and it resets cleanly each new day at `18:00`), Carbon Stored, Depth Gauge, Heading-Up Sonar, Clock/Moon phase, and tips.
- **Circadian Food-Web AI (30+ Species):**
  - **Prey & Small Reef Fish** detect and actively flee from nearby threats.
  - **Mid-tier carnivores & predators** hunt lower-tier fish with lock-on chases, occasional target switches, and early give-ups; predators also tire out after chasing and scale in endurance, recovery speed, and attack cadence as days progress.
  - **Day / Night Alertness:** Diurnal reef fish and sea turtles are most alert by day and rest at night; nocturnal DVM prey, nurse sharks, and lionfish peak at night; crepuscular snappers, groupers, and tarpon peak at dawn/dusk; deep-sea residents and filter-feeding giants stay constant; and twilight sight hunters depend on moonlight and daylight (poor sight on dark nights, long-range pursuit by day).
  - **Solid Collisions & Pre-Loading:** All non-prey sea creatures (sea turtles, whale sharks, rays, reef fish, deep residents, predators) have smooth sliding collisions, and ocean life pre-loads cleanly during the Main Menu and Intro before moving when gameplay begins.

## Assets and source files

- [Art/LanternShark](Art/LanternShark/README.md) contains the editable model sources, textures, and the original 16 [Python scripts](Art/LanternShark/python/scripts). Build commands and dependencies are in [SOURCE_README.md](Art/LanternShark/SOURCE_README.md).
- [Coral Reef Decor Pack](Assets/Coral%20Reef%20Decor%20Pack) and [Assets/Environment](Assets/Environment) contain the environment assets from the second round of help.
- **SwitchShark > Paint Seabed (Coral Reef pack)** repaints the reef decorations while keeping terrain heights, textures, and the starting route clear.
- Imported assets retain their attribution files. See [MarineAssetCredits.txt](Assets/MarineAssetCredits.txt) and [THIRD_PARTY_ASSETS.md](Art/LanternShark/THIRD_PARTY_ASSETS.md).

After cloning, run `git lfs pull` to download the large assets.

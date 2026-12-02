# SwitchShark / reSURFACE

**reSURFACE: A Lantern Shark's Night** is a Unity 6 underwater exhibit game about **diel vertical migration** and the **ocean's biological carbon pump**, built for both a custom **Arduino shark controller** and **mouse** controls.

Open the project with **Unity 6000.6.4f1**.

## Development stages

The branches identify these rounds of work, in this order:

| Stage | Branch | Contents |
| --- | --- | --- |
| 1 | [`help-student-1`](https://github.com/tedngmt/SwitchShark/tree/help-student-1) | First round of help: Python model builders, Blender sources, textures, rigs and animal animations. |
| 2 | [`help-student-2`](https://github.com/tedngmt/SwitchShark/tree/help-student-2) | Second round of help, formerly `ted`: the coral reef pack, environment assets, underwater effects and free-roam prototype. |
| 3 | [`student-final`](https://github.com/tedngmt/SwitchShark/tree/student-final) | The student's submitted game, preserved at commit `b0bdd66d7bfc6c0a945d29e8c3f12eb9e3db7046`. |
| 4 | [`main`](https://github.com/tedngmt/SwitchShark/tree/main) | Current integration and improvements: ocean-themed UI & `reSURFACE` branding, lantern shark companion HUD, mouse controls matching Arduino, circadian food-web AI, solid creature collisions, pre-loaded ocean life, and difficulty balance. |

These branches preserve their original development histories. Keep the submitted `student-final` snapshot unchanged; continue new work on `main`.

## Play

Open [SwitchShark.unity](Assets/Scenes/SwitchShark.unity) and press **Play**.

### Windows export

Use **SwitchShark > Build Windows (16:9 & 16:10 Laptop)** to export `Builds/reSURFACE_Windows`.
Share the entire exported folder as a ZIP; players extract it and launch `reSURFACE.exe`.
Fullscreen automatically uses the display's native resolution; **Alt+Enter** switches to a resizable window.
The company name is **OceanX**. Windows player logs are written to `%USERPROFILE%\AppData\LocalLow\OceanX\SwitchShark\Player.log`.

The export checks runtime shader dependencies and rejects disabled SSAO renderer features that lose their resources during stripping in Unity 6000.6.
Keep `Assets/Resources/OrdnanceGlint.mat`: its shader reference ensures warning glints work in standalone builds.

### Main Menu & High Score

The ocean-themed main menu includes **START** (Arduino), **START (MOUSE)**, **HIGH SCORE**, and **CREDITS**.

- **Arduino:** Tilt up / down to highlight an option, then squeeze to confirm (just like pointing and clicking with a mouse). A squeeze on either Start button starts Arduino mode (shows a connection warning if no controller is detected).
- **Museum Mode:** Tick **Museum Mode** on the `ControlModeMenu` component to hide **START (MOUSE)** so exhibit visitors only see **START**, **HIGH SCORE**, and **CREDITS**. Visitors only have access to the Arduino controller (no keyboard or mouse); **Esc** is kept as a staff shortcut to close the game cleanly from any screen.
- **Credits:** Editable directly in [GameCredits.txt](Assets/Resources/GameCredits.txt) with no code changes.
- **High Score & Virtual Keyboard:** Ranked by **carbon stored in the deep** first, then **days survived**. After **GAME OVER**, any run that makes the Top 10 opens an ocean-themed on-screen virtual keyboard (`A–Z`, `SPACE`, `DEL`, `DONE`) usable via Arduino (tilt up / down / left / right to highlight a key, then squeeze to confirm) or mouse point + Left Click.

### Controls

The game supports **Arduino** (the museum exhibit controller) and **Mouse** (for development and desktop testing). Both use the same auto-swim forward movement so desktop testing mirrors the physical controller: **moving the mouse** corresponds to **tilting the Arduino**, and **Left Click / Hold** corresponds to **squeezing**. Holding boost doubles swimming speed (**`2×` cruise**) using **stamina** (the shark's breath). Save stamina for chasing fleeing prey or escaping predators, and release to recover.

| Input (Arduino — Museum) | Input (Mouse — Dev / Testing) | Action |
| --- | --- | --- |
| Tilt left / right | Move mouse left / right | Turn (auto-swim forward) |
| Tilt up / down | Move mouse up / down | Climb / dive |
| Hold squeeze | Hold Left Mouse | Boost (`2×` speed, uses stamina) |
| Tilt to highlight, then squeeze | Point with mouse, then Left Click | Select menu options & virtual keyboard keys |

*Staff / testing keyboard shortcuts (not exposed to museum visitors):* **Esc** closes the game cleanly from any screen (staff exit in Museum Mode); **Backspace**, **`1` / `2`**, and **Arrow keys / typing + Enter** also work when a keyboard is attached for testing.

## Gameplay & Mechanics

### 1. One Day in the Life of a Lantern Shark
The game runs on a continuous 24-hour clock (`1 game hour = 6 real seconds`, ~`2.4 minutes` per full day — time never jumps or skips, and nothing teleports the shark):

- **18:00 — New Cycle (`Day` / Dusk):** The shark starts at the boundary between the midnight and twilight zones. Every 24 hours at `18:00`, the survival check runs: if you met the daily food target, you survive the day, your shark grows, and the daily food counter resets to `0/required`.
- **19:00–05:00 — Night Feeding (`Rise` → `Eat`):** Climb into the twilight feeding zone under cover of darkness to hunt prey and fill your stomach. While hunting at night, meals stay in your stomach so you can carry their carbon back down.
- **05:00–07:00 — Dawn Return (`Return`):** As sunlight returns, pelagic sight hunters see much farther and chase faster. Dive back down to the dark midnight zone where daylight hunters cannot follow.
- **07:00–19:00 — Daytime in the Deep (`Day`) + Risk-Reward Polarity:** Stay safe in the deep while your stomach digests smoothly into sinking fecal pellets, storing carbon in the deep sea. Brave swimmers have **two daytime risk-reward choices**: forage rare deep-sea prey hovering around **Cold-Seep Chimneys & Sunken Shipwreck Oases** in the Midnight Zone, or dare a high-stakes climb into **Daylight Twilight**, where sharp-eyed hunters spot you from afar (`55 m`) but every caught prey rewards **`1.5×` carbon (`~0.75 g`) and `+40%` bonus healing**!
- **Overhead Shipping Noise Pollution (`OceanAtmosphereEvents`):** Periodically, a massive cargo-ship silhouette glides across the distant sunlit surface (`0 m`) with a churning wake and muffled underwater propeller rumble (`sfx_ship_rumble.wav`), briefly scattering nearby Twilight prey schools and jittering sonar blips — illustrating how commercial shipping noise disrupts marine life.

### 2. Ocean Depth Zones
- **Sunlit Zone (`0–200 m`):** Bright surface water inhabited by harmless giants (`whale shark`, `basking shark`, `manta ray`, `sea turtles`) and shallow reef life (`blue tang`, `parrotfish`, `butterflyfish`, `angelfish`, `groupers`, `snappers`, `nurse sharks`). Too bright for lantern sharks — reaching the `200 m` ceiling warns `"TOO BRIGHT ABOVE"`.
- **Upper Twilight — Feeding Zone (`200–450 m`):** Richest supply of night-migrating edible prey (`krill`, `prawn`, `lanternfish`, `bristlemouth`, `hatchetfish`, `firefly squid`, `glass squid`), alongside **Drifting Plastic Bags** ("fake prey" — pale translucent bags with no green prey rim and invisible on sonar; swallowing one fills 1 stomach slot with zero nutrition, zero carbon, and `-6 HP` toxic sickness).
- **Lower Twilight — Middle Water (`450–1,000 m`):** Secondary prey layer patrolled by sight-hunting predators (`mako`, `great white`, `tiger shark`, `tuna`, `swordfish`, `marlin`, `sailfish`, `barracuda`, `wahoo`, `dorado`, `amberjack`) and draped with **Drifting Ghost Fishing Nets** (swaying torn gillnet curtains that entangle and slow you to `~38%` speed until you spend stamina to boost free).
- **Midnight Zone — Home (`1,000–1,800 m`):** Pitch-dark refuge from daylight sight hunters, matching the Twilight Zone's challenge with both natural abyssal phenomena and human-impact hazards:
  - *Natural Deep-Sea Hazards (`DeepSeaHazards`):* Sculpted abyssal canyon ridges, **Brine Pools** (`-12 HP`, `-20` stamina anoxic shock + upward bounce), **Underwater Brine Waterfalls** (heavy downward hypersaline current), erupting **Cold-Seep Sulfide Chimneys** (telegraphed glow → tall toxic plumes), and basalt spires.
  - *Human-Impact & Conservation Hazards (`OceanPollutionHazards`):* **Corroded Radioactive Waste Drums** (oozing neon-green shimmer + dynamic **Geiger-counter clicks** that speed up as you approach, `-8 HP` if you linger), **Sunken Shipwrecks** (tilted rusted cargo hulls with **solid 3D stealth cover** + rising dark bunker-oil leaks that slow movement and drain stamina), and a **UXO Field** of **Sunken Unexploded Missiles & Tethered Naval Sea Mines** (pulsing red-amber warning glint; brushing too close triggers a heavy `-18 HP` underwater shockwave blast).
  - *Active Deep Wildlife:* Stinging jellyfish, rare deep prey, and deep-sea predators (`anglerfish`, deep sharks, `7 → 11`).

### 3. Survival, Digestion & Carbon Pump
- **Health:** Predator bites and jellyfish stings deal `-10 HP` with knockback and a brief stun. Eating prey heals the shark (scaled so completing a day's food quota heals `~30 HP`).
- **Two Ways to Lose:** Health reaches `0`, or you fail to eat enough prey by `18:00`.
- **Stamina:** Boost lasts `~7.1 s` from full stamina and refills smoothly when released. Draining stamina completely makes the shark briefly out of breath until it recovers to `22%`.
- **Digestion & Carbon Score:** During `Return` and `Day`, your stomach digests evenly until `19:00`, releasing sinking fecal pellets. Only prey digested in the **deep midnight zone** counts toward **Carbon Stored** (`~0.5 g` estimate per prey) — illustrating how vertically migrating animals sequester carbon in the deep ocean.

### 4. Natural Difficulty Progression
Each day grows harder for real ecological reasons:
- **Growth:** As the lantern shark grows over days, its daily food target climbs from **`3` → `9` prey** (and stomach capacity from `12` → `18`).
- **Scarcity:** Warming seas and fishing gradually reduce twilight prey abundance (`-4%/day`, bounded at a `60%` floor).
- **Moon Phases:** Lunar cycles (`New Moon` → `Full Moon`) brighten the night water, helping sight hunters spot you farther away (`13 m` on a dark new-moon night → `26 m` on a full moon → `55 m` in full daylight).
- **Predator Stamina & Escalation:** Predator populations grow across days (`5 deep + 7 twilight` up to `8 deep + 13 twilight`), while chase endurance increases (`8 s → 18 s` before tiring out), rest recovery shortens (`9 s → 4 s`), and attack cooldown tightens (`3.6 s → 1.8 s`).

### 5. Living Ocean Ecosystem & Smart AI (30+ Species)
- **Prey Highlight & Escape:** Edible prey carry a subtle green **Fresnel edge highlight** (keeping their natural colors clear inside) and flee faster than relaxed cruise (`4.7–5.8 u/s` vs `4.5 u/s` cruise), rewarding smart steering and short `2×` boost bursts (`9.0 u/s`). Catching prey triggers a snappy lantern shark bite animation.
- **Species-Accurate Senses & Stealth AI (All Creatures):** Every species uses biologically grounded eyesight (FOV half-angle & vision distance multiplier) **plus** a species-specific 360° non-visual feel sphere:
  - *Far 360° feel:* Sharks (`great white`, `tiger`, `mako`, deep sharks — lateral line + ampullae of Lorenzini electroreception, `11.5–14 u`) and `anglerfish` (abyssal neuromast filaments, `12.5 u` feel sphere with tiny `0.42×` eyes).
  - *Medium feel + sharp eyesight:* Fast pelagic visual hunters (`swordfish`, `marlin`, `sailfish`, `tuna`, `barracuda`, `wahoo`, `dorado` — long `1.1–1.22×` narrow forward sight cones + `5.8–7.5 u` lateral line) and nocturnal/crepuscular reef carnivores (`grouper`, `snapper`, `lionfish`, `eels`).
  - *Near / minimal feel:* Diurnal reef fish (`2.8–3.2 u`), crustaceans (`krill`/`prawn` antennae, `3.0 u`), `firefly squid` (`2.0 u`), and drifting `glass squid` (`0.8 u`).
  - *Sight only (`0 u` non-visual feel):* Marine reptiles (`green`, `leatherback`, `loggerhead`, `olive ridley` sea turtles — no lateral line or electroreception) and passive `jellyfish`.
  - Predators run **Patrol** → **Chase** → **Search** (investigating last known position & sweeping left/right) → **Patrol**, while escaping prey run **Calm** → **Flee** → **Look Around** → **Calm**. On the sonar radar, each predator displays **both** its species-accurate forward sight wedge **and** its 360° feel circle (**yellow** = patrol, **pulsing amber** = searching, **red** = chasing).
- **Multi-Tier Food Web:** Predators, deep residents, and reef carnivores actively hunt lower-tier creatures across the ocean using lock-on chases, occasional target-switching (`~25%`), early give-ups, and fatigue recovery.
- **Circadian Day / Night Alertness:**
  - *Diurnal* (`parrotfish`, `tang`, `butterflyfish`, `angelfish`, `sea turtles`): peak alert by day, calm/resting at night.
  - *Nocturnal* (`krill`, `prawn`, `lanternfish`, `squid`, `nurse shark`, `lionfish`): peak alert and active at night, energy-conserving by day.
  - *Crepuscular* (`snapper`, `grouper`, `tarpon`, `striped bass`, `barramundi`): peak hunting alertness at dawn and dusk.
  - *Constant* (`whale shark`, `basking shark`, `manta ray`, `eels`, `vampire squid`, deep predators): steady alertness day and night.
  - *Twilight Sight Hunters:* Special light-dependent vision driven by moon phase, depth, and daylight.
- **Solid Collisions & Pre-Loading:** All non-prey sea creatures have smooth sliding 3D collisions (no passing through sea turtles, whale sharks, rays, or reef fish). All ocean life pre-loads cleanly in place during the Main Menu and Intro, then begins moving together when gameplay starts.

### 6. Companion HUD & Threat Feedback
- **Lantern Shark Companion HUD:** Compact top-center HUD with an animated lantern shark avatar (calm, eating, panic, hurt expressions), **Health**, **Stamina**, daily **`FOOD current/required`** bar (continues climbing past required for bonus carbon), **Carbon Stored**, **Depth Gauge**, **Heading-Up Sonar** (**green directional dart** = food showing heading, **purple diamond** = jellyfish obstacle, **red directional dart** = predator showing heading, **yellow view wedge** = predator sight cone), **Clock & Moon Phase**, and rotating strategy/science tips.
- **Tactile Visual Warnings, Camera Shake & Exhibit Cards:** Screen edges respond to predator stealth state — **racing red heartbeat pulse** during Chase, **slow-breathing amber glow** during Search, brief red flash on impact — paired with **subtle motion-sickness-safe underwater camera shake** on mine detonations, predator bites, brine waterfall currents, and overhead cargo ships. Day 1 displays friendly **3-step museum walk-up guidance**, and **Game Over** features an **Ocean Impact Card** (total prey caught, daylight dares, plastic swallowed, and equivalent hours of a mature tree's CO₂ uptake).
- **Full Underwater Audio (`GameAudioManager`):** 38 original underwater `.wav` SFX in `Assets/Resources/Audio/` with **dynamic soundtrack ducking** during chases, mine detonations, Game Over, and High Score fanfares — covering Main Menu UI, Intro cutscene card reveals, dynamic `2×` boost hydro-rush (normal cruising stays quiet alongside the scene's ocean music), overhead cargo-ship propeller rumble, depth-zone transitions, eating/quota/full-stomach/carbon digestion, close prey startle flicks, gentle giant pass-by swells, low-health critical alert, stamina breath cues, predator stealth audio (spotted sting, dynamic 74–152 BPM racing heartbeat during chases, hollow sonar search pings, stealth-clear relief), predator bite, jellyfish electric sting, brine shock, ghost net snag, plastic ingestion crinkle, proximity-scaled **Geiger-counter ticks**, muffled underwater sea-mine detonation, 24-hour cycle transitions (19:00 dusk, 05:00 dawn, 18:00 day survived), Game Over, and High Score virtual keyboard feedback. Every clip can also be overridden in the Inspector.

### 7. Future Controller & Haptics Concept
See [Lantern Shark Controller.png](Lantern%20Shark%20Controller.png) for the creature-shaped gyro motion controller concept being explored for the NUS CDE / OceanX exhibit, including planned haptic feedback ideas (subtle-to-racing heartbeat when hunted, boost/breathing feedback, impact jolts, and feeding pulses).

## Assets and source files

- [Art/LanternShark](Art/LanternShark/README.md) contains the editable model sources, textures, and the original 16 [Python scripts](Art/LanternShark/python/scripts). Build commands and dependencies are in [SOURCE_README.md](Art/LanternShark/SOURCE_README.md).
- [Coral Reef Decor Pack](Assets/Coral%20Reef%20Decor%20Pack) and [Assets/Environment](Assets/Environment) contain the environment assets from the second round of help.
- **SwitchShark > Paint Seabed (Coral Reef pack)** repaints the reef decorations while keeping terrain heights, textures, and the starting route clear.
- Imported assets retain their attribution files. See [MarineAssetCredits.txt](Assets/MarineAssetCredits.txt), [GameCredits.txt](Assets/Resources/GameCredits.txt), and [THIRD_PARTY_ASSETS.md](Art/LanternShark/THIRD_PARTY_ASSETS.md).
- All procedural ocean hazards (`DeepSeaHazards`, `OceanPollutionHazards`), custom URP shaders (`BrineHazard`, `OceanDebris`), and 37 synthesized underwater `.wav` SFX are 100% original project assets (free of third-party license restrictions); `OceanPollutionHazards` also exposes optional Inspector prefab override slots if you want to drop in external 3D models later.

## Credits & Special Mention

See [GameCredits.txt](Assets/Resources/GameCredits.txt) for the full NUS College of Design and Engineering (`CDE3301` / `Project VR-303`) team and asset credits.

**Special Mention — AI-Assisted Development:** Built and refined with assistance from **Google Antigravity**, **Gemini**, **Claude Code**, and **Codex**.

After cloning, run `git lfs pull` to download the large assets.

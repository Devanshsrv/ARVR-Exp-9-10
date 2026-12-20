# VR Target Rush + Beat Rush

**A VR arcade shooting range for Meta Quest and PC VR, with Beat Rush, a rhythm-shooter mode that turns any song into a level.**

- **VR Target Rush** covers AR/VR lab Experiments 9 & 10. It is a stationary arcade shooter with dual-wielded blasters, timed rounds, combos and difficulty stages.
- **Beat Rush** is the capstone project built on top of it. You pick any song and enter its tempo, and the game generates a shooting level from it. A ring closes on each target exactly on its beat, and the closer a shot lands to the music, the more it scores.

Built in Unity 2022.3 (Built-in RP) with OpenXR 1.14 and the XR Interaction Toolkit 2.6.5.

[**⬇ Download builds (Release v1.0)**](https://github.com/Devanshsrv/ARVR-Exp-9-10/releases/tag/v1.0)

![Beat Rush gameplay: approach ring closing on a target, beat indicator on the HUD](Report/figures/fig_gameplay.png)

## Downloads

| File | What it is |
|---|---|
| `VRTargetRush_BeatRush_v0.3.1.apk` | **Latest Beat Rush build** for Meta Quest |
| `VRTargetRush_BeatRush_v0.3.apk`, `v0.2.apk` | Earlier Beat Rush builds |
| `VRTargetRush.apk` | Original lab version (Experiments 9 & 10) for Meta Quest |
| `VRTargetRush_Windows.zip` | Original lab version for Windows PC VR (OpenXR). Unzip it and run `VRTargetRush.exe` |

## Beat Rush: highlights

- **Bring your own music.** OGG, MP3 and WAV files are loaded at runtime on the headset with no third-party plugins. A BPM in the file name (e.g. `track 128bpm.mp3`) is filled in automatically.
- **Audio-clock rhythm engine.** `BeatManager` schedules the song with `AudioSource.PlayScheduled` on the DSP clock and derives every beat from it, so timing does not drift with frame rate. It smooths between audio buffer updates and survives headset pauses. In the editor, beat events fire within 3 ms of the exact beat times.
- **Automatic level generation.** There are no hand-made charts. Targets spawn *lead* beats early on every Nth beat, depending on density, difficulty, lifetime and length settings.
- **Beat-accurate scoring.** Each shot is timestamped the moment the gun fires and graded against its target's intended beat: **PERFECT** ≤100 ms, **GOOD** ≤200 ms, **OKAY** ≤300 ms.
- **Calibration tools:** tap tempo, a metronome-click preview for setting the offset, a built-in 120 BPM *Beat Test* track, a test preset and a live debug panel.
- **Procedural audio and visuals.** All models are built from simple shapes. All sound effects, the *Demo Beat* track and the *Beat Test* click track are generated in code.

## VR Target Rush: highlights

- Dual-wielded blasters, each with its own 10-round magazine, reload, laser sight and haptics.
- **Classic** (60 s) and **Endurance** (3 min, 5 escalating stages) modes, with best score and rank per mode.
- Normal, Precision, Bonus and Penalty targets (some of them moving), combo bonuses and accuracy tracking.
- Built for performance: object pooling, GPU instancing, static batching, a single shared particle system, and Single Pass Instanced rendering (~33 batches mid-round).

## Screenshots

| | |
|---|---|
| ![Main menu](Report/figures/fig_menu.png) | ![Song Setup](Report/figures/fig_setup.png) |
| Main menu: Classic, Endurance and Beat Rush | Song Setup: song, BPM, offset, density, difficulty |
| ![Perfect hit](Report/figures/fig_perfect.png) | ![Results](Report/figures/fig_results.png) |
| A PERFECT hit on the beat | Results: rhythm grades, accuracy and streak |
| ![Arena](Report/figures/fig_arena_play.png) | ![Debug panel](Report/figures/fig_debug.png) |
| The arena during a round | Live timing debug panel |

### Architecture

![System architecture](Report/figures/diag_architecture.png)

## Controls

| Action | VR controller | XR Device Simulator (editor) |
|---|---|---|
| Grab blaster (one per hand) | Grip | `G` |
| Fire | Trigger | Left mouse button |
| Reload (classic modes) | A / B right blaster, X / Y left | `B` / `N` |
| Press UI button | Point ray + trigger | Point ray + left mouse |
| Snap turn | Right stick | — |

In Beat Rush, targets are stationary and ammo is unlimited. **Shoot when the ring closes.**

## Install on Quest

1. Turn on **Developer Mode** for your headset in the Meta Horizon app.
2. Download an APK from the [release](https://github.com/Devanshsrv/ARVR-Exp-9-10/releases/tag/v1.0) and install it:
   ```
   adb install -r VRTargetRush_BeatRush_v0.3.1.apk
   ```
   (or use SideQuest / Meta Quest Developer Hub). It appears under *Unknown Sources*.
3. To add your own songs to Beat Rush, run:
   ```
   adb push "my song 128bpm.mp3" /sdcard/Android/data/com.arvr.vrtargetrush.beatrush/files/BeatRushSongs/
   ```
   Then press **REFRESH** on the Song Setup screen.

## Open the project

- **Unity 2022.3.62f1** (Android Build Support module for Quest builds)
- Scene: `Assets/VRTargetRush/Scenes/VRTargetRush.unity`
- Code: `Assets/VRTargetRush/Scripts/` (Beat Rush systems in `Scripts/BeatRush/`)
- The menu item **VR Target Rush → Build Game Scene** regenerates the scene, prefabs and materials (`Assets/VRTargetRush/Editor/VRTargetRushBuilder.cs`).
- Detailed technical notes: [`Assets/VRTargetRush/README.md`](Assets/VRTargetRush/README.md)
- Capstone report: [`Report/BeatRush_Capstone_Report.pdf`](Report/BeatRush_Capstone_Report.pdf)

## Author

Devansh Srivastava, AR/VR Development course (Experiments 9 & 10 and Capstone PBL).

## Tech

Unity 2022.3 LTS · Built-in Render Pipeline · OpenXR 1.14 · XR Interaction Toolkit 2.6.5 · Input System 1.14 · Unity DSP audio clock · TextMeshPro · C#

# VR Target Rush

Stationary arcade VR shooting range — ARVR Experiment 9 & 10.
Unity 2022.3.62f1 · XR Interaction Toolkit 2.6.5 · OpenXR 1.14.3 · Input System 1.14.0 · Built-in RP.

## Play
Scene: `Assets/VRTargetRush/Scenes/VRTargetRush.unity` (first scene in Build Settings).

| Action | VR controller | XR Device Simulator (editor, no headset) |
|---|---|---|
| Grab blaster (one per hand – dual wielding) | Grip | `G` (hold `Space`/`T`/`Y` to move a controller with the mouse) |
| Fire | Trigger (each hand fires its own blaster) | Left mouse button |
| Reload | A / B reloads the right-hand blaster, X / Y the left | `B` / `N` |
| Press UI button | Point ray + trigger | Point ray + left mouse (or click directly) |
| Snap turn | Right stick | — |
| Teleport (on station platform) | Left stick forward | — |

Modes (chosen on the start screen, defined in `GameManager` → *Modes*): **Classic** 60 s, and **Endurance** 3 min with five stages
(Warm-up → Heating up → Overdrive → Frenzy → Final rush) reaching 0.4 s spawn interval, 1.8 s target lifetime, up to 8 targets
and 75% faster-moving targets. Best score and rank are tracked per mode.

Two blasters dock on the console (left and right); each has its own 10-round magazine and the HUD shows `left | right` ammo.
Ray grabs pull the blaster straight into the hand; the thumbstick cannot move a held blaster (ray anchor control disabled).

Rules: Normal +10, Precision +25, Bonus +50, Penalty −20 (score never below 0).
Every 5 consecutive hits = +25 combo bonus. A miss, a penalty hit, or letting a positive target expire resets the combo.
Accuracy = positive hits / shots fired. Magazine 10, reload 1 s.

Classic difficulty (blended smoothly between stages):

| Stage | Starts | Spawn interval | Lifetime | Max targets | Moving |
|---|---|---|---|---|---|
| Warm-up | 0 s | 1.5 s | 4.0 s | 3 | 0% |
| Pressure | 20 s | 1.05 s | 3.2 s | 4 | 30% |
| Rush | 40 s | 0.75 s | 2.5 s | 5 | 50% |

## Scripts (`Assets/VRTargetRush/Scripts`)
- **GameManager** – state machine (Ready → Countdown → Playing → GameOver), round timer, start/restart.
- **ScoreManager** – score, statistics, combo.
- **TargetSpawner** – pooled spawning at free spawn points, difficulty stages. Update-driven (no coroutine), so a restart cannot create a duplicate spawn loop.
- **Target** – type/score, pop-in/out animation, movement, expiry. `TryHit()` can only succeed once (duplicate-scoring guard).
- **BlasterController** – fires on the XR Grab Interactable *Activate* event (trigger via XRI Default Input Actions), raycast from the muzzle, ammo/reload, laser sight, haptics.
- **BlasterDock** – returns a released blaster to its stand.
- **GameUIManager** – world-space menu, station HUD and wall scoreboard (event-driven).
- **AudioManager** – pooled AudioSources; sounds are synthesised at startup unless clips are assigned in the Inspector.
- **EffectsManager** – one shared particle system (EmitParams, no instantiation) and pooled score popups.
- **Editor/VRTargetRushBuilder** – menu **VR Target Rush → Build Game Scene** regenerates the scene, prefabs and materials.

## Performance notes
Object pooling for targets/popups/audio; GPU-instanced materials; static batching for the arena; no post-processing;
single shared particle system; one raycast per frame for the laser; MSAA 4×, hard shadows only, 1 cascade; OpenXR Single Pass Instanced.
Measured in the editor mid-round: ~33 batches, ~10k triangles.

## Platforms
- **Windows PC VR (OpenXR)** – built and verified to compile: `Builds/Windows/VRTargetRush.exe`. Interaction profiles: Oculus Touch, Quest Touch Plus, Valve Index, HTC Vive, Khronos Simple.
- **Android / Meta Quest** – built: `Builds/Android/VRTargetRush.apk` (OpenXR + Meta Quest Support, IL2CPP, ARM64, min API 29, target API 35, ASTC).
  Manifest verified: VR launcher category, head tracking, supported devices Quest / Quest 2 / Quest Pro / Quest 3 / Quest 3S.
  Install: enable Developer Mode on the headset, connect over USB, then `adb install -r Builds/Android/VRTargetRush.apk`
  (or use Meta Quest Developer Hub / SideQuest). The app appears under *Unknown Sources* in the headset library.
  Active Input Handling is set to *Input System Package (New)*; restart the editor once so it takes effect, then rebuild.

The XR Device Simulator is set to auto-start **in the editor only**. To test in the editor with a real headset (Quest Link / SteamVR), untick
*Project Settings → XR Plug-in Management → XR Interaction Toolkit → Use XR Device Simulator in scenes*.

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

## Beat Rush v0.3 changes
- **Own rules:** stationary targets only, unlimited ammo (blaster shows `INF`), reloading disabled; dual wielding unchanged.
  Classic / Endurance keep moving targets, magazines and reload (rules are switched on/off when Beat Rush starts/ends).
- **Lead time:** a target is spawned LEAD beats (1–4, default 2, never under 0.75 s) *before* the beat it belongs to.
  A ring shrinks onto the target and closes exactly on that beat – shoot then. Targets live on the song (DSP) clock.
- **Scoring:** each target stores its intended hit beat + timestamp; a hit is graded by `shot time – intended time`
  (PERFECT ≤100 ms, GOOD ≤200, OKAY ≤300, else NORMAL). Shot time is captured the instant the gun fires.
- **TEST PRESET** button: BEAT TEST click track (exact 120 BPM, beat 0 at 0 s), offset 0, a target every beat, Easy, 60 s, debug on.
- **DEBUG: ON/OFF** (Song Setup, remembered): panel to the left showing BPM, beat #, interval, music time (DSP clock and
  AudioSource), next beat, last spawn time vs intended hit time, beat-event error, last hit error + grade, a metronome dot,
  and a log of recent beats. Turn it OFF for the showcase.
  Reading it: "Beat event error" should stay within a few ms; "drift" (AudioSource vs DSP clock) should be small and steady;
  each spawn's intended hit should be exactly LEAD beats after its spawn beat.

## Beat Rush (v0.2)
Rhythm-shooter mode: main menu → **BEAT RUSH** → Song Setup → **CREATE LEVEL**.

1. **Song** – the list shows the built-in *Demo Beat* (128 BPM, offset 0) plus every OGG / MP3 / WAV file in
   `Application.persistentDataPath/BeatRushSongs` (created automatically; the exact path is shown on screen).
   On Quest copy songs with: `adb push "my song 128bpm.mp3" /sdcard/Android/data/com.arvr.vrtargetrush.beatrush/files/BeatRushSongs/`
   then press REFRESH. A number followed by "bpm" in the file name pre-fills the BPM. PREVIEW / STOP play the song.
2. **BPM** – steppers (±1, ±5, range 60–240) or TAP in time with the music.
3. **Offset** – time of the first beat (±10 / ±50 ms). Turn CLICK ON while previewing and nudge the offset until the
   metronome clicks sit on the music's beat. BPM and offset are remembered per song.
4. **Density** – Relaxed (target every 4 beats), Normal (2), Intense (1). Never closer than 0.4 s apart at high BPM.
5. **Difficulty** – Easy (mostly still, long life), Normal (still + moving), Hard (fast movers, short life, more precision targets).
6. **Lifetime** – Auto (8 / 6 / 4 beats by difficulty) or 2–8 beats.  **Length** – 60 / 90 / 120 s or full song (always stops at the song end).

How it works: `BeatManager` schedules the music with `AudioSource.PlayScheduled` on the DSP clock and is the only beat clock
(beat n = offset + n × 60/BPM). `BeatRushController` spawns through the existing `TargetSpawner` on every Nth beat event.
Each blaster timestamps the shot the moment it fires; `RhythmScoring` grades the hit against the nearest beat –
PERFECT ≤100 ms (+50), GOOD ≤200 ms (+25), OKAY ≤300 ms (+10), otherwise normal (+0) – added on top of the target score.
Penalty targets and misses get no rhythm grade. Windows and bonuses are editable on the *Beat Rush* object.
Results show Perfect/Good/Okay/Normal counts, rhythm accuracy (Perfect 100 %, Good 66 %, Okay 33 %), Perfect streak and best score per song.
Measured in the editor: beat events fire within 3 ms of the exact beat times.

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
- **BeatRush/** – `BeatManager` (DSP rhythm clock, OnBeat / OnSongStarted / OnSongEnded), `SongLibrary` (songs folder,
  runtime loading, demo track), `BeatRushController` (level generation from settings), `RhythmScoring` (grades, OnRhythmHit),
  `BeatRushMenu` (Song Setup screen), `BeatVisualizer` (HUD beat bar + arena pulse).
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

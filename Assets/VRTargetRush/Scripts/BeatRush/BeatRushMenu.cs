using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRTargetRush
{
    /// <summary>
    /// The Beat Rush "Song Setup" screen: pick a song from the songs folder (or the built-in demo), preview it with an
    /// optional metronome, set BPM (steppers or tap tempo), beat offset, density, difficulty, target lifetime and
    /// session length, then CREATE LEVEL. Opened from the main menu's BEAT RUSH button.
    /// </summary>
    public class BeatRushMenu : MonoBehaviour
    {
        static readonly int[] DurationOptions = { 60, 90, 120, 0 };
        static readonly int[] LifetimeOptions = { 0, 2, 3, 4, 6, 8 };
        static readonly int[] LeadOptions = { 1, 2, 3, 4 };
        const float MinBpm = 60f, MaxBpm = 240f;
        const int MinOffsetMs = -2000, MaxOffsetMs = 5000;

        [Header("Systems")]
        [SerializeField] GameManager gameManager;
        [SerializeField] BeatManager beatManager;
        [SerializeField] BeatRushController beatRush;
        [SerializeField] SongLibrary library;
        [SerializeField] AudioManager audioManager;

        [Header("Screens")]
        [SerializeField] GameObject mainMenuPanel;
        [SerializeField] GameObject setupRoot;
        [SerializeField] Button openButton;
        [SerializeField] Button backButton;
        [SerializeField] Button createButton;

        [Header("Song list")]
        [SerializeField] Transform listContent;
        [SerializeField] Button rowTemplate;
        [SerializeField] TextMeshProUGUI folderText;
        [SerializeField] TextMeshProUGUI statusText;
        [SerializeField] Button refreshButton;
        [SerializeField] Button previewButton;
        [SerializeField] Button stopButton;

        [Header("Settings")]
        [SerializeField] TextMeshProUGUI bpmText;
        [SerializeField] Button bpmMinus5, bpmMinus1, bpmPlus1, bpmPlus5, tapButton;
        [SerializeField] TextMeshProUGUI offsetText;
        [SerializeField] Button offsetMinus50, offsetMinus10, offsetPlus10, offsetPlus50, metronomeButton;
        [SerializeField] TextMeshProUGUI densityText;
        [SerializeField] Button densityPrev, densityNext;
        [SerializeField] TextMeshProUGUI difficultyText;
        [SerializeField] Button difficultyPrev, difficultyNext;
        [SerializeField] TextMeshProUGUI lifetimeText;
        [SerializeField] Button lifetimePrev, lifetimeNext;
        [SerializeField] TextMeshProUGUI durationText;
        [SerializeField] Button durationPrev, durationNext;
        [SerializeField] TextMeshProUGUI leadText;
        [SerializeField] Button leadPrev, leadNext;
        [SerializeField] TextMeshProUGUI summaryText;

        [Header("Testing")]
        [SerializeField] BeatDebugOverlay debugOverlay;
        [SerializeField] Button debugButton;
        [SerializeField] Button testPresetButton;

        static readonly Color RowNormal = new Color(0.08f, 0.12f, 0.18f);
        static readonly Color RowSelected = new Color(1f, 0.25f, 0.75f);

        readonly List<Button> rows = new List<Button>();
        readonly List<float> taps = new List<float>(8);
        SongEntry selected;
        AudioClip selectedClip;
        float bpm = 120f;
        int offsetMs;
        BeatDensity density = BeatDensity.Normal;
        BeatDifficulty difficulty = BeatDifficulty.Normal;
        int lifetimeIndex;
        int durationIndex = 1;
        int leadIndex = 1;
        bool metronome;
        readonly List<System.Action> unbind = new List<System.Action>();

        void Awake()
        {
            density = (BeatDensity)PlayerPrefs.GetInt("BeatRush.Density", (int)BeatDensity.Normal);
            difficulty = (BeatDifficulty)PlayerPrefs.GetInt("BeatRush.Difficulty", (int)BeatDifficulty.Normal);
            lifetimeIndex = Mathf.Clamp(PlayerPrefs.GetInt("BeatRush.Lifetime", 0), 0, LifetimeOptions.Length - 1);
            durationIndex = Mathf.Clamp(PlayerPrefs.GetInt("BeatRush.Duration", 1), 0, DurationOptions.Length - 1);
            leadIndex = Mathf.Clamp(PlayerPrefs.GetInt("BeatRush.Lead", 1), 0, LeadOptions.Length - 1);
            if (rowTemplate != null) rowTemplate.gameObject.SetActive(false);
            if (setupRoot != null) setupRoot.SetActive(false);
        }

        void OnEnable()
        {
            Bind(openButton, Open);
            Bind(backButton, Close);
            Bind(createButton, CreateLevel);
            Bind(refreshButton, RefreshList);
            Bind(previewButton, StartPreview);
            Bind(stopButton, StopPreview);
            Bind(bpmMinus5, () => ChangeBpm(-5));
            Bind(bpmMinus1, () => ChangeBpm(-1));
            Bind(bpmPlus1, () => ChangeBpm(1));
            Bind(bpmPlus5, () => ChangeBpm(5));
            Bind(tapButton, Tap);
            Bind(offsetMinus50, () => ChangeOffset(-50));
            Bind(offsetMinus10, () => ChangeOffset(-10));
            Bind(offsetPlus10, () => ChangeOffset(10));
            Bind(offsetPlus50, () => ChangeOffset(50));
            Bind(metronomeButton, ToggleMetronome);
            Bind(densityPrev, () => Cycle(ref density, -1));
            Bind(densityNext, () => Cycle(ref density, 1));
            Bind(difficultyPrev, () => Cycle(ref difficulty, -1));
            Bind(difficultyNext, () => Cycle(ref difficulty, 1));
            Bind(lifetimePrev, () => { lifetimeIndex = Wrap(lifetimeIndex - 1, LifetimeOptions.Length); Changed(); });
            Bind(lifetimeNext, () => { lifetimeIndex = Wrap(lifetimeIndex + 1, LifetimeOptions.Length); Changed(); });
            Bind(durationPrev, () => { durationIndex = Wrap(durationIndex - 1, DurationOptions.Length); Changed(); });
            Bind(durationNext, () => { durationIndex = Wrap(durationIndex + 1, DurationOptions.Length); Changed(); });
            Bind(leadPrev, () => { leadIndex = Wrap(leadIndex - 1, LeadOptions.Length); Changed(); });
            Bind(leadNext, () => { leadIndex = Wrap(leadIndex + 1, LeadOptions.Length); Changed(); });
            Bind(debugButton, ToggleDebug);
            Bind(testPresetButton, ApplyTestPreset);
            if (gameManager != null) gameManager.StateChanged += OnGameStateChanged;
        }

        void OnDisable()
        {
            foreach (var u in unbind) u();
            unbind.Clear();
            if (gameManager != null) gameManager.StateChanged -= OnGameStateChanged;
        }

        void Bind(Button b, UnityEngine.Events.UnityAction a)
        {
            if (b == null) return;
            UnityEngine.Events.UnityAction wrapped = () => { Click(); a(); };
            b.onClick.AddListener(wrapped);
            unbind.Add(() => b.onClick.RemoveListener(wrapped));
        }

        void Click()
        {
            if (audioManager != null) audioManager.Play2D(Sfx.UIClick, 0.7f);
        }

        // ---------------------------------------------------------------- screens

        public void Open()
        {
            if (gameManager != null && gameManager.State != GameState.Ready) return;
            if (mainMenuPanel != null) mainMenuPanel.SetActive(false);
            setupRoot.SetActive(true);
            RefreshList();
            Changed();
        }

        public void Close()
        {
            StopPreview();
            setupRoot.SetActive(false);
            if (mainMenuPanel != null && gameManager != null && gameManager.State == GameState.Ready) mainMenuPanel.SetActive(true);
        }

        void OnGameStateChanged(GameState state)
        {
            if (state != GameState.Ready && setupRoot != null && setupRoot.activeSelf)
            {
                StopPreview();
                setupRoot.SetActive(false);
            }
        }

        // ---------------------------------------------------------------- song list

        void RefreshList()
        {
            library.Refresh();
            foreach (var r in rows) Destroy(r.gameObject);
            rows.Clear();

            var songs = library.Songs;
            for (int i = 0; i < songs.Count; i++)
            {
                var row = Instantiate(rowTemplate, listContent);
                row.gameObject.SetActive(true);
                row.name = "Song " + i;
                var label = row.GetComponentInChildren<TextMeshProUGUI>();
                if (label != null) label.text = songs[i].DisplayName;
                int index = i;
                row.onClick.AddListener(() => { Click(); Select(index); });
                rows.Add(row);
            }

            if (folderText != null)
            {
                folderText.text = "Add your own songs (" + SongLibrary.SupportedFormatsLabel + ") to:\n<color=#7FE9FF>" +
                                  library.SongsFolder + "</color>\nthen press REFRESH. Tip: put the BPM in the file name, e.g. \"track 128bpm.mp3\".";
            }

            // keep the current selection if it still exists, otherwise select the demo
            int keep = 0;
            if (selected != null)
                for (int i = 0; i < songs.Count; i++)
                    if (songs[i].DisplayName == selected.DisplayName && songs[i].IsDemo == selected.IsDemo) keep = i;
            Select(keep);
        }

        void Select(int index)
        {
            var songs = library.Songs;
            if (index < 0 || index >= songs.Count) return;
            StopPreview();
            selected = songs[index];
            selectedClip = null;
            bpm = SongLibrary.GetSavedBpm(selected);
            offsetMs = SongLibrary.GetSavedOffsetMs(selected);
            for (int i = 0; i < rows.Count; i++)
            {
                var img = rows[i].GetComponent<Image>();
                if (img != null) img.color = i == index ? RowSelected : RowNormal;
            }
            SetStatus("Loading <b>" + selected.DisplayName + "</b>...", Color.white);
            Changed();

            var entry = selected;
            library.Load(entry, clip =>
            {
                if (entry != selected) return; // a newer selection superseded this load
                selectedClip = clip;
                if (clip != null) SetStatus("<color=#FF5CC8>SELECTED:</color> <b>" + entry.DisplayName + "</b>   (" + FormatTime(clip.length) + ")", Color.white);
                else SetStatus("Could not load this file. " + library.LastError, new Color(1f, 0.4f, 0.35f));
                Changed();
            });
        }

        void SetStatus(string text, Color c)
        {
            if (statusText == null) return;
            statusText.text = text;
            statusText.color = c;
        }

        // ---------------------------------------------------------------- preview

        void StartPreview()
        {
            if (selectedClip == null || beatManager == null) return;
            beatManager.MetronomeEnabled = metronome;
            beatManager.Play(selectedClip, bpm, offsetMs / 1000.0, 0.1, 0, true);
        }

        void StopPreview()
        {
            if (beatManager != null && beatManager.IsRunning && beatManager.IsPreview) beatManager.Stop();
        }

        void ToggleMetronome()
        {
            metronome = !metronome;
            if (beatManager != null) beatManager.MetronomeEnabled = metronome;
            Changed();
        }

        // ---------------------------------------------------------------- settings

        void ChangeBpm(float delta)
        {
            bpm = Mathf.Clamp(Mathf.Round(bpm + delta), MinBpm, MaxBpm);
            Changed();
        }

        void ChangeOffset(int deltaMs)
        {
            offsetMs = Mathf.Clamp(offsetMs + deltaMs, MinOffsetMs, MaxOffsetMs);
            Changed();
        }

        /// <summary>Tap tempo: tap in time with the music; BPM is the average of the recent tap intervals.</summary>
        void Tap()
        {
            float now = Time.realtimeSinceStartup;
            if (taps.Count > 0 && now - taps[taps.Count - 1] > 2f) taps.Clear();
            taps.Add(now);
            if (taps.Count > 8) taps.RemoveAt(0);
            if (taps.Count >= 3)
            {
                float avg = (taps[taps.Count - 1] - taps[0]) / (taps.Count - 1);
                if (avg > 0.01f) bpm = Mathf.Clamp(Mathf.Round(60f / avg), MinBpm, MaxBpm);
            }
            Changed();
        }

        void ToggleDebug()
        {
            if (debugOverlay != null) debugOverlay.SetDebugEnabled(!debugOverlay.DebugEnabled);
            Changed();
        }

        /// <summary>
        /// One-press test scenario: BEAT TEST click track, 120 BPM, offset 0, a target every beat, 2-beat lead,
        /// Easy (stationary, long grace), 60 s, debug panel on. Unlimited ammo / no reload apply in every Beat Rush round.
        /// </summary>
        void ApplyTestPreset()
        {
            var songs = library.Songs;
            int testIndex = 0;
            for (int i = 0; i < songs.Count; i++) if (songs[i].IsBeatTest) testIndex = i;
            Select(testIndex);
            bpm = SongLibrary.TestBpm;
            offsetMs = 0;
            density = BeatDensity.Intense;
            difficulty = BeatDifficulty.Easy;
            leadIndex = System.Array.IndexOf(LeadOptions, 2);
            lifetimeIndex = 0;
            durationIndex = 0;
            if (debugOverlay != null && !debugOverlay.DebugEnabled) debugOverlay.SetDebugEnabled(true);
            Changed();
        }

        void Cycle<T>(ref T value, int dir) where T : System.Enum
        {
            int count = System.Enum.GetValues(typeof(T)).Length;
            int next = Wrap(System.Convert.ToInt32(value) + dir, count);
            value = (T)System.Enum.ToObject(typeof(T), next);
            Changed();
        }

        static int Wrap(int v, int n) => ((v % n) + n) % n;

        /// <summary>Refreshes every label and pushes live timing changes to a running preview.</summary>
        void Changed()
        {
            if (beatManager != null && beatManager.IsRunning && beatManager.IsPreview) beatManager.SetTiming(bpm, offsetMs / 1000.0);

            if (bpmText != null) bpmText.text = bpm.ToString("0");
            if (offsetText != null) offsetText.text = (offsetMs >= 0 ? "+" : "") + offsetMs + " ms";
            if (densityText != null)
                densityText.text = density.ToString().ToUpperInvariant() + "  <size=70%><color=#9FB8C8>every " +
                                   BeatRushSettings.BeatsPerTarget(density) + (BeatRushSettings.BeatsPerTarget(density) == 1 ? " beat" : " beats") + "</color></size>";
            if (difficultyText != null) difficultyText.text = difficulty.ToString().ToUpperInvariant();
            if (lifetimeText != null)
                lifetimeText.text = LifetimeOptions[lifetimeIndex] == 0 ? "AUTO <size=70%><color=#9FB8C8>(by difficulty)</color></size>" : LifetimeOptions[lifetimeIndex] + " BEATS";
            if (durationText != null)
            {
                int d = DurationOptions[durationIndex];
                string label = d == 0 ? "FULL SONG" : d + " s";
                if (selectedClip != null && (d == 0 || selectedClip.length < d)) label += "  <size=70%><color=#9FB8C8>(" + FormatTime(selectedClip.length) + ")</color></size>";
                durationText.text = label;
            }
            if (leadText != null)
            {
                int requested = LeadOptions[leadIndex];
                int effective = beatRush != null ? beatRush.EffectiveLeadBeats(bpm, requested) : requested;
                leadText.text = effective + (effective == 1 ? " BEAT" : " BEATS") + "  <size=70%><color=#9FB8C8>(" +
                                (effective * 60.0 / bpm).ToString("0.00") + " s" + (effective != requested ? ", min lead" : "") + ")</color></size>";
            }
            if (debugButton != null)
            {
                var t = debugButton.GetComponentInChildren<TextMeshProUGUI>();
                if (t != null) t.text = debugOverlay != null && debugOverlay.DebugEnabled ? "DEBUG: ON" : "DEBUG: OFF";
            }
            if (metronomeButton != null)
            {
                var t = metronomeButton.GetComponentInChildren<TextMeshProUGUI>();
                if (t != null) t.text = metronome ? "CLICK ON" : "CLICK OFF";
            }
            if (summaryText != null)
            {
                double interval = 60.0 / bpm;
                string diff = difficulty == BeatDifficulty.Easy ? "Easy: long grace, few penalty targets."
                    : difficulty == BeatDifficulty.Normal ? "Normal: shorter grace, more precision targets."
                    : "Hard: short grace, many precision & penalty targets.";
                summaryText.text = "Beat every " + (interval * 1000).ToString("0") + " ms. Static targets, unlimited ammo. " + diff +
                                   "\nShoot each target when its ring closes. Preview with CLICK ON and nudge OFFSET to line up.";
            }
            if (createButton != null) createButton.interactable = selectedClip != null && !library.IsLoading;

            PlayerPrefs.SetInt("BeatRush.Density", (int)density);
            PlayerPrefs.SetInt("BeatRush.Difficulty", (int)difficulty);
            PlayerPrefs.SetInt("BeatRush.Lifetime", lifetimeIndex);
            PlayerPrefs.SetInt("BeatRush.Duration", durationIndex);
            PlayerPrefs.SetInt("BeatRush.Lead", leadIndex);
        }

        // ---------------------------------------------------------------- create

        void CreateLevel()
        {
            if (selectedClip == null || gameManager == null || beatRush == null) return;
            StopPreview();
            SongLibrary.SaveTiming(selected, bpm, offsetMs);
            PlayerPrefs.Save();

            beatRush.Configure(new BeatRushSettings
            {
                Song = selected,
                Clip = selectedClip,
                Bpm = bpm,
                OffsetMs = offsetMs,
                Density = density,
                Difficulty = difficulty,
                LifetimeBeats = LifetimeOptions[lifetimeIndex],
                LeadBeats = LeadOptions[leadIndex],
                DurationSeconds = DurationOptions[durationIndex],
            });

            int mode = gameManager.IndexOfMode(BeatRushController.ModeId);
            setupRoot.SetActive(false);
            gameManager.StartGame(mode);
        }

        static string FormatTime(float seconds)
        {
            int s = Mathf.RoundToInt(seconds);
            return (s / 60) + ":" + (s % 60).ToString("00");
        }
    }
}

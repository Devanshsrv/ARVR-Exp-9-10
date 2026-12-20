using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRTargetRush
{
    /// <summary>
    /// Drives every world-space UI surface: the menu canvas (mode select / countdown / game over), the HUD on the
    /// shooting station and the big scoreboard on the arena wall. Updates are event-driven; only the short
    /// wall-message fade runs in Update.
    /// </summary>
    public class GameUIManager : MonoBehaviour
    {
        const string BestScoreKeyPrefix = "VRTargetRush.BestScore.";

        [Header("Systems")]
        [SerializeField] GameManager gameManager;
        [SerializeField] ScoreManager scoreManager;
        [Tooltip("Element 0 = left-dock blaster, element 1 = right-dock blaster.")]
        [SerializeField] BlasterController[] blasters;
        [SerializeField] AudioManager audioManager;
        [SerializeField] BeatRushController beatRush;
        [SerializeField] RhythmScoring rhythmScoring;

        [Header("Menu canvas")]
        [SerializeField] GameObject startPanel;
        [SerializeField] GameObject countdownPanel;
        [SerializeField] TextMeshProUGUI countdownText;
        [SerializeField] GameObject gameOverPanel;
        [SerializeField] TextMeshProUGUI finalLabelText;
        [SerializeField] TextMeshProUGUI finalScoreText;
        [SerializeField] TextMeshProUGUI resultsText;
        [SerializeField] TextMeshProUGUI rankText;
        [SerializeField] TextMeshProUGUI bestScoreText;
        [SerializeField] Button classicButton;
        [SerializeField] Button enduranceButton;
        [SerializeField] Button playAgainButton;
        [SerializeField] Button menuButton;

        [Header("Station HUD")]
        [SerializeField] GameObject hudRoot;
        [SerializeField] TextMeshProUGUI scoreText;
        [SerializeField] TextMeshProUGUI timeText;
        [SerializeField] TextMeshProUGUI ammoText;
        [SerializeField] TextMeshProUGUI comboText;
        [SerializeField] TextMeshProUGUI accuracyText;
        [SerializeField] TextMeshProUGUI hintText;

        [Header("Wall scoreboard")]
        [SerializeField] TextMeshProUGUI wallTimeText;
        [SerializeField] TextMeshProUGUI wallScoreText;
        [SerializeField] TextMeshProUGUI wallMessageText;

        static readonly Color Cyan = new Color(0.25f, 0.9f, 1f);
        static readonly Color Warning = new Color(1f, 0.35f, 0.3f);
        static readonly Color Amber = new Color(1f, 0.78f, 0.2f);

        float messageHideTime = -1f;

        void OnEnable()
        {
            if (gameManager != null)
            {
                gameManager.StateChanged += OnStateChanged;
                gameManager.CountdownTick += OnCountdownTick;
                gameManager.SecondTick += OnSecondTick;
            }
            if (scoreManager != null)
            {
                scoreManager.StatsChanged += RefreshStats;
                scoreManager.ComboBonusAwarded += OnComboBonus;
                scoreManager.ComboBroken += OnComboBroken;
            }
            if (blasters != null)
                foreach (var b in blasters)
                {
                    if (b == null) continue;
                    b.AmmoChanged += RefreshAmmo;
                    b.ReloadStateChanged += OnReloadStateChanged;
                    b.HeldStateChanged += OnHeldStateChanged;
                }
            if (classicButton != null) classicButton.onClick.AddListener(OnClassicClicked);
            if (enduranceButton != null) enduranceButton.onClick.AddListener(OnEnduranceClicked);
            if (playAgainButton != null) playAgainButton.onClick.AddListener(OnPlayAgainClicked);
            if (menuButton != null) menuButton.onClick.AddListener(OnMenuClicked);
        }

        void OnDisable()
        {
            if (gameManager != null)
            {
                gameManager.StateChanged -= OnStateChanged;
                gameManager.CountdownTick -= OnCountdownTick;
                gameManager.SecondTick -= OnSecondTick;
            }
            if (scoreManager != null)
            {
                scoreManager.StatsChanged -= RefreshStats;
                scoreManager.ComboBonusAwarded -= OnComboBonus;
                scoreManager.ComboBroken -= OnComboBroken;
            }
            if (blasters != null)
                foreach (var b in blasters)
                {
                    if (b == null) continue;
                    b.AmmoChanged -= RefreshAmmo;
                    b.ReloadStateChanged -= OnReloadStateChanged;
                    b.HeldStateChanged -= OnHeldStateChanged;
                }
            if (classicButton != null) classicButton.onClick.RemoveListener(OnClassicClicked);
            if (enduranceButton != null) enduranceButton.onClick.RemoveListener(OnEnduranceClicked);
            if (playAgainButton != null) playAgainButton.onClick.RemoveListener(OnPlayAgainClicked);
            if (menuButton != null) menuButton.onClick.RemoveListener(OnMenuClicked);
        }

        void Start()
        {
            OnStateChanged(gameManager != null ? gameManager.State : GameState.Ready);
        }

        void OnClassicClicked() => StartMode(0);
        void OnEnduranceClicked() => StartMode(1);

        void StartMode(int index)
        {
            if (audioManager != null) audioManager.Play2D(Sfx.UIClick);
            if (gameManager != null) gameManager.StartGame(index);
        }

        void OnPlayAgainClicked()
        {
            if (audioManager != null) audioManager.Play2D(Sfx.UIClick);
            if (gameManager != null) gameManager.StartGame();
        }

        void OnMenuClicked()
        {
            if (audioManager != null) audioManager.Play2D(Sfx.UIClick);
            if (gameManager != null) gameManager.ReturnToMenu();
        }

        void OnStateChanged(GameState state)
        {
            SetActive(startPanel, state == GameState.Ready);
            SetActive(countdownPanel, state == GameState.Countdown);
            SetActive(gameOverPanel, state == GameState.GameOver);
            SetActive(hudRoot, state == GameState.Countdown || state == GameState.Playing);

            RefreshStats();
            RefreshAmmo();
            RefreshTime(gameManager != null ? Mathf.CeilToInt(gameManager.TimeRemaining) : 60);

            switch (state)
            {
                case GameState.Ready:
                    ShowWallMessage("GRAB YOUR BLASTERS\nCHOOSE A MODE", Cyan, 0f);
                    break;
                case GameState.Countdown:
                    if (gameManager != null)
                    {
                        string msg = gameManager.CurrentMode.displayName;
                        if (gameManager.IsBeatRush && beatRush != null) msg += "\n<size=55%>" + beatRush.SongName + "</size>";
                        ShowWallMessage(msg, gameManager.IsBeatRush ? new Color(1f, 0.35f, 0.8f) : Cyan, 0f);
                    }
                    break;
                case GameState.Playing:
                    ShowWallMessage("GO!", Cyan, 1f);
                    break;
                case GameState.GameOver:
                    ShowResults();
                    ShowWallMessage("GAME OVER", Warning, 0f);
                    if (audioManager != null) audioManager.Play2D(Sfx.GameOver);
                    break;
            }
            UpdateHint();
        }

        void OnCountdownTick(int value)
        {
            if (countdownText != null)
            {
                if (value > 0) countdownText.SetText("{0}", value);
                else countdownText.SetText("GO!");
            }
            if (value > 0) ShowWallMessage(value.ToString(), Cyan, 0f);
            if (audioManager != null) audioManager.Play2D(value > 0 ? Sfx.CountdownBeep : Sfx.Go);
        }

        void OnSecondTick(int secondsLeft)
        {
            RefreshTime(secondsLeft);
            if (secondsLeft <= 5 && secondsLeft > 0 && audioManager != null) audioManager.Play2D(Sfx.CountdownBeep, 0.6f);

            // Announce each new difficulty stage of the current mode.
            if (gameManager == null) return;
            var stages = gameManager.CurrentMode.stages;
            if (stages == null) return;
            int elapsed = Mathf.RoundToInt(gameManager.RoundDuration - secondsLeft);
            for (int i = 1; i < stages.Length; i++)
            {
                if (Mathf.RoundToInt(stages[i].startTime) == elapsed)
                {
                    ShowWallMessage(stages[i].name.ToUpperInvariant() + "!", Amber, 1.5f);
                    if (audioManager != null) audioManager.Play2D(Sfx.Combo, 0.6f);
                    break;
                }
            }
        }

        void RefreshTime(int seconds)
        {
            Color c = seconds <= 10 ? Warning : Color.white;
            string label = FormatTime(seconds);
            if (timeText != null) { timeText.text = label; timeText.color = c; }
            if (wallTimeText != null) { wallTimeText.text = label; wallTimeText.color = c; }
        }

        static string FormatTime(int seconds)
        {
            if (seconds < 60) return seconds.ToString();
            return (seconds / 60) + ":" + (seconds % 60).ToString("00");
        }

        void RefreshStats()
        {
            if (scoreManager == null) return;
            if (scoreText != null) scoreText.SetText("{0}", scoreManager.Score);
            if (wallScoreText != null) wallScoreText.SetText("{0}", scoreManager.Score);
            if (accuracyText != null) accuracyText.SetText("{0:0}%", scoreManager.Accuracy);
            if (comboText != null)
            {
                int combo = scoreManager.Combo;
                if (combo >= scoreManager.ComboDisplayThreshold) comboText.SetText("x{0}", combo);
                else comboText.SetText("-");
                comboText.color = combo >= scoreManager.ComboDisplayThreshold ? Amber : new Color(1f, 1f, 1f, 0.5f);
            }
        }

        /// <summary>HUD shows "left | right" ammo, e.g. "10 | 7". A reloading blaster shows "..".</summary>
        void RefreshAmmo()
        {
            if (blasters != null && ammoText != null && blasters.Length > 0)
            {
                bool anyEmpty = false, anyReloading = false;
                string text = "";
                for (int i = 0; i < blasters.Length; i++)
                {
                    var b = blasters[i];
                    if (b == null) continue;
                    if (text.Length > 0) text += " | ";
                    text += b.UnlimitedAmmo ? "INF" : b.IsReloading ? ".." : b.Ammo.ToString();
                    anyReloading |= b.IsReloading;
                    anyEmpty |= !b.IsReloading && b.Ammo == 0;
                }
                ammoText.text = text;
                ammoText.color = anyEmpty ? Warning : anyReloading ? Amber : Color.white;
            }
            UpdateHint();
        }

        void OnReloadStateChanged(bool reloading) => RefreshAmmo();
        void OnHeldStateChanged(bool held) => UpdateHint();

        void UpdateHint()
        {
            if (hintText == null) return;
            bool playing = gameManager != null && (gameManager.State == GameState.Playing || gameManager.State == GameState.Countdown);
            if (!playing || blasters == null) { hintText.SetText(""); return; }

            int held = 0;
            string empty = null;
            bool reloading = false;
            foreach (var b in blasters)
            {
                if (b == null || !b.IsHeld) continue;
                held++;
                if (b.IsReloading) reloading = true;
                else if (b.Ammo == 0) empty = b.HeldHand == Hand.Left ? "LEFT GUN EMPTY - PRESS X / Y" : "RIGHT GUN EMPTY - PRESS A / B";
            }

            if (held == 0) { hintText.SetText("GRAB A BLASTER (GRIP) - ONE FOR EACH HAND!"); hintText.color = Amber; }
            else if (gameManager.IsBeatRush) { hintText.SetText("SHOOT WHEN THE RING CLOSES - ON THE BEAT!"); hintText.color = new Color(1f, 0.45f, 0.85f); }
            else if (empty != null) { hintText.SetText(empty); hintText.color = Warning; }
            else if (reloading) { hintText.SetText("RELOADING..."); hintText.color = Amber; }
            else { hintText.SetText("TRIGGER: FIRE    A/B or X/Y: RELOAD THAT HAND"); hintText.color = new Color(1f, 1f, 1f, 0.6f); }
        }

        void OnComboBonus(int combo, int bonus)
        {
            ShowWallMessage("COMBO x" + combo + "!  +" + bonus, Amber, 1.2f);
            if (audioManager != null) audioManager.Play2D(Sfx.Combo, 0.8f);
        }

        void OnComboBroken()
        {
            if (gameManager != null && gameManager.IsPlaying) ShowWallMessage("COMBO LOST", Warning, 0.8f);
        }

        void ShowResults()
        {
            if (scoreManager == null || gameManager == null) return;
            var mode = gameManager.CurrentMode;
            int score = scoreManager.Score;
            // Beat Rush keeps a best score per song.
            string key = BestScoreKeyPrefix + mode.id + (gameManager.IsBeatRush && beatRush != null ? "." + beatRush.SongName : "");
            int best = PlayerPrefs.GetInt(key, 0);
            bool newBest = score > best;
            if (newBest)
            {
                best = score;
                PlayerPrefs.SetInt(key, best);
                PlayerPrefs.Save();
            }

            if (finalLabelText != null)
                finalLabelText.text = gameManager.IsBeatRush && beatRush != null
                    ? "BEAT RUSH  -  " + beatRush.SongName
                    : mode.displayName + "  -  FINAL SCORE";
            if (finalScoreText != null) finalScoreText.SetText("{0}", score);
            bool beat = gameManager.IsBeatRush && rhythmScoring != null;
            if (resultsText != null && beat)
            {
                resultsText.text =
                    "Targets hit<pos=62%><b>" + scoreManager.TargetsHit + "</b>   <size=80%>(" + scoreManager.Accuracy.ToString("0") + "% of shots)</size>\n" +
                    "<color=#5CF2FF>Perfect</color><pos=62%><b>" + rhythmScoring.PerfectHits + "</b>\n" +
                    "<color=#6CFF7A>Good</color><pos=62%><b>" + rhythmScoring.GoodHits + "</b>\n" +
                    "<color=#FFD24A>Okay</color><pos=62%><b>" + rhythmScoring.OkayHits + "</b>\n" +
                    "Normal<pos=62%><b>" + rhythmScoring.NormalHits + "</b>\n" +
                    "Rhythm accuracy<pos=62%><b>" + rhythmScoring.RhythmAccuracy.ToString("0") + "%</b>\n" +
                    "Perfect streak<pos=62%><b>" + rhythmScoring.BestPerfectStreak + "</b>   <size=80%>combo " + scoreManager.BestCombo + "</size>";
            }
            else if (resultsText != null)
            {
                resultsText.text =
                    "Shots fired<pos=70%><b>" + scoreManager.ShotsFired + "</b>\n" +
                    "Targets hit<pos=70%><b>" + scoreManager.TargetsHit + "</b>\n" +
                    "Accuracy<pos=70%><b>" + scoreManager.Accuracy.ToString("0") + "%</b>\n" +
                    "Highest combo<pos=70%><b>" + scoreManager.BestCombo + "</b>\n" +
                    "Targets missed<pos=70%><b>" + scoreManager.TargetsMissed + "</b>\n" +
                    "Penalty hits<pos=70%><b>" + scoreManager.PenaltyHits + "</b>";
            }
            if (rankText != null)
            {
                // Rank thresholds scale with round length so both modes are graded fairly.
                float k = mode.duration / 60f * (beat ? 2f : 1f); // rhythm bonuses roughly double Beat Rush scores
                string rank = score >= 600 * k ? "S" : score >= 400 * k ? "A" : score >= 250 * k ? "B" : score >= 120 * k ? "C" : "D";
                rankText.SetText("RANK " + rank);
            }
            if (bestScoreText != null)
                bestScoreText.text = newBest ? "<color=#FFD24A>NEW " + mode.displayName + " BEST!</color>" : mode.displayName + " best: " + best;
        }

        void ShowWallMessage(string message, Color color, float duration)
        {
            if (wallMessageText == null) return;
            wallMessageText.text = message;
            wallMessageText.color = color;
            wallMessageText.gameObject.SetActive(true);
            messageHideTime = duration > 0f ? Time.time + duration : -1f;
        }

        void Update()
        {
            if (messageHideTime > 0f && Time.time >= messageHideTime)
            {
                messageHideTime = -1f;
                if (wallMessageText != null) wallMessageText.gameObject.SetActive(false);
            }
        }

        static void SetActive(GameObject go, bool active)
        {
            if (go != null && go.activeSelf != active) go.SetActive(active);
        }
    }
}

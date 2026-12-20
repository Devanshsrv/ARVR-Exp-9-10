using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRTargetRush
{
    /// <summary>
    /// Beat Test / debug panel for Beat Rush. Shows the rhythm clock's state so you can confirm the system works:
    /// BPM, beat number, beat interval, music time (DSP song clock and the AudioSource's own position), next beat time,
    /// the last target's spawn time and intended hit time, beat-event timing error, the last shot's error and grade,
    /// plus a metronome dot that flashes on every beat and a short log of recent beats.
    /// Toggle with the DEBUG button on the Song Setup screen (remembered), or the Inspector. Off = zero cost.
    /// </summary>
    public class BeatDebugOverlay : MonoBehaviour
    {
        const string PrefKey = "BeatRush.Debug";

        [SerializeField] BeatManager beatManager;
        [SerializeField] BeatRushController beatRush;
        [SerializeField] RhythmScoring rhythmScoring;
        [SerializeField] GameManager gameManager;
        [SerializeField] GameObject panelRoot;
        [SerializeField] TextMeshProUGUI statsText;
        [SerializeField] TextMeshProUGUI logText;
        [SerializeField] Image metronomeDot;
        [SerializeField] TextMeshProUGUI beatNumberText;
        [SerializeField] float refreshRate = 12f;

        static readonly Color DotIdle = new Color(1f, 1f, 1f, 0.12f);
        static readonly Color DotBeat = new Color(1f, 0.3f, 0.8f, 1f);
        static readonly Color DotDownbeat = new Color(0.3f, 1f, 1f, 1f);

        readonly StringBuilder sb = new StringBuilder(1024);
        readonly StringBuilder logSb = new StringBuilder(512);
        float nextRefresh;
        float flash;
        Color flashColor;

        public bool DebugEnabled { get; private set; }

        void Awake()
        {
            DebugEnabled = PlayerPrefs.GetInt(PrefKey, 0) == 1;
            if (panelRoot != null) panelRoot.SetActive(false);
        }

        void OnEnable()
        {
            if (beatManager != null) beatManager.OnBeat += HandleBeat;
        }

        void OnDisable()
        {
            if (beatManager != null) beatManager.OnBeat -= HandleBeat;
        }

        public void SetDebugEnabled(bool on)
        {
            DebugEnabled = on;
            PlayerPrefs.SetInt(PrefKey, on ? 1 : 0);
            PlayerPrefs.Save();
            if (!on && panelRoot != null) panelRoot.SetActive(false);
        }

        void HandleBeat(int beat)
        {
            if (!DebugEnabled) return;
            flash = 1f;
            flashColor = beat % 4 == 0 ? DotDownbeat : DotBeat;
            if (beatNumberText != null) beatNumberText.SetText("{0}", beat);
        }

        bool ShouldShow()
        {
            if (!DebugEnabled || beatManager == null) return false;
            if (beatManager.IsRunning) return true; // preview or round
            return gameManager != null && gameManager.IsBeatRush && gameManager.State != GameState.Ready;
        }

        void Update()
        {
            bool show = ShouldShow();
            if (panelRoot != null && panelRoot.activeSelf != show) panelRoot.SetActive(show);
            if (!show) return;

            if (metronomeDot != null)
            {
                flash = Mathf.Max(0f, flash - Time.deltaTime * 6f);
                metronomeDot.color = Color.Lerp(DotIdle, flashColor, flash);
                metronomeDot.rectTransform.localScale = Vector3.one * (1f + 0.5f * flash);
            }

            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 1f / refreshRate;
            RefreshText();
        }

        void RefreshText()
        {
            var bm = beatManager;
            sb.Clear();
            sb.Append("<b>BEAT TEST / DEBUG</b>   ").Append(bm.IsPreview ? "<color=#FFD24A>PREVIEW</color>" : bm.IsRunning ? "<color=#6CFF7A>PLAYING</color>" : "<color=#FF6B5C>STOPPED</color>").Append('\n');
            sb.Append("BPM <b>").Append(bm.Bpm.ToString("0.#")).Append("</b>   interval <b>").Append(Ms(bm.BeatInterval)).Append(" ms</b>   offset ").Append(Ms(bm.Offset)).Append(" ms\n");
            sb.Append("Beat #<b>").Append(bm.CurrentBeat).Append("</b>   phase ").Append(bm.BeatPhase.ToString("0.00")).Append('\n');
            double song = bm.SongTime;
            double src = bm.MusicSourceTime;
            sb.Append("Music time (DSP clock)  <b>").Append(S(song)).Append(" s</b>\n");
            sb.Append("Music time (AudioSource) ").Append(S(src)).Append(" s   drift ").Append(SignedMs(src - song)).Append(" ms\n");
            sb.Append("Next beat at <b>").Append(S(bm.NextBeatTime)).Append(" s</b>  (in ").Append(Ms(bm.NextBeatTime - song)).Append(" ms)\n");
            sb.Append("Beat event error  <b>").Append(SignedMs(bm.LastBeatJitter)).Append(" ms</b>  (actual - scheduled)\n");

            if (beatRush != null && beatRush.RoundActive)
            {
                sb.Append("\n<color=#FF5CC8>SPAWN</color>  every ").Append(beatRush.BeatsPerTarget).Append(" beat(s), lead ").Append(beatRush.LeadBeats)
                  .Append(" beat(s), life ").Append(beatRush.TargetLifetime.ToString("0.00")).Append(" s\n");
                if (beatRush.LastSpawnBeat >= 0)
                {
                    sb.Append("Last spawn: beat #").Append(beatRush.LastSpawnBeat).Append(" at ").Append(S(beatRush.LastSpawnScheduledTime))
                      .Append(" s (actual ").Append(SignedMs(beatRush.LastSpawnActualTime - beatRush.LastSpawnScheduledTime)).Append(" ms)\n");
                    sb.Append("Intended hit: beat #<b>").Append(beatRush.LastHitBeat).Append("</b> at <b>").Append(S(beatRush.LastHitTime)).Append(" s</b>\n");
                }
                sb.Append("Spawned ").Append(beatRush.SpawnedCount).Append("   skipped (full / too late) ").Append(beatRush.SkippedCount).Append('\n');
            }

            if (rhythmScoring != null && !double.IsNaN(rhythmScoring.LastShotTime))
            {
                sb.Append("\n<color=#5CF2FF>LAST HIT</color>  shot ").Append(S(rhythmScoring.LastShotTime)).Append(" s  vs beat #")
                  .Append(rhythmScoring.LastShotIntendedBeat).Append(" ").Append(S(rhythmScoring.LastShotIntendedTime)).Append(" s\n");
                sb.Append("Error <b>").Append(SignedMs(rhythmScoring.LastShotOffset)).Append(" ms</b>  -> <b>").Append(rhythmScoring.LastGrade.ToString().ToUpperInvariant()).Append("</b>  (-early / +late)\n");
            }
            if (statsText != null) statsText.SetText(sb);

            if (logText != null)
            {
                logSb.Clear();
                logSb.Append("<b>Recent beats</b>  (# / actual / scheduled / error)\n");
                for (int i = 0; i < bm.BeatLogCount; i++)
                {
                    bm.GetBeatLog(i, out int beat, out double actual, out double expected);
                    logSb.Append('#').Append(beat).Append("   ").Append(S(actual)).Append("   ").Append(S(expected)).Append("   ").Append(SignedMs(actual - expected)).Append(" ms\n");
                }
                logText.SetText(logSb);
            }
        }

        static string S(double seconds) => seconds.ToString("0.000");
        static string Ms(double seconds) => (seconds * 1000.0).ToString("0");
        static string SignedMs(double seconds) => (seconds >= 0 ? "+" : "") + (seconds * 1000.0).ToString("0.0");
    }
}

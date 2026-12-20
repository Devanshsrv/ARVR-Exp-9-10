using UnityEngine;

namespace VRTargetRush
{
    public enum BeatDensity { Relaxed, Normal, Intense }
    public enum BeatDifficulty { Easy, Normal, Hard }

    /// <summary>Everything the player chose on the Song Setup screen.</summary>
    public class BeatRushSettings
    {
        public SongEntry Song;
        public AudioClip Clip;
        public float Bpm = 120f;
        public int OffsetMs;
        public BeatDensity Density = BeatDensity.Normal;
        public BeatDifficulty Difficulty = BeatDifficulty.Normal;
        /// <summary>How many beats before its hit beat a target appears.</summary>
        public int LeadBeats = 2;
        /// <summary>Total target lifetime in beats; 0 = automatic (lead time + a grace period by difficulty).</summary>
        public int LifetimeBeats;
        /// <summary>Session length in seconds; 0 = play the full song.</summary>
        public float DurationSeconds = 90f;

        public static int BeatsPerTarget(BeatDensity d) => d == BeatDensity.Relaxed ? 4 : d == BeatDensity.Normal ? 2 : 1;
    }

    /// <summary>
    /// Turns the Song Setup choices into a playable level - no authored targets or timestamps.
    /// Schedule: the player should hit a target on every Nth beat (N = density). Each target is spawned
    /// <see cref="LeadBeats"/> beats earlier, at a stationary spawn point, and carries its intended hit beat/time so
    /// rhythm scoring measures the shot against that beat (not just "the nearest beat").
    /// Beat Rush rules applied here: stationary targets only, unlimited ammo, no reloading.
    /// </summary>
    public class BeatRushController : MonoBehaviour
    {
        public const string ModeId = "beatrush";

        [SerializeField] GameManager gameManager;
        [SerializeField] BeatManager beatManager;
        [SerializeField] TargetSpawner spawner;
        [SerializeField] RhythmScoring rhythmScoring;
        [SerializeField] BlasterController[] blasters;
        [Tooltip("Never schedule hit beats closer together than this, whatever the BPM / density.")]
        [SerializeField] float minSecondsBetweenTargets = 0.4f;
        [Tooltip("Targets always appear at least this long before their hit beat (lead beats are raised if needed).")]
        [SerializeField] float minLeadSeconds = 0.75f;
        [Tooltip("A target is only spawned if at least this much time remains before its hit beat.")]
        [SerializeField] float minReactionSeconds = 0.35f;
        [Tooltip("Beat Rush targets use spawn points within this distance (m) of the player when available.")]
        [SerializeField] float maxSpawnDistance = 9.5f;

        public BeatRushSettings Settings { get; private set; }
        public bool HasLevel => Settings != null && Settings.Clip != null;
        public string SongName => Settings?.Song != null ? Settings.Song.DisplayName : "";
        public bool IsSongRunning => beatManager != null && beatManager.IsRunning && !beatManager.IsPreview;
        public double SongTime => beatManager != null ? beatManager.SongTime : 0;
        public bool RoundActive => roundActive;
        public int BeatsPerTarget { get; private set; } = 2;
        public int LeadBeats { get; private set; } = 2;
        public float TargetLifetime { get; private set; } = 3f;

        // ---- debug info about the most recent spawn
        public int LastSpawnBeat { get; private set; } = -1;
        public double LastSpawnScheduledTime { get; private set; }
        public double LastSpawnActualTime { get; private set; }
        public int LastHitBeat { get; private set; } = -1;
        public double LastHitTime { get; private set; }
        public int SpawnedCount { get; private set; }
        public int SkippedCount { get; private set; }

        DifficultyStage stage;
        bool roundActive;

        void OnEnable()
        {
            if (beatManager != null) beatManager.OnBeat += HandleBeat;
        }

        void OnDisable()
        {
            if (beatManager != null) beatManager.OnBeat -= HandleBeat;
        }

        public void Configure(BeatRushSettings settings) => Settings = settings;

        /// <summary>Round length: the chosen duration, but never past the end of the song.</summary>
        public float SessionDuration
        {
            get
            {
                if (!HasLevel) return 60f;
                float songLen = Settings.Clip.length;
                return Settings.DurationSeconds > 0f ? Mathf.Min(Settings.DurationSeconds, songLen) : songLen;
            }
        }

        /// <summary>Lead beats actually used for a BPM (raised so the lead is at least minLeadSeconds).</summary>
        public int EffectiveLeadBeats(float bpm, int requested)
        {
            double interval = 60.0 / bpm;
            int lead = Mathf.Max(1, requested);
            while (lead * interval < minLeadSeconds) lead++;
            return lead;
        }

        // ---------------------------------------------------------------- GameManager hooks

        public void PrepareRound()
        {
            StopSong();
            if (!HasLevel) return;
            double interval = 60.0 / Settings.Bpm;

            BeatsPerTarget = BeatRushSettings.BeatsPerTarget(Settings.Density);
            while (BeatsPerTarget * interval < minSecondsBetweenTargets) BeatsPerTarget *= 2; // keep fast songs sane

            LeadBeats = EffectiveLeadBeats(Settings.Bpm, Settings.LeadBeats);
            float lead = (float)(LeadBeats * interval);
            // Grace after the hit beat: long enough to cover the OKAY window and land late shots.
            float grace = Settings.Difficulty == BeatDifficulty.Easy ? Mathf.Max(0.8f, (float)(2 * interval))
                        : Settings.Difficulty == BeatDifficulty.Normal ? Mathf.Max(0.5f, (float)interval)
                        : Mathf.Max(0.4f, (float)(0.75 * interval));
            float total = Settings.LifetimeBeats > 0 ? (float)(Settings.LifetimeBeats * interval) : lead + grace;
            TargetLifetime = Mathf.Clamp(Mathf.Max(total, lead + 0.4f), 1f, 10f);

            stage = BuildStage(Settings.Difficulty);
            if (spawner != null) spawner.SetExternalTiming(true);
            SetBlasterRules(true);
            if (rhythmScoring != null) rhythmScoring.BeginRound();
            LastSpawnBeat = LastHitBeat = -1;
            SpawnedCount = SkippedCount = 0;
            roundActive = true;
        }

        /// <summary>Schedules the music so it starts exactly when the countdown reaches GO.</summary>
        public void ScheduleSong(double startDelay)
        {
            if (!HasLevel || beatManager == null) return;
            beatManager.MetronomeEnabled = false;
            beatManager.Play(Settings.Clip, Settings.Bpm, Settings.OffsetMs / 1000.0, startDelay, SessionDuration, false);
        }

        public void EndRound()
        {
            roundActive = false;
            StopSong();
            if (rhythmScoring != null) rhythmScoring.EndRound();
        }

        /// <summary>Leaving Beat Rush for another mode: restore the normal spawner timer and weapon rules.</summary>
        public void Deactivate()
        {
            EndRound();
            if (spawner != null) spawner.SetExternalTiming(false);
            SetBlasterRules(false);
        }

        void SetBlasterRules(bool beatRush)
        {
            if (blasters == null) return;
            foreach (var b in blasters)
                if (b != null) b.SetUnlimitedAmmo(beatRush);
        }

        void StopSong()
        {
            if (beatManager != null && beatManager.IsRunning) beatManager.Stop();
        }

        /// <summary>On beat b, spawn the target whose hit beat is b + LeadBeats (if that beat is on the density grid).</summary>
        void HandleBeat(int beat)
        {
            if (!roundActive || beatManager.IsPreview || gameManager == null) return;
            if (gameManager.State != GameState.Playing) return;

            int hitBeat = beat + LeadBeats;
            if (hitBeat % BeatsPerTarget != 0) return;
            double hitTime = beatManager.BeatTime(hitBeat);
            if (hitTime > SessionDuration - 0.05) return; // its beat would come after the level ends
            // If this beat event arrived late (frame hitch), don't spawn a target the player can no longer hit on time.
            if (hitTime - beatManager.SongTime < minReactionSeconds) { SkippedCount++; return; }

            if (spawner.SpawnExternal(stage, TargetLifetime, maxSpawnDistance, out Target t))
            {
                double scheduled = beatManager.BeatTime(beat);
                t.SetRhythmCue(hitBeat, scheduled, hitTime);
                LastSpawnBeat = beat;
                LastSpawnScheduledTime = scheduled;
                LastSpawnActualTime = beatManager.SongTime;
                LastHitBeat = hitBeat;
                LastHitTime = hitTime;
                SpawnedCount++;
            }
            else SkippedCount++;
        }

        /// <summary>Beat Rush stages: stationary only (movingChance 0); difficulty changes target mix and max count.</summary>
        static DifficultyStage BuildStage(BeatDifficulty d)
        {
            switch (d)
            {
                case BeatDifficulty.Easy:
                    return new DifficultyStage { name = "Easy", maxActiveTargets = 6, movingChance = 0f, normalWeight = 8f, precisionWeight = 1f, bonusWeight = 0.6f, penaltyWeight = 0.2f };
                case BeatDifficulty.Hard:
                    return new DifficultyStage { name = "Hard", maxActiveTargets = 8, movingChance = 0f, normalWeight = 4f, precisionWeight = 4.5f, bonusWeight = 1f, penaltyWeight = 1.2f };
                default:
                    return new DifficultyStage { name = "Normal", maxActiveTargets = 7, movingChance = 0f, normalWeight = 6f, precisionWeight = 3f, bonusWeight = 0.8f, penaltyWeight = 0.7f };
            }
        }
    }
}

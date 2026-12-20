using System;
using System.Collections;
using UnityEngine;

namespace VRTargetRush
{
    public enum GameState { Ready, Countdown, Playing, GameOver }

    /// <summary>A playable mode: round length plus its own difficulty curve.</summary>
    [Serializable]
    public class GameModeConfig
    {
        public string id = "classic";
        public string displayName = "CLASSIC";
        [Min(10f)] public float duration = 60f;
        [Tooltip("Ordered by startTime. Interval / lifetime blend smoothly towards the next stage.")]
        public DifficultyStage[] stages;
    }

    /// <summary>
    /// Owns the round lifecycle: Ready -> Countdown -> Playing -> GameOver -> (restart) Countdown...
    /// The round timer runs here, in Update, only while Playing, so a restart can never create a second timer.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class GameManager : MonoBehaviour
    {
        static GameManager instance;

        /// <summary>Scene singleton. Re-resolves itself if the static was reset (e.g. editor recompile in play mode).</summary>
        public static GameManager Instance
        {
            get
            {
                if (instance == null) instance = FindObjectOfType<GameManager>();
                return instance;
            }
            private set => instance = value;
        }

        [Header("Round")]
        [SerializeField] int countdownSeconds = 3;
        [SerializeField] GameModeConfig[] modes =
        {
            new GameModeConfig
            {
                id = "classic", displayName = "CLASSIC", duration = 60f,
                stages = new[]
                {
                    new DifficultyStage { name = "Warm-up", startTime = 0f, spawnInterval = 1.5f, targetLifetime = 4.0f, maxActiveTargets = 3, movingChance = 0f, normalWeight = 8f, precisionWeight = 1.5f, bonusWeight = 0f, penaltyWeight = 0.5f },
                    new DifficultyStage { name = "Speed up", startTime = 20f, spawnInterval = 1.05f, targetLifetime = 3.2f, maxActiveTargets = 4, movingChance = 0.3f, normalWeight = 6f, precisionWeight = 3f, bonusWeight = 0.6f, penaltyWeight = 1.2f },
                    new DifficultyStage { name = "Final rush", startTime = 40f, spawnInterval = 0.75f, targetLifetime = 2.5f, maxActiveTargets = 5, movingChance = 0.5f, normalWeight = 5f, precisionWeight = 4f, bonusWeight = 1.2f, penaltyWeight = 1.6f },
                },
            },
            new GameModeConfig
            {
                id = "endurance", displayName = "ENDURANCE", duration = 180f,
                stages = new[]
                {
                    new DifficultyStage { name = "Warm-up", startTime = 0f, spawnInterval = 1.2f, targetLifetime = 3.5f, maxActiveTargets = 4, movingChance = 0.15f, normalWeight = 6f, precisionWeight = 2f, bonusWeight = 0.3f, penaltyWeight = 1f },
                    new DifficultyStage { name = "Heating up", startTime = 30f, spawnInterval = 0.9f, targetLifetime = 3.0f, maxActiveTargets = 5, movingChance = 0.35f, moveSpeedMultiplier = 1.15f, normalWeight = 5f, precisionWeight = 3f, bonusWeight = 0.6f, penaltyWeight = 1.5f },
                    new DifficultyStage { name = "Overdrive", startTime = 75f, spawnInterval = 0.65f, targetLifetime = 2.5f, maxActiveTargets = 6, movingChance = 0.5f, moveSpeedMultiplier = 1.3f, normalWeight = 4f, precisionWeight = 4f, bonusWeight = 1f, penaltyWeight = 2f },
                    new DifficultyStage { name = "Frenzy", startTime = 120f, spawnInterval = 0.5f, targetLifetime = 2.1f, maxActiveTargets = 7, movingChance = 0.65f, moveSpeedMultiplier = 1.45f, normalWeight = 3.5f, precisionWeight = 4.5f, bonusWeight = 1.3f, penaltyWeight = 2.4f },
                    new DifficultyStage { name = "Final rush", startTime = 160f, spawnInterval = 0.4f, targetLifetime = 1.8f, maxActiveTargets = 8, movingChance = 0.75f, moveSpeedMultiplier = 1.6f, normalWeight = 3f, precisionWeight = 5f, bonusWeight = 1.6f, penaltyWeight = 2.8f },
                },
            },
            // Beat Rush: duration and spawning come from the Song Setup screen (BeatRushController), not from stages.
            new GameModeConfig { id = BeatRushController.ModeId, displayName = "BEAT RUSH", duration = 90f, stages = new DifficultyStage[0] },
        };

        [Header("Systems")]
        [SerializeField] ScoreManager scoreManager;
        [SerializeField] TargetSpawner targetSpawner;
        [SerializeField] BlasterController[] blasters;
        [SerializeField] BeatRushController beatRush;

        public GameState State { get; private set; } = GameState.Ready;
        public bool IsBeatRush => CurrentMode.id == BeatRushController.ModeId;
        public BeatRushController BeatRush => beatRush;
        public bool IsPlaying => State == GameState.Playing;
        public GameModeConfig CurrentMode => modes[currentModeIndex];
        public int CurrentModeIndex => currentModeIndex;
        public int ModeCount => modes.Length;
        public float RoundDuration => CurrentMode.duration;
        public float TimeRemaining { get; private set; }
        public float ElapsedTime => RoundDuration - TimeRemaining;
        public ScoreManager Score => scoreManager;
        public BlasterController[] Blasters => blasters;

        /// <summary>Raised whenever the state changes.</summary>
        public event Action<GameState> StateChanged;
        /// <summary>Raised during the countdown with 3, 2, 1 and finally 0 (= GO).</summary>
        public event Action<int> CountdownTick;
        /// <summary>Raised once per whole second of round time remaining while playing.</summary>
        public event Action<int> SecondTick;

        Coroutine countdownRoutine;
        int lastWholeSecond;
        int currentModeIndex;

        void Awake()
        {
            if (instance != null && instance != this)
            {
                Debug.LogWarning("[VRTargetRush] Duplicate GameManager destroyed.", this);
                Destroy(gameObject);
                return;
            }
            Instance = this;
            TimeRemaining = RoundDuration;
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        public GameModeConfig GetMode(int index) => modes[Mathf.Clamp(index, 0, modes.Length - 1)];

        public int IndexOfMode(string id)
        {
            for (int i = 0; i < modes.Length; i++)
                if (modes[i].id == id) return i;
            return -1;
        }

        /// <summary>Starts a round in the given mode. Ignored while a round is running.</summary>
        public void StartGame(int modeIndex)
        {
            if (State == GameState.Countdown || State == GameState.Playing) return;
            int index = Mathf.Clamp(modeIndex, 0, modes.Length - 1);
            if (modes[index].id == BeatRushController.ModeId && (beatRush == null || !beatRush.HasLevel))
            {
                Debug.LogWarning("[VRTargetRush] Beat Rush needs a song - create a level from the Song Setup menu first.");
                return;
            }
            currentModeIndex = index;
            ResetRound();
            countdownRoutine = StartCoroutine(CountdownRoutine());
        }

        /// <summary>Replays the current mode (Play Again).</summary>
        public void StartGame() => StartGame(currentModeIndex);

        /// <summary>Returns to the start menu without playing.</summary>
        public void ReturnToMenu()
        {
            if (State == GameState.Playing || State == GameState.Countdown) return;
            ResetRound();
            if (beatRush != null) beatRush.Deactivate();
            SetState(GameState.Ready);
        }

        void ResetRound()
        {
            if (countdownRoutine != null)
            {
                StopCoroutine(countdownRoutine);
                countdownRoutine = null;
            }
            if (targetSpawner != null)
            {
                targetSpawner.StopSpawning(true);
                targetSpawner.SetStages(CurrentMode.stages);
            }
            if (scoreManager != null) scoreManager.ResetStats();
            if (blasters != null)
                foreach (var b in blasters)
                    if (b != null) b.ResetWeapon();
            if (beatRush != null)
            {
                if (IsBeatRush)
                {
                    CurrentMode.duration = beatRush.SessionDuration; // chosen preset, clamped to the song length
                    beatRush.PrepareRound();
                }
                else beatRush.Deactivate();
            }
            TimeRemaining = RoundDuration;
            lastWholeSecond = Mathf.CeilToInt(RoundDuration);
        }

        IEnumerator CountdownRoutine()
        {
            SetState(GameState.Countdown);
            // Beat Rush: the music is scheduled on the DSP clock to start exactly when the countdown says GO.
            if (IsBeatRush && beatRush != null) beatRush.ScheduleSong(countdownSeconds);
            var wait = new WaitForSeconds(1f);
            for (int i = countdownSeconds; i > 0; i--)
            {
                CountdownTick?.Invoke(i);
                yield return wait;
            }
            CountdownTick?.Invoke(0);
            countdownRoutine = null;
            SetState(GameState.Playing);
            if (targetSpawner != null) targetSpawner.BeginSpawning();
        }

        void Update()
        {
            if (State != GameState.Playing) return;

            if (IsBeatRush && beatRush != null)
            {
                // Round time follows the song clock, so the round ends in sync with the music (or when it ends).
                TimeRemaining = beatRush.IsSongRunning
                    ? Mathf.Max(0f, RoundDuration - (float)System.Math.Max(0.0, beatRush.SongTime))
                    : 0f;
            }
            else TimeRemaining -= Time.deltaTime;
            int whole = Mathf.Max(0, Mathf.CeilToInt(TimeRemaining));
            if (whole != lastWholeSecond)
            {
                lastWholeSecond = whole;
                SecondTick?.Invoke(whole);
            }

            if (TimeRemaining <= 0f)
            {
                TimeRemaining = 0f;
                EndGame();
            }
        }

        /// <summary>Ends the round: stops spawning, clears targets, disables shooting (via state) and shows results.</summary>
        public void EndGame()
        {
            if (State != GameState.Playing) return;
            if (targetSpawner != null) targetSpawner.StopSpawning(true);
            if (IsBeatRush && beatRush != null) beatRush.EndRound();
            SetState(GameState.GameOver);
        }

        void SetState(GameState newState)
        {
            State = newState;
            StateChanged?.Invoke(newState);
        }
    }
}

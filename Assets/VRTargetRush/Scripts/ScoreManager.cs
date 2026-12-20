using System;
using UnityEngine;

namespace VRTargetRush
{
    /// <summary>
    /// Score, round statistics and the combo system.
    /// Combo: every consecutive hit on a positive target adds 1. A miss, a penalty hit or a positive
    /// target expiring resets it. Every <see cref="comboBonusInterval"/> hits awards bonus points.
    /// </summary>
    public class ScoreManager : MonoBehaviour
    {
        [SerializeField] int comboDisplayThreshold = 3;
        [SerializeField] int comboBonusInterval = 5;
        [SerializeField] int comboBonusPoints = 25;
        [SerializeField] bool clampScoreAtZero = true;

        public int Score { get; private set; }
        public int ShotsFired { get; private set; }
        /// <summary>Hits on positive (non-penalty) targets.</summary>
        public int TargetsHit { get; private set; }
        public int PenaltyHits { get; private set; }
        /// <summary>Positive targets that expired without being shot.</summary>
        public int TargetsMissed { get; private set; }
        /// <summary>Shots that hit no target at all.</summary>
        public int ShotsMissed { get; private set; }
        public int Combo { get; private set; }
        public int BestCombo { get; private set; }

        public int ComboDisplayThreshold => comboDisplayThreshold;

        /// <summary>Percentage of shots that hit a positive target. Safe when no shots were fired.</summary>
        public float Accuracy => ShotsFired > 0 ? 100f * TargetsHit / ShotsFired : 0f;

        public event Action StatsChanged;
        /// <summary>Raised with the current combo when it reaches a bonus milestone.</summary>
        public event Action<int, int> ComboBonusAwarded;
        /// <summary>Raised when an active combo (>= display threshold) is lost.</summary>
        public event Action ComboBroken;

        public void ResetStats()
        {
            Score = ShotsFired = TargetsHit = PenaltyHits = TargetsMissed = ShotsMissed = Combo = BestCombo = 0;
            StatsChanged?.Invoke();
        }

        public void RegisterShot()
        {
            ShotsFired++;
            StatsChanged?.Invoke();
        }

        /// <summary>Applies a target hit and returns the total points awarded (including any combo bonus).</summary>
        public int RegisterTargetHit(Target target, out int comboBonus)
        {
            comboBonus = 0;
            if (target == null) return 0;

            int points = target.ScoreValue;
            if (target.IsPenalty)
            {
                PenaltyHits++;
                BreakCombo();
            }
            else
            {
                TargetsHit++;
                Combo++;
                if (Combo > BestCombo) BestCombo = Combo;
                if (comboBonusInterval > 0 && Combo % comboBonusInterval == 0)
                {
                    comboBonus = comboBonusPoints;
                    points += comboBonus;
                    ComboBonusAwarded?.Invoke(Combo, comboBonus);
                }
            }

            AddScore(points);
            StatsChanged?.Invoke();
            return points;
        }

        /// <summary>Adds extra points on top of a hit (e.g. Beat Rush rhythm bonus).</summary>
        public void AddBonusPoints(int points)
        {
            if (points == 0) return;
            AddScore(points);
            StatsChanged?.Invoke();
        }

        public void RegisterMiss()
        {
            ShotsMissed++;
            BreakCombo();
            StatsChanged?.Invoke();
        }

        public void RegisterTargetExpired(Target target)
        {
            // Letting a penalty target expire is the correct play, so it is not counted against the player.
            if (target == null || target.IsPenalty) return;
            TargetsMissed++;
            BreakCombo();
            StatsChanged?.Invoke();
        }

        void AddScore(int delta)
        {
            Score += delta;
            if (clampScoreAtZero && Score < 0) Score = 0;
        }

        void BreakCombo()
        {
            if (Combo >= comboDisplayThreshold) ComboBroken?.Invoke();
            Combo = 0;
        }
    }
}

using System;
using UnityEngine;

namespace VRTargetRush
{
    public enum RhythmGrade { None, Normal, Okay, Good, Perfect }

    /// <summary>
    /// Grades successful hits by how close the shot was to the nearest beat and adds the rhythm bonus on top of the
    /// normal target score (via ScoreManager). The shot time is captured by the blaster at the moment it fires.
    /// Penalty targets and misses never get a rhythm grade.
    /// </summary>
    public class RhythmScoring : MonoBehaviour
    {
        [SerializeField] BeatManager beatManager;
        [SerializeField] ScoreManager scoreManager;

        [Header("Timing windows (seconds from the nearest beat)")]
        [SerializeField] float perfectWindow = 0.10f;
        [SerializeField] float goodWindow = 0.20f;
        [SerializeField] float okayWindow = 0.30f;

        [Header("Rhythm bonus (added to the target's score)")]
        [SerializeField] int perfectBonus = 50;
        [SerializeField] int goodBonus = 25;
        [SerializeField] int okayBonus = 10;
        [SerializeField] int normalBonus = 0;

        public int PerfectHits { get; private set; }
        public int GoodHits { get; private set; }
        public int OkayHits { get; private set; }
        public int NormalHits { get; private set; }
        public int RhythmBonusTotal { get; private set; }
        public int BestPerfectStreak { get; private set; }
        public int TotalGraded => PerfectHits + GoodHits + OkayHits + NormalHits;

        // ---- debug info about the most recent graded shot
        public double LastShotTime { get; private set; } = double.NaN;
        public double LastShotIntendedTime { get; private set; }
        public int LastShotIntendedBeat { get; private set; } = -1;
        public double LastShotOffset { get; private set; }
        public RhythmGrade LastGrade { get; private set; }

        /// <summary>Weighted timing accuracy: Perfect 100%, Good 66%, Okay 33%, Normal 0%.</summary>
        public float RhythmAccuracy => TotalGraded > 0
            ? (PerfectHits * 1f + GoodHits * 0.66f + OkayHits * 0.33f) * 100f / TotalGraded
            : 0f;

        /// <summary>True while a Beat Rush round is running (not while previewing in the menu).</summary>
        public bool IsActive => roundActive && beatManager != null && beatManager.IsRunning && !beatManager.IsPreview;

        /// <summary>Raised for every graded hit: grade, bonus points, signed offset from the beat (s).</summary>
        public event Action<RhythmGrade, int, double> OnRhythmHit;

        bool roundActive;
        int perfectStreak;

        public void BeginRound()
        {
            ResetStats();
            roundActive = true;
        }

        public void EndRound() => roundActive = false;

        public void ResetStats()
        {
            PerfectHits = GoodHits = OkayHits = NormalHits = RhythmBonusTotal = BestPerfectStreak = perfectStreak = 0;
            LastShotTime = double.NaN;
            LastShotIntendedBeat = -1;
            LastGrade = RhythmGrade.None;
        }

        /// <summary>Song time "now" - called by the blaster at the instant it fires.</summary>
        public double CaptureShotTime() => IsActive ? beatManager.SongTime : double.NaN;

        /// <summary>Grades a hit using the time the shot was fired and awards the bonus. Returns None if not applicable.</summary>
        public RhythmGrade EvaluateHit(Target target, double shotSongTime, out int bonus)
        {
            bonus = 0;
            if (!IsActive || target == null || target.IsPenalty || double.IsNaN(shotSongTime)) return RhythmGrade.None;

            // Beat Rush targets know the beat they belong to: measure against that exact timestamp.
            // (Fallback for a target without a schedule: nearest beat.)
            double reference = target.HasRhythmCue ? target.IntendedHitTime : shotSongTime - beatManager.OffsetFromNearestBeat(shotSongTime);
            double offset = shotSongTime - reference;
            double abs = Math.Abs(offset);
            LastShotTime = shotSongTime;
            LastShotIntendedTime = reference;
            LastShotIntendedBeat = target.HasRhythmCue ? target.IntendedBeat : -1;
            LastShotOffset = offset;
            RhythmGrade grade;
            if (abs <= perfectWindow) { grade = RhythmGrade.Perfect; bonus = perfectBonus; PerfectHits++; }
            else if (abs <= goodWindow) { grade = RhythmGrade.Good; bonus = goodBonus; GoodHits++; }
            else if (abs <= okayWindow) { grade = RhythmGrade.Okay; bonus = okayBonus; OkayHits++; }
            else { grade = RhythmGrade.Normal; bonus = normalBonus; NormalHits++; }

            if (grade == RhythmGrade.Perfect)
            {
                perfectStreak++;
                if (perfectStreak > BestPerfectStreak) BestPerfectStreak = perfectStreak;
            }
            else perfectStreak = 0;

            LastGrade = grade;
            if (bonus != 0 && scoreManager != null) scoreManager.AddBonusPoints(bonus);
            RhythmBonusTotal += bonus;
            OnRhythmHit?.Invoke(grade, bonus, offset);
            return grade;
        }
    }
}

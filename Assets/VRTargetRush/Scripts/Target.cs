using UnityEngine;

namespace VRTargetRush
{
    public enum TargetType { Normal, Precision, Bonus, Penalty }

    /// <summary>
    /// A pooled, shootable target. Lifecycle: Activate -> Appearing -> Alive -> (hit | expired | forced) -> Dying -> released to pool.
    /// <see cref="TryHit"/> flips <see cref="IsActive"/> and disables the collider on the first call, so a target can
    /// never award points twice.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class Target : MonoBehaviour
    {
        [SerializeField] TargetType type = TargetType.Normal;
        [SerializeField] int scoreValue = 10;
        [Tooltip("Child that holds the meshes; it is scaled for the pop-in / pop-out animation.")]
        [SerializeField] Transform visualRoot;
        [Tooltip("Optional child spun around the target's facing axis (degrees per second).")]
        [SerializeField] Transform spinner;
        [SerializeField] float spinSpeed = 0f;
        [SerializeField] Color effectColor = Color.cyan;
        [Tooltip("Beat Rush: ring that shrinks onto the target and closes exactly on its intended hit beat.")]
        [SerializeField] LineRenderer approachRing;
        [SerializeField] float approachStartScale = 2.6f;

        const float AppearDuration = 0.22f;
        const float DieDuration = 0.18f;
        const float WarnDuration = 1.0f;

        enum Phase { Inactive, Appearing, Alive, Dying }

        public TargetType Type => type;
        public int ScoreValue => scoreValue;
        public bool IsPenalty => type == TargetType.Penalty;
        public Color EffectColor => effectColor;
        /// <summary>True while the target can still be hit.</summary>
        public bool IsActive { get; private set; }
        public int SpawnPointIndex { get; private set; } = -1;

        // ---- Beat Rush rhythm cue (only set by BeatRushController)
        /// <summary>True when this target belongs to the beat schedule (Beat Rush).</summary>
        public bool HasRhythmCue { get; private set; }
        /// <summary>Beat index the player should shoot this target on.</summary>
        public int IntendedBeat { get; private set; }
        /// <summary>Song time (s) of the intended hit beat.</summary>
        public double IntendedHitTime { get; private set; }
        /// <summary>Song time (s) at which the target was scheduled to appear.</summary>
        public double CueSpawnTime { get; private set; }

        static readonly Color RingFar = new Color(1f, 0.25f, 0.75f, 0.9f);
        static readonly Color RingNow = new Color(1f, 1f, 1f, 1f);

        TargetSpawner owner;
        Collider hitCollider;
        Phase phase = Phase.Inactive;
        float phaseTime;
        float age;
        float lifetime;
        Vector3 basePosition;
        Vector3 moveAxis;
        float moveAmplitude;
        float moveSpeed;
        float movePhase;

        void Awake()
        {
            hitCollider = GetComponent<Collider>();
            if (visualRoot == null) visualRoot = transform;
        }

        public void Activate(TargetSpawner spawner, int spawnIndex, Vector3 position, Quaternion rotation,
            float life, float amplitude, float speed)
        {
            owner = spawner;
            SpawnPointIndex = spawnIndex;
            transform.SetPositionAndRotation(position, rotation);
            basePosition = position;
            moveAxis = rotation * Vector3.right;
            moveAmplitude = amplitude;
            moveSpeed = speed;
            movePhase = Random.value * Mathf.PI * 2f;
            lifetime = life;
            age = 0f;

            visualRoot.localScale = Vector3.zero;
            HasRhythmCue = false;
            if (approachRing != null) approachRing.enabled = false;
            gameObject.SetActive(true);
            hitCollider.enabled = true;
            IsActive = true;
            SetPhase(Phase.Appearing);
        }

        /// <summary>Assigns this target to a beat: it should be shot at song time <paramref name="hitTime"/>.</summary>
        public void SetRhythmCue(int hitBeat, double spawnTime, double hitTime)
        {
            HasRhythmCue = true;
            IntendedBeat = hitBeat;
            CueSpawnTime = spawnTime;
            IntendedHitTime = hitTime;
            if (approachRing != null && !IsPenalty)
            {
                approachRing.enabled = true;
                UpdateApproachRing();
            }
        }

        /// <summary>Shrinks the ring from approachStartScale to 1 so it closes exactly at the intended hit time.</summary>
        void UpdateApproachRing()
        {
            var clock = BeatManager.Instance;
            if (clock == null) return;
            double now = clock.SongTime;
            double span = IntendedHitTime - CueSpawnTime;
            float t = span > 0.0001 ? Mathf.Clamp01((float)((now - CueSpawnTime) / span)) : 1f;
            float s = Mathf.Lerp(approachStartScale, 1f, t);
            approachRing.transform.localScale = new Vector3(s, s, s);
            Color c = Color.Lerp(RingFar, RingNow, t * t);
            // After the hit beat the ring stays closed and fades out over ~0.3 s.
            double late = now - IntendedHitTime;
            if (late > 0) c.a = Mathf.Clamp01(1f - (float)late / 0.3f);
            approachRing.startColor = c;
            approachRing.endColor = c;
        }

        /// <summary>Registers a hit. Returns false if this target was already hit, expired or despawned.</summary>
        public bool TryHit()
        {
            if (!IsActive) return false;
            Deactivate();
            return true;
        }

        /// <summary>Removes the target without scoring (game over / restart).</summary>
        public void ForceDespawn()
        {
            if (IsActive) Deactivate();
        }

        void Deactivate()
        {
            IsActive = false;
            hitCollider.enabled = false;
            if (approachRing != null) approachRing.enabled = false;
            SetPhase(Phase.Dying);
            if (owner != null) owner.OnTargetDeactivated(this);
        }

        void SetPhase(Phase p)
        {
            phase = p;
            phaseTime = 0f;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            phaseTime += dt;

            switch (phase)
            {
                case Phase.Appearing:
                {
                    float t = Mathf.Clamp01(phaseTime / AppearDuration);
                    visualRoot.localScale = Vector3.one * EaseOutBack(t);
                    if (t >= 1f) SetPhase(Phase.Alive);
                    break;
                }
                case Phase.Alive:
                {
                    float remaining = lifetime - age;
                    // Pulse during the last second so the player can see the target is about to vanish.
                    float s = remaining < WarnDuration ? 1f + 0.08f * Mathf.Sin(age * 30f) : 1f;
                    visualRoot.localScale = new Vector3(s, s, s);
                    break;
                }
                case Phase.Dying:
                {
                    float t = Mathf.Clamp01(phaseTime / DieDuration);
                    float s = t < 0.35f ? Mathf.Lerp(1f, 1.3f, t / 0.35f) : Mathf.Lerp(1.3f, 0f, (t - 0.35f) / 0.65f);
                    visualRoot.localScale = new Vector3(s, s, s);
                    if (t >= 1f)
                    {
                        SetPhase(Phase.Inactive);
                        if (owner != null) owner.Release(this);
                        else gameObject.SetActive(false);
                    }
                    return;
                }
                default:
                    return;
            }

            if (spinner != null && spinSpeed != 0f) spinner.Rotate(0f, 0f, spinSpeed * dt, Space.Self);
            if (HasRhythmCue && approachRing != null && approachRing.enabled) UpdateApproachRing();

            if (moveAmplitude > 0f)
            {
                float offset = Mathf.Sin(age * moveSpeed + movePhase) * moveAmplitude;
                transform.position = basePosition + moveAxis * offset;
            }

            age += dt;
            // Beat Rush targets live on the song clock (DSP), so frame hitches can never desync them from the music.
            var clock = HasRhythmCue ? BeatManager.Instance : null;
            if (clock != null && clock.IsRunning) age = Mathf.Max(0f, (float)(clock.SongTime - CueSpawnTime));
            if (IsActive && age >= lifetime)
            {
                Deactivate();
                if (owner != null) owner.OnTargetExpired(this);
            }
        }

        static float EaseOutBack(float t)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }
    }
}

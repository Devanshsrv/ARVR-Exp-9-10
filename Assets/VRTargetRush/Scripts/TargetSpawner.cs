using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRTargetRush
{
    /// <summary>One difficulty stage of the round. Values are blended smoothly into the next stage.</summary>
    [Serializable]
    public class DifficultyStage
    {
        public string name = "Stage";
        [Tooltip("Seconds into the round when this stage starts.")]
        public float startTime;
        [Tooltip("Seconds between spawns.")]
        public float spawnInterval = 1.4f;
        [Tooltip("How long a target stays before it expires.")]
        public float targetLifetime = 3.5f;
        public int maxActiveTargets = 3;
        [Range(0f, 1f)] public float movingChance;
        [Tooltip("Multiplies the spawner's base move speed for moving targets.")]
        public float moveSpeedMultiplier = 1f;
        [Header("Spawn weights")]
        public float normalWeight = 1f;
        public float precisionWeight;
        public float bonusWeight;
        public float penaltyWeight;

        public float WeightOf(TargetType t)
        {
            switch (t)
            {
                case TargetType.Normal: return normalWeight;
                case TargetType.Precision: return precisionWeight;
                case TargetType.Bonus: return bonusWeight;
                default: return penaltyWeight;
            }
        }
    }

    [Serializable]
    public class TargetPrefabEntry
    {
        public TargetType type;
        public Target prefab;
        [Min(0)] public int prewarm = 6;
    }

    /// <summary>
    /// Spawns pooled targets at free spawn points while the game is Playing. Spawning is driven from Update using the
    /// GameManager's round clock (no coroutine), so stopping/restarting can never leave a duplicate spawn loop running.
    /// </summary>
    public class TargetSpawner : MonoBehaviour
    {
        [SerializeField] GameManager gameManager;
        [SerializeField] ScoreManager scoreManager;
        [SerializeField] EffectsManager effects;

        [Header("Spawning")]
        [SerializeField] Transform[] spawnPoints;
        [Tooltip("Targets turn to face this point (the player's head height at the shooting station).")]
        [SerializeField] Transform facePoint;
        [SerializeField] TargetPrefabEntry[] targetPrefabs;
        [SerializeField] float firstSpawnDelay = 0.4f;

        [Header("Movement")]
        [SerializeField] float moveAmplitude = 0.6f;
        [SerializeField] float moveSpeed = 1.6f;

        [Header("Fallback difficulty (the GameManager's selected mode overrides this)")]
        [SerializeField] DifficultyStage[] stages =
        {
            new DifficultyStage { name = "Warm-up", startTime = 0f, spawnInterval = 1.5f, targetLifetime = 4.0f, maxActiveTargets = 3, movingChance = 0f, normalWeight = 8f, precisionWeight = 1.5f, bonusWeight = 0f, penaltyWeight = 0.5f },
            new DifficultyStage { name = "Pressure", startTime = 20f, spawnInterval = 1.05f, targetLifetime = 3.2f, maxActiveTargets = 4, movingChance = 0.3f, normalWeight = 6f, precisionWeight = 3f, bonusWeight = 0.6f, penaltyWeight = 1.2f },
            new DifficultyStage { name = "Rush", startTime = 40f, spawnInterval = 0.75f, targetLifetime = 2.5f, maxActiveTargets = 5, movingChance = 0.5f, normalWeight = 5f, precisionWeight = 4f, bonusWeight = 1.2f, penaltyWeight = 1.6f },
        };

        static readonly TargetType[] AllTypes = { TargetType.Normal, TargetType.Precision, TargetType.Bonus, TargetType.Penalty };

        readonly Dictionary<TargetType, Stack<Target>> pools = new Dictionary<TargetType, Stack<Target>>();
        readonly Dictionary<TargetType, Target> prefabByType = new Dictionary<TargetType, Target>();
        readonly List<Target> activeTargets = new List<Target>(16);
        readonly List<int> freePointBuffer = new List<int>(32);
        bool[] pointOccupied;
        bool spawning;
        bool externalTiming;
        float spawnTimer;

        public int ActiveTargetCount => activeTargets.Count;
        public bool IsSpawning => spawning;
        public int SpawnPointCount => spawnPoints != null ? spawnPoints.Length : 0;

        void Awake()
        {
            if (gameManager == null) gameManager = FindObjectOfType<GameManager>();
            pointOccupied = new bool[SpawnPointCount];

            foreach (var entry in targetPrefabs)
            {
                if (entry == null || entry.prefab == null) continue;
                prefabByType[entry.type] = entry.prefab;
                var stack = new Stack<Target>(entry.prewarm);
                pools[entry.type] = stack;
                for (int i = 0; i < entry.prewarm; i++) stack.Push(CreateInstance(entry.prefab));
            }
        }

        Target CreateInstance(Target prefab)
        {
            var t = Instantiate(prefab, transform);
            t.gameObject.SetActive(false);
            return t;
        }

        /// <summary>Uses the difficulty stages of the selected game mode.</summary>
        public void SetStages(DifficultyStage[] modeStages)
        {
            if (modeStages != null && modeStages.Length > 0) stages = modeStages;
        }

        public void BeginSpawning()
        {
            spawning = true;
            spawnTimer = firstSpawnDelay;
        }

        public void StopSpawning(bool clearTargets)
        {
            spawning = false;
            if (!clearTargets) return;
            // Iterate backwards: ForceDespawn removes the target from activeTargets via OnTargetDeactivated.
            for (int i = activeTargets.Count - 1; i >= 0; i--) activeTargets[i].ForceDespawn();
        }

        /// <summary>
        /// When on, the spawner's own timer is idle and spawns only happen through <see cref="SpawnExternal"/>
        /// (Beat Rush drives it from the beat clock).
        /// </summary>
        public void SetExternalTiming(bool on) => externalTiming = on;

        /// <summary>
        /// Spawns one target now using the given rules (Beat Rush). Always stationary. Prefers spawn points within
        /// <paramref name="maxDistance"/> of the player (falls back to any free point). Respects max active targets.
        /// </summary>
        public bool SpawnExternal(DifficultyStage stage, float lifetime, float maxDistance, out Target spawned)
        {
            spawned = null;
            if (!spawning || stage == null) return false;
            if (activeTargets.Count >= stage.maxActiveTargets) return false;
            return TrySpawn(stage, lifetime, true, maxDistance, out spawned);
        }

        void Update()
        {
            if (externalTiming || !spawning || gameManager == null || !gameManager.IsPlaying) return;

            spawnTimer -= Time.deltaTime;
            if (spawnTimer > 0f) return;

            float elapsed = gameManager.ElapsedTime;
            GetStage(elapsed, out var stage, out float interval, out float lifetime);

            if (activeTargets.Count >= stage.maxActiveTargets)
            {
                spawnTimer = 0.15f; // retry shortly
                return;
            }

            spawnTimer = interval;
            TrySpawn(stage, lifetime, false, 0f, out _);
        }

        /// <summary>Current stage plus spawn interval / lifetime blended smoothly towards the next stage.</summary>
        void GetStage(float elapsed, out DifficultyStage stage, out float interval, out float lifetime)
        {
            int idx = 0;
            for (int i = 0; i < stages.Length; i++)
                if (elapsed >= stages[i].startTime) idx = i;

            stage = stages[idx];
            interval = stage.spawnInterval;
            lifetime = stage.targetLifetime;

            if (idx + 1 < stages.Length)
            {
                var next = stages[idx + 1];
                float span = Mathf.Max(0.01f, next.startTime - stage.startTime);
                float t = Mathf.Clamp01((elapsed - stage.startTime) / span);
                interval = Mathf.Lerp(stage.spawnInterval, next.spawnInterval, t);
                lifetime = Mathf.Lerp(stage.targetLifetime, next.targetLifetime, t);
            }
        }

        bool TrySpawn(DifficultyStage stage, float lifetime, bool forceStatic, float maxDistance, out Target spawned)
        {
            spawned = null;
            freePointBuffer.Clear();
            Vector3 viewer = facePoint != null ? facePoint.position : Vector3.zero;
            if (maxDistance > 0f)
                for (int i = 0; i < pointOccupied.Length; i++)
                    if (!pointOccupied[i] && spawnPoints[i] != null && Vector3.Distance(spawnPoints[i].position, viewer) <= maxDistance)
                        freePointBuffer.Add(i);
            if (freePointBuffer.Count == 0)
                for (int i = 0; i < pointOccupied.Length; i++)
                    if (!pointOccupied[i] && spawnPoints[i] != null) freePointBuffer.Add(i);
            if (freePointBuffer.Count == 0) return false;

            TargetType type = PickType(stage);
            Target target = Get(type);
            if (target == null) return false;

            int pointIndex = freePointBuffer[UnityEngine.Random.Range(0, freePointBuffer.Count)];
            Vector3 pos = spawnPoints[pointIndex].position;
            Vector3 toPlayer = facePoint != null ? facePoint.position - pos : Vector3.back;
            toPlayer.y = 0f; // keep targets upright
            Quaternion rot = Quaternion.LookRotation(toPlayer.sqrMagnitude > 0.001f ? toPlayer : Vector3.back, Vector3.up);

            bool moving = !forceStatic && type != TargetType.Bonus && UnityEngine.Random.value < stage.movingChance;
            pointOccupied[pointIndex] = true;
            activeTargets.Add(target);
            target.Activate(this, pointIndex, pos, rot, lifetime, moving ? moveAmplitude : 0f, moveSpeed * stage.moveSpeedMultiplier);
            if (effects != null) effects.PlaySpawn(target);
            spawned = target;
            return true;
        }

        TargetType PickType(DifficultyStage stage)
        {
            float total = 0f;
            foreach (var t in AllTypes)
                if (prefabByType.ContainsKey(t)) total += Mathf.Max(0f, stage.WeightOf(t));
            if (total <= 0f) return TargetType.Normal;

            float r = UnityEngine.Random.value * total;
            foreach (var t in AllTypes)
            {
                if (!prefabByType.ContainsKey(t)) continue;
                r -= Mathf.Max(0f, stage.WeightOf(t));
                if (r <= 0f) return t;
            }
            return TargetType.Normal;
        }

        Target Get(TargetType type)
        {
            if (pools.TryGetValue(type, out var stack) && stack.Count > 0) return stack.Pop();
            if (prefabByType.TryGetValue(type, out var prefab)) return CreateInstance(prefab); // pool grows if needed
            return null;
        }

        /// <summary>Called by a target when it stops being hittable (hit, expired or forced).</summary>
        internal void OnTargetDeactivated(Target target)
        {
            activeTargets.Remove(target);
            int idx = target.SpawnPointIndex;
            if (idx >= 0 && idx < pointOccupied.Length) pointOccupied[idx] = false;
        }

        internal void OnTargetExpired(Target target)
        {
            if (scoreManager != null) scoreManager.RegisterTargetExpired(target);
            if (effects != null) effects.PlayExpire(target);
        }

        /// <summary>Called by a target when its despawn animation has finished.</summary>
        internal void Release(Target target)
        {
            target.gameObject.SetActive(false);
            if (!pools.TryGetValue(target.Type, out var stack))
            {
                stack = new Stack<Target>();
                pools[target.Type] = stack;
            }
            stack.Push(target);
        }

        void OnDrawGizmosSelected()
        {
            if (spawnPoints == null) return;
            Gizmos.color = Color.cyan;
            foreach (var p in spawnPoints)
                if (p != null) Gizmos.DrawWireSphere(p.position, 0.25f);
        }
    }
}

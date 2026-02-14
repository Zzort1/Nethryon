using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
// OLD - ignore this file
namespace Riviana.Client.AI
{
    [ExecuteAlways]
    public sealed class EnemySpawner : MonoBehaviour
    {
        [Header("Spawn Area (local space)")]
        public Vector3 areaCenter = Vector3.zero;
        public float areaRadius = 20f;
        public int count = 6;
        public int seed = 12345;
        public float minSeparation = 1.5f;

        [Header("Enemy")]
        public GameObject enemyPrefab;         // prefab with NavMeshAgent + EnemyAgent + Health + EnemyInit

        [Header("Respawn")]
        public bool enableRespawn = true;
        public float respawnDelaySeconds = 60f;

        [Header("Ground Probe")]
        public LayerMask groundMask;           // terrain-only layer
        public float skyHeight = 1000f;
        public float navSampleMaxDistance = 4.0f;
        public int jitterTries = 8;
        public float jitterRadius = 3.0f;
        public int navAreaMask = NavMesh.AllAreas;

        // Internal slot model
        [System.Serializable]
        sealed class Slot
        {
            public Vector3 baseWS;
            public Transform instance;
            public float respawnAt;   // Time.time when allowed to respawn
        }

        [SerializeField] List<Vector3> _fixedPoints = new();
        [SerializeField] List<Slot> _slots = new();

        void OnValidate()
        {
            if (areaRadius < 0f) areaRadius = 0f;
            if (count < 0) count = 0;
            if (navSampleMaxDistance < 0.5f) navSampleMaxDistance = 0.5f;
            if (jitterRadius < 0f) jitterRadius = 0f;

            GenerateFixedPoints();
            EnsureSlotList();
        }

        void Awake()
        {
            GenerateFixedPoints();
            EnsureSlotList();
        }

        void Start()
        {
            if (Application.isPlaying)
            {
                // initial fill
                for (int i = 0; i < _slots.Count; i++)
                    TrySpawnInSlot(_slots[i]);
            }
        }

        void Update()
        {
            if (!Application.isPlaying) return;

            // Respawn loop
            if (enableRespawn)
            {
                float now = Time.time;
                for (int i = 0; i < _slots.Count; i++)
                {
                    var s = _slots[i];
                    if (s.instance == null && now >= s.respawnAt)
                        TrySpawnInSlot(s);
                }
            }
        }

        // ---------------- core ----------------

        void EnsureSlotList()
        {
            // resize slots to match count/fixed points
            _slots ??= new List<Slot>();
            while (_slots.Count < Mathf.Max(1, count))
                _slots.Add(new Slot());

            while (_slots.Count > Mathf.Max(1, count))
                _slots.RemoveAt(_slots.Count - 1);

            for (int i = 0; i < _slots.Count; i++)
            {
                _slots[i].baseWS = transform.TransformPoint(_fixedPoints[i % _fixedPoints.Count]);
            }
        }

        void TrySpawnInSlot(Slot slot)
        {
            if (!enemyPrefab) return;

            if (TryFindSpawnOnNavMesh(slot.baseWS, new System.Random(seed + _slots.IndexOf(slot)), out var navPos))
            {
                var go = Instantiate(enemyPrefab, navPos, Quaternion.identity, transform);
                slot.instance = go.transform;

                // Warp agent onto navmesh (safety)
                var agent = go.GetComponent<NavMeshAgent>();
                if (agent && agent.enabled) agent.Warp(navPos);

                // Set enemy home for leash/wander
                var ai = go.GetComponent<EnemyAgent>();
                if (ai) ai.SetHome(navPos);

                // Hook death to schedule respawn
                var health = go.GetComponent<Health>();
                if (health != null)
                {
                    var captured = slot;
                    health.OnDeath += () =>
                    {
                        captured.respawnAt = Time.time + respawnDelaySeconds;
                        var dead = captured.instance ? captured.instance.gameObject : null;
                        captured.instance = null;
                        if (dead) Destroy(dead);
                    };
                }
            }
            else
            {
                // Can't find navmesh here�try later again
                slot.instance = null;
                slot.respawnAt = Time.time + respawnDelaySeconds;
                Debug.LogWarning($"Spawner '{name}': no NavMesh under {slot.baseWS}. Will retry after delay.");
            }
        }

        bool TryFindSpawnOnNavMesh(Vector3 baseWorldPos, System.Random rng, out Vector3 navPos)
        {
            Vector3 start = new Vector3(baseWorldPos.x, baseWorldPos.y + skyHeight, baseWorldPos.z);
            float rayLen = skyHeight * 2f;

            if (RayToGround(start, rayLen, out var hit))
            {
                if (TrySampleNavmesh(hit.point, navSampleMaxDistance, out var nh))
                {
                    navPos = nh.position;
                    return true;
                }
            }

            for (int i = 0; i < jitterTries; i++)
            {
                double u = rng.NextDouble();
                double v = rng.NextDouble();
                float ang = (float)(u * Mathf.PI * 2.0);
                float rad = (float)(v) * jitterRadius;

                Vector3 jitterXZ = new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);
                Vector3 jStart = start + jitterXZ;

                if (RayToGround(jStart, rayLen, out var jHit))
                {
                    if (TrySampleNavmesh(jHit.point, navSampleMaxDistance, out var jNav))
                    {
                        navPos = jNav.position;
                        return true;
                    }
                }
            }

            navPos = default;
            return false;
        }

        bool RayToGround(Vector3 start, float rayLength, out RaycastHit hit)
        {
            return Physics.Raycast(start, Vector3.down, out hit, rayLength, groundMask, QueryTriggerInteraction.Ignore);
        }

        bool TrySampleNavmesh(Vector3 pos, float maxDist, out NavMeshHit hit)
        {
            return NavMesh.SamplePosition(pos, out hit, maxDist, navAreaMask);
        }

        void GenerateFixedPoints()
        {
            _fixedPoints.Clear();
            var rng = new System.Random(seed);
            int tries = 0;
            while (_fixedPoints.Count < Mathf.Max(1, count) && tries < count * 30)
            {
                tries++;
                float u = (float)rng.NextDouble();
                float v = (float)rng.NextDouble();
                float r = areaRadius * Mathf.Sqrt(u);
                float a = 2f * Mathf.PI * v;
                var p = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r) + areaCenter;

                bool ok = true;
                for (int i = 0; i < _fixedPoints.Count; i++)
                {
                    if (Vector3.SqrMagnitude(_fixedPoints[i] - p) < minSeparation * minSeparation)
                    { ok = false; break; }
                }
                if (ok) _fixedPoints.Add(p);
            }
            if (_fixedPoints.Count == 0) _fixedPoints.Add(areaCenter);
        }

#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(0f, 0.6f, 1f, 0.15f);
            Gizmos.DrawSphere(areaCenter, areaRadius);

            Gizmos.color = new Color(0f, 0.8f, 1f, 0.9f);
            for (int i = 0; i < _fixedPoints.Count; i++)
            {
                Vector3 p = _fixedPoints[i];
                Gizmos.DrawWireSphere(p, 0.35f);

                Vector3 start = p + Vector3.up * skyHeight;
                Gizmos.DrawLine(start, start - Vector3.up * (skyHeight * 2f));
            }
        }
#endif
    }
}

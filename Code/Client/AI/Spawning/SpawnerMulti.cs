// Assets/Scripts/MonoBehaviours/AI/EnemySpawnerMulti.cs
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// OLD - ignore this file
namespace Riviana.Client.AI
{
    [ExecuteAlways]
    public sealed class EnemySpawnerMulti : MonoBehaviour
    {
        [System.Serializable]
        public class Group
        {
            public string name = "Group";
            public Vector3 localCenter = Vector3.zero;
            public float radius = 20f;
            public int count = 5;
            public float minSeparation = 1.5f;
            public int seed = 1001;

            [Header("Enemy")]
            public GameObject prefab;            // prefab with Agent + EnemyInit + Health
            public string enemyIdOverride = "";  // optional: replace EnemyInit.enemyId
            public int fixedLevel = 0;           // optional: set EnemyInit.overrideLevel

            [Header("Visuals")]
            public bool tint = false;
            public Color tintColor = Color.white;
        }

        [Header("Groups")]
        public List<Group> groups = new();

        [Header("Respawn")]
        public bool enableRespawn = true;
        public float respawnDelaySeconds = 60f;

        [Header("Ground Probe (shared)")]
        public LayerMask groundMask;
        public float skyHeight = 1000f;
        public float navSampleMaxDistance = 4.0f;
        public int jitterTries = 8;
        public float jitterRadius = 3.0f;
        public int navAreaMask = NavMesh.AllAreas;

        // ---- internals ----
        sealed class Slot
        {
            public int groupIndex;
            public Vector3 baseWS;
            public Transform instance;
            public float respawnAt;
        }

        readonly List<List<Vector3>> _pointsPerGroup = new();
        readonly List<Slot> _slots = new();

        void OnValidate()
        {
            if (groups == null) groups = new List<Group>();
            RegenerateAll();
        }
        void Awake() => RegenerateAll();

        void Start()
        {
            if (!Application.isPlaying) return;
            for (int i = 0; i < _slots.Count; i++)
                TrySpawnInSlot(_slots[i]);
        }

        void Update()
        {
            if (!Application.isPlaying || !enableRespawn) return;

            float now = Time.time;
            for (int i = 0; i < _slots.Count; i++)
            {
                var s = _slots[i];
                if (s.instance == null && now >= s.respawnAt)
                    TrySpawnInSlot(s);
            }
        }

        // --- build ---
        void RegenerateAll()
        {
            _pointsPerGroup.Clear();
            _slots.Clear();

            if (groups == null || groups.Count == 0) return;

            for (int gi = 0; gi < groups.Count; gi++)
            {
                var g = groups[gi];
                var pts = GeneratePoints(g);
                _pointsPerGroup.Add(pts);

                for (int i = 0; i < pts.Count; i++)
                {
                    _slots.Add(new Slot
                    {
                        groupIndex = gi,
                        baseWS = transform.TransformPoint(pts[i]),
                        instance = null,
                        respawnAt = 0f
                    });
                }
            }
        }

        List<Vector3> GeneratePoints(Group g)
        {
            var list = new List<Vector3>();
            var rng = new System.Random(g.seed);
            int tries = 0;
            int needed = Mathf.Max(0, g.count);
            while (list.Count < needed && tries < needed * 30)
            {
                tries++;
                float u = (float)rng.NextDouble();
                float v = (float)rng.NextDouble();
                float r = g.radius * Mathf.Sqrt(u);
                float a = 2f * Mathf.PI * v;
                var p = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r) + g.localCenter;

                bool ok = true;
                for (int i = 0; i < list.Count; i++)
                    if ((list[i] - p).sqrMagnitude < g.minSeparation * g.minSeparation) { ok = false; break; }

                if (ok) list.Add(p);
            }
            if (list.Count == 0) list.Add(g.localCenter);
            return list;
        }

        // --- spawn ---
        void TrySpawnInSlot(Slot slot)
        {
            var g = (slot.groupIndex >= 0 && slot.groupIndex < groups.Count) ? groups[slot.groupIndex] : null;
            if (g == null || !g.prefab) return;

            var rng = new System.Random(g.seed + slot.groupIndex * 1000 + _slots.IndexOf(slot));
            if (TryFindSpawnOnNavMesh(slot.baseWS, rng, out var navPos))
            {
                var go = Instantiate(g.prefab, navPos, Quaternion.identity, transform);
                slot.instance = go.transform;

                var agent = go.GetComponent<NavMeshAgent>();
                if (agent && agent.enabled) agent.Warp(navPos);

                var ai = go.GetComponent<EnemyAgent>();
                if (ai) ai.SetHome(navPos);

                var init = go.GetComponent<EnemyInit>();
                if (init)
                {
                    if (!string.IsNullOrEmpty(g.enemyIdOverride)) init.enemyId = g.enemyIdOverride;
                    if (g.fixedLevel > 0) init.overrideLevel = g.fixedLevel;
                }

                if (g.tint)
                    ApplyTint(go, g.tintColor);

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
                slot.instance = null;
                slot.respawnAt = Time.time + respawnDelaySeconds;
                Debug.LogWarning($"Spawner '{name}': no NavMesh under {slot.baseWS}. Will retry after delay.");
            }
        }

        bool TryFindSpawnOnNavMesh(Vector3 baseWorldPos, System.Random rng, out Vector3 navPos)
        {
            Vector3 start = new Vector3(baseWorldPos.x, baseWorldPos.y + skyHeight, baseWorldPos.z);
            float rayLen = skyHeight * 2f;

            if (RayToGround(start, rayLen, out var hit) && TrySampleNavmesh(hit.point, navSampleMaxDistance, out var nh))
            { navPos = nh.position; return true; }

            for (int i = 0; i < jitterTries; i++)
            {
                double u = rng.NextDouble();
                double v = rng.NextDouble();
                float ang = (float)(u * Mathf.PI * 2.0);
                float rad = (float)v * jitterRadius;
                Vector3 jStart = start + new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);

                if (RayToGround(jStart, rayLen, out var jHit) && TrySampleNavmesh(jHit.point, navSampleMaxDistance, out var jNav))
                { navPos = jNav.position; return true; }
            }

            navPos = default;
            return false;
        }

        bool RayToGround(Vector3 start, float rayLength, out RaycastHit hit)
            => Physics.Raycast(start, Vector3.down, out hit, rayLength, groundMask, QueryTriggerInteraction.Ignore);

        bool TrySampleNavmesh(Vector3 pos, float maxDist, out NavMeshHit hit)
            => NavMesh.SamplePosition(pos, out hit, maxDist, navAreaMask);

        static void ApplyTint(GameObject go, Color c)
        {
            var rens = go.GetComponentsInChildren<Renderer>(true);
            var mpb = new MaterialPropertyBlock();
            for (int i = 0; i < rens.Length; i++)
            {
                var r = rens[i]; if (!r) continue;
                r.GetPropertyBlock(mpb);
                // URP Lit uses _BaseColor; fallback to _Color
                if (HasProp(r, "_BaseColor")) mpb.SetColor("_BaseColor", c);
                else if (HasProp(r, "_Color")) mpb.SetColor("_Color", c);
                r.SetPropertyBlock(mpb);
            }
        }
        static bool HasProp(Renderer r, string name)
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) { var m = mats[i]; if (m && m.HasProperty(name)) return true; }
            return false;
        }

#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            if (groups == null) return;
            var prev = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;

            for (int gi = 0; gi < groups.Count; gi++)
            {
                var g = groups[gi];
                var col = g.tint ? g.tintColor : new Color(1f, 1f, 1f, 1f);
                col.a = 0.12f;
                Gizmos.color = col;
                Gizmos.DrawSphere(g.localCenter, g.radius);

                Gizmos.color = new Color(col.r, col.g, col.b, 0.9f);
                Gizmos.DrawWireSphere(g.localCenter, g.radius);
            }
            Gizmos.matrix = prev;
        }
#endif
    }
}

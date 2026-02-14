using UnityEngine;
using Unity.Netcode;
using Riviana.Client.AI;
using Riviana.Domain;

namespace Riviana.Client
{
    /// <summary>
    /// Server-authoritative homing projectile (server sim).
    /// </summary>
    public sealed class Projectile : NetworkBehaviour
    {
        [Header("Motion")]
        public float speed = 18f;
        public Transform target;                 // server-side
        public float _maxLife = 6f;

        [Header("Damage payload")]
        public AbilityConfig ability;            // for CombatMath
        public CombatSnapshot attackerSnapshot;  // snapshot at fire time

        [Tooltip("Optional: attacker root (for aggro). Only used for AI targeting visuals.")]
        public Component attacker;

        // Captured when spawned server-side
        public ulong attackerClientId = ulong.MaxValue;

        [Header("FX")]
        public GameObject impactVfx;

        [Header("Terrain / Crater")]
        [SerializeField] private TerrainDeformer _terrainDeformer; // on same prefab

        float _life;

        void Awake()
        {
            // Auto-wire TerrainDeformer if not set in inspector
            if (_terrainDeformer == null)
                _terrainDeformer = GetComponent<TerrainDeformer>();
        }

        // Called by the spawner immediately after Instantiate (before Spawn()).
        public void InitAttacker(ulong ownerClientId, Component attackerRef = null)
        {
            attackerClientId = ownerClientId;
            attacker = attackerRef ? attackerRef : attacker;
            XpDebug.Log(this, $"Projectile.InitAttacker ownerClientId={attackerClientId} attackerRef={(attackerRef ? attackerRef.name : "null")}");
        }

        void Update()
        {
            if (!IsServer) return;

            _life += Time.deltaTime;
            if (_life > _maxLife) { DespawnSelf(); return; }

            if (!target) { DespawnSelf(); return; }

            // homing
            Vector3 tgtPos = target.position + Vector3.up * 0.9f;
            Vector3 dir = (tgtPos - transform.position);
            float dist = dir.magnitude;

            if (dist < 0.2f) { Hit(); return; }

            dir /= Mathf.Max(0.0001f, dist);
            transform.position += dir * (speed * Time.deltaTime);
            transform.forward = Vector3.Lerp(transform.forward, dir, 0.5f);
        }

        void Hit()
        {
            // --- Terrain crater (server authoritative + synced via RPC) ---
            if (IsServer && _terrainDeformer != null && TryGetCraterPoint(out var craterPoint))
            {
                // 1) deform server terrain
                _terrainDeformer.CreateCrater(craterPoint);

                // 2) tell all clients to do the same
                CreateCraterClientRpc(craterPoint);
            }

            // host-only cosmetic impact
            if (impactVfx) Instantiate(impactVfx, transform.position, Quaternion.identity);

            Health hp = target ? target.GetComponent<Health>() : null;
            var defenderInit = target ? target.GetComponent<EnemyInit>() : null;
            CombatSnapshot defenderSnap = defenderInit ? defenderInit.Snapshot : default;

            // AI aggro hint
            var enemyAgent = target ? target.GetComponentInParent<EnemyAgent>() : null;
            if (enemyAgent != null)
            {
                Transform attackerRoot = ResolveAttackerRoot(attacker);
                if (!attackerRoot) attackerRoot = transform;
                enemyAgent.OnDamagedBy(attackerRoot);
            }

            if (hp != null)
            {
                var result = CombatMath.ComputeDamage(attackerSnapshot, defenderSnap, ability);

                hp.ApplyDamageDetailed(
                    result.finalDamage,
                    result.isCrit,
                    transform.position,
                    attackerClientId
                );
                XpDebug.Log(this, $"Projectile.Hit dmg={result.finalDamage} crit={result.isCrit} calling ApplyDamageDetailed(..,{attackerClientId})");
            }

            XpDebug.Log(this, $"Projectile.Hit target={(target ? target.name : "null")} attackerCid={attackerClientId}");

            DespawnSelf();
        }

        void DespawnSelf()
        {
            if (IsServer && NetworkObject != null && NetworkObject.IsSpawned)
                NetworkObject.Despawn(true);
            else
                Destroy(gameObject);
        }

        // ------------------------------------------------------------------
        // Crater helpers + RPC
        // ------------------------------------------------------------------

        /// <summary>
        /// Server-side: figure out where the crater should be (ground under target / projectile).
        /// </summary>
        private bool TryGetCraterPoint(out Vector3 craterPoint)
        {
            Vector3 origin = target ? target.position : transform.position;

            // Cast down from slightly above to find the ground (terrain or whatever collider)
            if (Physics.Raycast(origin + Vector3.up * 5f, Vector3.down, out RaycastHit hit, 200f))
            {
                craterPoint = hit.point;
                return true;
            }

            // Fallback – still return something so craters always happen
            craterPoint = origin;
            return true;
        }

        [ClientRpc]
        private void CreateCraterClientRpc(Vector3 craterPoint)
        {
            // Host acts as server + client; server has already applied the deformation.
            if (IsServer)
                return;

            if (_terrainDeformer == null)
                return;

            _terrainDeformer.CreateCrater(craterPoint);
        }

        // ------------------------------------------------------------------
        // Utility
        // ------------------------------------------------------------------

        static Transform ResolveAttackerRoot(Component attackerComp)
        {
            if (!attackerComp) return null;

            var marker = attackerComp.GetComponentInParent<PlayerMarker>();
            if (marker) return marker.transform;

            var rb = attackerComp.GetComponentInParent<Rigidbody>();
            if (rb) return rb.transform;

            return attackerComp.transform.root;
        }
    }
}

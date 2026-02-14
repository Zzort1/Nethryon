using Unity.Netcode;
using UnityEngine;
using UnityEngine.Audio;
using Riviana.Client.AI;
using Riviana.Domain;

namespace Riviana.Client
{
    public sealed class SparkOfChaosProjectile : NetworkBehaviour
    {
        [Header("Motion")]
        public float speed = 10f;
        public float maxDistance = 30f;
        public float groundOffset = 1.0f;
        public float groundProbeHeight = 50f;
        public LayerMask groundMask = ~0;
        public LayerMask enemyLayer;
        public float hitRadius = 0.75f;
        public float _maxLife = 6f;

        [Header("Damage payload")]
        public AbilityConfig ability;
        public CombatSnapshot attackerSnapshot;
        public Component attacker;
        public ulong attackerClientId = ulong.MaxValue;

        [Header("Debuff")]
        public string debuffId = "spark_of_chaos";
        public float dotDurationSeconds = 3f;
        public float dotTickInterval = 1f;
        public float dotTickDamageMultiplier = 0.35f;

        [Header("Detonation")]
        public float detonationRadius = 10f;
        public float detonationDamageMultiplier = 2.5f;
        public float heavyDotDurationSeconds = 6f;
        public float heavyDotTickInterval = 1f;
        public float heavyDotTickDamageMultiplier = 0.55f;

        [Header("FX")]
        public GameObject impactVfx;
        public GameObject detonationVfx;
        public GameObject detonationEmitterVfx;

        [Header("Audio")]
        public AudioClip crackleLoopClip;
        public AudioMixerGroup crackleMixerGroup;
        public float crackleLoopVolume = 0.5f;
        public float crackleLoopPitch = 1.0f;
        public float crackleLoopMinDist = 2f;
        public float crackleLoopMaxDist = 25f;
        public AudioClip detonationSfx;
        public float detonationVolume = 1.0f;
        public float detonationPitch = 1.0f;
        public float detonationMinDist = 4f;
        public float detonationMaxDist = 35f;
        public bool detonationAddReverb = true;
        public bool detonationAddEcho = true;
        public bool detonationAddLowpass = true;

        private Vector3 _direction;
        private Vector3 _startPos;
        private float _life;
        private bool _initialized;
        private bool _detonated;
        private AudioSource _crackleLoopInstance;

        private void Awake()
        {
            if (groundMask.value == 0 || groundMask.value == ~0)
            {
                int terrainMask = LayerMask.GetMask("Terrain");
                if (terrainMask != 0)
                    groundMask = terrainMask;
            }
        }

        public void Initialize(
            Vector3 directionFlat,
            Component attackerRef,
            ulong ownerClientId,
            AbilityConfig cfg,
            CombatSnapshot snapshot)
        {
            _direction = directionFlat;
            _direction.y = 0f;
            if (_direction.sqrMagnitude < 0.0001f)
                _direction = transform.forward;
            _direction.Normalize();

            _startPos = transform.position;
            attacker = attackerRef;
            attackerClientId = ownerClientId;
            ability = cfg;
            attackerSnapshot = snapshot;
            _initialized = true;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (!_initialized)
            {
                _direction = transform.forward;
                _direction.y = 0f;
                if (_direction.sqrMagnitude < 0.0001f)
                    _direction = Vector3.forward;
                _direction.Normalize();
                _startPos = transform.position;
            }

            StartCrackleLoop();
        }

        private void Update()
        {
            if (!IsServer) return;

            _life += Time.deltaTime;
            if (_life > _maxLife)
            {
                DespawnSelf();
                return;
            }

            float traveledSqr = (transform.position - _startPos).sqrMagnitude;
            if (traveledSqr >= maxDistance * maxDistance)
            {
                DespawnSelf();
                return;
            }

            Vector3 next = transform.position + _direction * (speed * Time.deltaTime);
            transform.position = AdjustToGround(next);
            transform.forward = Vector3.Lerp(transform.forward, _direction, 0.35f);

            if (TryFindEnemyHit(out var hitTransform))
                HandleImpact(hitTransform);
        }

        private Vector3 AdjustToGround(Vector3 pos)
        {
            Vector3 rayStart = pos + Vector3.up * groundProbeHeight;
            if (Physics.Raycast(rayStart, Vector3.down, out var hit, groundProbeHeight * 2f, groundMask))
                return hit.point + Vector3.up * groundOffset;

            return pos;
        }

        private bool TryFindEnemyHit(out Transform hitTransform)
        {
            hitTransform = null;
            Collider[] hits = Physics.OverlapSphere(transform.position, hitRadius, enemyLayer, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                var hp = hits[i].GetComponentInParent<Health>();
                if (hp == null || hp.IsDead) continue;

                var enemyInit = hits[i].GetComponentInParent<EnemyInit>();
                if (enemyInit == null) continue;

                hitTransform = enemyInit.transform;
                return true;
            }

            return false;
        }

        private void HandleImpact(Transform target)
        {
            if (target == null) return;

            var enemyInit = target.GetComponentInParent<EnemyInit>();
            var health = target.GetComponentInParent<Health>();
            if (enemyInit == null || health == null) return;

            DamageResult baseResult;
            try
            {
                baseResult = CombatMath.ComputeDamage(attackerSnapshot, enemyInit.Snapshot, ability);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[SparkOfChaos] ComputeDamage failed: {ex}");
                baseResult = new DamageResult { finalDamage = 1f, isCrit = false };
            }

            float finalDamage = Mathf.Max(0.01f, baseResult.finalDamage);
            health.ApplyDamageDetailed(finalDamage, baseResult.isCrit, transform.position, attackerClientId);

            if (!string.IsNullOrWhiteSpace(debuffId))
            {
                health.ServerApplyStatusEffect(debuffId, dotDurationSeconds);
                health.ServerApplyDamageOverTime(
                    debuffId,
                    attackerSnapshot,
                    ability,
                    dotDurationSeconds,
                    dotTickInterval,
                    dotTickDamageMultiplier,
                    attackerClientId,
                    attacker);
            }

            var enemyAgent = target.GetComponentInParent<EnemyAgent>();
            if (enemyAgent != null && attacker != null)
                enemyAgent.OnDamagedBy(attacker.transform);

            if (impactVfx != null)
                Instantiate(impactVfx, transform.position, Quaternion.identity);

            DespawnSelf();
        }

        public void TriggerDetonation()
        {
            if (!IsServer || _detonated)
                return;

            _detonated = true;

            SparkOfChaosDamage.ApplyDetonation(
                transform.position,
                detonationRadius,
                enemyLayer,
                ability,
                attackerSnapshot,
                attacker,
                attackerClientId,
                debuffId,
                heavyDotDurationSeconds,
                heavyDotTickInterval,
                heavyDotTickDamageMultiplier,
                detonationDamageMultiplier);

            PlayDetonationFxClientRpc(transform.position);

            DespawnSelf();
        }

        [ClientRpc]
        private void PlayDetonationFxClientRpc(Vector3 worldPos)
        {
            StopCrackleLoop();

            if (detonationVfx != null)
                Instantiate(detonationVfx, worldPos, Quaternion.identity);

            if (detonationEmitterVfx != null)
                Instantiate(detonationEmitterVfx, worldPos, Quaternion.identity);

            if (detonationSfx != null)
            {
                AudioOneShot3D.PlayBoomy(
                    clip: detonationSfx,
                    position: worldPos,
                    mixerGroup: null,
                    volume: detonationVolume,
                    pitch: detonationPitch,
                    minDist: detonationMinDist,
                    maxDist: detonationMaxDist,
                    addReverb: detonationAddReverb,
                    addEcho: detonationAddEcho,
                    addLowpass: detonationAddLowpass
                );
            }
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            StopCrackleLoop();
        }

        private void DespawnSelf()
        {
            StopCrackleLoop();
            if (IsServer && NetworkObject != null && NetworkObject.IsSpawned)
                NetworkObject.Despawn(true);
            else
                Destroy(gameObject);
        }

        private void StartCrackleLoop()
        {
            if (crackleLoopClip == null || _crackleLoopInstance != null)
                return;

            _crackleLoopInstance = gameObject.AddComponent<AudioSource>();
            _crackleLoopInstance.clip = crackleLoopClip;
            _crackleLoopInstance.loop = true;
            _crackleLoopInstance.volume = crackleLoopVolume;
            _crackleLoopInstance.pitch = crackleLoopPitch;
            _crackleLoopInstance.spatialBlend = 1f;
            _crackleLoopInstance.rolloffMode = AudioRolloffMode.Logarithmic;
            _crackleLoopInstance.minDistance = crackleLoopMinDist;
            _crackleLoopInstance.maxDistance = crackleLoopMaxDist;
            _crackleLoopInstance.dopplerLevel = 0f;
            if (crackleMixerGroup != null)
                _crackleLoopInstance.outputAudioMixerGroup = crackleMixerGroup;

            _crackleLoopInstance.Play();
        }

        private void StopCrackleLoop()
        {
            if (_crackleLoopInstance == null)
                return;

            _crackleLoopInstance.Stop();
            Destroy(_crackleLoopInstance);
            _crackleLoopInstance = null;
        }
    }
}

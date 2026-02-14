using UnityEngine;

namespace Riviana.Client.UI
{
    [RequireComponent(typeof(Health))]
    public sealed class DamageNumberSpawner : MonoBehaviour
    {
        [Header("Assign a world-space parent that survives enemy death.")]
        [Tooltip("Something like a singleton empty GameObject in the scene named 'WorldFloatingText'.")]
        public Transform floatingParent;

        [Header("Prefab for the floating text")]
        public DamageTextFX damageTextPrefab;

        [Header("Prefab for the floating text when THIS unit is damaged")]
        public DamageTextFX selfDamageTextPrefab;

        [Header("If hitPos == Vector3.zero, we spawn at this offset above the enemy")]
        public Vector3 fallbackOffset = new Vector3(0f, 1.6f, 0f);

        Health _hp;

        void Awake()
        {
            _hp = GetComponent<Health>();
        }

        void OnEnable()
        {
            if (_hp != null)
            {
                _hp.OnDamaged += HandleDamaged;
                _hp.OnDamagedSelf += HandleDamagedSelf;
            }
        }

        void OnDisable()
        {
            if (_hp != null)
            {
                _hp.OnDamaged -= HandleDamaged;
                _hp.OnDamagedSelf -= HandleDamagedSelf;
            }
        }

        void HandleDamaged(float amount, bool isCrit, Vector3 worldPos)
        {
            Debug.Log(
                $"[DamageNumberSpawner] HandleDamaged amount={amount} crit={isCrit} at {worldPos} (owner={gameObject.name})",
                this
            );

            SpawnDamageText(damageTextPrefab, amount, isCrit, worldPos, warnOnMissing: true);
        }

        void HandleDamagedSelf(float amount, bool isCrit, Vector3 worldPos)
        {
            SpawnDamageText(selfDamageTextPrefab, amount, isCrit, worldPos, warnOnMissing: false);
        }

        void SpawnDamageText(DamageTextFX prefab, float amount, bool isCrit, Vector3 worldPos, bool warnOnMissing)
        {
            if (!prefab)
            {
                if (warnOnMissing)
                {
                    Debug.LogWarning("[DamageNumberSpawner] No damageTextPrefab assigned!", this);
                }
                return;
            }

            // pick spawn point
            Vector3 spawnPos = (worldPos == Vector3.zero)
                ? (transform.position + fallbackOffset)
                : worldPos;

            // spawn text into the safe parent (so if THIS enemy dies right now, the text survives)
            DamageTextFX fx = Instantiate(
                prefab,
                spawnPos,
                Quaternion.identity,
                floatingParent ? floatingParent : null
            );

            if (!fx)
            {
                Debug.LogError("[DamageNumberSpawner] Failed to Instantiate DamageTextFX prefab?", this);
                return;
            }

            fx.Initialize(amount, isCrit, spawnPos);
        }
    }
}

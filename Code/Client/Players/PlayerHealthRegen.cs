using UnityEngine;
using Unity.Netcode;

namespace Riviana.Client
{
    [RequireComponent(typeof(Health))]
    public sealed class PlayerHealthRegen : NetworkBehaviour
    {
        [Header("Regen Rates (HP per second)")]
        [SerializeField] float outOfCombatRegenPerSecond = 80f;
        [SerializeField] float inCombatRegenPerSecond = 1f;

        [Header("Combat")]
        [Tooltip("Seconds without taking damage before considered out of combat.")]
        [SerializeField] float outOfCombatDelay = 6f;

        Health _health;
        int _lastHp;
        float _lastDamagedAt;
        float _regenAccumulator;

        void Awake()
        {
            _health = GetComponent<Health>();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsServer && _health != null)
            {
                _lastHp = _health.Current;
                _lastDamagedAt = Time.time;
            }
        }

        void Update()
        {
            if (!IsServer || _health == null)
                return;

            if (_health.IsDead)
                return;

            int current = _health.Current;
            if (current < _lastHp)
                _lastDamagedAt = Time.time;

            _lastHp = current;

            if (current >= _health.Max)
                return;

            bool outOfCombat = (Time.time - _lastDamagedAt) >= outOfCombatDelay;
            float regenRate = outOfCombat ? outOfCombatRegenPerSecond : inCombatRegenPerSecond;
            if (regenRate <= 0f)
                return;

            _regenAccumulator += regenRate * Time.deltaTime;
            if (_regenAccumulator < 1f)
                return;

            int amount = Mathf.FloorToInt(_regenAccumulator);
            _regenAccumulator -= amount;
            _health.Heal(amount);
        }
    }
}

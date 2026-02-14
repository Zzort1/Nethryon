using UnityEngine;
using Riviana.Domain;

namespace Riviana.Client
{
    [RequireComponent(typeof(Health))]
    public sealed class PlayerInit : MonoBehaviour
    {
        public CombatSnapshot Snapshot { get; private set; }

        public event System.Action<CombatSnapshot> OnSnapshotChanged;

        private PlayerExperience _xp;

        void Awake()
        {
            if (GetComponent<Riviana.Client.PlayerHealthRegen>() == null)
                gameObject.AddComponent<Riviana.Client.PlayerHealthRegen>();

            // Initialize a neutral snapshot; level will be overwritten when XP arrives.
            Snapshot = new CombatSnapshot
            {
                level = 1,
                baseStats = new BaseStats { str = 0, agi = 0, @int = 0, vitality = 0 },
                derived = new DerivedTuning { baseHpPerVit = 0f, baseResource = 0, baseCritChance = 0f, baseAttackSpeed = 1.0f },
                offence = new Offence { rangedPower = 0f, spellPower = 0f, critChance = 0f, critDamageMultiplier = 1.25f },
                defence = new Defence { armor = 0f, resilience = 0f }
            };

            _xp = GetComponentInChildren<PlayerExperience>(true);
        }

        void OnEnable()
        {
            if (_xp != null)
            {
                _xp.OnProgressChanged -= OnProgressChanged;
                _xp.OnProgressChanged += OnProgressChanged;
            }
        }

        void OnDisable()
        {
            if (_xp != null) _xp.OnProgressChanged -= OnProgressChanged;
        }

        private void OnProgressChanged(int level, int _, int __)
        {
            var s = Snapshot;
            s.level = Mathf.Max(1, level);
            Snapshot = s;
            OnSnapshotChanged?.Invoke(Snapshot);  // <— add this
        }
        // Keep for future (don’t re-init Health here; server owns HP)
        public void OverrideSnapshot(in CombatSnapshot s, bool _ = false)
        {
            Snapshot = s;
            OnSnapshotChanged?.Invoke(Snapshot);
        }
    }
}

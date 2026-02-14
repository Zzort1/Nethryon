using UnityEngine;
using Unity.Netcode;         // NetworkManager.Singleton.IsServer
using Riviana.Domain;
using Riviana.Systems;

namespace Riviana.Client
{
    [RequireComponent(typeof(Health))]
    public sealed class EnemyInit : MonoBehaviour
    {
        [Header("Config")]
        public string enemyId = "basic_goblin";

        [Tooltip("If > 0, overrides config level after load.")]
        public int overrideLevel = 0;

        [Header("Debug")]
        [SerializeField] private bool debugLogs = false;

        public CombatSnapshot Snapshot { get; private set; }

        private Health _hp;

        void Awake() => _hp = GetComponent<Health>();

        void Start()
        {
            var db  = JsonGameDatabase.Instance;
            var cfg = db ? db.EnemyOrNull(enemyId) : null;

            // Baseline snapshot at level 1.
            CombatSnapshot s;
            if (cfg == null)
            {
                s = new CombatSnapshot
                {
                    level     = 1,
                    baseStats = new BaseStats { str = 6, agi = 6, @int = 3, vitality = 8 },
                    derived   = new DerivedTuning { baseHpPerVit = 10f, baseResource = 0, baseCritChance = 0.02f, baseAttackSpeed = 1.0f },
                    offence   = new Offence { rangedPower = 2f, spellPower = 0f, critChance = 0f, critDamageMultiplier = 1.25f },
                    defence   = new Defence { armor = 0.02f, resilience = 0.0f }
                };
            }
            else
            {
                s = new CombatSnapshot
                {
                    level     = 1,
                    baseStats = cfg.@base,
                    derived   = cfg.derived,
                    offence   = cfg.offence,
                    defence   = cfg.defence
                };
            }

            // Decide final level (override wins).
            int configLevel = (cfg != null) ? Mathf.Max(1, cfg.level) : 1;
            int finalLevel  = configLevel;
            if (overrideLevel > 0)
                finalLevel = Mathf.Max(1, overrideLevel);

            // Apply perLevel once: from level 1 -> finalLevel.
            int delta = Mathf.Max(0, finalLevel - 1);
            if (cfg != null && delta > 0)
                ApplyPerLevel(ref s, cfg, delta);

            s.level = finalLevel;

            // Sanitize / clamp
            Sanitize(ref s);

            Snapshot = s;

            if (debugLogs)
            {
                Debug.Log(
                    $"[EnemyInit] [{name}] id={enemyId} level={Snapshot.level} " +
                    $"STR={Snapshot.baseStats.str} AGI={Snapshot.baseStats.agi} INT={Snapshot.baseStats.@int} VIT={Snapshot.baseStats.vitality} | " +
                    $"HP/VIT={Snapshot.derived.baseHpPerVit:0.###} baseCrit={Snapshot.derived.baseCritChance:0.###} | " +
                    $"spellPower={Snapshot.offence.spellPower:0.###} critChance={Snapshot.offence.critChance:0.###} critMul={Snapshot.offence.critDamageMultiplier:0.###} | " +
                    $"armor={Snapshot.defence.armor:0.###} res={Snapshot.defence.resilience:0.###}",
                    this
                );
            }

            // SERVER owns numbers -> init HP.
            if (_hp && NetworkManager.Singleton && NetworkManager.Singleton.IsServer)
            {
                int maxHp = Mathf.Max(
                    1,
                    Mathf.RoundToInt(
                        Snapshot.baseStats.vitality * Mathf.Max(1f, Snapshot.derived.baseHpPerVit)
                    )
                );

                _hp.ServerInitFromStats(maxHp, maxHp);
            }
        }

        static void ApplyPerLevel(ref CombatSnapshot s, EnemyConfig cfg, int deltaLevels)
        {
            if (cfg == null || cfg.perLevel == null || deltaLevels <= 0) return;

            var pl = cfg.perLevel;

            // BaseStats: accumulate floats, then round once per stat
            s.baseStats.str      += Mathf.RoundToInt(pl.baseStats.str * deltaLevels);
            s.baseStats.agi      += Mathf.RoundToInt(pl.baseStats.agi * deltaLevels);
            s.baseStats.@int     += Mathf.RoundToInt(pl.baseStats.@int * deltaLevels);
            s.baseStats.vitality += Mathf.RoundToInt(pl.baseStats.vitality * deltaLevels);

            // Derived
            s.derived.baseHpPerVit    += pl.derived.baseHpPerVit * deltaLevels;
            s.derived.baseResource    += pl.derived.baseResource * deltaLevels;
            s.derived.baseCritChance  += pl.derived.baseCritChance * deltaLevels;
            s.derived.baseAttackSpeed += pl.derived.baseAttackSpeed * deltaLevels;

            // Offence
            s.offence.rangedPower          += pl.offence.rangedPower * deltaLevels;
            s.offence.spellPower           += pl.offence.spellPower * deltaLevels;
            s.offence.critChance           += pl.offence.critChance * deltaLevels;
            s.offence.critDamageMultiplier += pl.offence.critDamageMultiplier * deltaLevels;

            // Defence
            s.defence.armor      += pl.defence.armor * deltaLevels;
            s.defence.resilience += pl.defence.resilience * deltaLevels;
        }

        static void Sanitize(ref CombatSnapshot s)
        {
            s.level = Mathf.Max(1, s.level);

            s.baseStats.str      = Mathf.Max(0, s.baseStats.str);
            s.baseStats.agi      = Mathf.Max(0, s.baseStats.agi);
            s.baseStats.@int     = Mathf.Max(0, s.baseStats.@int);
            s.baseStats.vitality = Mathf.Max(1, s.baseStats.vitality);

            s.derived.baseHpPerVit    = Mathf.Max(1f, s.derived.baseHpPerVit);
            s.derived.baseAttackSpeed = Mathf.Max(0.01f, s.derived.baseAttackSpeed);
            s.derived.baseCritChance  = NormalizeChance01(s.derived.baseCritChance);

            s.offence.rangedPower = Mathf.Max(0f, s.offence.rangedPower);
            s.offence.spellPower  = Mathf.Max(0f, s.offence.spellPower);

            // Offence critChance is optional override; normalize if present.
            s.offence.critChance = NormalizeChance01(s.offence.critChance);

            s.offence.critDamageMultiplier = Mathf.Max(1.01f, s.offence.critDamageMultiplier);

            s.defence.armor      = Mathf.Clamp01(s.defence.armor);
            s.defence.resilience = Mathf.Clamp01(s.defence.resilience);
        }

        static float NormalizeChance01(float raw)
        {
            // Accept 0..1 or 0..100
            if (raw > 1f) raw *= 0.01f;
            return Mathf.Clamp01(raw);
        }
    }
}

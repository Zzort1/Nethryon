using System;

namespace Riviana.Domain
{
    [Serializable]
    public struct BaseStats
    {
        public int str;
        public int agi;
        public int @int;
        public int vitality;
    }

    [Serializable]
    public struct DerivedTuning
    {
        public float baseHpPerVit;     // <-- must match JSON "baseHpPerVit"
        public float baseResource;
        public float baseCritChance;
        public float baseAttackSpeed;
    }

    [Serializable]
    public struct Offence
    {
        public float rangedPower;
        public float spellPower;
        public float critChance;              // optional override; 0 = use derived.baseCritChance
        public float critDamageMultiplier;    // e.g., 1.25
    }

    [Serializable]
    public struct Defence
    {
        public float armor;       // 0..1
        public float resilience;  // 0..1
    }

    [Serializable]
    public struct CombatSnapshot
    {
        public int level;
        public BaseStats baseStats;
        public DerivedTuning derived;
        public Offence offence;
        public Defence defence;

        public float MaxHP => baseStats.vitality * derived.baseHpPerVit;
    }

    [Serializable]
    public sealed class PlayerConfig
    {
        public int level;
        public BaseStats @base;     // <-- JSON "base" maps here
        public DerivedTuning derived;
        public Offence offence;
        public Defence defence;
    }

    [Serializable]
    public sealed class AbilityConfig
    {
        public string id;
        public string name;
        public string damageType;      // "physical" | "magic"
        public float baseDamage;
        public float apScale;          // linear AP scaling
        public float projectileSpeed;
        public float critChanceBonus;
        public float cooldown;
        public float resourceCost;
        public float castRange;
        public string iconResourcePath;
    }

    [Serializable]
    public sealed class EnemyConfig
    {
        public string id;
        public string name;
        public int level;
        public BaseStats @base;
        public DerivedTuning derived;
        public Offence offence;
        public Defence defence;

        public EnemyPerLevel perLevel;
    }

    [Serializable]
    public struct BaseStatsF
    {
        public float str, agi, @int, vitality;
    }

    [Serializable]
    public struct DerivedTuningF
    {
        public float baseHpPerVit;
        public float baseResource;
        public float baseCritChance;
        public float baseAttackSpeed;
    }

    [Serializable]
    public struct OffenceF
    {
        public float rangedPower;
        public float spellPower;
        public float critChance;
        public float critDamageMultiplier;
    }

    [Serializable]
    public struct DefenceF
    {
        public float armor;
        public float resilience;
    }

    [Serializable]
    public sealed class EnemyPerLevel
    {
        public BaseStatsF baseStats;
        public DerivedTuningF derived;
        public OffenceF offence;
        public DefenceF defence;
    }


    [Serializable]
    public sealed class AbilityDatabase
    {
        public AbilityConfig[] abilities;
    }

    [Serializable]
    public sealed class EnemyDatabase
    {
        public EnemyConfig[] enemies;
    }
}

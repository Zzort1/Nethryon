using System;

namespace Riviana.Domain
{
    [Serializable]
    public struct EnemyScalingTuning
    {
        public float hpPerVit;
        public float atkPerStr;
        public float atkPerAgi;
        public float spellPerInt;
        public float armorPerLevel;
        public float resiliencePerLevel;
    }

    public static class EnemyScaling
    {
        public static void Apply(ref CombatSnapshot s, EnemyScalingTuning tuning, int levelsGained)
        {
            if (levelsGained <= 0) return;

            s.derived.baseHpPerVit = Math.Max(0f, s.derived.baseHpPerVit + tuning.hpPerVit * levelsGained);

            s.offence.rangedPower += (tuning.atkPerStr + tuning.atkPerAgi) * levelsGained;
            s.offence.spellPower += tuning.spellPerInt * levelsGained;

            s.defence.armor = Math.Min(0.75f, s.defence.armor + tuning.armorPerLevel * levelsGained);
            s.defence.resilience = Math.Min(0.50f, s.defence.resilience + tuning.resiliencePerLevel * levelsGained);
        }
    }
}

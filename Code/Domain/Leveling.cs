using System;

namespace Riviana.Domain
{
    public static class Leveling
    {
        public const int LevelCap = 100;

        /// XP required to go from `level` to `level+1`.
        public static int XpToNext(int level)
        {
            if (level >= LevelCap) return 0;
            if (level < 1) level = 1;
            // Linear ramp hits ~4.95M total by 100; easy to reason about
            return 1000 * level;
        }

        /// Sum of XP needed to reach `targetLevel` (i.e., start at level 1 with 0 XP).
        public static int TotalXpToReach(int targetLevel)
        {
            if (targetLevel <= 1) return 0;
            if (targetLevel > LevelCap) targetLevel = LevelCap;
            long n = targetLevel - 1;
            long sum = 1000L * n * (n + 1) / 2; // 1000 * (1 + 2 + ... + (L-1))
            return (int)Math.Min(int.MaxValue, sum);
        }

        /// Level up stat gains (simple baseline you can tune).
        public static void ApplyLevelUps(ref CombatSnapshot s, int levelsGained)
        {
            if (levelsGained <= 0) return;

            s.baseStats.vitality += 3 * levelsGained;
            s.baseStats.str += 2 * levelsGained;
            s.baseStats.agi += 2 * levelsGained;
            s.baseStats.@int += 1 * levelsGained;

            s.offence.rangedPower += 0.6f * levelsGained;
            s.offence.spellPower += 0.6f * levelsGained;
            s.offence.critChance = Math.Min(0.50f, s.offence.critChance + 0.001f * levelsGained); // +0.1%/lvl soft cap
            s.offence.critDamageMultiplier = Math.Max(1.25f, s.offence.critDamageMultiplier);        // keep >=1.25

            s.defence.armor = Math.Min(0.75f, s.defence.armor + 0.002f * levelsGained);
            s.defence.resilience = Math.Min(0.50f, s.defence.resilience + 0.001f * levelsGained);
        }
    }

    /// XP award policy for a single mob kill.
    public static class XpAwards
    {
        /// Returns per-kill XP before any rested/bonus modifiers.
        /// baseXp: your baseline for equal-level non-elite.
        public static int MobXp(int mobLevel, int playerLevel, int baseXp, float eliteMult = 1f)
        {
            int dl = mobLevel - playerLevel;             // + if harder, - if easier
            float scale = 1f + 0.12f * dl;               // �12% per level difference
            if (dl <= -10) scale = 0.10f;                // trivial
            if (dl >= +10) scale = 2.50f;                // brutal
            float v = baseXp * scale * Math.Max(0.1f, eliteMult);
            int xp = (int)Math.Round(v);
            return Math.Max(1, xp);
        }
    }
}

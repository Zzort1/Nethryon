// Domain/CombatMath.cs
using System;

namespace Riviana.Domain
{
    public static partial class CombatMath
    {
        // ===== Level & AP tuning (your existing knobs) =========================
        // Early feels punchy; late is gentler than before
        const int   EARLY_BREAK_LEVEL = 10;
        const float EARLY_RATE  = 1.158f; // ~3.75x by L10 (same as before)
        const float LATE_RATE   = 1.043f; // slightly less late growth

        // Lower advantage vs low-level mobs; smaller clamp
        const float VS_DELTA_RATE  = 1.03f;
        const int   VS_DELTA_CLAMP = 6;

        // Optional AP soft-cap: apEff = ap * K / (K + ap)
        const float AP_SOFTCAP_K = 120f; // lower → stronger cap (try 100–150)

        // ===== Crit tuning (new) ==============================================
        // Minimum baseline crit chance (8%)
        public const float MIN_CRIT_BASE = 0.08f;

        // Per-level bonus (0.25% per level above 1)
        public const float LEVEL_CRIT_PER_LEVEL = 0.0025f;

        // Stat scaling (per point). AGI contributes more than INT by default.
        public const float AGI_CRIT_PER_POINT = 0.00025f; // 0.025% per AGI
        public const float INT_CRIT_PER_POINT = 0.00015f; // 0.015% per INT

        // Hard cap (pre/post resilience)
        public const float CRIT_CAP = 0.60f;

        // ----------------------------------------------------------------------

        public static float LevelDamageMultiplier(int level)
        {
            if (level <= 1) return 1f;
            if (level <= EARLY_BREAK_LEVEL)
                return Pow(EARLY_RATE, level - 1);

            float early = Pow(EARLY_RATE, EARLY_BREAK_LEVEL - 1);
            int lateLvls = level - EARLY_BREAK_LEVEL;
            return early * Pow(LATE_RATE, lateLvls);
        }

        /// <summary>
        /// Attacker-side crit chance from level + stats + gear/db.
        /// Does NOT include defender Resilience. No Unity refs.
        /// </summary>
        public static float CritChanceFromStats(in CombatSnapshot s)
        {
            // Flat sources (gear/talents/db). Treat negatives as 0.
            float flat = Max0(s.derived.baseCritChance) + Max0(s.offence.critChance);

            // Per-level bonus (starts at L2)
            float levelBonus = Math.Max(0, s.level - 1) * LEVEL_CRIT_PER_LEVEL;

            // Stat scaling (AGI/INT)
            float statBonus =
                s.baseStats.agi * AGI_CRIT_PER_POINT +
                s.baseStats.@int * INT_CRIT_PER_POINT;

            float raw = MIN_CRIT_BASE + flat + levelBonus + statBonus;
            return Clamp01(raw, 0f, CRIT_CAP);
        }

        /// <summary>
        /// Final crit chance against a defender (applies Resilience multiplicatively).
        /// Ability crit bonus is added before resilience, then capped.
        /// </summary>
        public static float CritChanceVersus(in CombatSnapshot attacker,
                                             in CombatSnapshot defender,
                                             float abilityCritBonus = 0f)
        {
            float baseCrit = CritChanceFromStats(attacker) + Max0(abilityCritBonus);
            baseCrit = Clamp01(baseCrit, 0f, CRIT_CAP);

            float resilience = Clamp01(defender.defence.resilience, 0f, 1f);
            float vs = baseCrit * (1f - resilience);
            return Clamp01(vs, 0f, CRIT_CAP);
        }

        public static DamageResult ComputeDamage(in CombatSnapshot attacker,
                                                 in CombatSnapshot defender,
                                                 in AbilityConfig ability)
        {
            var type = ParseDamageType(ability.damageType);

            // 1) Build AP (softer stat weights, emphasize explicit power)
            float ap = (type == DamageType.Physical)
                ? attacker.baseStats.str * 0.30f
                + attacker.baseStats.agi * 0.10f
                + attacker.offence.rangedPower
                : attacker.baseStats.@int * 0.60f
                + attacker.offence.spellPower;

            // Optional soft cap to avoid runaway at high stat totals
            ap = SoftCap(ap, AP_SOFTCAP_K);

            // 2) Linear AP scaling + base
            float apScale = (ability.apScale <= 0f ? 1f : ability.apScale);
            float dmg     = ability.baseDamage + ap * apScale;

            // 3) Level power (non-linear, piecewise)
            dmg *= LevelDamageMultiplier(attacker.level);

            // 4) Relative level bonus/penalty (reduced)
            int delta = Math.Clamp(attacker.level - defender.level, -VS_DELTA_CLAMP, VS_DELTA_CLAMP);
            if (delta > 0)      dmg *= Pow(VS_DELTA_RATE, delta);
            else if (delta < 0) dmg /= Pow(VS_DELTA_RATE, -delta);

            // 5) Crit (use new model)
            float critChance = CritChanceVersus(attacker, defender, ability.critChanceBonus);
            bool crit = Roll(critChance);
            if (crit) dmg *= Math.Max(1f, attacker.offence.critDamageMultiplier);

            // 6) Mitigation
            if (type == DamageType.Physical) dmg *= (1f - Clamp01(defender.defence.armor, 0f, 1f));
            dmg *= (1f - Clamp01(defender.defence.resilience * 0.5f, 0f, 1f));
            if (dmg < 0f) dmg = 0f;

            return new DamageResult { finalDamage = dmg, isCrit = crit };
        }

        // --- helpers ---
        static DamageType ParseDamageType(string s)
        {
            if (string.IsNullOrEmpty(s)) return DamageType.Physical;
            s = s.ToLowerInvariant();
            if (s == "physical" || s == "phys") return DamageType.Physical;
            // treat elementals as magic for now
            // (fire, frost, lightning, arcane, shadow, holy, poison, etc.)
            return DamageType.Magic;
        }

        static float SoftCap(float ap, float k) => ap * (k / (k + ap)); // smooth diminishing returns

        static float Clamp01(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        static float Max0(float v) => v < 0f ? 0f : v;

        static bool  Roll(float p01) { var r = _rng.NextDouble(); return r < p01; }
        static float Pow(float b, int e)   => (float)System.Math.Pow(b, e);
        static float Pow(float b, float e) => (float)System.Math.Pow(b, e);

        static readonly Random _rng = new Random();
    }
}

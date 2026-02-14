using UnityEngine;

namespace Riviana.Domain
{
    public static class EnemyDamageCurves
    {
        // Tuned anchors:
        // L1   = 8
        // L50  = 2500
        // L100 = 12000
        private const float D1 = 8f;
        private const float A  = 931.1607857f;
        private const float B  = 0.0265691356f;

        /// <summary>
        /// Exponential-ish curve for lightning (absolute damage).
        /// Clamp to [1..100] by default since you referenced level 100.
        /// </summary>
        public static float LightningDamage(int level)
        {
            level = Mathf.Clamp(level, 1, 100);
            float t = level - 1f;
            return D1 + A * (Mathf.Exp(B * t) - 1f);
        }

        /// <summary>
        /// If you want the SAME growth curve but different baseline per enemy/ability,
        /// scale around level 1 so level 1 == baseAtLevel1.
        /// </summary>
        public static float ScaledFromLevel1(int level, float baseAtLevel1)
        {
            float curveAt1 = LightningDamage(1);
            float curveAtL = LightningDamage(level);
            float ratio = curveAtL / Mathf.Max(0.001f, curveAt1);
            return baseAtLevel1 * ratio;
        }
    }
}

using System;

namespace Riviana.Domain
{
    /// What kind of damage an ability does.
    public enum DamageType
    {
        Physical = 0,
        Magic = 1
    }

    /// Result of a single damage computation.
    [Serializable]
    public struct DamageResult
    {
        public float finalDamage;   // post-crit, post-mitigation
        public bool isCrit;        // if a crit was applied
    }
}

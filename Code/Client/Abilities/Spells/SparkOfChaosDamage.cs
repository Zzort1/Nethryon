using UnityEngine;
using Riviana.Domain;
using Riviana.Client.AI;

namespace Riviana.Client
{
    public static class SparkOfChaosDamage
    {
        public static void ApplyDetonation(
            Vector3 explosionCenter,
            float radius,
            LayerMask enemyLayer,
            AbilityConfig ability,
            CombatSnapshot attackerSnapshot,
            Component attacker,
            ulong attackerClientId,
            string debuffId,
            float dotDuration,
            float dotTickInterval,
            float dotTickMultiplier,
            float damageMultiplier)
        {
            if (ability == null)
                return;

            Collider[] hits = Physics.OverlapSphere(
                explosionCenter,
                Mathf.Max(0.1f, radius),
                enemyLayer,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hits.Length; i++)
            {
                var hit = hits[i];
                if (!hit) continue;

                var defenderInit = hit.GetComponentInParent<EnemyInit>();
                var health = hit.GetComponentInParent<Health>();
                if (health == null || defenderInit == null) continue;

                DamageResult baseResult;
                try
                {
                    baseResult = CombatMath.ComputeDamage(attackerSnapshot, defenderInit.Snapshot, ability);
                }
                catch (System.Exception ex)
                {
                    Debug.LogError($"[SparkOfChaos] ComputeDamage failed: {ex}");
                    baseResult = new DamageResult { finalDamage = 1f, isCrit = false };
                }

                float finalDamage = Mathf.Max(0.01f, baseResult.finalDamage * Mathf.Max(0.1f, damageMultiplier));
                health.ApplyDamageDetailed(finalDamage, baseResult.isCrit, explosionCenter, attackerClientId);

                if (!string.IsNullOrWhiteSpace(debuffId) && dotDuration > 0f)
                {
                    health.ServerApplyStatusEffect(debuffId, dotDuration);
                    health.ServerApplyDamageOverTime(
                        debuffId,
                        attackerSnapshot,
                        ability,
                        dotDuration,
                        dotTickInterval,
                        dotTickMultiplier,
                        attackerClientId,
                        attacker);
                }

                var enemyAgent = hit.GetComponentInParent<EnemyAgent>();
                if (enemyAgent != null && attacker != null)
                    enemyAgent.OnDamagedBy(attacker.transform);
            }
        }
    }
}

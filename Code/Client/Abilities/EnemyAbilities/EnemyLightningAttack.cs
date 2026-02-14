using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using Unity.Netcode;
using Riviana.Client; // EnemyInit, Health
using Riviana.Domain; // EnemyDamageCurves

namespace Riviana.Client.AI
{
    [RequireComponent(typeof(EnemyAgent))]
    [RequireComponent(typeof(NavMeshAgent))]
    [RequireComponent(typeof(EnemyLightningNet))]
    public sealed class EnemyLightningAttack : NetworkBehaviour
    {
        [Header("Combat")]
        [SerializeField] private float castRange = 15f;
        [SerializeField] private float cooldownSeconds = 2.5f;
        [SerializeField] private float windupSeconds = 0.35f;

        [Header("Damage Scaling (uses EnemyDamageCurves)")]
        [Tooltip("Baseline for level 1 before curve scaling.")]
        [SerializeField] private float baseDamageAtLevel1 = 10f;

        [Tooltip("Spell power multiplier (added after curve).")]
        [SerializeField] private float damagePerSpellPower = 1.0f;

        [Tooltip("Optional global multiplier for difficulty tuning.")]
        [SerializeField] private float globalDamageMul = 1.0f;

        [Tooltip("Random damage variation (+/-). 0.15 = +/-15%.")]
        [SerializeField, Range(0f, 0.5f)] private float damageRandomPct = 0.15f;

        [Header("Movement Control")]
        [Tooltip("When target is within range, stop moving so we stand still and cast.")]
        [SerializeField] private bool stopWhileInRange = true;

        [Tooltip("How close we allow movement before stopping. Usually slightly inside castRange.")]
        [SerializeField] private float stopDistancePadding = 0.35f;

        [Header("Animation")]
        [Tooltip("Optional. If null, will try GetComponentInChildren<Animator>().")]
        [SerializeField] private Animator animator;

        [Tooltip("Animator Trigger to fire when a cast starts (windup begins).")]
        [SerializeField] private string attackTriggerName = "Attack";

        [Header("Debug")]
        [SerializeField] private bool debugLogs = false;

        private EnemyAgent _enemyAgent;
        private NavMeshAgent _nav;
        private EnemyLightningNet _net;
        private EnemyInit _init;

        private float _nextCastTime;
        private Coroutine _castRoutine;

        private int _attackTriggerHash;

        private void Awake()
        {
            _enemyAgent = GetComponent<EnemyAgent>();
            _nav = GetComponent<NavMeshAgent>();
            _net = GetComponent<EnemyLightningNet>();
            _init = GetComponent<EnemyInit>();

            ResolveAnimator();
            _attackTriggerHash = Animator.StringToHash(string.IsNullOrWhiteSpace(attackTriggerName) ? "Attack" : attackTriggerName);
        }

        private void OnValidate()
        {
            _attackTriggerHash = Animator.StringToHash(string.IsNullOrWhiteSpace(attackTriggerName) ? "Attack" : attackTriggerName);
        }

        private void ResolveAnimator()
        {
            if (animator != null) return;
            animator = GetComponentInChildren<Animator>(true);
        }

        private void Update()
        {
            if (!IsServer) return;
            if (_enemyAgent == null || _nav == null || _net == null) return;

            if (_enemyAgent._state != EnemyAgent.State.Chase)
            {
                ClearStop();
                return;
            }

            var target = _enemyAgent.Target;
            if (!target)
            {
                ClearStop();
                return;
            }

            float range2 = castRange * castRange;
            float d2 = (target.position - transform.position).sqrMagnitude;

            bool inRange = d2 <= range2;

            if (stopWhileInRange && inRange) ApplyStop();
            else ClearStop();

            if (!inRange) return;
            if (Time.time < _nextCastTime) return;
            if (_castRoutine != null) return;

            _castRoutine = StartCoroutine(CastRoutine(target));
        }

        private IEnumerator CastRoutine(Transform target)
        {
            _nextCastTime = Time.time + Mathf.Max(0.05f, cooldownSeconds);

            // Replicate the "Attack" trigger at cast start (windup begins)
            PlayAttackAnimClientRpc();

            if (windupSeconds > 0f)
                yield return new WaitForSeconds(windupSeconds);

            _castRoutine = null;

            if (!IsServer) yield break;
            if (_enemyAgent == null || _enemyAgent._state != EnemyAgent.State.Chase) yield break;
            if (!target) yield break;

            float d2 = (target.position - transform.position).sqrMagnitude;
            if (d2 > castRange * castRange) yield break;

            // --- Compute Damage ---
            bool isCrit;
            float dmg = ComputeLightningDamage(out isCrit);

            var targetHealth =
                target.GetComponent<Health>() ??
                target.GetComponentInParent<Health>();

            if (targetHealth != null && targetHealth.IsInitialized && !targetHealth.IsDead)
                targetHealth.ApplyNpcDamage(dmg, isCrit, target.position);

            // --- VFX ---
            _net.ServerPlayLightning(target);

            if (debugLogs)
                Debug.Log($"[{name}] Lightning -> {target.name} dmg={dmg:0.0} crit={isCrit}", this);
        }

        private float ComputeLightningDamage(out bool isCrit)
        {
            // Defaults
            int level = 1;
            float spellPower = 0f;
            float critChance = 0f;
            float critMul = 1.25f;

            bool hadInit = (_init != null);

            if (_init != null)
            {
                var s = _init.Snapshot;

                // Raw snapshot values
                DL($"Snapshot: level={s.level}, spellPower={s.offence.spellPower}, critChance={s.offence.critChance}, critMul={s.offence.critDamageMultiplier}");

                level = Mathf.Max(1, s.level);
                spellPower = Mathf.Max(0f, s.offence.spellPower);

                critChance = (s.offence.critChance > 0f) ? s.offence.critChance : s.derived.baseCritChance;
                critChance = Mathf.Clamp01(critChance);

                critMul = Mathf.Max(1.01f, s.offence.critDamageMultiplier);

                DL($"Sanitized: level={level}, spellPower={spellPower:0.###}, critChance(clamped)={critChance:0.###}, critMul={critMul:0.###}");
            }
            else
            {
                DL("EnemyInit missing -> using defaults.");
            }

            // ---- Base damage (curve) ----
            float baseDamage = EnemyDamageCurves.ScaledFromLevel1(level, baseDamageAtLevel1);
            DL($"BaseCurve: baseDamageAtLevel1={baseDamageAtLevel1:0.###}, level={level} => baseDamage={baseDamage:0.###}");

            // ---- Add spell power scaling ----
            float spTerm = spellPower * Mathf.Max(0f, damagePerSpellPower);
            DL($"SpellPower: spellPower={spellPower:0.###} * damagePerSpellPower={damagePerSpellPower:0.###} => +{spTerm:0.###}");

            float dmg = baseDamage + spTerm;

            // ---- Global multiplier ----
            float gmul = Mathf.Max(0.01f, globalDamageMul);
            dmg *= gmul;
            DL($"GlobalMul: globalDamageMul={globalDamageMul:0.###} (used={gmul:0.###}) => dmg={dmg:0.###}");

            // ---- Random variation ----
            float pct = Mathf.Clamp(damageRandomPct, 0f, 0.95f);
            float roll = Random.Range(1f - pct, 1f + pct);
            float dmgBeforeRand = dmg;
            dmg *= roll;
            DL($"Random: pct={pct:0.###} => roll={roll:0.###} | {dmgBeforeRand:0.###} -> {dmg:0.###}");

            // ---- Crit roll ----
            float critRoll = Random.value;
            bool canCrit = critChance > 0f;
            isCrit = canCrit && (critRoll < critChance);

            DL($"Crit: canCrit={canCrit} critChance={critChance:0.###} roll={critRoll:0.###} => isCrit={isCrit}");

            if (isCrit)
            {
                float beforeCrit = dmg;
                dmg *= critMul;
                DL($"CritApply: critMul={critMul:0.###} | {beforeCrit:0.###} -> {dmg:0.###}");
            }

            float final = Mathf.Max(0.01f, dmg);
            DL($"FinalDamage: {final:0.###} (hadInit={hadInit})");

            return final;
        }

        private void ApplyStop()
        {
            if (_nav == null) return;
            float stopDist = Mathf.Max(0.1f, castRange - Mathf.Max(0f, stopDistancePadding));
            _nav.stoppingDistance = stopDist;
            _nav.isStopped = true;
            if (_nav.isOnNavMesh)
                _nav.ResetPath();
        }

        private void ClearStop()
        {
            if (_nav == null) return;
            if (_castRoutine == null)
                _nav.isStopped = false;
        }

        [ClientRpc]
        private void PlayAttackAnimClientRpc()
        {
            if (animator == null) ResolveAnimator();
            if (animator == null) return;

            animator.SetTrigger(_attackTriggerHash);
        }

        private void DL(string msg)
        {
            if (!debugLogs) return;
            Debug.Log($"[EnemyLightningAttack] [{name}] {msg}", this);
        }
    }
}

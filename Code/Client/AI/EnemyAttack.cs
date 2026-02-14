using System.Collections;
using Unity.Netcode;
using UnityEngine;
using Riviana.Client; // Health, EnemyInit
using UnityEngine.Audio;

namespace Riviana.Client.AI
{
    [RequireComponent(typeof(EnemyAgent))]
    [RequireComponent(typeof(Riviana.Client.Health))]
    public sealed class EnemyAttack : NetworkBehaviour
    {
        [Header("Attack")]
        [SerializeField] private float attackRange = 1.6f;

        [Tooltip("Cooldown measured from attack START (animation start), not from impact.")]
        [SerializeField] private float attackCooldown = 1.5f;

        [Tooltip("Delay between animation start and when damage is applied (impact moment).")]
        [Min(0f)]
        [SerializeField] private float windupSeconds = 0.35f;

        [Header("Damage Scaling (uses EnemyInit.Snapshot)")]
        [Tooltip("Base melee damage at level 1 (before power/crit/random).")]
        [SerializeField] private float baseDamageAtLevel1 = 10f;

        [Tooltip("Multiply Snapshot.offence.rangedPower by this and add to damage (melee power term).")]
        [SerializeField] private float damagePerRangedPower = 1.0f;

        [Tooltip("Optional final multiplier (difficulty tuning).")]
        [SerializeField] private float globalDamageMul = 1.0f;

        [Tooltip("Random damage variance. 0.15 = +/-15% per hit.")]
        [Range(0f, 0.95f)]
        [SerializeField] private float damageRandomPct = 0.15f;

        [Header("Crit")]
        [Tooltip("If true, roll crits using Snapshot.offence.critChance (fallback to derived.baseCritChance).")]
        [SerializeField] private bool enableCrit = true;

        [Header("Animation")]
        [Tooltip("Optional. If null, will try GetComponentInChildren<Animator>().")]
        [SerializeField] private Animator animator;

        [Tooltip("Normal trigger base. Variants: Attack, Attack2, Attack3...")]
        [SerializeField] private string attackTriggerBase = "Attack";

        [Tooltip("How many normal variants exist (1 = Attack only, 2 = Attack+Attack2, etc.)")]
        [Min(1)]
        [SerializeField] private int attackVariantCount = 1;

        [Tooltip("Crit trigger base. Variants: Crit, Crit1, Crit2...")]
        [SerializeField] private string critTriggerBase = "Crit";

        [Tooltip("How many crit variants exist (1 = Crit only, 2 = Crit+Crit1, etc.)")]
        [Min(1)]
        [SerializeField] private int critVariantCount = 1;

        [Header("Animation Randomness")]
        [Tooltip("If enabled, we sometimes try to avoid repeating the same animation twice in a row. " +
                 "With only 2 variants, ALWAYS-avoid-repeat causes 1,2,1,2... so this uses a chance instead.")]
        [SerializeField] private bool avoidImmediateRepeat = false;

        [Tooltip("When avoidImmediateRepeat is on and we rolled the same as last time, re-roll with this chance.")]
        [Range(0f, 1f)]
        [SerializeField] private float avoidRepeatChance = 0.35f;

        [Header("Debug")]
        [SerializeField] private bool debugLogs = false;

        public float AttackRange => attackRange;

        private EnemyAgent _agent;
        private Riviana.Client.Health _selfHealth;
        private EnemyInit _init;

        private float _nextAttackTime;
        private Coroutine _attackRoutine;

        // Animation internals
        private int[] _attackTriggerHashes;
        private int[] _critTriggerHashes;
        private int _lastAttackVariant = -1;
        private int _lastCritVariant = -1;


        [Header("Audio (Networked)")]
        [SerializeField] private AudioMixerGroup meleeMixerGroup;

        // You can set either a single clip OR a list. If list has entries, it will be used.
        [SerializeField] private AudioClip swingSfx;
        [SerializeField] private AudioClip[] swingSfxVariants;

        [SerializeField, Range(0f, 1f)] private float swingVolume = 0.8f;
        [SerializeField] private float swingPitch = 1.0f;
        [SerializeField] private float swingMinDist = 2f;
        [SerializeField] private float swingMaxDist = 18f;

        [SerializeField] private AudioClip impactSfx;
        [SerializeField] private AudioClip[] impactSfxVariants;

        [SerializeField, Range(0f, 1f)] private float impactVolume = 0.9f;
        [SerializeField] private float impactPitch = 1.0f;
        [SerializeField] private float impactMinDist = 2f;
        [SerializeField] private float impactMaxDist = 20f;

        private void Awake()
        {
            _agent = GetComponent<EnemyAgent>();
            _selfHealth = GetComponent<Riviana.Client.Health>();
            _init = GetComponent<EnemyInit>();

            ResolveAnimator();
            RebuildAllTriggerHashes();
        }

        private void OnValidate()
        {
            RebuildAllTriggerHashes();
        }

        private void ResolveAnimator()
        {
            if (animator != null) return;
            animator = GetComponentInChildren<Animator>(true);
        }

        private AudioClip PickClip(AudioClip single, AudioClip[] variants)
        {
            if (variants != null && variants.Length > 0)
                return variants[Random.Range(0, variants.Length)];
            return single;
        }

        private void RebuildAllTriggerHashes()
        {
            // Normal: Attack, Attack2, Attack3...
            _attackTriggerHashes = BuildTriggerHashes(
                baseName: string.IsNullOrWhiteSpace(attackTriggerBase) ? "Attack" : attackTriggerBase,
                count: Mathf.Max(1, attackVariantCount),
                numberedSuffixStartsAt: 2 // Attack2...
            );

            // Crit: Crit, Crit1, Crit2...
            _critTriggerHashes = BuildTriggerHashes(
                baseName: string.IsNullOrWhiteSpace(critTriggerBase) ? "Crit" : critTriggerBase,
                count: Mathf.Max(1, critVariantCount),
                numberedSuffixStartsAt: 1 // Crit1...
            );

            if (_lastAttackVariant >= _attackTriggerHashes.Length) _lastAttackVariant = -1;
            if (_lastCritVariant >= _critTriggerHashes.Length) _lastCritVariant = -1;
        }

        private static int[] BuildTriggerHashes(string baseName, int count, int numberedSuffixStartsAt)
        {
            // Variant 0 = baseName ("Attack" / "Crit")
            // Variant 1+ = baseName + suffix (Attack2..., Crit1...)
            var hashes = new int[count];
            hashes[0] = Animator.StringToHash(baseName);

            for (int i = 1; i < count; i++)
            {
                int suffix = numberedSuffixStartsAt + (i - 1);
                hashes[i] = Animator.StringToHash($"{baseName}{suffix}");
            }

            return hashes;
        }

        private int PickVariantIndexServer(bool isCrit)
        {
            var arr = isCrit ? _critTriggerHashes : _attackTriggerHashes;
            int count = arr?.Length ?? 0;
            if (count <= 1) return 0;

            int last = isCrit ? _lastCritVariant : _lastAttackVariant;
            int idx = Random.Range(0, count);

            // Chance-based "avoid repeat" (prevents deterministic alternation with 2 variants)
            if (avoidImmediateRepeat && idx == last && Random.value < avoidRepeatChance)
            {
                // Re-roll once; still allowed to repeat (natural), just less likely.
                idx = Random.Range(0, count);
            }

            if (isCrit) _lastCritVariant = idx;
            else _lastAttackVariant = idx;

            return idx;
        }

        private void Update()
        {
            if (!IsServer)
            {
                if (debugLogs) Debug.Log($"[{name}] EnemyAttack early return: not server.", this);
                return;
            }

            if (_agent == null || _selfHealth == null || _selfHealth.IsDead)
            {
                if (debugLogs)
                    Debug.Log($"[{name}] EnemyAttack early return: agent={_agent != null}, health={_selfHealth != null}, isDead={_selfHealth != null && _selfHealth.IsDead}.", this);
                StopAttackRoutineIfRunning();
                return;
            }

            if (_agent._state != EnemyAgent.State.Chase)
            {
                if (debugLogs) Debug.Log($"[{name}] EnemyAttack early return: state={_agent._state}.", this);
                StopAttackRoutineIfRunning();
                return;
            }

            var target = _agent.Target;
            if (!target)
            {
                if (debugLogs) Debug.Log($"[{name}] EnemyAttack early return: no target.", this);
                StopAttackRoutineIfRunning();
                return;
            }

            // If already winding up, let the routine finish (it will re-check range at impact).
            if (_attackRoutine != null) return;

            // Only start an attack when in range AND cooldown is ready.
            if (!IsInMeleeRange(target, attackRange)) return;
            if (Time.time < _nextAttackTime) return;

            _attackRoutine = StartCoroutine(AttackRoutine(target));
        }

        private enum MeleeSfxType : byte { Swing = 0, Impact = 1 }

        [ClientRpc]
        private void PlayMeleeSfxClientRpc(byte type, Vector3 worldPos)
        {
            var sfxType = (MeleeSfxType)type;

            AudioClip clip;
            float vol, pitch, minD, maxD;

            if (sfxType == MeleeSfxType.Swing)
            {
                clip = PickClip(swingSfx, swingSfxVariants);
                vol = swingVolume;
                pitch = swingPitch;
                minD = swingMinDist;
                maxD = swingMaxDist;
            }
            else
            {
                clip = PickClip(impactSfx, impactSfxVariants);
                vol = impactVolume;
                pitch = impactPitch;
                minD = impactMinDist;
                maxD = impactMaxDist;
            }

            if (clip == null) return;

            // Reuse your existing helper used in EnemyLightningNet.
            AudioOneShot3D.PlayBoomy(
                clip: clip,
                position: worldPos,
                mixerGroup: meleeMixerGroup,
                volume: vol,
                pitch: pitch,
                minDist: minD,
                maxDist: maxD,
                addReverb: true,
                addEcho: false,
                addLowpass: true
            );
        }


        private IEnumerator AttackRoutine(Transform target)
        {
            // Cooldown from attack START
            _nextAttackTime = Time.time + Mathf.Max(0.01f, attackCooldown);

            // Snapshot inputs now, roll crit now so animation matches damage type.
            GetDamageInputs(out int level, out float rangedPower, out float critChance01, out float critMul);
            bool isCrit = RollCritServer(critChance01);

            int variantIndex = PickVariantIndexServer(isCrit);

            // Replicate animation start immediately
            PlayAttackAnimClientRpc(isCrit, variantIndex);

            PlayMeleeSfxClientRpc((byte)MeleeSfxType.Swing, transform.position);

            // Wait until the impact moment in the animation
            if (windupSeconds > 0f)
                yield return new WaitForSeconds(windupSeconds);

            _attackRoutine = null;

            // Impact-time validation (miss if anything changed)
            if (!IsServer) yield break;
            if (_agent == null || _agent._state != EnemyAgent.State.Chase) yield break;
            if (_selfHealth == null || _selfHealth.IsDead) yield break;
            if (!target) yield break;

            var targetHealth =
                target.GetComponent<Riviana.Client.Health>() ??
                target.GetComponentInParent<Riviana.Client.Health>();

            if (targetHealth == null) yield break;
            if (!targetHealth.IsInitialized) yield break;
            if (targetHealth.IsDead) yield break;

            // Re-check range at IMPACT time (so players can dodge out)
            if (!IsInMeleeRange(target, attackRange))
            {
                if (debugLogs) Debug.Log($"[{name}] Melee MISS (moved out of range before impact).", this);
                yield break;
            }

            float dmg = ComputeMeleeDamage(level, rangedPower, isCrit, critMul);
            targetHealth.ApplyNpcDamage(dmg, isCrit, target.position);
            PlayMeleeSfxClientRpc((byte)MeleeSfxType.Impact, target.position);

            if (debugLogs)
                Debug.Log($"[{name}] Melee HIT -> {target.name} dmg={dmg:0.0} crit={isCrit} anim={(isCrit ? "Crit" : "Attack")}#{variantIndex}", this);
        }

        private void StopAttackRoutineIfRunning()
        {
            if (_attackRoutine == null) return;
            StopCoroutine(_attackRoutine);
            _attackRoutine = null;
        }

        // NOTE: Correct range check (above line would always be 0). Use this:
        private bool IsInMeleeRange(Transform target, float range)
        {
            float r2 = range * range;
            return (target.position - transform.position).sqrMagnitude <= r2;
        }

        private void GetDamageInputs(out int level, out float rangedPower, out float critChance01, out float critMul)
        {
            // Defaults
            level = 1;
            rangedPower = 0f;
            critChance01 = 0f;
            critMul = 1.25f;

            if (_init == null)
            {
                DL("EnemyInit missing -> using defaults.");
                return;
            }

            var s = _init.Snapshot;

            level = Mathf.Max(1, s.level);
            rangedPower = Mathf.Max(0f, s.offence.rangedPower);

            float rawCrit = (s.offence.critChance > 0f) ? s.offence.critChance : s.derived.baseCritChance;
            critChance01 = Mathf.Clamp01(rawCrit);

            critMul = Mathf.Max(1.01f, s.offence.critDamageMultiplier);

            DL($"Inputs: level={level}, rangedPower={rangedPower:0.###}, critChance01={critChance01:0.###}, critMul={critMul:0.###}");
        }

        private bool RollCritServer(float critChance01)
        {
            if (!enableCrit) { DL("Crit: disabled."); return false; }
            if (critChance01 <= 0f) { DL("Crit: chance is 0."); return false; }

            float roll = Random.value;
            bool isCrit = roll < critChance01;
            DL($"CritRoll: chance={critChance01:0.###} roll={roll:0.###} => {isCrit}");
            return isCrit;
        }

        private float ComputeMeleeDamage(int level, float rangedPower, bool isCrit, float critMul)
        {
            // ---- Base damage (curve) ----
            float baseDamage = Riviana.Domain.EnemyDamageCurves.ScaledFromLevel1(level, baseDamageAtLevel1);
            DL($"BaseCurve: baseDamageAtLevel1={baseDamageAtLevel1:0.###}, level={level} => baseDamage={baseDamage:0.###}");

            // ---- Add rangedPower scaling (melee power term) ----
            float powerTerm = rangedPower * Mathf.Max(0f, damagePerRangedPower);
            DL($"Power: rangedPower={rangedPower:0.###} * damagePerRangedPower={damagePerRangedPower:0.###} => +{powerTerm:0.###}");

            float dmg = baseDamage + powerTerm;

            // ---- Global multiplier ----
            float gmul = Mathf.Max(0.01f, globalDamageMul);
            dmg *= gmul;
            DL($"GlobalMul: globalDamageMul={globalDamageMul:0.###} (used={gmul:0.###}) => dmg={dmg:0.###}");

            // ---- Random variation ----
            float pct = Mathf.Clamp(damageRandomPct, 0f, 0.95f);
            float roll = Random.Range(1f - pct, 1f + pct);
            float beforeRand = dmg;
            dmg *= roll;
            DL($"Random: pct={pct:0.###} => roll={roll:0.###} | {beforeRand:0.###} -> {dmg:0.###}");

            // ---- Crit apply ----
            if (isCrit)
            {
                float beforeCrit = dmg;
                dmg *= critMul;
                DL($"CritApply: critMul={critMul:0.###} | {beforeCrit:0.###} -> {dmg:0.###}");
            }

            float final = Mathf.Max(0.01f, dmg);
            DL($"FinalDamage: {final:0.###}");
            return final;
        }

        private void DL(string msg)
        {
            if (!debugLogs) return;
            Debug.Log($"[EnemyAttack] [{name}] {msg}", this);
        }

        [ClientRpc]
        private void PlayAttackAnimClientRpc(bool isCrit, int variantIndex)
        {
            if (animator == null) ResolveAnimator();
            if (animator == null) return;

            if (_attackTriggerHashes == null || _attackTriggerHashes.Length == 0 ||
                _critTriggerHashes == null || _critTriggerHashes.Length == 0)
            {
                RebuildAllTriggerHashes();
            }

            var arr = isCrit ? _critTriggerHashes : _attackTriggerHashes;
            int count = arr.Length;
            if (count <= 0) return;

            int idx = Mathf.Clamp(variantIndex, 0, count - 1);
            animator.SetTrigger(arr[idx]);
        }
    }
}

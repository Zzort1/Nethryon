using UnityEngine;
using Unity.Netcode;
using UnityEngine.Audio;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using Riviana.Domain;

namespace Riviana.Client
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class SwordSwingDebugCastRouter : NetworkBehaviour
    {
        [Header("Ability")]
        [SerializeField] private SwordSwingAbilityHandler swordSwingHandler;
        [SerializeField] private string abilityId = "sword_swing_1h";

        [Header("Animation (owner client)")]
        [SerializeField] private Animator animator;
        [SerializeField] private string attackTriggerName = "GeneralSkill1";

        [Header("SYNC COOLDOWN")]
        [Tooltip("Hard lock: minimum seconds between swings (animation + damage).")]
        [SerializeField] private float swingCycleSeconds = 1.5f;

        [Tooltip("If true and DB/config cooldown exists, prefer that (otherwise use swingCycleSeconds).")]
        [SerializeField] private bool preferConfigCooldown = false;

        [Header("Context wiring")]
        [SerializeField] private Transform casterRoot;          // if null, uses this.transform
        [SerializeField] private Transform muzzle;             // optional
        [SerializeField] private AbilityPrefabRegistry prefabs; // optional
        [SerializeField] private AudioMixerGroup mixerGroup;    // optional
        [SerializeField] private LayerMask enemyLayer;

        [Tooltip("A transform whose FORWARD reflects the player's look pitch (head/chest aim). If null uses casterRoot.")]
        [SerializeField] private Transform aimTransform; // pitch-influenced transform
        [SerializeField] private float castRange = 5.0f;

        [Header("Impact Aim Timing")]
        [Tooltip("Send impact aim this many seconds BEFORE server impact time. 0.03–0.10 is typical.")]
        [SerializeField] private float impactAimLeadSeconds = 0.05f;

        private PlayerInit _playerInit;
        private AbilityConfig _cfg;

        private float _nextLocalAllowedTime;
        private float _nextServerAllowedTime;

        // owner-only pending impact send
        private uint _pendingSwingSeq;
        private float _pendingImpactSendTime;
        private bool _hasPendingImpactSend;

        private void Awake()
        {
            if (!casterRoot) casterRoot = transform;
            _playerInit = casterRoot.GetComponentInChildren<PlayerInit>(true);

            Debug.Log($"[SwordSwingRouter] Awake on {name} (IsServer={NetworkManager.Singleton && NetworkManager.Singleton.IsServer})");
        }

        private void Start()
        {
            if (!swordSwingHandler)
                Debug.LogWarning("[SwordSwingRouter] swordSwingHandler not assigned.");
            if (!_playerInit)
                Debug.LogWarning("[SwordSwingRouter] PlayerInit not found (damage may be wrong / default).");
            if (enemyLayer.value == 0)
                Debug.LogWarning("[SwordSwingRouter] enemyLayer is 0 (Nothing). Overlap will hit nothing.");
            if (!animator)
                Debug.LogWarning("[SwordSwingRouter] Animator not assigned (attack animation won't play).");

            _cfg = BuildContext().GetConfigOrNull(abilityId);
        }

        private void Update()
        {
            if (!IsOwner) return;

            // fire scheduled "impact aim" send
            if (_hasPendingImpactSend && Time.time >= _pendingImpactSendTime)
            {
                _hasPendingImpactSend = false;
                Vector3 aim3D = GetAim3DNow();
                ImpactAimServerRpc(_pendingSwingSeq, aim3D);
            }

#if ENABLE_INPUT_SYSTEM
            bool pressed = Keyboard.current != null && Keyboard.current.digit1Key.wasPressedThisFrame;
#else
            bool pressed = Input.GetKeyDown(KeyCode.Alpha1);
#endif
            if (!pressed) return;

            float cd = GetSyncedCooldownSeconds();

            if (Time.time < _nextLocalAllowedTime)
            {
                float remain = _nextLocalAllowedTime - Time.time;
                Debug.Log($"[SwordSwingRouter] CLIENT ignored (cooldown). remain={remain:0.00}s cd={cd:0.00}s");
                return;
            }

            _nextLocalAllowedTime = Time.time + cd;

            // Optional: local immediate anim for snappy feel
            if (animator)
            {
                animator.ResetTrigger(attackTriggerName);
                animator.SetTrigger(attackTriggerName);
            }

            AttackStartServerRpc();
        }

        private Vector3 GetAim3DNow()
        {
            Transform a = aimTransform ? aimTransform : casterRoot;
            Vector3 aim3D = a ? a.forward : Vector3.forward;
            if (aim3D.sqrMagnitude < 0.0001f && casterRoot) aim3D = casterRoot.forward;
            if (aim3D.sqrMagnitude < 0.0001f) aim3D = Vector3.forward;
            return aim3D.normalized;
        }

        private float GetSyncedCooldownSeconds()
        {
            if (!preferConfigCooldown) return swingCycleSeconds;

            if (_cfg != null && _cfg.cooldown > 0f)
                return _cfg.cooldown;

            return swingCycleSeconds;
        }

        [ServerRpc]
        private void AttackStartServerRpc(ServerRpcParams rpcParams = default)
        {
            float cd = GetSyncedCooldownSeconds();

            if (Time.time < _nextServerAllowedTime)
            {
                float remain = _nextServerAllowedTime - Time.time;
                Debug.Log($"[SwordSwingRouter] SERVER ignored (cooldown). client={OwnerClientId} remain={remain:0.00}s cd={cd:0.00}s");
                return;
            }

            _nextServerAllowedTime = Time.time + cd;

            if (!swordSwingHandler)
            {
                Debug.LogError("[SwordSwingRouter] swordSwingHandler is null on server.");
                return;
            }

            var ctx = BuildContext();
            swordSwingHandler.Configure(ctx, _cfg);

            // Begin swing on server -> gives us a swingSeq
            uint swingSeq = swordSwingHandler.Server_BeginSwing(ctx);

            // Server-auth animation start for everyone
            PlayAttackAnimClientRpc();

            // Tell owner when to send impact aim (one packet)
            float hitDelay = swordSwingHandler.Debug_HitDelaySeconds;
            ScheduleImpactAimClientRpc(swingSeq, hitDelay);
        }

        [ClientRpc]
        private void ScheduleImpactAimClientRpc(uint swingSeq, float hitDelaySeconds)
        {
            if (!IsOwner) return;

            _pendingSwingSeq = swingSeq;

            // Send shortly before impact
            float sendAt = Time.time + Mathf.Max(0f, hitDelaySeconds - Mathf.Max(0f, impactAimLeadSeconds));
            _pendingImpactSendTime = sendAt;
            _hasPendingImpactSend = true;
        }

        [ServerRpc]
        private void ImpactAimServerRpc(uint swingSeq, Vector3 aimForward3D, ServerRpcParams rpcParams = default)
        {
            if (!swordSwingHandler) return;

            if (aimForward3D.sqrMagnitude < 0.0001f) aimForward3D = Vector3.forward;
            aimForward3D.Normalize();

            // store aim for the impact moment
            swordSwingHandler.Server_SetImpactAim(swingSeq, aimForward3D);
        }

        private AbilityContext BuildContext()
        {
            return new AbilityContext
            {
                caster = casterRoot ? casterRoot : transform,
                muzzle = muzzle,
                cam = Camera.main,
                playerInit = _playerInit,
                prefabs = prefabs,
                mixerGroup = mixerGroup,
                castRange = castRange,
                enemyLayer = enemyLayer,

                // Not used for impact aim in this model (impact aim comes via Server_SetImpactAim),
                // but keep fields clean / explicit.
                hasAimForwardOverride = false,
                aimForwardOverride = Vector3.zero
            };
        }

        [ClientRpc]
        private void PlayAttackAnimClientRpc()
        {
            if (!animator) return;
            animator.ResetTrigger(attackTriggerName);
            animator.SetTrigger(attackTriggerName);
        }
    }
}

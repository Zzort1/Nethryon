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
    public sealed class SwordSwingUpDebugCastRouter : NetworkBehaviour
    {
        [Header("Ability")]
        [SerializeField] private SwordSwingUpAbilityHandler swordSwingHandler;
        [SerializeField] private string abilityId = "sword_swing_up_1h";

        [Header("Animation (owner client)")]
        [SerializeField] private Animator animator;
        [SerializeField] private string attackTriggerName = "GeneralSkill2";

        [Header("SYNC COOLDOWN")]
        [Tooltip("Hard lock: minimum seconds between swings (animation + damage).")]
        [SerializeField] private float swingCycleSeconds = 4f;

        [Tooltip("If true and DB/config cooldown exists, prefer that (otherwise use swingCycleSeconds).")]
        [SerializeField] private bool preferConfigCooldown = false;

        [Header("Context wiring")]
        [SerializeField] private Transform casterRoot;          // if null, uses this.transform
        [SerializeField] private Transform muzzle;             // optional
        [SerializeField] private AbilityPrefabRegistry prefabs; // optional
        [SerializeField] private AudioMixerGroup mixerGroup;    // optional
        [SerializeField] private LayerMask enemyLayer;
        [SerializeField] private Transform aimTransform; // assign the rotating model root
        [SerializeField] private float castRange = 5.0f;

        private PlayerInit _playerInit;
        private AbilityConfig _cfg;

        private float _nextLocalAllowedTime;
        private float _nextServerAllowedTime;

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

            _cfg = BuildContext(Vector3.forward).GetConfigOrNull(abilityId);
        }

        private void Update()
        {
            if (!IsOwner) return;

#if ENABLE_INPUT_SYSTEM
            bool pressed = Keyboard.current != null && Keyboard.current.digit2Key.wasPressedThisFrame;
#else
            bool pressed = Input.GetKeyDown(KeyCode.Alpha2);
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

            if (animator)
            {
                animator.ResetTrigger(attackTriggerName);
                animator.SetTrigger(attackTriggerName);
            }

            Transform t = aimTransform ? aimTransform : casterRoot;
            Vector3 aim = t.forward;
            aim.y = 0f;
            aim = aim.sqrMagnitude < 0.0001f ? Vector3.forward : aim.normalized;

            Debug.Log($"[SwordSwingRouter] CLIENT cast accepted. cd={cd:0.00}s aimFrom={t.name} yaw={t.eulerAngles.y:0.0} aim={aim}");
            RequestSwordSwingServerRpc(aim);
        }

        private float GetSyncedCooldownSeconds()
        {
            if (!preferConfigCooldown) return swingCycleSeconds;

            if (_cfg != null && _cfg.cooldown > 0f)
                return _cfg.cooldown;

            return swingCycleSeconds;
        }

        [ServerRpc]
        private void RequestSwordSwingServerRpc(Vector3 aimForward)
        {
            float cd = GetSyncedCooldownSeconds();

            if (Time.time < _nextServerAllowedTime)
            {
                float remain = _nextServerAllowedTime - Time.time;
                Debug.Log($"[SwordSwingRouter] SERVER ignored (cooldown). client={OwnerClientId} remain={remain:0.00}s cd={cd:0.00}s");
                return;
            }

            _nextServerAllowedTime = Time.time + cd;

            Debug.Log($"[SwordSwingRouter] SERVER accepted cast. client={OwnerClientId} cd={cd:0.00}s aim={aimForward}");

            if (!swordSwingHandler)
            {
                Debug.LogError("[SwordSwingRouter] swordSwingHandler is null on server.");
                return;
            }

            var ctx = BuildContext(aimForward);

            swordSwingHandler.Configure(ctx, _cfg);

            Debug.Log($"[SwordSwingRouter] SERVER calling handler.Cast abilityId={abilityId} caster={ctx.caster.name}");
            float returnedCd = swordSwingHandler.Cast(ctx, null);

            Debug.Log($"[SwordSwingRouter] SERVER handler.Cast returned cooldown={returnedCd:0.00} (router enforced cd={cd:0.00})");

            PlayAttackAnimClientRpc();
        }

        private AbilityContext BuildContext(Vector3 aimForward)
        {
            return new AbilityContext
            {
                caster = aimTransform ? aimTransform : casterRoot,
                muzzle = muzzle,
                cam = Camera.main,
                playerInit = _playerInit,
                prefabs = prefabs,
                mixerGroup = mixerGroup,
                castRange = castRange,
                enemyLayer = enemyLayer,
                aimForwardOverride = aimForward,
                hasAimForwardOverride = true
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

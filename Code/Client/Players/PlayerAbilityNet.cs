using System;
using System.Collections;
using Unity.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Audio;
using Unity.Netcode;
using Riviana.Input; // generated PlayerInputActions
using Riviana.Client.Targeting;
using Riviana.Client.UI;

namespace Riviana.Client
{
    [RequireComponent(typeof(NetworkObject))]
    public sealed class PlayerAbilityNet : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private AbilityLoadout loadout; // drag PlayerAbilities child here in inspector

        [Header("Animation (spell cast)")]
        [SerializeField] private Animator animator;

        [Tooltip("If true, ResetTrigger(triggerName) is called before SetTrigger(triggerName).")]
        [SerializeField] private bool resetBeforeSet = true;

        [Header("Impact Aim (owner sends aim shortly before server needs it)")]
        [SerializeField, Tooltip("Send aim this many seconds before the server needs it (impact time OR cast time).")]
        private float impactAimLeadSeconds = 0.05f;

        // owner-only pending aim send
        private uint _pendingAimSeq;
        private string _pendingAimAbilityId;
        private float _pendingAimSendTime;
        private bool _hasPendingAimSend;

        [SerializeField] private Transform aimTransform; // pitch-influenced transform

        [Header("Spark of Chaos Aim (OWNER client)")]
        [SerializeField] private LayerMask sparkAimGroundMask = default;
        [SerializeField] private float sparkAimMaxDistance = 30f;
        [SerializeField] private float sparkAimGroundOffset = 0.05f;
        [SerializeField] private float sparkAimLineWidth = 0.15f;
        [SerializeField, Range(2, 64)] private int sparkAimSegments = 16;
        [SerializeField] private Material sparkAimLineMaterial;

        private const string SparkOfChaosId = "spark_of_chaos";
        private const string MicroBoltId = "micro_bolt";
        private bool _sparkAimActive;
        private AbilityTrigger _sparkAimTrigger;
        private LineRenderer _sparkAimLine;
        private Camera _sparkAimCamera;

        [Header("Micro Bolt Aim (OWNER client)")]
        [SerializeField] private LayerMask microBoltAimGroundMask = default;
        [SerializeField] private float microBoltAimMaxDistance = 30f;
        [SerializeField] private float microBoltAimGroundOffset = 0.05f;
        [SerializeField] private float microBoltAimLineWidth = 0.12f;
        [SerializeField, Range(2, 64)] private int microBoltAimSegments = 16;
        [SerializeField] private Material microBoltAimLineMaterial;

        private bool _microBoltAimActive;
        private AbilityTrigger _microBoltAimTrigger;
        private LineRenderer _microBoltAimLine;

        // ------------------------------------------------------------------
        // CAST WIND-UP (SERVER)
        // ------------------------------------------------------------------
        [Header("Cast Wind-up (SERVER)")]
        [Tooltip("Delay from key press to when the SERVER actually casts Primary (Q).")]
        [SerializeField] private float primaryWindupSeconds = 0.50f;

        [Tooltip("Delay from key press to when the SERVER actually casts Secondary (E).")]
        [SerializeField] private float secondaryWindupSeconds = 0.50f;

        [Tooltip("Delay from key press to when the SERVER actually casts Ultimate (R).")]
        [SerializeField] private float ultimateWindupSeconds = 0.50f;

        [Tooltip("Delay from click (after aiming) to when the SERVER actually casts Spark of Chaos. " +
         "Set this equal to Lightning Bolt windup if you want them to match.")]
        [SerializeField] private float sparkOfChaosWindupSeconds = 0.50f;

        [Tooltip("If true, server prevents starting another wind-up while one is pending.")]
        [SerializeField] private bool blockWhileWindingUp = true;



        private Coroutine _serverPendingCast; // server-only: pending wind-up coroutine
        private PlayerInputActions _inputs;

        // ------------------------------------------------------------------
        // Target selection (OWNER client only)
        // ------------------------------------------------------------------
        [Header("Target Selection (OWNER client)")]
        [SerializeField] private TargetingManager targetingManager;

        // owner-only: current selected target net id (0 = none)
        private ulong _ownerSelectedTargetNetId;

        // Optional external setter (if you prefer not to auto-find TargetingManager)
        public void SetOwnerSelectedTargetNetId(ulong netId)
        {
            _ownerSelectedTargetNetId = netId;
            if (IsOwner && loadout != null)
                loadout.SetClientSelectedTargetNetId(netId);
        }

        // ------------------------------------------------------------------
        // Lightning audio config.
        // ------------------------------------------------------------------
        [Header("Lightning Audio")]
        [SerializeField] private AudioClip lightningCastSfx;
        [SerializeField, Range(0f, 1f)] private float lightningCastVolume = 0.90f;
        [SerializeField] private float lightningCastPitch = 1.0f;

        [SerializeField] private AudioClip lightningImpactSfx;
        [SerializeField, Range(0f, 1f)] private float lightningImpactVolume = 0.40f;
        [SerializeField] private float lightningImpactPitch = 1.0f;

        [Tooltip("Delay between cast flash and impact boom on clients.")]
        [SerializeField] private float lightningImpactDelaySeconds = 0.02f;

        [Header("Lightning 3D Falloff Distances")]
        [SerializeField] private float lightningCastMinDist = 2f;
        [SerializeField] private float lightningCastMaxDist = 25f;
        [SerializeField] private float lightningImpactMinDist = 2f;
        [SerializeField] private float lightningImpactMaxDist = 30f;

        [Header("Mixer Routing (optional)")]
        [SerializeField] private AudioMixerGroup lightningMixerGroup;

        [Header("Spark of Chaos Audio")]
        [SerializeField] private AudioClip sparkOfChaosCastSfx;
        [SerializeField, Range(0f, 1f)] private float sparkOfChaosCastVolume = 0.55f;
        [SerializeField] private float sparkOfChaosCastPitch = 1.0f;
        [SerializeField] private float sparkOfChaosCastMinDist = 2f;
        [SerializeField] private float sparkOfChaosCastMaxDist = 25f;

        [Header("Micro Bolt Audio")]
        [SerializeField] private AudioClip microBoltCastSfx;
        [SerializeField, Range(0f, 1f)] private float microBoltCastVolume = 0.55f;
        [SerializeField] private float microBoltCastPitch = 1.0f;
        [SerializeField] private float microBoltCastMinDist = 2f;
        [SerializeField] private float microBoltCastMaxDist = 25f;

        [Header("Blink Audio")]
        [SerializeField] private AudioClip blinkCastSfx;
        [SerializeField, Range(0f, 1f)] private float blinkCastVolume = 0.65f;
        [SerializeField] private float blinkCastPitch = 1.0f;
        [SerializeField] private float blinkCastMinDist = 2f;
        [SerializeField] private float blinkCastMaxDist = 25f;
        [SerializeField, Range(1, 6)] private int blinkHideFrames = 2;

        public int BlinkHideFrames => blinkHideFrames;

        [SerializeField] private PlayerControlGate controlGate;

        // ------------------------------------------------------------------
        // Owner cooldown sync (UI)
        // ------------------------------------------------------------------
        public event Action<string, double, float> OwnerCooldownReadyAt; // (abilityId, readyAtServerTime, cooldownSeconds)

        private readonly System.Collections.Generic.Dictionary<string, double> _ownerReadyAt = new();
        private readonly System.Collections.Generic.Dictionary<string, float> _ownerCooldownSeconds = new();

        // Blocks spamming casts during the wind-up window on the client (owner-only)
        private readonly System.Collections.Generic.Dictionary<AbilityTrigger, double> _localWindupUntil
            = new System.Collections.Generic.Dictionary<AbilityTrigger, double>();

        // ------------------------------------------------------------------
        // Aim-at-end-of-windup storage (SERVER)
        // ------------------------------------------------------------------
        private readonly System.Collections.Generic.Dictionary<uint, Vector3> _serverAim3DBySeq
            = new System.Collections.Generic.Dictionary<uint, Vector3>();

        private uint _serverAimSeqCounter = 0;

        private sealed class AbilitySwapState
        {
            public int slotIndex;
            public string originalAbilityId;
            public string swappedAbilityId;
            public Coroutine revertRoutine;
        }

        private readonly System.Collections.Generic.Dictionary<int, AbilitySwapState> _abilitySwaps
            = new System.Collections.Generic.Dictionary<int, AbilitySwapState>();

        // ------------------------------------------------------------------
        // Unity / Netcode lifecycle
        // ------------------------------------------------------------------
        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (!loadout)
                loadout = GetComponentInChildren<AbilityLoadout>(true);

            if (!animator)
                animator = GetComponentInChildren<Animator>(true);

            if (!controlGate)
                controlGate = GetComponent<PlayerControlGate>() ?? GetComponentInParent<PlayerControlGate>();

            // Only the LOCAL owner of this player should read inputs.
            if (IsOwner && IsClient)
            {
                OwnerCooldownReadyAt += OnOwnerCooldownReadyAt;
                BindInput();

                // Option A: capture selected target per-owner (do NOT use this on server).
                if (!targetingManager)
                    targetingManager = FindFirstObjectByType<TargetingManager>(FindObjectsInactive.Include);

                if (targetingManager != null)
                {
                    targetingManager.OnSelectionChanged += OnSelectionChanged_LocalOwner;
                    // seed initial
                    OnSelectionChanged_LocalOwner(targetingManager.SelectedTarget);
                }

                EnsureSparkAimLine();
            }
        }

        private void OnDisable()
        {
            OwnerCooldownReadyAt -= OnOwnerCooldownReadyAt;

            if (IsOwner && targetingManager != null)
                targetingManager.OnSelectionChanged -= OnSelectionChanged_LocalOwner;

            // If this instance is also the server, stop any pending wind-up casts on disable.
            if (IsServer && _serverPendingCast != null)
            {
                StopCoroutine(_serverPendingCast);
                _serverPendingCast = null;
            }
        }

        private void OnSelectionChanged_LocalOwner(GameObject selected)
        {
            ulong netId = 0;

            if (selected != null)
            {
                var no = selected.GetComponentInParent<NetworkObject>();
                if (no != null)
                    netId = no.NetworkObjectId;
            }

            _ownerSelectedTargetNetId = netId;

            // keep loadout's client-side prechecks consistent
            if (loadout != null)
                loadout.SetClientSelectedTargetNetId(netId);
        }

        public void ServerSwapOwnerAbility(string fromAbilityId, string toAbilityId, float durationSeconds)
        {
            if (!IsServer || loadout == null)
                return;

            if (!loadout.TryGetSlotByAbilityId(fromAbilityId, out _, out int slotIndex))
                return;

            if (!loadout.SwapAbilityInSlot(slotIndex, toAbilityId))
                return;

            if (_abilitySwaps.TryGetValue(slotIndex, out var existing) && existing.revertRoutine != null)
                StopCoroutine(existing.revertRoutine);

            var state = new AbilitySwapState
            {
                slotIndex = slotIndex,
                originalAbilityId = fromAbilityId,
                swappedAbilityId = toAbilityId
            };
            state.revertRoutine = StartCoroutine(ServerRevertAbilitySwap(state, durationSeconds));
            _abilitySwaps[slotIndex] = state;

            var send = new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = new[] { OwnerClientId } }
            };
            SwapAbilityClientRpc(new FixedString64Bytes(fromAbilityId), new FixedString64Bytes(toAbilityId), send);
        }

        public void ServerConsumeAbilitySwap(string swappedAbilityId)
        {
            if (!IsServer || loadout == null || string.IsNullOrWhiteSpace(swappedAbilityId))
                return;

            AbilitySwapState state = null;
            int slotIndex = -1;

            foreach (var entry in _abilitySwaps)
            {
                if (!string.Equals(entry.Value.swappedAbilityId, swappedAbilityId, StringComparison.OrdinalIgnoreCase))
                    continue;

                slotIndex = entry.Key;
                state = entry.Value;
                break;
            }

            if (state == null || slotIndex < 0)
                return;

            if (state.revertRoutine != null)
                StopCoroutine(state.revertRoutine);

            loadout.SwapAbilityInSlot(slotIndex, state.originalAbilityId);
            _abilitySwaps.Remove(slotIndex);

            var send = new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = new[] { OwnerClientId } }
            };
            SwapAbilityClientRpc(new FixedString64Bytes(state.swappedAbilityId), new FixedString64Bytes(state.originalAbilityId), send);
        }

        private IEnumerator ServerRevertAbilitySwap(AbilitySwapState state, float durationSeconds)
        {
            yield return new WaitForSeconds(Mathf.Max(0.05f, durationSeconds));

            if (!IsServer || loadout == null)
                yield break;

            loadout.SwapAbilityInSlot(state.slotIndex, state.originalAbilityId);

            var send = new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = new[] { OwnerClientId } }
            };
            SwapAbilityClientRpc(new FixedString64Bytes(state.swappedAbilityId), new FixedString64Bytes(state.originalAbilityId), send);
        }

        [ClientRpc]
        private void SwapAbilityClientRpc(FixedString64Bytes fromAbilityId, FixedString64Bytes toAbilityId, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner)
                return;

            ApplyAbilitySwapLocal(fromAbilityId.ToString(), toAbilityId.ToString());
        }

        private void ApplyAbilitySwapLocal(string fromAbilityId, string toAbilityId)
        {
            if (loadout != null)
                loadout.SwapAbility(fromAbilityId, toAbilityId, out _);

            var abilitySlots = FindObjectsByType<ActionBarSlotUI>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (abilitySlots.Length == 0)
                return;

            Sprite icon = LoadAbilityIcon(toAbilityId);
            foreach (var slot in abilitySlots)
            {
                if (slot == null || !string.Equals(slot.AbilityId, fromAbilityId, StringComparison.OrdinalIgnoreCase))
                    continue;

                slot.AssignAbility(toAbilityId);
                slot.SetIconSprite(icon);

                var hotbarSlot = slot.GetComponent<AbilityHotBarSlotUI>();
                if (hotbarSlot != null)
                    hotbarSlot.SetAbilityId(toAbilityId);
            }
        }

        private Sprite LoadAbilityIcon(string abilityId)
        {
            if (string.IsNullOrWhiteSpace(abilityId))
                return null;

            var db = Riviana.Systems.JsonGameDatabase.Instance;
            var cfg = db != null ? db.AbilityOrNull(abilityId) : null;
            if (cfg == null || string.IsNullOrWhiteSpace(cfg.iconResourcePath))
                return null;

            return Resources.Load<Sprite>(cfg.iconResourcePath);
        }

        private void BindInput()
        {
            // PlayerAbilityNet no longer reads "AbilityPrimary/Secondary/..." actions,
            // because action bar keybinds are dynamic and handled by ActionBarManager.
            // We still keep a reference to Inputs so other systems can use it if needed.
            if (_inputs != null) return;

            var svc = Riviana.Client.Input.InputService.I;
            _inputs = svc != null ? svc.Actions : null;

            // Do NOT force-enable Player map here; InputService owns enable/disable (typing, UI, etc.)
            // If you have other dependencies that require Player enabled, keep it centralized in InputService.
        }

        private void OnOwnerCooldownReadyAt(string abilityId, double readyAtServerTime, float cooldownSeconds)
        {
            _ownerReadyAt[abilityId] = readyAtServerTime;
            _ownerCooldownSeconds[abilityId] = cooldownSeconds;
        }

        private double NowServerTime()
        {
            return (NetworkManager.Singleton != null) ? NetworkManager.Singleton.ServerTime.Time : Time.unscaledTimeAsDouble;
        }

        private bool TryGetAbilityIdForTrigger(AbilityTrigger trigger, out string abilityId)
        {
            abilityId = null;
            if (loadout == null) return false;

            var slots = loadout.Slots;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].trigger == trigger)
                {
                    abilityId = slots[i].abilityId;
                    return !string.IsNullOrWhiteSpace(abilityId);
                }
            }
            return false;
        }

        private bool TryGetSlotForAbilityId(string abilityId, out AbilitySlot slot, out int slotIndex)
        {
            slot = null;
            slotIndex = -1;

            if (loadout == null || string.IsNullOrWhiteSpace(abilityId))
                return false;

            return loadout.TryGetSlotByAbilityId(abilityId, out slot, out slotIndex);
        }

        private static bool AbilityUsesAimAtEndOfWindup(string abilityId)
        {
            return string.Equals(abilityId, "ground_shockwave", StringComparison.Ordinal);
        }

        private Vector3 GetAimForward3D()
        {
            Transform a = aimTransform;
            if (!a && loadout) a = loadout.transform;
            if (!a) a = transform;

            Vector3 aim = a.forward;
            if (aim.sqrMagnitude < 0.0001f)
                aim = Vector3.forward;

            return aim.normalized;
        }

        private Vector3 GetAimForwardFlat()
        {
            Vector3 fwd;

            if (aimTransform) fwd = aimTransform.forward;
            else if (loadout && loadout.transform) fwd = loadout.transform.forward;
            else fwd = transform.forward;

            fwd.y = 0f;

            if (fwd.sqrMagnitude < 0.0001f)
                fwd = transform.forward;
            if (fwd.sqrMagnitude < 0.0001f)
                fwd = Vector3.forward;

            return fwd.normalized;
        }

        private bool ClientCanStartCast(AbilityTrigger trigger)
        {
            if (controlGate != null && !controlGate.CanCombat)
                return false;

            if (loadout == null) return false;

            // Local precheck: target existence/range.
            if (TriggerRequiresTarget(trigger))
            {
                // general "some target in range" check
                if (!loadout.ClientHasTargetInRangeForTrigger(trigger))
                    return false;

                // selected-target abilities: ensure selected target exists/in range
                if (!loadout.ClientHasSelectedTargetInRangeForTrigger(trigger))
                    return false;
            }

            // block spam during the windup window
            var now = NowServerTime();
            if (_localWindupUntil.TryGetValue(trigger, out var until) && now < until)
                return false;

            // cooldown gate (server-authoritative time)
            if (TryGetAbilityIdForTrigger(trigger, out var abilityId))
            {
                if (_ownerReadyAt.TryGetValue(abilityId, out var readyAt) && now < readyAt)
                    return false;
            }

            return true;
        }

        private bool ClientCanStartCastByAbilityId(string abilityId, out AbilityTrigger trigger)
        {
            trigger = AbilityTrigger.Primary;

            if (!TryGetSlotForAbilityId(abilityId, out var slot, out _))
                return false;

            trigger = slot.trigger;
            return ClientCanStartCast(trigger);
        }

        private void MarkLocalWindup(AbilityTrigger trigger)
        {
            var now = NowServerTime();
            _localWindupUntil[trigger] = now + GetWindupSeconds(trigger);
        }

        public void LocalRequestCast(AbilityTrigger trigger)
        {
            if (!IsOwner || !IsClient) return;
            if (_inputs == null && loadout == null) return;

            if (!ClientCanStartCast(trigger))
                return;

            if (TryBeginSkillshotAim(trigger))
                return;

            MarkLocalWindup(trigger);
            PlayAbilityAnimLocal(trigger);
            TryLocalBlinkHide(trigger);

            // Option A: always send aim + selected target net id
            RequestCastServerRpc(trigger, GetAimForwardFlat(), _ownerSelectedTargetNetId);
        }

        public bool LocalRequestCastByAbilityId(string abilityId)
        {
            if (!IsOwner || !IsClient) return false;
            if (loadout == null) return false;

            if (!ClientCanStartCastByAbilityId(abilityId, out var trigger))
                return false;

            if (TryBeginSkillshotAimByAbilityId(abilityId, trigger))
                return true;

            MarkLocalWindup(trigger);
            PlayAbilityAnimLocal(trigger);
            TryLocalBlinkHide(abilityId);

            RequestCastByAbilityIdServerRpc(new FixedString64Bytes(abilityId), GetAimForwardFlat(), _ownerSelectedTargetNetId);
            return true;
        }

        [ClientRpc]
        private void OwnerCooldownReadyAtClientRpc(
            FixedString64Bytes abilityId,
            double readyAtServerTime,
            float cooldownSeconds,
            ClientRpcParams rpcParams = default)
        {
            OwnerCooldownReadyAt?.Invoke(abilityId.ToString(), readyAtServerTime, cooldownSeconds);
        }

        public bool TryGetOwnerCooldown(string abilityId, out double readyAtServerTime, out float cooldownSeconds)
        {
            if (_ownerReadyAt.TryGetValue(abilityId, out readyAtServerTime))
            {
                _ownerCooldownSeconds.TryGetValue(abilityId, out cooldownSeconds);
                if (cooldownSeconds <= 0f) cooldownSeconds = 0.01f;
                return true;
            }

            cooldownSeconds = 0f;
            readyAtServerTime = 0;
            return false;
        }

        // ------------------------------------------------------------------
        // AIM scheduling (owner send)
        // ------------------------------------------------------------------

        [ClientRpc]
        private void ScheduleImpactAimClientRpc(uint aimSeq, float hitDelaySeconds, FixedString64Bytes abilityId, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner) return;

            _pendingAimSeq = aimSeq;
            _pendingAimAbilityId = abilityId.ToString();

            float sendAt = Time.time + Mathf.Max(0f, hitDelaySeconds - Mathf.Max(0f, impactAimLeadSeconds));
            _pendingAimSendTime = sendAt;
            _hasPendingAimSend = true;
        }

        [ServerRpc]
        private void ImpactAimServerRpc(uint aimSeq, Vector3 aimForward3D, FixedString64Bytes abilityId, ServerRpcParams rpcParams = default)
        {
            if (!IsServer || !loadout) return;

            // anti-spoof
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;

            string id = abilityId.ToString();
            if (string.IsNullOrWhiteSpace(id)) return;

            if (aimForward3D.sqrMagnitude < 0.0001f) aimForward3D = Vector3.forward;
            aimForward3D.Normalize();

            // 1) Melee swing special-case: aim goes into handler (aim-at-impact)
            var slots = loadout.Slots;
            for (int i = 0; i < slots.Count; i++)
            {
                if (!string.Equals(slots[i].abilityId, id, StringComparison.Ordinal))
                    continue;

                var sword = slots[i].handler as SwordSwingAbilityHandler;
                if (sword != null)
                {
                    sword.Server_SetImpactAim(aimSeq, aimForward3D);
                    return;
                }

                var swordUp = slots[i].handler as SwordSwingUpAbilityHandler;
                if (swordUp != null)
                {
                    swordUp.Server_SetImpactAim(aimSeq, aimForward3D);
                    return;
                }

                break;
            }

            // 2) Otherwise store for "aim-at-end-of-windup" (shockwave)
            _serverAim3DBySeq[aimSeq] = aimForward3D;
        }

        public void ServerScheduleImpactAimForOwner(string abilityId, uint aimSeq, float delaySecondsUntilNeeded)
        {
            if (!IsServer) return;
            if (string.IsNullOrWhiteSpace(abilityId)) return;

            var rpcParams = new ClientRpcParams
            {
                Send = new ClientRpcSendParams
                {
                    TargetClientIds = new[] { OwnerClientId }
                }
            };

            ScheduleImpactAimClientRpc(aimSeq, delaySecondsUntilNeeded, new FixedString64Bytes(abilityId), rpcParams);
        }

        private void Update()
        {
            if (!IsOwner || !IsClient)
                return;

            if (_sparkAimActive)
                UpdateSparkAim();
            if (_microBoltAimActive)
                UpdateMicroBoltAim();

            // fire scheduled aim send
            if (_hasPendingAimSend && Time.time >= _pendingAimSendTime)
            {
                _hasPendingAimSend = false;

                Vector3 aim3D = GetAimForward3D();
                ImpactAimServerRpc(_pendingAimSeq, aim3D, new FixedString64Bytes(_pendingAimAbilityId ?? ""));
            }

            // IMPORTANT:
            // Casting input is now handled by ActionBarManager (dynamic keybinds) calling:
            //   _net.LocalRequestCastByAbilityId(slot.AbilityId);
            //
            // Therefore PlayerAbilityNet no longer polls hard-coded Input Actions here.
            // Leave this Update running only for the scheduled aim sending above.
        }

        private void EnsureSparkAimLine()
        {
            if (_sparkAimLine != null)
                return;

            if (sparkAimGroundMask.value == 0 || sparkAimGroundMask.value == ~0)
            {
                int terrainMask = LayerMask.GetMask("Terrain");
                if (terrainMask != 0)
                    sparkAimGroundMask = terrainMask;
            }

            var lineObj = new GameObject("SparkAimLine");
            lineObj.transform.SetParent(transform, false);
            _sparkAimLine = lineObj.AddComponent<LineRenderer>();
            _sparkAimLine.enabled = false;
            _sparkAimLine.useWorldSpace = true;
            _sparkAimLine.positionCount = Mathf.Max(2, sparkAimSegments + 1);
            _sparkAimLine.startWidth = sparkAimLineWidth;
            _sparkAimLine.endWidth = sparkAimLineWidth;
            _sparkAimLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _sparkAimLine.receiveShadows = false;
            _sparkAimLine.generateLightingData = true;
            _sparkAimLine.textureMode = LineTextureMode.Stretch;

            if (sparkAimLineMaterial != null)
                _sparkAimLine.material = sparkAimLineMaterial;
        }

        private void EnsureMicroBoltAimLine()
        {
            if (_microBoltAimLine != null)
                return;

            if (microBoltAimGroundMask.value == 0 || microBoltAimGroundMask.value == ~0)
            {
                int terrainMask = LayerMask.GetMask("Terrain");
                if (terrainMask != 0)
                    microBoltAimGroundMask = terrainMask;
            }

            var lineObj = new GameObject("MicroBoltAimLine");
            lineObj.transform.SetParent(transform, false);
            _microBoltAimLine = lineObj.AddComponent<LineRenderer>();
            _microBoltAimLine.enabled = false;
            _microBoltAimLine.useWorldSpace = true;
            _microBoltAimLine.positionCount = Mathf.Max(2, microBoltAimSegments + 1);
            _microBoltAimLine.startWidth = microBoltAimLineWidth;
            _microBoltAimLine.endWidth = microBoltAimLineWidth;
            _microBoltAimLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _microBoltAimLine.receiveShadows = false;
            _microBoltAimLine.generateLightingData = true;
            _microBoltAimLine.textureMode = LineTextureMode.Stretch;

            if (microBoltAimLineMaterial != null)
                _microBoltAimLine.material = microBoltAimLineMaterial;
        }

        private bool TryBeginSkillshotAim(AbilityTrigger trigger)
        {
            if (loadout == null)
                return false;

            if (!loadout.TryGetAbilityIdForTrigger(trigger, out var abilityId))
                return false;

            return TryBeginSkillshotAimByAbilityId(abilityId, trigger);
        }

        private bool TryBeginSkillshotAimByAbilityId(string abilityId, AbilityTrigger trigger)
        {
            if (string.Equals(abilityId, SparkOfChaosId, StringComparison.OrdinalIgnoreCase))
            {
                BeginSparkAim(trigger);
                return true;
            }

            if (string.Equals(abilityId, MicroBoltId, StringComparison.OrdinalIgnoreCase))
            {
                BeginMicroBoltAim(trigger);
                return true;
            }

            return false;
        }

        private void BeginSparkAim(AbilityTrigger trigger)
        {
            CancelMicroBoltAim();
            _sparkAimTrigger = trigger;
            _sparkAimActive = true;
            EnsureSparkAimLine();

            if (_sparkAimLine != null)
                _sparkAimLine.enabled = true;

            if (_sparkAimCamera == null)
                _sparkAimCamera = Camera.main;
        }

        private void CancelSparkAim()
        {
            _sparkAimActive = false;
            if (_sparkAimLine != null)
                _sparkAimLine.enabled = false;
        }

        private void BeginMicroBoltAim(AbilityTrigger trigger)
        {
            CancelSparkAim();
            _microBoltAimTrigger = trigger;
            _microBoltAimActive = true;
            EnsureMicroBoltAimLine();

            if (_microBoltAimLine != null)
                _microBoltAimLine.enabled = true;

            if (_sparkAimCamera == null)
                _sparkAimCamera = Camera.main;
        }

        private void CancelMicroBoltAim()
        {
            _microBoltAimActive = false;
            if (_microBoltAimLine != null)
                _microBoltAimLine.enabled = false;
        }

        private void UpdateSparkAim()
        {
            if (_inputs == null)
                BindInput();

            if (_inputs == null)
                return;

            if (_sparkAimCamera == null)
                _sparkAimCamera = Camera.main;

            bool pointerOverUi = EventSystem.current != null && IsPointerOverUI();

            if (!pointerOverUi)
                UpdateSparkAimLine();

            if (_inputs.Player.Cancel.WasPressedThisFrame() || _inputs.UI.RIghtClick.WasPressedThisFrame())
            {
                CancelSparkAim();
                return;
            }

            if (_inputs.UI.Click.WasPressedThisFrame() && !pointerOverUi)
            {
                if (!ClientCanStartCast(_sparkAimTrigger))
                {
                    CancelSparkAim();
                    return;
                }

                if (TryGetAimForwardFlat(sparkAimGroundMask, sparkAimMaxDistance, out var aimForwardFlat))
                {
                    MarkLocalWindup(_sparkAimTrigger);
                    PlayAbilityAnimLocal(_sparkAimTrigger);
                    RequestCastServerRpc(_sparkAimTrigger, aimForwardFlat, _ownerSelectedTargetNetId);
                    CancelSparkAim();
                }
            }
        }

        private void UpdateMicroBoltAim()
        {
            if (_inputs == null)
                BindInput();

            if (_inputs == null)
                return;

            if (_sparkAimCamera == null)
                _sparkAimCamera = Camera.main;

            bool pointerOverUi = EventSystem.current != null && IsPointerOverUI();

            if (!pointerOverUi)
                UpdateAimLine(
                    _microBoltAimLine,
                    microBoltAimGroundMask,
                    microBoltAimMaxDistance,
                    microBoltAimGroundOffset,
                    microBoltAimSegments,
                    GetMicroBoltAimRayDistance());

            if (_inputs.Player.Cancel.WasPressedThisFrame() || _inputs.UI.RIghtClick.WasPressedThisFrame())
            {
                CancelMicroBoltAim();
                return;
            }

            if (_inputs.UI.Click.WasPressedThisFrame() && !pointerOverUi)
            {
                if (!ClientCanStartCast(_microBoltAimTrigger))
                {
                    CancelMicroBoltAim();
                    return;
                }

                if (TryGetAimForwardFlat(microBoltAimGroundMask, microBoltAimMaxDistance, out var aimForwardFlat))
                {
                    MarkLocalWindup(_microBoltAimTrigger);
                    PlayAbilityAnimLocal(_microBoltAimTrigger);
                    RequestCastServerRpc(_microBoltAimTrigger, aimForwardFlat, _ownerSelectedTargetNetId);
                    CancelMicroBoltAim();
                }
            }
        }

        private bool TryGetAimForwardFlat(LayerMask groundMask, float maxDistance, out Vector3 aimForwardFlat)
        {
            aimForwardFlat = Vector3.zero;

            if (_sparkAimCamera == null || loadout == null)
                return false;

            Vector2 pointerPos = _inputs.UI.Point.ReadValue<Vector2>();
            Ray ray = _sparkAimCamera.ScreenPointToRay(pointerPos);

            if (!Physics.Raycast(ray, out var hit, GetAimRayDistance(maxDistance), groundMask, QueryTriggerInteraction.Ignore))
                return false;

            Vector3 origin = loadout.transform.position;
            Vector3 groundOrigin = ProjectToGround(origin, groundMask);
            Vector3 target = hit.point;

            Vector3 flat = target - groundOrigin;
            flat.y = 0f;
            if (flat.sqrMagnitude < 0.0001f)
                return false;

            float dist = flat.magnitude;
            if (dist > maxDistance)
                flat = flat.normalized * maxDistance;

            aimForwardFlat = flat.normalized;
            return true;
        }

        private void UpdateSparkAimLine()
        {
            UpdateAimLine(
                _sparkAimLine,
                sparkAimGroundMask,
                sparkAimMaxDistance,
                sparkAimGroundOffset,
                sparkAimSegments,
                GetSparkAimRayDistance());
        }

        private void UpdateAimLine(
            LineRenderer line,
            LayerMask groundMask,
            float maxDistance,
            float groundOffset,
            int segments,
            float rayDistance)
        {
            if (line == null || _sparkAimCamera == null || loadout == null)
                return;

            Vector2 pointerPos = _inputs.UI.Point.ReadValue<Vector2>();
            Ray ray = _sparkAimCamera.ScreenPointToRay(pointerPos);

            if (!Physics.Raycast(ray, out var hit, rayDistance, groundMask, QueryTriggerInteraction.Ignore))
            {
                line.enabled = false;
                return;
            }

            line.enabled = true;

            Vector3 origin = loadout.transform.position;
            Vector3 groundOrigin = ProjectToGround(origin, groundMask);
            Vector3 target = hit.point;

            Vector3 flat = target - groundOrigin;
            flat.y = 0f;
            if (flat.sqrMagnitude < 0.0001f)
                return;

            float dist = flat.magnitude;
            if (dist > maxDistance)
                flat = flat.normalized * maxDistance;

            Vector3 start = groundOrigin + Vector3.up * groundOffset;
            Vector3 end = start + flat;
            end = ProjectToGround(end, groundMask) + Vector3.up * groundOffset;

            BuildAimCurve(line, start, end, segments, groundOffset, groundMask);
        }

        private float GetSparkAimRayDistance()
        {
            return GetAimRayDistance(sparkAimMaxDistance);
        }

        private float GetMicroBoltAimRayDistance()
        {
            return GetAimRayDistance(microBoltAimMaxDistance);
        }

        private float GetAimRayDistance(float maxDistance)
        {
            return Mathf.Max(250f, maxDistance * 8f);
        }

        private void BuildAimCurve(
            LineRenderer line,
            Vector3 start,
            Vector3 end,
            int segments,
            float groundOffset,
            LayerMask groundMask)
        {
            int segs = Mathf.Max(1, segments);
            int pointCount = segs + 1;

            if (line.positionCount != pointCount)
                line.positionCount = pointCount;

            for (int i = 0; i <= segs; i++)
            {
                float t = segs > 0 ? (float)i / segs : 1f;
                Vector3 point = Vector3.Lerp(start, end, t);
                Vector3 grounded = ProjectToGround(point, groundMask) + Vector3.up * groundOffset;
                line.SetPosition(i, grounded);
            }
        }

        private Vector3 ProjectToGround(Vector3 position, LayerMask groundMask)
        {
            Vector3 rayStart = position + Vector3.up * 50f;
            if (Physics.Raycast(rayStart, Vector3.down, out var hit, 120f, groundMask, QueryTriggerInteraction.Ignore))
                return hit.point;

            return position;
        }

        private bool IsPointerOverUI()
        {
            if (EventSystem.current == null || _inputs == null)
                return false;

            var ped = new PointerEventData(EventSystem.current)
            {
                position = _inputs.UI.Point.ReadValue<Vector2>()
            };

            var results = new System.Collections.Generic.List<RaycastResult>(8);
            EventSystem.current.RaycastAll(ped, results);
            return results.Count > 0;
        }


        private void OwnerTryCast(AbilityTrigger trigger)
        {
            if (!ClientCanStartCast(trigger))
                return;

            MarkLocalWindup(trigger);
            PlayAbilityAnimLocal(trigger);

            // Option A: always send aim + selected target net id
            RequestCastServerRpc(trigger, GetAimForwardFlat(), _ownerSelectedTargetNetId);
        }


        // ------------------------------------------------------------------
        // Asking the server to cast an ability (Option A: aim + selected target net id)
        // ------------------------------------------------------------------

        [ServerRpc]
        private void RequestCastServerRpc(
            AbilityTrigger trigger,
            Vector3 aimForwardFlat,
            ulong selectedTargetNetId,
            ServerRpcParams rpcParams = default)
        {
            if (!IsServer)
                return;

            // server: do not start windup or replicate animation while dead/ghost
            if (controlGate != null && !controlGate.CanCombat)
                return;

            ulong senderId = rpcParams.Receive.SenderClientId;
            if (senderId != OwnerClientId)
                return;

            if (!loadout)
                return;

            // sanitize aim
            aimForwardFlat.y = 0f;
            if (aimForwardFlat.sqrMagnitude < 0.0001f)
                aimForwardFlat = transform.forward;
            if (aimForwardFlat.sqrMagnitude < 0.0001f)
                aimForwardFlat = Vector3.forward;
            aimForwardFlat.Normalize();

            var slots = loadout.Slots;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].trigger != trigger)
                    continue;

                // server-side gate WITH aim + selected target net id
                if (!loadout.ServerCanStartCastSlot(i, aimForwardFlat, selectedTargetNetId))
                    return;

                string abilityId = slots[i].abilityId;

                // replicate animation to everyone else (owner already played locally)
                PlayAbilityAnimOthersClientRpc(trigger, OwnerClientId);

                float windup = GetWindupSeconds(trigger);

                // Shockwave: ignore press-time aim; capture at end-of-windup
                if (windup > 0f && AbilityUsesAimAtEndOfWindup(abilityId))
                {
                    uint seq = ++_serverAimSeqCounter;
                    ServerScheduleImpactAimForOwner(abilityId, seq, windup);
                    ServerStartWindupThenCast_AimAtEnd(slotIndex: i, windupSeconds: windup, aimSeq: seq, selectedTargetNetId: selectedTargetNetId);
                }
                else
                {
                    ServerStartWindupThenCast(slotIndex: i, windupSeconds: windup, aimForwardFlat: aimForwardFlat, selectedTargetNetId: selectedTargetNetId);
                }

                break;
            }
        }

        [ServerRpc]
        private void RequestCastByAbilityIdServerRpc(
            FixedString64Bytes abilityId,
            Vector3 aimForwardFlat,
            ulong selectedTargetNetId,
            ServerRpcParams rpcParams = default)
        {
            if (!IsServer)
                return;

            if (controlGate != null && !controlGate.CanCombat)
                return;

            if (rpcParams.Receive.SenderClientId != OwnerClientId)
                return;

            if (!loadout)
                return;

            string id = abilityId.ToString();
            if (string.IsNullOrWhiteSpace(id))
                return;

            if (!TryGetSlotForAbilityId(id, out var slot, out var slotIndex))
                return;

            aimForwardFlat.y = 0f;
            if (aimForwardFlat.sqrMagnitude < 0.0001f)
                aimForwardFlat = transform.forward;
            if (aimForwardFlat.sqrMagnitude < 0.0001f)
                aimForwardFlat = Vector3.forward;
            aimForwardFlat.Normalize();

            if (!loadout.ServerCanStartCastSlot(slotIndex, aimForwardFlat, selectedTargetNetId))
                return;

            PlayAbilityAnimOthersClientRpc(slot.trigger, OwnerClientId);

            float windup = GetWindupSeconds(slot.trigger);
            if (windup > 0f && AbilityUsesAimAtEndOfWindup(id))
            {
                uint seq = ++_serverAimSeqCounter;
                ServerScheduleImpactAimForOwner(id, seq, windup);
                ServerStartWindupThenCast_AimAtEnd(slotIndex, windup, seq, selectedTargetNetId);
            }
            else
            {
                ServerStartWindupThenCast(slotIndex, windup, aimForwardFlat, selectedTargetNetId);
            }
        }

        private float GetWindupSeconds(AbilityTrigger trigger)
        {
            switch (trigger)
            {
                case AbilityTrigger.Primary: return Mathf.Max(0f, primaryWindupSeconds);
                case AbilityTrigger.Secondary: return Mathf.Max(0f, secondaryWindupSeconds);
                case AbilityTrigger.Ultimate: return Mathf.Max(0f, ultimateWindupSeconds);
                case AbilityTrigger.GeneralSkill3: return Mathf.Max(0f, sparkOfChaosWindupSeconds);
                default: return 0f;
            }
        }

        // ------------------------------------------------------------------
        // Cooldown notify helper (server -> owner)
        // ------------------------------------------------------------------
        private void ServerNotifyOwnerCooldownFromSlot(int slotIndex, string castAbilityId = null)
        {
            if (!IsServer || !loadout) return;
            if (slotIndex < 0 || slotIndex >= loadout.Slots.Count) return;

            var abilityId = !string.IsNullOrWhiteSpace(castAbilityId)
                ? castAbilityId
                : loadout.Slots[slotIndex].abilityId;
            if (string.IsNullOrWhiteSpace(abilityId)) return;

            if (!loadout.ServerTryGetNextReadyAt(abilityId, out var readyAtUnityTime))
                return;

            double remaining = Math.Max(0.0, readyAtUnityTime - Time.time);
            double readyAtServerTime = NowServerTime() + remaining;
            float cooldownSeconds = (float)remaining;

            var rpcParams = new ClientRpcParams
            {
                Send = new ClientRpcSendParams
                {
                    TargetClientIds = new[] { OwnerClientId }
                }
            };

            OwnerCooldownReadyAtClientRpc(new FixedString64Bytes(abilityId), readyAtServerTime, cooldownSeconds, rpcParams);
        }

        // ------------------------------------------------------------------
        // SERVER wind-up scheduler (aim + selected target net id)
        // ------------------------------------------------------------------
        private void ServerStartWindupThenCast(int slotIndex, float windupSeconds, Vector3 aimForwardFlat, ulong selectedTargetNetId)
        {
            if (!IsServer)
                return;

            if (blockWhileWindingUp && _serverPendingCast != null)
                return;

            if (_serverPendingCast != null)
            {
                StopCoroutine(_serverPendingCast);
                _serverPendingCast = null;
            }

            if (windupSeconds <= 0f)
            {
                if (loadout && loadout.ServerTryCastSlot(slotIndex, aimForwardFlat, selectedTargetNetId, out var castAbilityId))
                    ServerNotifyOwnerCooldownFromSlot(slotIndex, castAbilityId);
                return;
            }

            _serverPendingCast = StartCoroutine(Server_WindupThenCast(slotIndex, windupSeconds, aimForwardFlat, selectedTargetNetId));
        }

        private void ServerStartWindupThenCast_AimAtEnd(int slotIndex, float windupSeconds, uint aimSeq, ulong selectedTargetNetId)
        {
            if (!IsServer)
                return;

            if (blockWhileWindingUp && _serverPendingCast != null)
                return;

            if (_serverPendingCast != null)
            {
                StopCoroutine(_serverPendingCast);
                _serverPendingCast = null;
            }

            if (windupSeconds <= 0f)
            {
                var flat = GetAimForwardFlat();
                if (loadout && loadout.ServerTryCastSlot(slotIndex, flat, selectedTargetNetId, out var castAbilityId))
                    ServerNotifyOwnerCooldownFromSlot(slotIndex, castAbilityId);
                return;
            }

            _serverPendingCast = StartCoroutine(Server_WindupThenCast_AimAtEnd(slotIndex, windupSeconds, aimSeq, selectedTargetNetId));
        }

        private IEnumerator Server_WindupThenCast(int slotIndex, float windupSeconds, Vector3 aimForwardFlat, ulong selectedTargetNetId)
        {
            yield return new WaitForSeconds(windupSeconds);

            _serverPendingCast = null;

            if (!IsServer || !IsSpawned || !loadout)
                yield break;

            bool ok = loadout.ServerTryCastSlot(slotIndex, aimForwardFlat, selectedTargetNetId, out var castAbilityId);
            if (ok)
                ServerNotifyOwnerCooldownFromSlot(slotIndex, castAbilityId);
        }

        private IEnumerator Server_WindupThenCast_AimAtEnd(int slotIndex, float windupSeconds, uint aimSeq, ulong selectedTargetNetId)
        {
            yield return new WaitForSeconds(windupSeconds);

            _serverPendingCast = null;

            if (!IsServer || !IsSpawned || !loadout)
                yield break;

            Vector3 aim3D;
            if (!_serverAim3DBySeq.TryGetValue(aimSeq, out aim3D) || aim3D.sqrMagnitude < 0.0001f)
                aim3D = transform.forward;

            _serverAim3DBySeq.Remove(aimSeq);

            // flatten for BuildContext(aimForwardFlat)
            aim3D.y = 0f;
            if (aim3D.sqrMagnitude < 0.0001f)
                aim3D = transform.forward;
            if (aim3D.sqrMagnitude < 0.0001f)
                aim3D = Vector3.forward;

            aim3D.Normalize();

            bool ok = loadout.ServerTryCastSlot(slotIndex, aim3D, selectedTargetNetId, out var castAbilityId);
            if (ok)
                ServerNotifyOwnerCooldownFromSlot(slotIndex, castAbilityId);
        }

        // ------------------------------------------------------------------
        // Animation replication (spells)
        // ------------------------------------------------------------------
        private void PlayAbilityAnimLocal(AbilityTrigger trigger)
        {
            if (controlGate != null && !controlGate.CanCombat) return;
            FireAnimatorTrigger(GetTriggerName(trigger));
        }

        [ClientRpc]
        private void PlayAbilityAnimOthersClientRpc(AbilityTrigger trigger, ulong ownerClientId)
        {
            if (NetworkManager.Singleton != null &&
                NetworkManager.Singleton.LocalClientId == ownerClientId)
            {
                return;
            }
            if (controlGate != null && !controlGate.CanCombat) return;

            FireAnimatorTrigger(GetTriggerName(trigger));
        }

        private static bool TriggerRequiresTarget(AbilityTrigger t)
        {
            switch (t)
            {
                case AbilityTrigger.Primary:
                case AbilityTrigger.Secondary:
                case AbilityTrigger.Ultimate:
                    return true;
                default:
                    return false;
            }
        }

        private string GetTriggerName(AbilityTrigger trigger)
        {
            return trigger.ToString();
        }

        private void FireAnimatorTrigger(string triggerName)
        {
            if (string.IsNullOrWhiteSpace(triggerName))
                return;

            if (!animator)
            {
                animator = GetComponentInChildren<Animator>(true);
                if (!animator) return;
            }

            if (resetBeforeSet)
                animator.ResetTrigger(triggerName);

            animator.SetTrigger(triggerName);
        }

        // ------------------------------------------------------------------
        // LIGHTNING REPLICATION (VFX + AUDIO)
        // ------------------------------------------------------------------
        [ClientRpc]
        public void PlayLightningVfxClientRpc(
            ulong casterNetId,
            ulong targetNetId,
            Vector3 fallbackStartPos,
            Vector3 fallbackEndPos,
            string abilityId)
        {
            if (!loadout)
            {
                loadout = GetComponentInChildren<AbilityLoadout>(true);
                if (!loadout)
                {
                    Debug.LogWarning("[PlayerAbilityNet] PlayLightningVfxClientRpc: no AbilityLoadout.");
                    return;
                }
            }

            GameObject prefab = loadout.ResolvePrefabForAbility(abilityId);
            if (!prefab)
            {
                Debug.LogWarning($"[PlayerAbilityNet] No prefab registered for '{abilityId}'.");
                return;
            }

            GameObject boltGO = UnityEngine.Object.Instantiate(prefab);
            if (!boltGO)
                return;

            var bolt =
                boltGO.GetComponent<LightningBoltFx>() ??
                boltGO.GetComponentInChildren<LightningBoltFx>(true);

            if (!bolt)
            {
                Debug.LogWarning($"[PlayerAbilityNet] Prefab '{prefab.name}' had no LightningBoltFx.");
                UnityEngine.Object.Destroy(boltGO);
                return;
            }

            Transform casterT = null;
            Transform targetT = null;

            if (NetworkManager.Singleton != null &&
                NetworkManager.Singleton.SpawnManager != null)
            {
                if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(casterNetId, out var casterNO) &&
                    casterNO != null)
                {
                    var sockets = casterNO.GetComponentInChildren<VfxSockets>(true);
                    casterT = sockets != null ? sockets.GetLightningOrigin() : null;
                    if (!casterT) casterT = casterNO.transform;
                }

                if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(targetNetId, out var targetNO) &&
                    targetNO != null)
                {
                    targetT = targetNO.transform;
                }
            }

            Vector3 audioStartPos;
            Vector3 audioEndPos;

            if (casterT != null && targetT != null)
            {
                bolt.followStart = true;
                bolt.followEnd = true;

                bolt.SetEndpoints(casterT, targetT);

                audioStartPos = casterT.position;
                audioEndPos = targetT.position;
            }
            else if (casterT != null)
            {
                bolt.SetStartTransformAndEndWorld(casterT, fallbackEndPos);

                audioStartPos = casterT.position;
                audioEndPos = fallbackEndPos;
            }
            else
            {
                bolt.followStart = false;
                bolt.followEnd = false;

                bolt.SetEndpointsWorld(fallbackStartPos, fallbackEndPos);
                bolt.PlayImmediate();

                audioStartPos = fallbackStartPos;
                audioEndPos = fallbackEndPos;
            }

            if (abilityId == "lightning_bolt" && lightningCastSfx != null)
            {
                var mix = lightningMixerGroup ? lightningMixerGroup : loadout.MixerGroupOrNull;

                AudioOneShot3D.PlayBoomy(
                    clip: lightningCastSfx,
                    position: audioStartPos,
                    mixerGroup: mix,
                    volume: lightningCastVolume,
                    pitch: lightningCastPitch,
                    minDist: lightningCastMinDist,
                    maxDist: lightningCastMaxDist,
                    addReverb: true,
                    addEcho: false,
                    addLowpass: true
                );
            }

            if (abilityId == "lightning_bolt" && lightningImpactSfx != null)
            {
                StartCoroutine(PlayImpactLaterClient(
                    audioEndPos,
                    lightningImpactPitch,
                    lightningImpactVolume,
                    lightningImpactDelaySeconds
                ));
            }
        }

        private IEnumerator PlayImpactLaterClient(
            Vector3 worldPos,
            float pitch,
            float volume,
            float delaySeconds)
        {
            yield return new WaitForSeconds(delaySeconds);

            if (!loadout || lightningImpactSfx == null)
                yield break;

            var mix = lightningMixerGroup ? lightningMixerGroup : loadout.MixerGroupOrNull;

            AudioOneShot3D.PlayBoomy(
                clip: lightningImpactSfx,
                position: worldPos,
                mixerGroup: mix,
                volume: volume,
                pitch: pitch,
                minDist: lightningImpactMinDist,
                maxDist: lightningImpactMaxDist,
                addReverb: true,
                addEcho: true,
                addLowpass: true
            );
        }

        [ClientRpc]
        public void PlaySparkOfChaosCastSfxClientRpc(Vector3 worldPos, ClientRpcParams rpcParams = default)
        {
            if (sparkOfChaosCastSfx == null)
                return;

            if (!loadout)
                loadout = GetComponentInChildren<AbilityLoadout>(true);

            var mix = lightningMixerGroup ? lightningMixerGroup : loadout.MixerGroupOrNull;

            AudioOneShot3D.PlayBoomy(
                clip: sparkOfChaosCastSfx,
                position: worldPos,
                mixerGroup: mix,
                volume: sparkOfChaosCastVolume,
                pitch: sparkOfChaosCastPitch,
                minDist: sparkOfChaosCastMinDist,
                maxDist: sparkOfChaosCastMaxDist,
                addReverb: true,
                addEcho: false,
                addLowpass: false
            );
        }

        [ClientRpc]
        public void PlayMicroBoltCastSfxClientRpc(Vector3 worldPos, ClientRpcParams rpcParams = default)
        {
            if (microBoltCastSfx == null)
                return;

            if (!loadout)
                loadout = GetComponentInChildren<AbilityLoadout>(true);

            var mix = lightningMixerGroup ? lightningMixerGroup : loadout.MixerGroupOrNull;

            AudioOneShot3D.PlayBoomy(
                clip: microBoltCastSfx,
                position: worldPos,
                mixerGroup: mix,
                volume: microBoltCastVolume,
                pitch: microBoltCastPitch,
                minDist: microBoltCastMinDist,
                maxDist: microBoltCastMaxDist,
                addReverb: true,
                addEcho: false,
                addLowpass: false
            );
        }

        [ClientRpc]
        public void PlayBlinkCastSfxClientRpc(Vector3 worldPos, ClientRpcParams rpcParams = default)
        {
            if (blinkCastSfx == null)
                return;

            if (!loadout)
                loadout = GetComponentInChildren<AbilityLoadout>(true);

            var mix = lightningMixerGroup ? lightningMixerGroup : loadout.MixerGroupOrNull;

            AudioOneShot3D.PlayBoomy(
                clip: blinkCastSfx,
                position: worldPos,
                mixerGroup: mix,
                volume: blinkCastVolume,
                pitch: blinkCastPitch,
                minDist: blinkCastMinDist,
                maxDist: blinkCastMaxDist,
                addReverb: true,
                addEcho: false,
                addLowpass: false
            );
        }

        [ClientRpc]
        public void BlinkHideOwnerClientRpc(int hideFrames, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner)
                return;

            if (hideFrames <= 0)
                return;

            StartBlinkHideLocal(hideFrames);
        }

        // ------------------------------------------------------------------
        // SHOCKWAVE REPLICATION (telegraph -> rupture VFX)
        // ------------------------------------------------------------------
        [ClientRpc]
        public void PlayShockwaveClientRpc(
            Vector3[] pathPoints,
            string abilityId,
            float ruptureDelaySeconds)
        {
            if (!loadout)
            {
                loadout = GetComponentInChildren<AbilityLoadout>(true);
                if (!loadout)
                {
                    Debug.LogWarning("[PlayerAbilityNet] PlayShockwaveClientRpc: no AbilityLoadout.");
                    return;
                }
            }

            GameObject prefab = loadout.ResolvePrefabForAbility(abilityId);
            if (!prefab)
            {
                Debug.LogWarning($"[PlayerAbilityNet] No prefab registered for '{abilityId}'.");
                return;
            }

            GameObject fxGO = UnityEngine.Object.Instantiate(prefab);
            if (!fxGO)
                return;

            var fx = fxGO.GetComponent<ShockwaveLineFx>() ??
                     fxGO.GetComponentInChildren<ShockwaveLineFx>(true);

            if (!fx)
            {
                Debug.LogWarning($"[PlayerAbilityNet] Prefab '{prefab.name}' missing ShockwaveLineFx.");
                return;
            }

            fx.Play(pathPoints, ruptureDelaySeconds, loadout.MixerGroupOrNull);
        }

        private Coroutine _blinkHideRoutine;

        private IEnumerator BlinkHideRoutine(int hideFrames)
        {
            CacheBlinkHideState();
            ApplyBlinkHideState();

            try
            {
                for (int i = 0; i < hideFrames; i++)
                    yield return null;
            }
            finally
            {
                RestoreBlinkHideState();
                _blinkHideRoutine = null;
            }
        }

        private void StartBlinkHideLocal(int hideFrames)
        {
            if (hideFrames <= 0)
                return;

            if (_blinkHideRoutine != null)
                StopCoroutine(_blinkHideRoutine);

            if (_blinkHidden)
                RestoreBlinkHideState();

            _blinkHideRoutine = StartCoroutine(BlinkHideRoutine(hideFrames));
        }

        private void TryLocalBlinkHide(AbilityTrigger trigger)
        {
            if (!IsOwner || !IsClient)
                return;

            if (!loadout)
                loadout = GetComponentInChildren<AbilityLoadout>(true);

            if (!loadout || !loadout.TryGetAbilityIdForTrigger(trigger, out var abilityId))
                return;

            if (!string.Equals(abilityId, "blink", StringComparison.Ordinal))
                return;

            StartBlinkHideLocal(blinkHideFrames);
        }

        private void TryLocalBlinkHide(string abilityId)
        {
            if (!IsOwner || !IsClient)
                return;

            if (!string.Equals(abilityId, "blink", StringComparison.Ordinal))
                return;

            StartBlinkHideLocal(blinkHideFrames);
        }

        private Renderer[] _blinkRenderers;
        private bool[] _blinkRendererStates;
        private Canvas[] _blinkCanvases;
        private bool[] _blinkCanvasStates;
        private CanvasGroup[] _blinkCanvasGroups;
        private (float alpha, bool interactable, bool blocksRaycasts)[] _blinkCanvasGroupStates;
        private GameObject _blinkVisualRoot;
        private bool _blinkRootWasActive;
        private bool _blinkHidden;

        private void CacheBlinkHideState()
        {
            var plc = GetComponentInParent<PlayerLifeCycle>();
            _blinkVisualRoot = plc != null ? plc.GetCorpseVisualSource() : gameObject;

            _blinkRenderers = GetComponentsInChildren<Renderer>(true);
            _blinkCanvases = GetComponentsInChildren<Canvas>(true);
            _blinkCanvasGroups = GetComponentsInChildren<CanvasGroup>(true);

            _blinkRendererStates = new bool[_blinkRenderers.Length];
            for (int i = 0; i < _blinkRenderers.Length; i++)
                _blinkRendererStates[i] = _blinkRenderers[i].enabled;

            _blinkCanvasStates = new bool[_blinkCanvases.Length];
            for (int i = 0; i < _blinkCanvases.Length; i++)
                _blinkCanvasStates[i] = _blinkCanvases[i].enabled;

            _blinkCanvasGroupStates = new (float alpha, bool interactable, bool blocksRaycasts)[_blinkCanvasGroups.Length];
            for (int i = 0; i < _blinkCanvasGroups.Length; i++)
            {
                var group = _blinkCanvasGroups[i];
                _blinkCanvasGroupStates[i] = (group.alpha, group.interactable, group.blocksRaycasts);
            }

            _blinkRootWasActive = _blinkVisualRoot != null && _blinkVisualRoot.activeSelf;
        }

        private void ApplyBlinkHideState()
        {
            if (_blinkHidden)
                return;

            for (int i = 0; i < _blinkRenderers.Length; i++)
                _blinkRenderers[i].enabled = false;

            for (int i = 0; i < _blinkCanvases.Length; i++)
                _blinkCanvases[i].enabled = false;

            for (int i = 0; i < _blinkCanvasGroups.Length; i++)
            {
                var group = _blinkCanvasGroups[i];
                group.alpha = 0f;
                group.interactable = false;
                group.blocksRaycasts = false;
            }

            if (_blinkVisualRoot != null && _blinkVisualRoot != gameObject)
                _blinkVisualRoot.SetActive(false);

            _blinkHidden = true;
        }

        private void RestoreBlinkHideState()
        {
            if (!_blinkHidden)
                return;

            if (_blinkVisualRoot != null && _blinkVisualRoot != gameObject)
                _blinkVisualRoot.SetActive(_blinkRootWasActive);

            for (int i = 0; i < _blinkRenderers.Length; i++)
                _blinkRenderers[i].enabled = _blinkRendererStates[i];

            for (int i = 0; i < _blinkCanvases.Length; i++)
                _blinkCanvases[i].enabled = _blinkCanvasStates[i];

            for (int i = 0; i < _blinkCanvasGroups.Length; i++)
            {
                var group = _blinkCanvasGroups[i];
                var state = _blinkCanvasGroupStates[i];
                group.alpha = state.alpha;
                group.interactable = state.interactable;
                group.blocksRaycasts = state.blocksRaycasts;
            }

            _blinkHidden = false;
        }
    }
}

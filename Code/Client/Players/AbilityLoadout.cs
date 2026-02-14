using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using Riviana.Systems;
using Riviana.Domain;

namespace Riviana.Client
{
    /// <summary>
    /// Lives on PlayerContainer/PlayerAbilities (child, NOT a NetworkBehaviour).
    ///
    /// Holds:
    /// - ability slots for this player
    /// - cooldown / GCD state
    /// - target acquisition (SERVER-safe; no TargetingManager dependency)
    /// - prefab lookup
    ///
    /// The server calls ServerTryCastSlot() through PlayerAbilityNet.
    /// Handlers (e.g. LightningAbilityHandler) are discovered here and invoked.
    ///
    /// OPTION A:
    /// - Client passes selectedTargetNetId and aimForwardFlat into the server cast request.
    /// - Server resolves the target from SpawnManager (network truth), not UI state.
    /// </summary>
    public sealed class AbilityLoadout : MonoBehaviour
    {
        [Header("Roots & References")]
        [Tooltip("Your actual player root (movement/HP lives here). If left empty, tries PlayerInit in parents, else transform.root.")]
        [SerializeField] private Transform casterRoot;

        [Tooltip("PlayerInit that provides the attacker snapshot. If empty, searched in parents.")]
        [SerializeField] private PlayerInit playerInit;

        [Tooltip("Optional muzzle/spawn transform for projectiles / lightning start. If empty, starts at casterRoot.")]
        [SerializeField] private Transform projectileSpawn;

        [Tooltip("Where to discover IAbilityHandler components. Usually this same GameObject or a child like 'PlayerAbilities'.")]
        [SerializeField] private Transform abilityScopeRoot;

        [Header("General Setup")]
        [SerializeField] private AbilityPrefabRegistry prefabRegistry;
        [SerializeField] private AudioMixerGroup mixerGroup;
        [SerializeField] private float castRange = 25f;
        [SerializeField] private LayerMask enemyLayer;
        [Tooltip("Global cooldown between ANY casts.")]
        [SerializeField] private float globalGCD = 1.10f;

        [Header("Slots (auto-binds by AbilityId)")]
        [SerializeField] private List<AbilitySlot> slots = new();
        public IReadOnlyList<AbilitySlot> Slots => slots;

        public AudioMixerGroup MixerGroup => mixerGroup;

        // --- runtime state ---
        private Camera _cam;

        // abilityId -> when that specific ability can next be cast
        private readonly Dictionary<string, float> _nextReady = new();

        // global gcd timestamp
        private float _gcdReadyAt;

        // lookup tables built at runtime
        private readonly Dictionary<string, IAbilityHandler> _handlersById = new();
        private readonly Dictionary<string, AbilityConfig> _configsById = new();
        private readonly Dictionary<string, IAbilityHandler> _discoveredById = new();

        [SerializeField] private PlayerControlGate controlGate;

        // Client-side only: selected target NetId (set externally by client targeting/UI).
        private ulong _clientSelectedTargetNetId;

        /// <summary>
        /// Client-side: call this when local selection changes (from your targeting/selection system).
        /// This is only used for local animation prechecks.
        /// </summary>
        public void SetClientSelectedTargetNetId(ulong selectedTargetNetId)
        {
            _clientSelectedTargetNetId = selectedTargetNetId;
        }

        public bool TryGetSlotByAbilityId(string abilityId, out AbilitySlot slot, out int slotIndex)
        {
            slot = null;
            slotIndex = -1;

            if (string.IsNullOrWhiteSpace(abilityId))
                return false;

            for (int i = 0; i < slots.Count; i++)
            {
                if (string.Equals(slots[i].abilityId, abilityId, StringComparison.Ordinal))
                {
                    slot = slots[i];
                    slotIndex = i;
                    return true;
                }
            }

            return false;
        }

        public bool TryGetAbilityIdForTrigger(AbilityTrigger trigger, out string abilityId)
        {
            abilityId = null;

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

        public bool SwapAbility(string fromAbilityId, string toAbilityId, out int slotIndex)
        {
            slotIndex = -1;

            if (string.IsNullOrWhiteSpace(fromAbilityId) || string.IsNullOrWhiteSpace(toAbilityId))
                return false;

            if (!TryGetSlotByAbilityId(fromAbilityId, out _, out slotIndex))
                return false;

            return SwapAbilityInSlot(slotIndex, toAbilityId);
        }

        public bool SwapAbilityInSlot(int slotIndex, string newAbilityId)
        {
            if (slotIndex < 0 || slotIndex >= slots.Count)
                return false;

            if (string.IsNullOrWhiteSpace(newAbilityId))
                return false;

            var slot = slots[slotIndex];
            slot.abilityId = newAbilityId;

            if (_discoveredById.TryGetValue(newAbilityId, out var handler) && handler is MonoBehaviour mb)
                slot.handler = mb;

            _handlersById[newAbilityId] = slot.handler as IAbilityHandler;
            slots[slotIndex] = slot;
            return true;
        }

        private void Awake()
        {
            _cam = Camera.main;

            if (!controlGate) controlGate = GetComponentInParent<PlayerControlGate>();

            if (!playerInit) playerInit = GetComponentInParent<PlayerInit>();
            if (!casterRoot) casterRoot = playerInit ? playerInit.transform : transform.root;
            if (!abilityScopeRoot) abilityScopeRoot = transform;

            // Auto-discover all IAbilityHandler components in this subtree
            _discoveredById.Clear();
            foreach (var mb in abilityScopeRoot.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb is IAbilityHandler h && !string.IsNullOrEmpty(h.AbilityId))
                {
                    if (!_discoveredById.ContainsKey(h.AbilityId))
                        _discoveredById[h.AbilityId] = h;
                }
            }

            // Autofill missing handler refs in slots
            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                if (!s.handler && _discoveredById.TryGetValue(s.abilityId, out var h))
                    s.handler = h as MonoBehaviour;
            }
        }

        private IEnumerator Start()
        {
            // Let singletons (like JsonGameDatabase) wake up
            yield return null;

            int guard = 60; // ~1 sec worst case
            while (JsonGameDatabase.Instance == null && guard-- > 0)
                yield return null;

            ConfigureHandlers();
        }

        private void ConfigureHandlers()
        {
            var ctx = BuildContext();

            foreach (var s in slots)
            {
                var h = ResolveHandlerForSlot(s, allowAutoDiscover: true);
                if (h == null)
                {
                    Debug.LogWarning(
                        $"[AbilityLoadout] No handler found for abilityId '{s.abilityId}' in '{abilityScopeRoot?.name}'.",
                        this
                    );
                    continue;
                }

                _handlersById[s.abilityId] = h;

                var db = JsonGameDatabase.Instance;
                var cfg = (db != null) ? db.AbilityOrNull(s.abilityId) : null;
                _configsById[s.abilityId] = cfg;

                h.Configure(ctx, cfg);
            }
        }

        private IAbilityHandler ResolveHandlerForSlot(AbilitySlot s, bool allowAutoDiscover)
        {
            if (string.IsNullOrEmpty(s.abilityId)) return null;

            // cache hit?
            if (_handlersById.TryGetValue(s.abilityId, out var cached) && cached != null)
                return cached;

            // direct reference?
            if (s.handler is IAbilityHandler direct)
                return direct;

            // discovered in subtree?
            if (allowAutoDiscover && _discoveredById.TryGetValue(s.abilityId, out var found))
                return found;

            return null;
        }

        private AbilityContext BuildContext(Vector3? aimForwardFlatOpt = null)
        {
            var ctx = new AbilityContext
            {
                caster = casterRoot ? casterRoot : transform,
                muzzle = projectileSpawn ? projectileSpawn : (casterRoot ? casterRoot : transform),
                cam = _cam,
                playerInit = playerInit,
                prefabs = prefabRegistry,
                mixerGroup = mixerGroup,
                castRange = castRange,
                enemyLayer = enemyLayer,
                aimForwardOverride = Vector3.zero,
                hasAimForwardOverride = false
            };

            if (aimForwardFlatOpt.HasValue)
            {
                Vector3 f = aimForwardFlatOpt.Value;
                f.y = 0f;
                if (f.sqrMagnitude > 0.0001f)
                {
                    ctx.aimForwardOverride = f.normalized;
                    ctx.hasAimForwardOverride = true;
                }
            }

            return ctx;
        }

        private static bool UsesSelectedTarget(IAbilityHandler handler)
        {
            return handler is IRequiresSelectedTarget;
        }

        // ---------- TARGET ACQUISITION (SERVER-SAFE) ----------

        private Transform AcquireTargetServer(AbilityContext ctx)
        {
            Transform best = null;

            // 1) Use aim-forward (provided by client) if available
            if (ctx.hasAimForwardOverride)
            {
                Vector3 origin =
                    (ctx.muzzle ? ctx.muzzle.position : (casterRoot ? casterRoot.position : transform.position))
                    + Vector3.up * 1.2f;

                Vector3 dir = ctx.aimForwardOverride;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.0001f) dir.Normalize();

                if (Physics.SphereCast(origin, 0.25f, dir, out var hit, castRange, enemyLayer, QueryTriggerInteraction.Ignore))
                {
                    var hp = hit.collider.transform.GetComponentInParent<Health>();
                    if (hp) best = hp.transform;
                }
            }

            // 2) Fallback: closest enemy around caster
            if (!best)
            {
                var origin = casterRoot ? casterRoot.position : transform.position;
                Collider[] hits = Physics.OverlapSphere(origin, castRange, enemyLayer, QueryTriggerInteraction.Ignore);

                float bestD2 = float.PositiveInfinity;
                for (int i = 0; i < hits.Length; i++)
                {
                    var hp = hits[i].GetComponentInParent<Health>();
                    if (!hp) continue;

                    float d2 = (hp.transform.position - origin).sqrMagnitude;
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        best = hp.transform;
                    }
                }
            }

            return best;
        }

        private Transform AcquireSelectedEnemyTargetByNetId(ulong targetNetId)
        {
            if (targetNetId == 0) return null;

            var nm = Unity.Netcode.NetworkManager.Singleton;
            if (nm == null) return null;
            if (!nm.IsClient) return null;
            if (nm.SpawnManager == null) return null;

            if (!nm.SpawnManager.SpawnedObjects.TryGetValue(targetNetId, out var netObj) || netObj == null)
                return null;

            var enemy = netObj.GetComponentInParent<EnemyInit>();
            if (!enemy) return null;

            var health = enemy.GetComponentInParent<Health>();
            if (health != null && health.IsDead) return null;

            var origin = casterRoot ? casterRoot.position : transform.position;
            if ((enemy.transform.position - origin).sqrMagnitude > castRange * castRange)
                return null;

            return enemy.transform;
        }

        // ---------- TARGET ACQUISITION (CLIENT-SIDE PRECHECKS ONLY) ----------

        private Transform AcquireTargetClient()
        {
            Transform best = null;

            // Center-of-camera check (client only)
            if (_cam)
            {
                var ray = _cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
                if (Physics.SphereCast(ray, 0.25f, out var hit, castRange, enemyLayer, QueryTriggerInteraction.Ignore))
                {
                    var hp = hit.collider.transform.GetComponentInParent<Health>();
                    if (hp) best = hp.transform;
                }
            }

            // Fallback: closest enemy around caster
            if (!best)
            {
                var origin = casterRoot ? casterRoot.position : transform.position;
                Collider[] hits = Physics.OverlapSphere(origin, castRange, enemyLayer, QueryTriggerInteraction.Ignore);

                float bestD2 = float.PositiveInfinity;
                for (int i = 0; i < hits.Length; i++)
                {
                    var hp = hits[i].GetComponentInParent<Health>();
                    if (!hp) continue;

                    float d2 = (hp.transform.position - origin).sqrMagnitude;
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        best = hp.transform;
                    }
                }
            }

            return best;
        }

        private Transform AcquireSelectedEnemyTargetClient()
        {
            // Uses locally stored selected net id (set externally).
            return AcquireSelectedEnemyTargetByNetId(_clientSelectedTargetNetId);
        }

        // ---------- SERVER CAST ENTRYPOINTS ----------

        /// <summary>
        /// Legacy entrypoint (kept for compatibility).
        /// WARNING: Selected-target abilities will fail because server has no selectedTargetNetId.
        /// Update PlayerAbilityNet to call the 3-arg overload.
        /// </summary>
        public bool ServerTryCastSlot(int slotIndex)
        {
            return ServerTryCastSlot(slotIndex, Vector3.zero, 0);
        }

        /// <summary>
        /// Legacy entrypoint (kept for compatibility).
        /// WARNING: Selected-target abilities will fail because server has no selectedTargetNetId.
        /// Update PlayerAbilityNet to call the 3-arg overload.
        /// </summary>
        public bool ServerTryCastSlot(int slotIndex, Vector3 aimForwardFlat)
        {
            return ServerTryCastSlot(slotIndex, aimForwardFlat, 0);
        }

        /// <summary>
        /// OPTION A (recommended):
        /// Server-authoritative cast with client-provided:
        /// - aimForwardFlat: flattened aim direction (for non-selected-target abilities)
        /// - selectedTargetNetId: the client's selected enemy NetworkObjectId (for selected-target abilities)
        /// </summary>
        public bool ServerTryCastSlot(int slotIndex, Vector3 aimForwardFlat, ulong selectedTargetNetId)
        {
            return ServerTryCastSlot(slotIndex, aimForwardFlat, selectedTargetNetId, out _);
        }

        public bool ServerTryCastSlot(
            int slotIndex,
            Vector3 aimForwardFlat,
            ulong selectedTargetNetId,
            out string castAbilityId)
        {
            castAbilityId = null;

            // Server-authoritative combat gate
            if (controlGate != null && !controlGate.CanCombat)
            {
                Debug.LogWarning($"[AbilityLoadout] Cast blocked by ControlGate. CanCombat=false (owner={OwnerIfAny()})", this);
                return false;
            }

            if (slotIndex < 0 || slotIndex >= slots.Count)
                return false;

            // global GCD gate
            if (Time.time < _gcdReadyAt)
                return false;

            var slot = slots[slotIndex];
            castAbilityId = slot.abilityId;

            // per-slot handler
            var handler = ResolveHandlerForSlot(slot, allowAutoDiscover: true);
            if (handler == null)
            {
                Debug.LogWarning($"[AbilityLoadout] No handler for '{slot.abilityId}'", this);
                return false;
            }

            // per-ability cooldown
            if (_nextReady.TryGetValue(slot.abilityId, out float readyAt) && Time.time < readyAt)
                return false;

            // build context INCLUDING aimForwardFlat
            var ctx = BuildContext(aimForwardFlat);

            // Determine whether this ability requires a target
            bool requiresTarget = !(handler is ITargetOptionalAbility);

            Transform target = null;
            if (requiresTarget)
            {
                target = UsesSelectedTarget(handler)
                    ? AcquireSelectedEnemyTargetByNetId(selectedTargetNetId)
                    : AcquireTargetServer(ctx);

                if (!target)
                {
                    Debug.LogWarning($"[AbilityLoadout] No target for '{slot.abilityId}' from {name} (client {OwnerIfAny()}).");
                    return false;
                }
            }

            // ensure config is loaded and handler has it
            if (!_configsById.TryGetValue(slot.abilityId, out var cfg) || cfg == null)
            {
                var db = JsonGameDatabase.Instance;
                if (db != null)
                {
                    cfg = db.AbilityOrNull(slot.abilityId);
                    _configsById[slot.abilityId] = cfg;
                }
            }
            handler.Configure(ctx, cfg);

            float cd;
            try
            {
                cd = handler.Cast(ctx, target);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AbilityLoadout] Ability '{slot.abilityId}' Cast() threw: {ex}", this);
                return false;
            }

            // stamp cooldowns
            if (!string.IsNullOrWhiteSpace(castAbilityId))
                _nextReady[castAbilityId] = Time.time + Mathf.Max(0.01f, cd);
            _gcdReadyAt = Time.time + globalGCD;
            return true;
        }

        // ---------- CLIENT PRECHECKS ----------

        /// <summary>
        /// CLIENT-SIDE precheck to avoid playing cast animations when nothing is in range.
        /// This is local-only. The server still decides.
        /// </summary>
        public bool ClientHasTargetInRangeForTrigger(AbilityTrigger trigger)
        {
            if (controlGate != null && !controlGate.CanCombat)
                return false;

            int slotIndex = -1;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].trigger == trigger)
                {
                    slotIndex = i;
                    break;
                }
            }

            if (slotIndex < 0)
                return false;

            var slot = slots[slotIndex];
            var handler = ResolveHandlerForSlot(slot, allowAutoDiscover: true);
            if (handler == null)
                return false;

            bool requiresTarget = !(handler is ITargetOptionalAbility);
            if (!requiresTarget)
                return true;

            return UsesSelectedTarget(handler)
                ? AcquireSelectedEnemyTargetClient() != null
                : AcquireTargetClient() != null;
        }

        /// <summary>
        /// CLIENT-SIDE check for abilities that require the currently selected target.
        /// Returns true for abilities that don't require a selected target.
        /// </summary>
        public bool ClientHasSelectedTargetInRangeForTrigger(AbilityTrigger trigger)
        {
            if (controlGate != null && !controlGate.CanCombat)
                return false;

            int slotIndex = -1;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].trigger == trigger)
                {
                    slotIndex = i;
                    break;
                }
            }

            if (slotIndex < 0)
                return false;

            var slot = slots[slotIndex];
            var handler = ResolveHandlerForSlot(slot, allowAutoDiscover: true);
            if (handler == null)
                return false;

            bool requiresTarget = !(handler is ITargetOptionalAbility);
            if (!requiresTarget)
                return true;

            if (!UsesSelectedTarget(handler))
                return true;

            return AcquireSelectedEnemyTargetClient() != null;
        }

        // ---------- MISC ----------

        public bool ServerTryGetNextReadyAt(string abilityId, out float readyAt)
        {
            return _nextReady.TryGetValue(abilityId, out readyAt);
        }

        private string OwnerIfAny()
        {
            var netObj = GetComponentInParent<Unity.Netcode.NetworkObject>();
            return netObj ? netObj.OwnerClientId.ToString() : "no-owner";
        }

        /// <summary>
        /// Legacy entrypoint (kept). For selected-target abilities, this will not be reliable
        /// without selectedTargetNetId. Prefer the overload with aimForwardFlat + selectedTargetNetId.
        /// </summary>
        public bool ServerCanStartCastSlot(int slotIndex)
        {
            return ServerCanStartCastSlot(slotIndex, Vector3.zero, 0);
        }

        public bool ServerCanStartCastSlot(int slotIndex, Vector3 aimForwardFlat, ulong selectedTargetNetId)
        {
            if (controlGate != null && !controlGate.CanCombat)
                return false;

            if (slotIndex < 0 || slotIndex >= slots.Count)
                return false;

            if (Time.time < _gcdReadyAt)
                return false;

            var slot = slots[slotIndex];

            var handler = ResolveHandlerForSlot(slot, allowAutoDiscover: true);
            if (handler == null)
                return false;

            if (_nextReady.TryGetValue(slot.abilityId, out float readyAt) && Time.time < readyAt)
                return false;

            bool requiresTarget = !(handler is ITargetOptionalAbility);
            if (requiresTarget)
            {
                var ctx = BuildContext(aimForwardFlat);

                Transform t = UsesSelectedTarget(handler)
                    ? AcquireSelectedEnemyTargetByNetId(selectedTargetNetId)
                    : AcquireTargetServer(ctx);

                if (!t) return false;
            }

            return true;
        }

        // Returns the prefab registered for a given abilityId (e.g. "lightning_bolt")
        public GameObject ResolvePrefabForAbility(string abilityId)
        {
            if (string.IsNullOrEmpty(abilityId) || prefabRegistry == null)
                return null;

            if (prefabRegistry.TryGet(abilityId, out var entry))
                return entry.prefab;

            return null;
        }

        public AudioMixerGroup MixerGroupOrNull => mixerGroup;

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (!abilityScopeRoot) abilityScopeRoot = transform;
            if (!casterRoot && transform.root) casterRoot = transform.root;
            if (!playerInit)
            {
                playerInit = GetComponentInParent<PlayerInit>();
                if (!playerInit)
                {
                    Debug.LogWarning(
                        $"[AbilityLoadout] No PlayerInit found in parents of '{name}'. Drag your Player root into 'playerInit'.",
                        this
                    );
                }
            }

            var found = new HashSet<string>();
            foreach (var mb in (abilityScopeRoot ? abilityScopeRoot : transform).GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb is IAbilityHandler h && !string.IsNullOrEmpty(h.AbilityId))
                    found.Add(h.AbilityId);
            }

            for (int i = 0; i < slots.Count; i++)
            {
                var id = slots[i].abilityId;
                if (string.IsNullOrEmpty(id))
                {
                    Debug.LogWarning($"[AbilityLoadout] Slot {i} has empty abilityId.", this);
                    continue;
                }
                if (!found.Contains(id))
                {
                    Debug.LogWarning(
                        $"[AbilityLoadout] No IAbilityHandler with AbilityId '{id}' found under '{(abilityScopeRoot ? abilityScopeRoot.name : name)}'. Add a handler component or fix the id.",
                        this
                    );
                }
            }
        }
#endif
    }

    /// <summary>
    /// Tiny interface that ability handlers can implement so AbilityLoadout
    /// can ask them "which prefab do you spawn for visuals?"
    /// </summary>
    public interface IAbilityPrefabSource
    {
        GameObject PrefabToSpawn { get; }
    }
}

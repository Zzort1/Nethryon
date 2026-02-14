using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using Riviana.Domain;

namespace Riviana.Client
{
    [DisallowMultipleComponent]
    public sealed class Health : NetworkBehaviour
    {
        [Header("Debug")]
        [SerializeField] private bool debugLogs = false;

        private readonly NetworkVariable<int> _netMaxHP = new(
            1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _netCurrentHP = new(
            1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> _netInitialized = new(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public bool IsInitialized => _netInitialized.Value;

        public int Max => _netMaxHP.Value;
        public int Current => _netCurrentHP.Value;
        public bool IsDead => _netCurrentHP.Value <= 0;

        public ulong LastHitByClientId { get; private set; } = ulong.MaxValue;
        public ulong XpTaggerClientId { get; private set; } = ulong.MaxValue;
        public bool HasXpTag => XpTaggerClientId != ulong.MaxValue;

        private readonly Dictionary<ulong, int> _damageByAttacker = new();

        public struct StatusEffectState : INetworkSerializable, IEquatable<StatusEffectState>
        {
            public FixedString64Bytes id;
            public double endTime;
            public float duration;

            public string Id => id.ToString();
            public double EndTime => endTime;
            public float Duration => duration;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref id);
                serializer.SerializeValue(ref endTime);
                serializer.SerializeValue(ref duration);
            }

            public bool Equals(StatusEffectState other) => id.Equals(other.id);
        }

        private NetworkList<StatusEffectState> _statusEffects;
        public NetworkList<StatusEffectState> StatusEffects => _statusEffects;
        public event Action OnStatusEffectsChanged;

        private readonly List<ActiveDot> _activeDots = new();

        private struct ActiveDot
        {
            public string id;
            public double endTime;
            public double nextTickTime;
            public float tickInterval;
            public float tickMultiplier;
            public AbilityConfig ability;
            public CombatSnapshot attackerSnapshot;
            public ulong attackerClientId;
            public Component attacker;
        }

        public event Action<float, float> OnHealthChanged; // (cur,max)
        public event Action<float, bool, Vector3> OnDamaged;
        public event Action<float, bool, Vector3> OnDamagedSelf;
        public event Action<int, Vector3> OnHealedSelf; // (amount, pos)
        public event Action OnDeath;

        private bool _deathRaised;

        // ---------- utils ----------
        private string Who =>
            $"[{name}] (NetObjId={(NetworkObject ? NetworkObject.NetworkObjectId.ToString() : "n/a")}, Owner={OwnerClientId}, S={IsServer}, C={IsClient}, O={IsOwner})";

        private void D(string msg)
        {
            if (debugLogs) Debug.Log($"[Health] {Who} {msg}", this);
        }

        private void Awake()
        {
            _statusEffects ??= new NetworkList<StatusEffectState>();
        }

        // ---------- lifecycle ----------
        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (IsServer)
            {
                // Seed safe defaults (still considered NOT initialized until ServerInitFromStats runs)
                if (_netMaxHP.Value <= 0) _netMaxHP.Value = 1;
                if (_netCurrentHP.Value <= 0) _netCurrentHP.Value = _netMaxHP.Value;

                _netInitialized.Value = false; // key change
                _deathRaised = (_netCurrentHP.Value <= 0);
                LastHitByClientId = ulong.MaxValue;
                XpTaggerClientId = ulong.MaxValue;
                _damageByAttacker.Clear();
                _activeDots.Clear();
                _statusEffects.Clear();
            }

            _netCurrentHP.OnValueChanged += OnHPChanged;
            _netMaxHP.OnValueChanged += OnHPChangedMax;
            _statusEffects.OnListChanged += HandleStatusEffectsChanged;

            D($"OnNetworkSpawn -> cur={_netCurrentHP.Value}, max={_netMaxHP.Value}");
            RaiseHPEventsLocal();
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            _netCurrentHP.OnValueChanged -= OnHPChanged;
            _netMaxHP.OnValueChanged -= OnHPChangedMax;
            if (_statusEffects != null)
                _statusEffects.OnListChanged -= HandleStatusEffectsChanged;
            D($"OnNetworkDespawn cur={_netCurrentHP.Value}, max={_netMaxHP.Value}");
        }

        private void HandleStatusEffectsChanged(NetworkListEvent<StatusEffectState> evt)
        {
            OnStatusEffectsChanged?.Invoke();
        }

        private void OnHPChanged(int previous, int next)
        {
            D($"OnHPChanged {previous} -> {next}");
            RaiseHPEventsLocal();
            if (next <= 0 && !_deathRaised)
            {
                _deathRaised = true;
                D("OnDeath()");
                OnDeath?.Invoke();
            }
        }

        private void OnHPChangedMax(int previous, int next)
        {
            D($"OnHPChangedMax {previous} -> {next}");
            RaiseHPEventsLocal();
        }

        private void RaiseHPEventsLocal()
        {
            OnHealthChanged?.Invoke(_netCurrentHP.Value, _netMaxHP.Value);
        }

        // ---------- server init / updates ----------
        /// <summary>SERVER ONLY. Initialize from level-curve + multipliers + DB current HP.</summary>
        public void ServerInitFromStats(int maxHp, int hpCurrent)
        {
            if (!IsServer) { D("ServerInitFromStats called on non-server (ignored)"); return; }

            int m = Mathf.Max(1, maxHp);
            int c = Mathf.Clamp(hpCurrent, 0, m);

            _netMaxHP.Value = m;
            _netCurrentHP.Value = c;

            _deathRaised = (_netCurrentHP.Value <= 0);
            LastHitByClientId = ulong.MaxValue;
            XpTaggerClientId = ulong.MaxValue;
            _damageByAttacker.Clear();

            _netInitialized.Value = true;

            D($"ServerInitFromStats set cur={_netCurrentHP.Value}, max={_netMaxHP.Value}");
            RaiseHPEventsLocal(); // replicates to clients
        }

        /// <summary>SERVER ONLY. Update max HP (e.g., on level change) and keep ratio if requested.</summary>
        public void ServerApplyNewMax(int newMaxHp, bool keepRatio = true)
        {
            if (!IsServer) return;

            newMaxHp = Mathf.Max(1, newMaxHp);
            if (keepRatio && _netMaxHP.Value > 0)
            {
                float ratio = Mathf.Clamp01(_netCurrentHP.Value / (float)_netMaxHP.Value);
                _netMaxHP.Value = newMaxHp;
                _netCurrentHP.Value = Mathf.Clamp(Mathf.CeilToInt(newMaxHp * ratio), 0, newMaxHp);
            }
            else
            {
                _netMaxHP.Value = newMaxHp;
                _netCurrentHP.Value = Mathf.Min(_netCurrentHP.Value, newMaxHp);
            }

            _netInitialized.Value = true;

            _deathRaised = (_netCurrentHP.Value <= 0);
            D($"ServerApplyNewMax -> cur={_netCurrentHP.Value}, max={_netMaxHP.Value}");
            RaiseHPEventsLocal();
        }

        // ---------- damage / heal ----------
        public void ApplyDamage(float amount)
            => ApplyDamageDetailed(amount, false, transform.position, ulong.MaxValue);

        public void ApplyDamageDetailed(float amount, bool isCrit, Vector3 hitPos, ulong attackerClientId)
        {
            if (!IsServer || amount <= 0f || _netCurrentHP.Value <= 0) return;

            int before = _netCurrentHP.Value;
            int after = Mathf.Max(0, before - Mathf.RoundToInt(amount));
            bool kill = (before > 0 && after <= 0);
            int appliedDamage = before - after;

            D($"ApplyDamage {amount} (crit={isCrit}) before={before} after={after} kill={kill}");

            // --- NEW: ensure last damager is recorded even on one-shots ---
            if (attackerClientId != ulong.MaxValue)
            {
                // Best-effort: set loot owner credit on the victim's EnemyAgent
                // (works even if the mob dies before EnemyAgent.OnDamagedBy is called)
                var enemyAgent = GetComponentInParent<Riviana.Client.AI.EnemyAgent>();
                if (enemyAgent != null)
                {
                    enemyAgent.SetLastDamagerFromClientId(attackerClientId);
                }

                // Optional: also inform AI targeting/lock logic (only if you want this behavior)
                // Resolve attacker transform from clientId.
                Transform attackerTransform = null;
                var nm = NetworkManager.Singleton;
                if (nm != null && nm.ConnectedClients != null &&
                    nm.ConnectedClients.TryGetValue(attackerClientId, out var cc) &&
                    cc != null && cc.PlayerObject != null)
                {
                    attackerTransform = cc.PlayerObject.transform;
                }

                if (enemyAgent != null && attackerTransform != null)
                {
                    // This sets chase lock windows etc. It's safe, but optional.
                    enemyAgent.OnDamagedBy(attackerTransform);
                }
            }

            // Existing attacker bookkeeping + feedback
            if (attackerClientId != ulong.MaxValue)
            {
                LastHitByClientId = attackerClientId;
                if (XpTaggerClientId == ulong.MaxValue)
                    XpTaggerClientId = attackerClientId;

                if (appliedDamage > 0)
                {
                    if (_damageByAttacker.TryGetValue(attackerClientId, out var dmg))
                        _damageByAttacker[attackerClientId] = dmg + appliedDamage;
                    else
                        _damageByAttacker[attackerClientId] = appliedDamage;
                }

                var send = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { attackerClientId } } };
                DamageFeedbackForClientRpc(amount, isCrit, hitPos, send);
                if (kill) FinalBlowFeedbackForClientRpc(amount, isCrit, hitPos, send);
            }

            if (OwnerClientId != ulong.MaxValue
                && NetworkManager.Singleton != null
                && NetworkManager.Singleton.ConnectedClients.ContainsKey(OwnerClientId))
            {
                var send = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { OwnerClientId } } };
                DamageFeedbackForOwnerClientRpc(amount, isCrit, hitPos, send);
            }

            _netCurrentHP.Value = after;
            RaiseHPEventsLocal();

            if (kill && !_deathRaised)
            {
                _deathRaised = true;
                D("OnDeath()");
                OnDeath?.Invoke();
            }
        }


        public void Heal(int amount)
        {
            if (!IsServer || amount <= 0 || _netCurrentHP.Value <= 0) return;
            int before = _netCurrentHP.Value;
            _netCurrentHP.Value = Mathf.Min(_netMaxHP.Value, before + amount);
            D($"Heal {amount} -> {before} to {_netCurrentHP.Value} (max={_netMaxHP.Value})");

            if (OwnerClientId != ulong.MaxValue
                && NetworkManager.Singleton != null
                && NetworkManager.Singleton.ConnectedClients.ContainsKey(OwnerClientId))
            {
                var send = new ClientRpcParams
                {
                    Send = new ClientRpcSendParams { TargetClientIds = new[] { OwnerClientId } }
                };
                HealFeedbackForOwnerClientRpc(amount, transform.position, send);
            }
            RaiseHPEventsLocal();
        }

        public void RefillToMax()
        {
            if (!IsServer) return;
            _netCurrentHP.Value = _netMaxHP.Value;
            _deathRaised = false;
            LastHitByClientId = ulong.MaxValue;
            XpTaggerClientId = ulong.MaxValue;
            _damageByAttacker.Clear();
            _activeDots.Clear();
            _statusEffects.Clear();
            _netInitialized.Value = true;
            D($"RefillToMax -> cur={_netCurrentHP.Value}, max={_netMaxHP.Value}");
            RaiseHPEventsLocal();
        }

        public void ApplyNpcDamage(float amount, bool isCrit, Vector3 hitPos)
        {
            ApplyDamageDetailed(amount, isCrit, hitPos, ulong.MaxValue);
        }

        public int GetDamageForAttacker(ulong attackerClientId)
        {
            return _damageByAttacker.TryGetValue(attackerClientId, out var dmg) ? dmg : 0;
        }

        public Dictionary<ulong, int> GetDamageByAttackersSnapshot()
        {
            return new Dictionary<ulong, int>(_damageByAttacker);
        }

        public void ForceSyncUI() => RaiseHPEventsLocal();

        private void Update()
        {
            if (!IsServer) return;

            CleanupExpiredStatusEffects();
            TickDamageOverTime();
        }

        private void CleanupExpiredStatusEffects()
        {
            if (_statusEffects == null || _statusEffects.Count == 0)
                return;

            double now = NowServerTime();
            for (int i = _statusEffects.Count - 1; i >= 0; i--)
            {
                var state = _statusEffects[i];
                if (now >= state.endTime)
                    _statusEffects.RemoveAt(i);
            }
        }

        private void TickDamageOverTime()
        {
            if (_activeDots.Count == 0)
                return;

            double now = NowServerTime();
            for (int i = _activeDots.Count - 1; i >= 0; i--)
            {
                var dot = _activeDots[i];
                if (now >= dot.endTime)
                {
                    _activeDots.RemoveAt(i);
                    continue;
                }

                if (now < dot.nextTickTime)
                    continue;

                dot.nextTickTime = now + Math.Max(0.05f, dot.tickInterval);
                _activeDots[i] = dot;

                var defenderInit = GetComponentInParent<EnemyInit>();
                DamageResult baseResult;
                try
                {
                    baseResult = CombatMath.ComputeDamage(dot.attackerSnapshot, defenderInit != null ? defenderInit.Snapshot : default, dot.ability);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[Health] DOT ComputeDamage failed: {ex}");
                    baseResult = new DamageResult { finalDamage = 1f, isCrit = false };
                }

                float damage = Mathf.Max(0.01f, baseResult.finalDamage * Mathf.Max(0.1f, dot.tickMultiplier));
                ApplyDamageDetailed(damage, baseResult.isCrit, transform.position, dot.attackerClientId);

                var enemyAgent = GetComponentInParent<Riviana.Client.AI.EnemyAgent>();
                if (enemyAgent != null && dot.attacker != null)
                    enemyAgent.OnDamagedBy(dot.attacker.transform);
            }
        }

        public bool TryGetStatusEffect(string id, out StatusEffectState state)
        {
            state = default;
            if (string.IsNullOrWhiteSpace(id) || _statusEffects == null)
                return false;

            for (int i = 0; i < _statusEffects.Count; i++)
            {
                if (_statusEffects[i].id.Equals(id))
                {
                    state = _statusEffects[i];
                    return true;
                }
            }

            return false;
        }

        public void ServerApplyStatusEffect(string id, float durationSeconds)
        {
            if (!IsServer || string.IsNullOrWhiteSpace(id))
                return;

            double endTime = NowServerTime() + Math.Max(0.05f, durationSeconds);
            var newState = new StatusEffectState
            {
                id = id,
                endTime = endTime,
                duration = Mathf.Max(0.05f, durationSeconds)
            };

            for (int i = 0; i < _statusEffects.Count; i++)
            {
                if (_statusEffects[i].id.Equals(id))
                {
                    _statusEffects[i] = newState;
                    return;
                }
            }

            _statusEffects.Add(newState);
        }

        public void ServerRemoveStatusEffect(string id)
        {
            if (!IsServer || string.IsNullOrWhiteSpace(id) || _statusEffects == null)
                return;

            for (int i = _statusEffects.Count - 1; i >= 0; i--)
            {
                if (_statusEffects[i].id.Equals(id))
                    _statusEffects.RemoveAt(i);
            }

            for (int i = _activeDots.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_activeDots[i].id, id, StringComparison.Ordinal))
                    _activeDots.RemoveAt(i);
            }
        }

        public void ServerApplyDamageOverTime(
            string id,
            CombatSnapshot attackerSnapshot,
            AbilityConfig ability,
            float durationSeconds,
            float tickIntervalSeconds,
            float tickMultiplier,
            ulong attackerClientId,
            Component attacker = null)
        {
            if (!IsServer || string.IsNullOrWhiteSpace(id) || ability == null)
                return;

            double now = NowServerTime();
            double endTime = now + Math.Max(0.05f, durationSeconds);
            float interval = Mathf.Max(0.05f, tickIntervalSeconds);

            for (int i = 0; i < _activeDots.Count; i++)
            {
                if (string.Equals(_activeDots[i].id, id, StringComparison.Ordinal))
                {
                    var dot = _activeDots[i];
                    dot.endTime = endTime;
                    dot.tickInterval = interval;
                    dot.tickMultiplier = tickMultiplier;
                    dot.ability = ability;
                    dot.attackerSnapshot = attackerSnapshot;
                    dot.attackerClientId = attackerClientId;
                    dot.attacker = attacker;
                    if (dot.nextTickTime < now)
                        dot.nextTickTime = now + interval;
                    _activeDots[i] = dot;
                    return;
                }
            }

            _activeDots.Add(new ActiveDot
            {
                id = id,
                endTime = endTime,
                nextTickTime = now + interval,
                tickInterval = interval,
                tickMultiplier = tickMultiplier,
                ability = ability,
                attackerSnapshot = attackerSnapshot,
                attackerClientId = attackerClientId,
                attacker = attacker
            });
        }

        private double NowServerTime()
        {
            return NetworkManager.Singleton != null
                ? NetworkManager.Singleton.ServerTime.Time
                : Time.unscaledTimeAsDouble;
        }

        // ---- attacker-only FX ----
        [ClientRpc] private void DamageFeedbackForClientRpc(float amount, bool isCrit, Vector3 hitPos, ClientRpcParams p = default) => OnDamaged?.Invoke(amount, isCrit, hitPos);
        [ClientRpc] private void FinalBlowFeedbackForClientRpc(float amount, bool isCrit, Vector3 hitPos, ClientRpcParams p = default) => OnDamaged?.Invoke(amount, isCrit, hitPos);
        [ClientRpc] private void DamageFeedbackForOwnerClientRpc(float amount, bool isCrit, Vector3 hitPos, ClientRpcParams p = default) => OnDamagedSelf?.Invoke(amount, isCrit, hitPos);
        [ClientRpc] private void HealFeedbackForOwnerClientRpc(int amount, Vector3 pos, ClientRpcParams p = default) => OnHealedSelf?.Invoke(amount, pos);
    }
}

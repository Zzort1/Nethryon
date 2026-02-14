using UnityEngine;
using Riviana.Domain;
using Riviana.Systems;
using Unity.Netcode;
using System.Collections;

namespace Riviana.Client
{
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(PlayerInit), typeof(Health))]
    public sealed class PlayerExperience : NetworkBehaviour
    {
        [Header("Runtime")]
        [SerializeField] private int _level = 1;
        [SerializeField] private int _xp = 0;
        [SerializeField] private int _xpToNext = 110;

        public int Level => _level;
        public int Xp => _xp;
        public int XpToNext => _xpToNext;

        public event System.Action<int, int, int> OnProgressChanged; // (level, xp, xpToNext)

        public float Progress01 => _xpToNext > 0 ? (float)_xp / _xpToNext : 1f;

        private PlayerInit _init;
        private Health _hp;
        private PlayerPersistence _pp;
        private PlayerProgressServer _serverPersist;

        private readonly NetworkVariable<int> _netLevel = new(
            1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _netXp = new(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _netXpToNext = new(
            110, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        void Awake()
        {
            _init = GetComponent<PlayerInit>();
            _hp = GetComponent<Health>();
            _pp = GetComponentInParent<PlayerPersistence>();
            _serverPersist = GetComponentInParent<PlayerProgressServer>();
            if (_serverPersist == null) _serverPersist = gameObject.AddComponent<PlayerProgressServer>();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            _netLevel.OnValueChanged += OnNetProgressChanged;
            _netXp.OnValueChanged += OnNetProgressChanged;
            _netXpToNext.OnValueChanged += OnNetProgressChanged;

            if (!IsServer)
                ApplyNetProgress(_netLevel.Value, _netXp.Value, _netXpToNext.Value);
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            _netLevel.OnValueChanged -= OnNetProgressChanged;
            _netXp.OnValueChanged -= OnNetProgressChanged;
            _netXpToNext.OnValueChanged -= OnNetProgressChanged;
        }

        private void OnNetProgressChanged(int previous, int next)
        {
            if (IsServer) return;
            ApplyNetProgress(_netLevel.Value, _netXp.Value, _netXpToNext.Value);
        }

        IEnumerator Start()
        {
            if (!IsOwner || IsServer)
                yield break;

            while (_pp == null || !_pp.HasLoadedPose || string.IsNullOrEmpty(_pp.CharacterId))
                yield return null;

            yield return LoadFromApiAndApply(_pp.CharacterId);

            if (IsServer) _serverPersist.Prime(_pp.CharacterId, this);

            RaiseProgressChanged();
        }

        // === Server-authoritative setters ===

        // 3-arg form used by PlayerProgressServer after POST/GET
        // === Server-authoritative setter (single source of truth) ===
        public void SetProgressFromServer(int level, int xp, int xpToNext)
            => ApplyServerProgress(level, xp, xpToNext);


        private IEnumerator LoadFromApiAndApply(string characterId)
        {
            if (ServerApi.I == null)
            {
                Debug.LogError("[XP] ServerApi missing; cannot load progress.");
                yield break;
            }

            ServerApi.ProgressView view = null; string err = null; bool done = false;
            yield return ServerApi.I.GetProgressView(characterId,
                v => { view = v; done = true; },
                e => { err = e; done = true; });

            if (!done || view == null)
            {
                Debug.LogError("[XP] Load progress-view failed: " + err);
                yield break;
            }

            ApplyServerProgress(view.level, view.xp, view.xpToNext);
        }

        private void ApplyServerProgress(int level, int xp, int xpToNext)
        {
            level = Mathf.Max(1, level);
            xp = Mathf.Max(0, xp);
            xpToNext = Mathf.Max(1, xpToNext); // must come from server DB

            // If level changed vs our current snapshot, apply the level-ups to stats
            var snap = _init.Snapshot;
            int delta = level - snap.level;
            if (delta > 0)
            {
                Leveling.ApplyLevelUps(ref snap, delta);
                snap.level = level;
                _init.OverrideSnapshot(snap, true);
            }

            _level = level;
            _xp = xp;
            _xpToNext = xpToNext;

            if (IsServer)
            {
                _netLevel.Value = level;
                _netXp.Value = xp;
                _netXpToNext.Value = xpToNext;
            }

            RaiseProgressChanged();

            // NEW: pull fresh snapshot for this level
            var pp = GetComponentInParent<PlayerPersistence>();
            var init = GetComponent<PlayerInit>();
            if (IsOwner && IsClient && !IsServer && ServerApi.I != null && pp != null && !string.IsNullOrEmpty(pp.CharacterId) && init != null)
                StartCoroutine(RefreshSnapshot(pp.CharacterId, init));
        }

        private void ApplyNetProgress(int level, int xp, int xpToNext)
        {
            _level = Mathf.Max(1, level);
            _xp = Mathf.Max(0, xp);
            _xpToNext = Mathf.Max(1, xpToNext);
            RaiseProgressChanged();
        }

        private IEnumerator RefreshSnapshot(string characterId, PlayerInit init)
        {
            ServerApi.CharacterSnapshotDto dto = null;
            string err = null;

            // If this code is executing on the server, use service auth.
            // If it's executing on a client (owner), use player auth.
            var apiClient = IsServer ? ServerApi.I.Server : ServerApi.I.Player;

            yield return apiClient.GetSnapshot(
                characterId,
                ok: s => { dto = s; },
                fail: e => { err = e; });

            if (dto != null && init != null)
            {
                var s = ServerApi.ToDomain(dto);
                init.OverrideSnapshot(s, false);
                RaiseProgressChanged();
            }
            else
            {
                Debug.LogWarning("[XP] RefreshSnapshot failed: " + err);
            }
        }


        private void ApplyLevelAndXp(int targetLevel, int targetXp)
        {
            // Apply level deltas to snapshot so MaxHP etc. are correct
            var snap = _init.Snapshot;          // built earlier from your base template
            int delta = targetLevel - snap.level;
            if (delta > 0) Leveling.ApplyLevelUps(ref snap, delta);
            snap.level = targetLevel;

            _init.OverrideSnapshot(snap, true);

            _level = targetLevel;
            _xp = targetXp;
        }

        // 🔒 Dev-only local XP (keep disabled in builds)
#if UNITY_EDITOR
        public void AddXp(int amount)
        {
            // For editor testing only; real flow is server award → SetProgressFromServer(...)
            if (amount <= 0) return;
            Debug.LogWarning("[XP] Editor-only AddXp called; use server award in production.");
            _xp += amount;
            RaiseProgressChanged();
        }
#endif

        public void RequestAwardXpFromClient(int amount)
        {
            if (!IsServer && _serverPersist != null)
                _serverPersist.AwardXpServerRpc(amount);
        }

        private void RaiseProgressChanged() => OnProgressChanged?.Invoke(_level, _xp, _xpToNext);
    }
}

using Unity.Netcode;
using UnityEngine;

namespace Riviana.Client
{
    [RequireComponent(typeof(Health))]
    public sealed class PlayerDeathHandler : NetworkBehaviour
    {
        [Header("Spirit World (Placeholder)")]
        [SerializeField] private Transform spiritSpawn;
        [SerializeField] private bool teleportToSpiritSpawn = true;
        [SerializeField] private string spiritLayerName = "Spirit";

        private readonly NetworkVariable<bool> _isDeadNet = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private Health _health;
        private PlayerMovementServer _movementServer;
        private PlayerMovement _movementLegacy;
        private PlayerMovementClient _movementClient;
        private PlayerAbilityNet _abilityNet;
        private AbilityLoadout _abilityLoadout;

        public bool IsDead => _isDeadNet.Value;

        void Awake()
        {
            _health = GetComponent<Health>();
            _movementServer = GetComponent<PlayerMovementServer>();
            _movementLegacy = GetComponent<PlayerMovement>();
            _movementClient = GetComponent<PlayerMovementClient>();
            _abilityNet = GetComponent<PlayerAbilityNet>();
            _abilityLoadout = GetComponentInChildren<AbilityLoadout>(true);
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (IsServer && _health != null)
                _health.OnDeath += HandleDeath;

            if (IsClient)
                _isDeadNet.OnValueChanged += OnDeadStateChanged;

            if (IsServer && _health != null && _health.IsDead)
                HandleDeath();
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();

            if (IsServer && _health != null)
                _health.OnDeath -= HandleDeath;

            if (IsClient)
                _isDeadNet.OnValueChanged -= OnDeadStateChanged;
        }

        private void HandleDeath()
        {
            if (!IsServer)
                return;

            if (_isDeadNet.Value)
                return;

            _isDeadNet.Value = true;

            ApplyServerDeathState();

            if (IsClient)
                ApplyClientDeathState();
        }

        private void OnDeadStateChanged(bool previous, bool next)
        {
            if (next)
                ApplyClientDeathState();
        }

        private void ApplyServerDeathState()
        {
            DisableMovement();
            DisableCombat();
            EnterSpiritWorldPlaceholder();
        }

        private void ApplyClientDeathState()
        {
            DisableMovement();
            DisableCombat();
        }

        private void DisableMovement()
        {
            if (_movementServer != null)
                _movementServer.enabled = false;

            if (_movementLegacy != null)
                _movementLegacy.enabled = false;

            if (_movementClient != null)
                _movementClient.enabled = false;
        }

        private void DisableCombat()
        {
            if (_abilityNet != null)
                _abilityNet.enabled = false;

            if (_abilityLoadout != null)
                _abilityLoadout.enabled = false;
        }

        private void EnterSpiritWorldPlaceholder()
        {
            if (!teleportToSpiritSpawn)
                return;

            if (spiritSpawn != null)
            {
                transform.position = spiritSpawn.position;
                transform.rotation = spiritSpawn.rotation;
            }

            if (!string.IsNullOrWhiteSpace(spiritLayerName))
            {
                int layer = LayerMask.NameToLayer(spiritLayerName);
                if (layer >= 0)
                    gameObject.layer = layer;
                else
                    Debug.LogWarning($"[PlayerDeathHandler] Spirit layer '{spiritLayerName}' not found.", this);
            }
        }
    }
}

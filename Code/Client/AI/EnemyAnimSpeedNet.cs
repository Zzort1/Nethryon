using UnityEngine;
using UnityEngine.AI;
using Unity.Netcode;

namespace Riviana.Client.AI
{
    [RequireComponent(typeof(NetworkObject))]
    public sealed class EnemyAnimSpeedNet : NetworkBehaviour
    {
        [Header("Refs")]
        [SerializeField] private Animator animator;
        [SerializeField] private NavMeshAgent agent; // server only; clients have it disabled

        [Header("Animator")]
        [SerializeField] private string speedParam = "Speed";
        [Tooltip("If true, send 0..1 normalized speed instead of m/s.")]
        [SerializeField] private bool normalize = false;
        [Tooltip("Max speed used when normalize = true (eg returnSpeed or chaseSpeed).")]
        [SerializeField] private float normalizeMax = 6.5f;

        [Header("Networking")]
        [Tooltip("How often (seconds) the server sends speed updates.")]
        [SerializeField] private float sendInterval = 0.1f;

        [Header("Smoothing")]
        [SerializeField] private float clientSmoothSharpness = 20f;

        private int _speedHash;
        private float _nextSendAt;
        private float _smoothed;

        private readonly NetworkVariable<float> _netSpeed =
            new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private void Awake()
        {
            if (!animator) animator = GetComponentInChildren<Animator>();
            if (!agent) agent = GetComponent<NavMeshAgent>();
            _speedHash = Animator.StringToHash(speedParam);
        }

        private void Update()
        {
            if (IsServer)
            {
                // Server: compute actual speed (m/s)
                float s = 0f;
                if (agent && agent.enabled && agent.isOnNavMesh)
                    s = agent.velocity.magnitude;

                if (normalize)
                    s = (normalizeMax > 0.001f) ? Mathf.Clamp01(s / normalizeMax) : 0f;

                // Throttle network writes
                if (Time.time >= _nextSendAt)
                {
                    _netSpeed.Value = s;
                    _nextSendAt = Time.time + Mathf.Max(0.02f, sendInterval);
                }
            }

            // Everyone: drive Animator from replicated value (smooth it a bit)
            if (animator)
            {
                float target = _netSpeed.Value;
                float t = 1f - Mathf.Exp(-clientSmoothSharpness * Time.deltaTime);
                _smoothed = Mathf.Lerp(_smoothed, target, t);
                animator.SetFloat(_speedHash, _smoothed);
            }
        }
    }
}

using UnityEngine;

namespace Riviana.Client
{
    public sealed class PlayerMarker : MonoBehaviour
    {
        [Tooltip("For future: team/faction id. Enemies can ignore same-team, etc.")]
        public int teamId = 0;

        [SerializeField] private Health _health;

        public bool IsAlive => _health && !_health.IsDead;

        void Awake()
        {
            if (!_health)
                _health = GetComponentInParent<Health>();
        }
    }
}

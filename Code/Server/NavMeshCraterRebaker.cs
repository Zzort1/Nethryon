using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using Unity.AI.Navigation;
using Unity.Netcode;

namespace Riviana.Client.AI
{
    /// <summary>
    /// Server-side helper:
    /// - When a crater is created, spawn a temporary NavMeshObstacle so AI
    ///   immediately avoids the area.
    /// - After a delay, rebake one or more NavMeshSurface(s), but only if we
    ///   haven't baked too recently and aren't already baking.
    /// </summary>
    public sealed class ServerNavMeshCraterManager : MonoBehaviour
    {
        public static ServerNavMeshCraterManager Instance { get; private set; }

        [Header("NavMesh")]
        [Tooltip("NavMesh surfaces that should be rebuilt when terrain changes.")]
        [SerializeField] private NavMeshSurface[] navSurfaces;

        [Tooltip("Minimum time between full NavMesh rebuilds (seconds).")]
        [SerializeField] private float minSecondsBetweenBakes = 10f;

        [Header("Temporary Obstacle")]
        [Tooltip("Prefab with NavMeshObstacle (carving = true). Optional.")]
        [SerializeField] private GameObject navObstaclePrefab;

        [Tooltip("How long the temporary obstacle lives (seconds).")]
        [SerializeField] private float obstacleLifetime = 10f;

        private bool _isBaking;
        private float _lastBakeTime;

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        /// <summary>
        /// Called by server when a crater is created.
        /// </summary>
        public void OnCraterCreated(Vector3 worldPos, float craterRadius)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer)
                return; // only the server drives navmesh logic

            // 1) Spawn a temporary NavMeshObstacle so AI instantly avoids the area.
            if (navObstaclePrefab != null)
            {
                var obstacleGO = Instantiate(navObstaclePrefab, worldPos, Quaternion.identity);
                var obstacle = obstacleGO.GetComponent<NavMeshObstacle>();

                if (obstacle != null)
                {
                    obstacle.carving = true;
                    obstacle.carveOnlyStationary = false;

                    // Match obstacle size to crater radius
                    if (obstacle.shape == NavMeshObstacleShape.Capsule)
                    {
                        obstacle.radius = craterRadius;
                    }
                    else if (obstacle.shape == NavMeshObstacleShape.Box)
                    {
                        obstacle.size = new Vector3(craterRadius * 2f, obstacle.size.y, craterRadius * 2f);
                    }
                }

                // Obstacle automatically removed after lifetime
                Destroy(obstacleGO, obstacleLifetime);
            }

            // 2) Schedule a rebake after the obstacle has done its job.
            StartCoroutine(CoRebakeAfterDelay(obstacleLifetime));
        }

        private IEnumerator CoRebakeAfterDelay(float delay)
        {
            yield return new WaitForSeconds(delay);

            if (!CanBakeNow())
                yield break;

            _isBaking = true;
            _lastBakeTime = Time.time;

            // Rebuild all configured surfaces. This is synchronous and can hitch,
            // but you said you're ok to pay that cost.
            foreach (var surface in navSurfaces)
            {
                if (!surface) continue;

                surface.BuildNavMesh();        // one big shot per surface
                // If this stutters too much, add:  yield return null;  between surfaces.
            }

            _isBaking = false;
        }

        private bool CanBakeNow()
        {
            if (_isBaking) return false;
            if (Time.time - _lastBakeTime < minSecondsBetweenBakes) return false;
            return true;
        }
    }
}

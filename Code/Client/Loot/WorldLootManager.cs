using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Riviana.Client.Loot
{
    /// <summary>
    /// Owner-only ground loot visualization + pickup.
    ///
    /// This polls the backend for drops near the local player and spawns a single
    /// generic prefab per drop. Clicking the prefab loots the drop into BAG_MAIN.
    ///
    /// Prefab expectation (you create this in Unity):
    /// - Resources path: "Prefabs/UI/GroundLootDrop" (change in inspector if you want)
    /// - Has a Collider (for OnMouseDown) and a WorldLootDropClient component.
    /// - Optionally has a TextMeshPro label assigned in WorldLootDropClient.
    /// </summary>
    public sealed class WorldLootManager : MonoBehaviour
    {
        [Header("Polling")]
        [SerializeField] private float pollIntervalSeconds = 0.5f;
        [SerializeField] private float radius = 30f;

        [Header("Prefab")]
        [Tooltip("Resources.Load path for the ground loot prefab.")]
        [SerializeField] private string lootDropPrefabResourcesPath = "Prefabs/UI/GroundLootDrop";

        private readonly Dictionary<string, WorldLootDropClient> _spawned = new();

        private string _characterId;
        private bool _running;

        private void OnEnable()
        {
            // Try to auto-bind once PlayerPersistence has a character.
            StartCoroutine(AutoBindLocalCharacter());
        }

        private void OnDisable()
        {
            StopAllCoroutines();
            ResetSessionState();
            ClearSpawnedDrops();
        }

        private IEnumerator AutoBindLocalCharacter()
        {
            // PlayerPersistence is in Riviana.Client namespace.
            var deadline = Time.time + 10f;
            while (Time.time < deadline)
            {
                var pp = FindAnyObjectByType<Riviana.Client.PlayerPersistence>();
                if (pp != null && !string.IsNullOrWhiteSpace(pp.CharacterId))
                {
                    _characterId = pp.CharacterId;
                    break;
                }
                yield return null;
            }

            if (string.IsNullOrWhiteSpace(_characterId))
            {
                Debug.LogWarning("[WorldLootManager] Could not bind local characterId; ground loot polling disabled.");
                yield break;
            }

            if (_running) yield break;
            _running = true;
            StartCoroutine(PollLoop());
        }

        private IEnumerator PollLoop()
        {
            while (enabled)
            {
                if (!HasValidSession())
                {
                    ResetSessionState();
                    ClearSpawnedDrops();
                    yield break;
                }

                yield return PollOnce();
                yield return new WaitForSeconds(pollIntervalSeconds);
            }
        }

        private IEnumerator PollOnce()
        {
            if (!HasValidSession())
                yield break;

            var api = ServerApi.I;
            if (api == null)
                yield break;

            // Local player position (if not found, skip)
            var pp = FindAnyObjectByType<Riviana.Client.PlayerPersistence>();
            if (pp == null)
                yield break;

            Vector3 pos = pp.transform.position;
            string worldId = SceneManager.GetActiveScene().name;

            bool done = false;
            ServerApi.WorldDropListDto result = null;
            string err = null;

            yield return api.Player.GetWorldDrops(
                worldId,
                _characterId,
                pos.x, pos.y, pos.z,
                radius,
                ok: r => { result = r; done = true; },
                fail: e => { err = e; done = true; }
            );

            if (!done) yield break;
            if (!string.IsNullOrEmpty(err))
            {
                Debug.LogWarning("[WorldLootManager] drop poll failed: " + err);
                yield break;
            }

            var drops = result?.drops ?? Array.Empty<ServerApi.WorldDropDto>();
            UpsertDrops(drops, _characterId, worldId, removeMissing: true);
        }


        public void UpsertDrops(ServerApi.WorldDropDto[] drops, string characterId, string worldId, bool removeMissing)
        {
            var sourceDrops = drops ?? Array.Empty<ServerApi.WorldDropDto>();

            var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in sourceDrops)
            {
                if (d == null || string.IsNullOrWhiteSpace(d.dropId)) continue;

                active.Add(d.dropId);
                if (_spawned.TryGetValue(d.dropId, out var existing) && existing != null)
                {
                    existing.Bind(d, characterId, worldId);
                    continue;
                }

                SpawnDrop(d, characterId, worldId);
            }

            if (!removeMissing) return;

            var toRemove = new List<string>();
            foreach (var kv in _spawned)
            {
                if (!active.Contains(kv.Key))
                {
                    if (kv.Value != null) Destroy(kv.Value.gameObject);
                    toRemove.Add(kv.Key);
                }
            }

            foreach (var id in toRemove) _spawned.Remove(id);
        }

        private bool HasValidSession()
        {
            return !string.IsNullOrWhiteSpace(_characterId)
                   && !string.IsNullOrWhiteSpace(GameSession.AccessToken);
        }

        private void ResetSessionState()
        {
            _running = false;
            _characterId = null;
        }

        private void ClearSpawnedDrops()
        {
            foreach (var drop in _spawned.Values)
            {
                if (drop != null) Destroy(drop.gameObject);
            }
            _spawned.Clear();
        }


        private static Quaternion ResolveDropRotation(ServerApi.WorldDropDto drop)
        {
            if (drop == null) return Quaternion.identity;

            var q = new Quaternion(drop.rotX, drop.rotY, drop.rotZ, drop.rotW);
            return q == Quaternion.identity && Mathf.Approximately(drop.rotW, 0f)
                ? Quaternion.identity
                : q.normalized;
        }

        private void SpawnDrop(ServerApi.WorldDropDto drop, string characterId, string worldId)
        {
            var prefab = Resources.Load<GameObject>(lootDropPrefabResourcesPath);
            if (prefab == null)
            {
                Debug.LogError($"[WorldLootManager] Missing prefab at Resources/{lootDropPrefabResourcesPath}. Create it and add a Collider + WorldLootDropClient.");
                return;
            }

            var go = Instantiate(prefab);
            go.transform.SetPositionAndRotation(
                new Vector3(drop.x, drop.y, drop.z),
                ResolveDropRotation(drop)
            );

            var client = go.GetComponent<WorldLootDropClient>();
            if (client == null)
                client = go.AddComponent<WorldLootDropClient>();

            client.Bind(drop, characterId, worldId);
            _spawned[drop.dropId] = client;
        }
    }
}

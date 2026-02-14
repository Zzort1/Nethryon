using System.Collections;
using Riviana.Client.Players;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Riviana.Client.Loot
{
    public sealed class WorldLootDropClient : MonoBehaviour
    {
        [Header("Optional label")]
        [SerializeField] private TextMeshProUGUI label;

        [Header("Click")]
        [SerializeField] private Camera cam;
        [SerializeField] private LayerMask clickableMask = ~0; // set to Loot layer if you have one

        [Header("Model (optional)")]
        [SerializeField] private Transform modelRoot;          // where to place the instantiated model
        [SerializeField] private GameObject fallbackSphere;    // assign your sphere object in prefab
        private GameObject _spawnedModel;
        private Rigidbody _modelRb;
        private string _currentVisualPrefabPath;

        [Header("World sync")]
        [SerializeField] private float syncIntervalSeconds = 0.75f;
        [SerializeField] private float minPositionDelta = 0.08f;
        [SerializeField] private float minRotationDeltaDegrees = 2f;
        [SerializeField] private float settledLinearSpeed = 0.08f;
        [SerializeField] private float settledAngularSpeed = 5f;

        [Header("Optional icon")]
        [SerializeField] private Image iconImage;

        private Collider _col;

        private string _dropId;
        private string _characterId;
        private string _worldId;
        private bool _looting;
        private bool _syncLoopStarted;

        private Vector3 _lastSyncedPos;
        private Quaternion _lastSyncedRot = Quaternion.identity;

        private void Awake()
        {
            _col = GetComponent<Collider>();
            if (cam == null) cam = Camera.main;

            // Prevent UI label from blocking clicks
            if (label != null) label.raycastTarget = false;

            if (iconImage != null) iconImage.raycastTarget = false;
        }

        public void Bind(ServerApi.WorldDropDto drop, string characterId, string worldId)
        {
            _dropId = drop?.dropId;
            _characterId = characterId;
            _worldId = worldId;

            if (label != null)
                label.text = BuildLabel(drop);

            ApplyVisuals(drop);

            if (iconImage != null)
            {
                var it = (drop?.items != null && drop.items.Length > 0) ? drop.items[0] : null;
                SetIcon(it?.iconAddress);
            }

            if (!_syncLoopStarted && !string.IsNullOrWhiteSpace(_dropId))
            {
                _syncLoopStarted = true;
                StartCoroutine(SyncTransformLoop());
            }
        }

        private void SetIcon(string iconAddress)
        {
            if (iconImage == null) return;

            if (string.IsNullOrWhiteSpace(iconAddress))
            {
                iconImage.enabled = false;
                return;
            }

            var sprite = Resources.Load<Sprite>(iconAddress);
            if (sprite == null)
            {
                Debug.LogWarning($"[WorldLootDropClient] Icon not found in Resources: '{iconAddress}'");
                iconImage.enabled = false;
                return;
            }

            iconImage.sprite = sprite;
            iconImage.enabled = true;
            iconImage.preserveAspect = true;
        }

        private void ApplyVisuals(ServerApi.WorldDropDto drop)
        {
            var it = (drop?.items != null && drop.items.Length > 0) ? drop.items[0] : null;
            string prefabPath = it?.prefabAddress;

            if (string.Equals(_currentVisualPrefabPath, prefabPath) && _spawnedModel != null)
                return;

            if (_spawnedModel != null) Destroy(_spawnedModel);
            _spawnedModel = null;
            _modelRb = null;
            _currentVisualPrefabPath = prefabPath;

            if (fallbackSphere != null) fallbackSphere.SetActive(true);

            if (string.IsNullOrWhiteSpace(prefabPath))
                return;

            var loaded = Resources.Load<GameObject>(prefabPath);
            if (loaded == null)
            {
                Debug.LogWarning($"[WorldLootDropClient] Prefab not found in Resources: '{prefabPath}'");
                return;
            }

            if (modelRoot == null) modelRoot = transform;

            _spawnedModel = Instantiate(loaded, modelRoot);
            _spawnedModel.transform.localPosition = Vector3.zero;
            _spawnedModel.transform.localRotation = Quaternion.identity;
            _spawnedModel.transform.localScale = Vector3.one;
            _spawnedModel.SetActive(true);
            ConfigureSpawnedModelPhysics();

            ConfigureSpawnedModelPhysics();

            ConfigureSpawnedModelPhysics();

            if (fallbackSphere != null) fallbackSphere.SetActive(false);
        }

        private void ConfigureSpawnedModelPhysics()
        {
            if (_spawnedModel == null) return;

            var colliders = _spawnedModel.GetComponentsInChildren<Collider>(includeInactive: true);
            if (colliders.Length == 0)
            {
                var mf = _spawnedModel.GetComponentInChildren<MeshFilter>(includeInactive: true);
                if (mf != null && mf.sharedMesh != null)
                {
                    var mc = _spawnedModel.AddComponent<MeshCollider>();
                    mc.sharedMesh = mf.sharedMesh;
                    mc.convex = true;
                    colliders = new Collider[] { mc };
                }
                else
                {
                    colliders = new Collider[] { _spawnedModel.AddComponent<BoxCollider>() };
                }
            }

            foreach (var col in colliders)
            {
                if (col is MeshCollider meshCol)
                {
                    meshCol.convex = true;
                }
            }

            _modelRb = _spawnedModel.GetComponent<Rigidbody>();
            if (_modelRb == null) _modelRb = _spawnedModel.AddComponent<Rigidbody>();
            _modelRb.useGravity = true;
            _modelRb.isKinematic = false;

            _lastSyncedPos = _spawnedModel.transform.position;
            _lastSyncedRot = _spawnedModel.transform.rotation;
        }

        private IEnumerator SyncTransformLoop()
        {
            var wait = new WaitForSeconds(syncIntervalSeconds);

            while (enabled)
            {
                if (!_looting && !string.IsNullOrWhiteSpace(_dropId) && !string.IsNullOrWhiteSpace(_characterId))
                {
                    yield return TrySyncTransform();
                }

                yield return wait;
            }
        }

        private IEnumerator TrySyncTransform()
        {
            if (_spawnedModel == null)
                yield break;

            var currentPos = _spawnedModel.transform.position;
            var currentRot = _spawnedModel.transform.rotation;

            bool moved = Vector3.Distance(currentPos, _lastSyncedPos) >= minPositionDelta;
            bool rotated = Quaternion.Angle(currentRot, _lastSyncedRot) >= minRotationDeltaDegrees;

            if (!moved && !rotated)
                yield break;

            bool atRest = _modelRb != null
                && _modelRb.linearVelocity.magnitude <= settledLinearSpeed
                && _modelRb.angularVelocity.magnitude <= settledAngularSpeed;

            var req = new ServerApi.UpdateWorldDropTransformRequestDto
            {
                characterId = _characterId,
                worldId = _worldId,
                x = currentPos.x,
                y = currentPos.y,
                z = currentPos.z,
                rotX = currentRot.x,
                rotY = currentRot.y,
                rotZ = currentRot.z,
                rotW = currentRot.w,
                atRest = atRest
            };

            bool done = false;
            string err = null;

            var api = ServerApi.I;
            if (api == null)
                yield break;

            yield return api.Player.UpdateWorldDropTransform(
                _dropId,
                req,
                ok: () => done = true,
                fail: e =>
                {
                    err = e;
                    done = true;
                }
            );

            if (!done || !string.IsNullOrEmpty(err))
                yield break;

            _lastSyncedPos = currentPos;
            _lastSyncedRot = currentRot;
        }

        private void Update()
        {
            if (_looting) return;
            if (string.IsNullOrWhiteSpace(_dropId) || string.IsNullOrWhiteSpace(_characterId)) return;
            if (_col == null || cam == null) return;

            var mouse = Mouse.current;
            if (mouse == null) return;

            if (!mouse.leftButton.wasPressedThisFrame) return;

            var ray = cam.ScreenPointToRay(mouse.position.ReadValue());
            if (Physics.Raycast(ray, out var hit, 500f, clickableMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider == _col)
                {
                    Debug.Log("[WorldLootDropClient] Clicked drop " + _dropId);
                    StartCoroutine(LootNow());
                }
            }
        }

        private string BuildLabel(ServerApi.WorldDropDto drop)
        {
            var items = drop?.items;
            if (items == null || items.Length == 0) return "(empty)";

            var top = items[0];
            int stacks = items.Length;

            string topName = string.IsNullOrWhiteSpace(top?.name) ? $"Item {top?.itemId}" : top.name;
            string qty = top != null && top.quantity > 1 ? $" x{top.quantity}" : string.Empty;

            if (stacks <= 1) return topName + qty;
            return $"{topName}{qty} (+{stacks - 1})";
        }

        private IEnumerator LootNow()
        {
            _looting = true;

            var api = ServerApi.I;
            if (api == null)
            {
                _looting = false;
                yield break;
            }

            var req = new ServerApi.LootWorldDropRequestDto { characterId = _characterId };

            bool done = false;
            string err = null;

            yield return api.Player.LootWorldDrop(
                _dropId,
                req,
                ok: () => { done = true; },
                fail: e => { err = e; done = true; }
            );

            if (!string.IsNullOrEmpty(err))
            {
                Debug.LogWarning("[WorldLootDropClient] loot failed: " + err);
                _looting = false;
                yield break;
            }

            InventoryEvents.RaiseInventoryChanged(
                _characterId,
                "world_drop_looted"
            );

            Destroy(gameObject);
        }
    }
}

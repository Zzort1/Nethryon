using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Riviana.Client
{
    public sealed class CorpseMarker : NetworkBehaviour
    {
        public NetworkVariable<ulong> SourcePlayerNetId = new(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<float> DeathPoseNormalized = new(
            1f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        [Header("Build / Pose")]
        [SerializeField] private Transform visualParent;
        [SerializeField] private string deathClipNameContains = "Death";
        [SerializeField] private string deathTriggerName = "Death";
        [SerializeField] private float retrySeconds = 0.25f;
        [SerializeField] private bool debugLogs = true;

        [Header("Click Collider")]
        [SerializeField] private bool addConvexClickMeshCollider = true;
        [SerializeField] private bool clickColliderUsesCorpseLayer = true;

        private GameObject _visualInstance;
        private Coroutine _buildLoop;

        public void InitServer(ulong sourcePlayerNetId, float deathPoseNormalized = 1f)
        {
            if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsServer)
                return;

            SourcePlayerNetId.Value = sourcePlayerNetId;
            DeathPoseNormalized.Value = Mathf.Clamp01(deathPoseNormalized);
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (!IsClient) return;

            if (!visualParent) visualParent = transform;

            SourcePlayerNetId.OnValueChanged += OnSourcePlayerNetIdChanged;

            if (_buildLoop != null) StopCoroutine(_buildLoop);
            _buildLoop = StartCoroutine(BuildLoop());
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();

            if (IsClient)
                SourcePlayerNetId.OnValueChanged -= OnSourcePlayerNetIdChanged;

            if (_buildLoop != null) { StopCoroutine(_buildLoop); _buildLoop = null; }

            if (_visualInstance) Destroy(_visualInstance);
        }

        private void OnSourcePlayerNetIdChanged(ulong prev, ulong next)
        {
            if (!IsClient) return;

            if (debugLogs)
                Debug.Log($"[CorpseMarker] SourcePlayerNetId changed {prev} -> {next}", this);

            if (_buildLoop != null) StopCoroutine(_buildLoop);
            _buildLoop = StartCoroutine(BuildLoop());
        }

        private IEnumerator BuildLoop()
        {
            while (true)
            {
                if (TryBuildVisual(out var built))
                {
                    if (_visualInstance) Destroy(_visualInstance);
                    _visualInstance = built;

                    if (debugLogs)
                        Debug.Log($"[CorpseMarker] Built corpse visual OK (src={SourcePlayerNetId.Value}).", this);

                    // IMPORTANT: pose after one frame so Animator/rig is initialised
                    StartCoroutine(PoseAndFinalizeNextFrame(_visualInstance));

                    yield break;
                }

                yield return new WaitForSeconds(Mathf.Max(0.05f, retrySeconds));
            }
        }

        private IEnumerator PoseAndFinalizeNextFrame(GameObject builtVisual)
        {
            // Wait one frame (Animator init)
            yield return null;

            if (!builtVisual) yield break;

            bool posed = CorpsePoseOnSpawn.PoseToDeathAndFreeze(
                builtVisual,
                deathClipNameContains: deathClipNameContains,
                deathTriggerName: deathTriggerName,
                poseNormalized: 0.98f,            // just before the end
                freeze: true,
                debugLogs: true
            );

            if (!posed && debugLogs)
                Debug.LogWarning("[CorpseMarker] Could not pose to death (corpse may appear standing).", this);

            // Bake click collider AFTER pose so mesh matches the death pose
            if (addConvexClickMeshCollider && builtVisual)
                AddClickableMeshCollider(builtVisual);

            // Finally disable scripts/physics etc AFTER pose
            if (builtVisual)
                DisableAllNonRenderComponents(builtVisual);
        }

        private bool TryBuildVisual(out GameObject builtVisual)
        {
            builtVisual = null;

            if (!IsClient) return false;

            ulong srcId = SourcePlayerNetId.Value;
            if (srcId == 0)
            {
                if (debugLogs) Debug.Log("[CorpseMarker] Waiting: SourcePlayerNetId is 0.", this);
                return false;
            }

            var nm = NetworkManager.Singleton;
            if (nm == null || nm.SpawnManager == null)
            {
                if (debugLogs) Debug.Log("[CorpseMarker] Waiting: NetworkManager/SpawnManager missing.", this);
                return false;
            }

            if (!nm.SpawnManager.SpawnedObjects.TryGetValue(srcId, out var playerNO) || playerNO == null)
            {
                if (debugLogs) Debug.Log($"[CorpseMarker] Waiting: Source player {srcId} not in SpawnedObjects yet.", this);
                return false;
            }

            var life = playerNO.GetComponent<PlayerLifeCycle>();
            if (life == null)
            {
                if (debugLogs) Debug.Log($"[CorpseMarker] Waiting: PlayerLifeCycle not found on source player {srcId}.", this);
                return false;
            }

            var srcVisual = life.GetCorpseVisualSource();
            if (srcVisual == null)
            {
                if (debugLogs) Debug.Log($"[CorpseMarker] Waiting: GetCorpseVisualSource() returned null for {srcId}.", this);
                return false;
            }

            builtVisual = life.CreateCorpseVisual(visualParent);
            if (builtVisual == null)
                return false;

            builtVisual.name = $"CorpseVisual_{srcId}";
            builtVisual.SetActive(true);

            // builtVisual.transform.localPosition = Vector3.zero;
            // builtVisual.transform.localRotation = Quaternion.identity;
            // builtVisual.transform.localScale = Vector3.one;

            return true;
        }

        private static void DisableAllNonRenderComponents(GameObject root)
        {
            foreach (var b in root.GetComponentsInChildren<Behaviour>(true))
            {
                // Leave Animator enabled so the corpse pose can evaluate properly
                if (b is Animator) continue;
                b.enabled = false;
            }

            foreach (var c in root.GetComponentsInChildren<Collider>(true))
            {
                if (c && c.gameObject && c.gameObject.name == "__CorpseClickCollider")
                    continue;

                if (c) c.enabled = false;
            }

            foreach (var rb in root.GetComponentsInChildren<Rigidbody>(true))
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.isKinematic = true;
                rb.useGravity = false;
                rb.detectCollisions = false;
            }
        }

        private void AddClickableMeshCollider(GameObject visualRoot)
        {
            int targetLayer = clickColliderUsesCorpseLayer ? gameObject.layer : visualRoot.layer;

            var skinned = visualRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (skinned && skinned.sharedMesh)
            {
                var baked = new Mesh();
                skinned.BakeMesh(baked);

                var clickGo = new GameObject("__CorpseClickCollider");
                clickGo.transform.SetParent(skinned.transform, false);
                clickGo.layer = targetLayer;

                var mc = clickGo.AddComponent<MeshCollider>();
                mc.sharedMesh = baked;
                mc.convex = true;
                mc.isTrigger = true;
                return;
            }

            var mf = visualRoot.GetComponentInChildren<MeshFilter>(true);
            if (mf && mf.sharedMesh)
            {
                var clickGo = new GameObject("__CorpseClickCollider");
                clickGo.transform.SetParent(mf.transform, false);
                clickGo.layer = targetLayer;

                var mc = clickGo.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                mc.convex = true;
                mc.isTrigger = true;
            }
        }
    }
}

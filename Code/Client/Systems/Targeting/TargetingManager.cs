using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using Unity.Netcode;
using Riviana.Client.Input;
using Riviana.Input;

namespace Riviana.Client.Targeting
{
    public sealed class TargetingManager : MonoBehaviour
    {
        [Header("Raycast")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private LayerMask targetMask = default;
        [SerializeField] private float maxDistance = 1000f;

        [Header("Tab Targeting")]
        [SerializeField] private float tabMaxDistanceCenter = 40f;
        [SerializeField] private float tabMaxDistanceEdge = 30f;
        [SerializeField, Range(0.05f, 0.49f)] private float tabScreenEdgeFraction = 0.25f;

        [Header("Occlusion")]
        [Tooltip("Layers that can block targeting (usually Everything / DefaultRaycastLayers). Must INCLUDE target layers too.")]
        [SerializeField] private LayerMask occlusionMask = ~0;

        [Header("Grounding")]
        [SerializeField] private LayerMask groundMask = default;

        [Header("Audio")]
        [SerializeField] private AudioClip targetSelectClip;
        [SerializeField] private AudioClip targetClearClip;
        [SerializeField] private float targetSelectVolume = 1f;
        [SerializeField] private float targetClearVolume = 1f;
        private AudioSource _audio;

        public static bool SuppressClearThisFrame { get; set; }

        private PlayerInputActions _inputs;
        private TargetableVisuals _hovered;
        private TargetableVisuals _selected;
        private Transform _localPlayer;
        private Riviana.Client.Health _selectedHealth;

        public event Action<GameObject> OnSelectionChanged;
        public GameObject SelectedTarget => _selected ? _selected.gameObject : null;
        public GameObject HoveredTarget => _hovered ? _hovered.gameObject : null;

        public void SelectTarget(GameObject target)
        {
            if (target == null)
            {
                ClearSelection();
                return;
            }

            var root = ResolveTargetRoot(target);
            if (root == null)
                return;

            var visuals = root.GetComponent<TargetableVisuals>() ?? root.AddComponent<TargetableVisuals>();
            Select(visuals);
        }

        private void Awake()
        {
            if (!targetCamera)
                targetCamera = Camera.main;

            if (targetMask.value == 0)
                targetMask = TargetingColorPalette.DefaultTargetMask;

            if (occlusionMask.value == 0 || occlusionMask.value == ~0)
                occlusionMask = Physics.DefaultRaycastLayers; // Everything except IgnoreRaycast

            if (groundMask.value == 0 || groundMask.value == ~0)
            {
                int terrainMask = LayerMask.GetMask("Terrain");
                if (terrainMask != 0)
                    groundMask = terrainMask;
            }
        }

        private void Update()
        {
            if (!targetCamera) return;

            if (_inputs == null)
                _inputs = InputService.I?.Actions;

            if (_inputs == null)
                return;

            bool isPointerOverUI = EventSystem.current != null && IsPointerOverUI();

            bool isOrbitingOrAiming = _inputs.Player.CameraOrbit.IsPressed() || _inputs.Player.CameraAim.IsPressed();
            if (!isOrbitingOrAiming && !isPointerOverUI)
                UpdateHover();
            else if (isPointerOverUI)
                ClearHover();

            if (_inputs.UI.Click.WasPressedThisFrame())
            {
                if (!isPointerOverUI && _hovered != null)
                    Select(_hovered);
            }

            if (_inputs.Player.ClearTarget.WasPressedThisFrame())
            {
                if (SuppressClearThisFrame)
                {
                    SuppressClearThisFrame = false;
                }
                else
                {
                    ClearSelectionWithAudio();
                }
            }

            if (_inputs.Player.Tab.WasPressedThisFrame())
                CycleTabTarget();

            if (_selected != null && !_selected.gameObject.activeInHierarchy)
                ClearSelection();
        }

        private static readonly List<RaycastResult> _uiHits = new List<RaycastResult>(16);

        private bool IsPointerOverUI()
        {
            if (EventSystem.current == null) return false;
            if (_inputs == null) return false;

            Vector2 pointerPos = _inputs.UI.Point.ReadValue<Vector2>();
            var ped = new PointerEventData(EventSystem.current) { position = pointerPos };

            _uiHits.Clear();
            EventSystem.current.RaycastAll(ped, _uiHits);
            return _uiHits.Count > 0;
        }

        private void UpdateHover()
        {
            if (!TryGetTargetUnderPointer(out var visuals))
            {
                ClearHover();
                return;
            }

            if (visuals != _hovered)
            {
                ClearHover();
                _hovered = visuals;
                ConfigureVisuals(_hovered);
                _hovered.SetHovered(true);
            }
        }


        private static bool IsInMask(int layer, LayerMask mask)
        {
            return (mask.value & (1 << layer)) != 0;
        }

        private bool TryGetTargetUnderPointer(out TargetableVisuals visuals)
        {
            visuals = null;

            Vector2 pointerPos = _inputs.UI.Point.ReadValue<Vector2>();
            Ray ray = targetCamera.ScreenPointToRay(pointerPos);

            // Raycast against OCCLUDERS (terrain/walls/rocks/targets). Closest hit wins.
            if (!Physics.Raycast(ray, out var hit, maxDistance, occlusionMask, QueryTriggerInteraction.Ignore))
                return false;

            // Resolve to unit root (your existing logic).
            GameObject root = ResolveTargetRoot(hit.collider);
            if (!root)
                return false;

            // Ensure what we hit is actually targetable (either the hit object layer or the resolved root layer).
            bool isTargetable =
                IsInMask(hit.collider.gameObject.layer, targetMask) ||
                IsInMask(root.layer, targetMask);

            if (!isTargetable)
                return false;

            visuals = root.GetComponent<TargetableVisuals>() ?? root.AddComponent<TargetableVisuals>();
            return true;
        }

        private void Select(TargetableVisuals visuals)
        {
            if (_selected == visuals) return;

            if (_selected != null)
                _selected.SetSelected(false);

            ClearSelectedHealthSubscription();

            _selected = visuals;
            ConfigureVisuals(_selected);
            _selected.SetSelected(true);
            BindSelectedHealth(_selected);
            OnSelectionChanged?.Invoke(_selected.gameObject);
            PlayTargetSelect();
        }

        private void ClearHover()
        {
            if (_hovered == null) return;
            _hovered.SetHovered(false);
            _hovered = null;
        }

        public void ClearSelection()
        {
            if (_selected == null) return;
            ClearSelectedHealthSubscription();
            _selected.SetSelected(false);
            _selected = null;
            OnSelectionChanged?.Invoke(null);
        }

        public void ClearSelectionWithAudio()
        {
            if (_selected == null) return;
            ClearSelection();
            PlayTargetClear();
        }

        internal void NotifyTargetDestroyed(TargetableVisuals visuals)
        {
            if (ReferenceEquals(_hovered, visuals))
                ClearHoverImmediate();

            if (ReferenceEquals(_selected, visuals))
                ForceClearSelection();
        }

        private void ClearHoverImmediate()
        {
            if (_hovered != null)
                _hovered.SetHovered(false);
            _hovered = null;
        }

        private void ForceClearSelection()
        {
            ClearSelectedHealthSubscription();
            if (_selected != null)
                _selected.SetSelected(false);
            _selected = null;
            OnSelectionChanged?.Invoke(null);
        }

        private void ConfigureVisuals(TargetableVisuals visuals)
        {
            if (!visuals) return;
            Color color = TargetingColorPalette.FromLayer(visuals.gameObject.layer);
            visuals.Configure(color, groundMask);
        }

        private readonly struct TabCandidate
        {
            public readonly TargetableVisuals Visuals;
            public readonly float ViewportX;
            public readonly float Distance;

            public TabCandidate(TargetableVisuals visuals, float viewportX, float distance)
            {
                Visuals = visuals;
                ViewportX = viewportX;
                Distance = distance;
            }
        }

        private static readonly List<TabCandidate> _tabCandidates = new List<TabCandidate>(32);

        private void CycleTabTarget()
        {
            if (!targetCamera) return;
            if (!TryGetLocalPlayer(out var playerTransform)) return;

            _tabCandidates.Clear();
            GatherTabCandidates(playerTransform.position, _tabCandidates);

            if (_tabCandidates.Count == 0) return;

            bool hasEnemy = false;
            for (int i = 0; i < _tabCandidates.Count; i++)
            {
                if (TargetingColorPalette.IsEnemyLayer(_tabCandidates[i].Visuals.gameObject.layer))
                {
                    hasEnemy = true;
                    break;
                }
            }

            if (hasEnemy)
            {
                for (int i = _tabCandidates.Count - 1; i >= 0; i--)
                {
                    if (!TargetingColorPalette.IsEnemyLayer(_tabCandidates[i].Visuals.gameObject.layer))
                        _tabCandidates.RemoveAt(i);
                }
            }

            if (_tabCandidates.Count == 0) return;

            _tabCandidates.Sort((a, b) =>
            {
                int xCompare = a.ViewportX.CompareTo(b.ViewportX);
                if (xCompare != 0) return xCompare;
                return a.Distance.CompareTo(b.Distance);
            });

            int nextIndex = 0;
            if (_selected != null)
            {
                for (int i = 0; i < _tabCandidates.Count; i++)
                {
                    if (_tabCandidates[i].Visuals == _selected)
                    {
                        nextIndex = (i + 1) % _tabCandidates.Count;
                        break;
                    }
                }
            }

            Select(_tabCandidates[nextIndex].Visuals);
        }

        private void GatherTabCandidates(Vector3 playerPos, List<TabCandidate> candidates)
        {
            var targets = FindObjectsByType<Riviana.Client.Health>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            foreach (var health in targets)
            {
                if (health == null || health.IsDead) continue;
                Transform rootTransform = NormalizeUnitRoot(health.transform);
                if (rootTransform == null) continue;

                if (_localPlayer != null && rootTransform == _localPlayer) continue;
                if (!rootTransform.gameObject.activeInHierarchy) continue;
                if (!IsInMask(rootTransform.gameObject.layer, targetMask)) continue;

                Vector3 targetPoint = GetTargetPoint(rootTransform);
                if (!IsWithinViewport(targetPoint, out float viewportX)) continue;

                float allowedDistance = GetAllowedTabDistance(viewportX);
                if (allowedDistance <= 0f) continue;

                float distanceToTarget = Vector3.Distance(playerPos, rootTransform.position);
                if (distanceToTarget > allowedDistance) continue;

                if (!HasLineOfSight(targetPoint, rootTransform)) continue;

                var visuals = rootTransform.GetComponent<TargetableVisuals>() ??
                              rootTransform.gameObject.AddComponent<TargetableVisuals>();
                candidates.Add(new TabCandidate(visuals, viewportX, distanceToTarget));
            }
        }

        private bool TryGetLocalPlayer(out Transform playerTransform)
        {
            if (_localPlayer != null && _localPlayer.gameObject.activeInHierarchy)
            {
                playerTransform = _localPlayer;
                return true;
            }

            var localPlayerObj = NetworkManager.Singleton?.SpawnManager?.GetLocalPlayerObject();
            if (localPlayerObj != null)
            {
                _localPlayer = localPlayerObj.transform;
                playerTransform = _localPlayer;
                return true;
            }

            var allPlayers = FindObjectsByType<Riviana.Client.PlayerPersistence>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            ulong localClientId = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;

            foreach (var player in allPlayers)
            {
                if (player == null) continue;
                if (localClientId != ulong.MaxValue && player.OwnerClientId == localClientId)
                {
                    _localPlayer = player.transform;
                    playerTransform = _localPlayer;
                    return true;
                }
            }

            foreach (var player in allPlayers)
            {
                if (player != null && player.IsOwner)
                {
                    _localPlayer = player.transform;
                    playerTransform = _localPlayer;
                    return true;
                }
            }

            playerTransform = null;
            return false;
        }

        private Vector3 GetTargetPoint(Transform targetRoot)
        {
            if (targetRoot == null) return Vector3.zero;

            var collider = targetRoot.GetComponentInChildren<Collider>();
            if (collider != null) return collider.bounds.center;

            var renderer = targetRoot.GetComponentInChildren<Renderer>();
            if (renderer != null) return renderer.bounds.center;

            return targetRoot.position;
        }

        private bool IsWithinViewport(Vector3 worldPoint, out float viewportX)
        {
            viewportX = 0f;
            if (!targetCamera) return false;

            Vector3 viewport = targetCamera.WorldToViewportPoint(worldPoint);
            if (viewport.z <= 0f) return false;
            if (viewport.x < 0f || viewport.x > 1f) return false;
            if (viewport.y < 0f || viewport.y > 1f) return false;

            viewportX = viewport.x;
            return true;
        }

        private float GetAllowedTabDistance(float viewportX)
        {
            float edge = Mathf.Clamp(tabScreenEdgeFraction, 0.05f, 0.49f);
            if (viewportX < edge || viewportX > 1f - edge)
                return -1f;

            float offset01 = Mathf.Abs(viewportX - 0.5f) / edge;
            return Mathf.Lerp(tabMaxDistanceCenter, tabMaxDistanceEdge, offset01);
        }

        private bool HasLineOfSight(Vector3 targetPoint, Transform targetRoot)
        {
            Vector3 origin = targetCamera.transform.position;
            Vector3 direction = targetPoint - origin;
            float distance = direction.magnitude;
            if (distance <= Mathf.Epsilon) return true;

            direction /= distance;
            var hits = Physics.RaycastAll(origin, direction, distance, occlusionMask, QueryTriggerInteraction.Ignore);
            if (hits.Length == 0) return true;

            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            foreach (var hit in hits)
            {
                if (hit.collider == null) continue;

                if (hit.collider.transform == targetRoot || hit.collider.transform.IsChildOf(targetRoot))
                    return true;

                var resolvedRoot = ResolveTargetRoot(hit.collider);
                if (resolvedRoot != null)
                {
                    if (resolvedRoot.transform == targetRoot)
                        return true;

                    if (IsInMask(resolvedRoot.layer, targetMask))
                        continue;
                }

                if (IsInMask(hit.collider.gameObject.layer, targetMask))
                    continue;

                return false;
            }

            return false;
        }

        private void BindSelectedHealth(TargetableVisuals visuals)
        {
            if (!visuals) return;

            _selectedHealth = visuals.GetComponent<Riviana.Client.Health>();
            if (_selectedHealth == null)
                _selectedHealth = visuals.GetComponentInParent<Riviana.Client.Health>();

            if (_selectedHealth == null)
                return;

            _selectedHealth.OnDeath -= HandleSelectedDeath;
            _selectedHealth.OnDeath += HandleSelectedDeath;
        }

        private void ClearSelectedHealthSubscription()
        {
            if (_selectedHealth == null) return;
            _selectedHealth.OnDeath -= HandleSelectedDeath;
            _selectedHealth = null;
        }

        private void HandleSelectedDeath()
        {
            ClearSelection();
        }

        /// <summary>
        /// Resolve collider hit to your true "unit root" (PlayerContainer / Enemy root),
        /// even if physics hits a child object (Player capsule or BaseModel colliders).
        /// </summary>
        private static GameObject ResolveTargetRoot(Collider hit)
        {
            if (!hit) return null;

            // 1) Prefer explicit gameplay roots (per your structure: these live on PlayerContainer root)
            var health = hit.GetComponentInParent<Riviana.Client.Health>();
            if (health) return NormalizeUnitRoot(health.transform).gameObject;

            var persistence = hit.GetComponentInParent<Riviana.Client.PlayerPersistence>();
            if (persistence) return NormalizeUnitRoot(persistence.transform).gameObject;

            var enemy = hit.GetComponentInParent<Riviana.Client.EnemyInit>();
            if (enemy) return NormalizeUnitRoot(enemy.transform).gameObject;

            return null;
        }

        private static GameObject ResolveTargetRoot(GameObject target)
        {
            if (!target) return null;

            var health = target.GetComponentInParent<Riviana.Client.Health>();
            if (health) return NormalizeUnitRoot(health.transform).gameObject;

            var persistence = target.GetComponentInParent<Riviana.Client.PlayerPersistence>();
            if (persistence) return NormalizeUnitRoot(persistence.transform).gameObject;

            var enemy = target.GetComponentInParent<Riviana.Client.EnemyInit>();
            if (enemy) return NormalizeUnitRoot(enemy.transform).gameObject;

            return target;
        }

        /// <summary>
        /// Ensure we return the top-level root that owns the unit components and model,
        /// not a nested child (e.g., "Player" capsule object).
        /// </summary>
        private static Transform NormalizeUnitRoot(Transform t)
        {
            if (t == null) return null;

            // A) Walk upward while parent still "looks like" the same unit root.
            // This protects against cases where GetComponentInParent finds the component on a child,
            // or where prefabs are nested.
            Transform current = t;
            while (current.parent != null && ParentIsSameUnit(current.parent))
                current = current.parent;

            // B) If we somehow ended up on the child "Player" object,
            // climb until we find a parent that contains BaseModel/EnemyModel as a child.
            // (This matches your structure: PlayerContainer -> Player -> BaseModel)
            Transform probe = current;
            for (int i = 0; i < 8 && probe != null; i++)
            {
                if (probe.Find("BaseModel") != null || probe.Find("EnemyModel") != null)
                    return probe;

                probe = probe.parent;
            }

            return current;
        }

        private static bool ParentIsSameUnit(Transform parent)
        {
            if (parent == null) return false;

            // If parent also has unit-defining components, treat it as the real root.
            // This allows you to move these components to the top-level container and still resolve correctly.
            return parent.GetComponent<Riviana.Client.Health>() != null
                || parent.GetComponent<Riviana.Client.PlayerPersistence>() != null
                || parent.GetComponent<Riviana.Client.EnemyInit>() != null;
        }

        private void EnsureAudio()
        {
            if (_audio != null) return;
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 0f;

            if (targetSelectClip == null)
                targetSelectClip = Resources.Load<AudioClip>("Audio/UI/target_select");
            if (targetClearClip == null)
                targetClearClip = Resources.Load<AudioClip>("Audio/UI/target_clear");
        }

        private void PlayTargetSelect()
        {
            EnsureAudio();
            if (targetSelectClip != null)
                _audio.PlayOneShot(targetSelectClip, targetSelectVolume);
        }

        private void PlayTargetClear()
        {
            EnsureAudio();
            if (targetClearClip != null)
                _audio.PlayOneShot(targetClearClip, targetClearVolume);
        }
    }
}

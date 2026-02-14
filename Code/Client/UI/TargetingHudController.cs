using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using Riviana.Client;
using Riviana.Client.Targeting;
using UnityEngine.UI;

namespace Riviana.Client.UI
{
    /// <summary>
    /// Manually-authored HUD controller. Expects a pre-built hierarchy in the scene/prefab.
    /// </summary>
    public sealed class TargetingHudController : MonoBehaviour
    {
        [Header("Manual References (assign in Inspector)")]
        [SerializeField] private RectTransform hudRoot;
        [SerializeField] private UnitFrameUI playerFrame;
        [SerializeField] private UnitFrameUI targetFrame;

        [Header("System")]
        [SerializeField] private TargetingManager manager;

        private Coroutine _bindLocalRoutine;

        private void Awake()
        {
            // Guard against accidental duplicates in the scene (common with additive UI).
            var all = FindObjectsByType<TargetingHudController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (all.Length > 1 && all[0] != this)
            {
                Debug.LogWarning("[TargetingHudController] Duplicate detected; disabling this instance.");
                enabled = false;
                return;
            }

            if (!manager)
                manager = FindFirstObjectByType<TargetingManager>(FindObjectsInactive.Include);

            if (!hudRoot)
                hudRoot = transform as RectTransform;

            if (targetFrame != null)
            {
                targetFrame.Unbind();
                targetFrame.gameObject.SetActive(false);
            }
        }

        private void OnEnable()
        {
            if (manager != null)
                manager.OnSelectionChanged += HandleSelectionChanged;

            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDisable()
        {
            if (manager != null)
                manager.OnSelectionChanged -= HandleSelectionChanged;

            SceneManager.sceneLoaded -= OnSceneLoaded;

            if (_bindLocalRoutine != null)
            {
                StopCoroutine(_bindLocalRoutine);
                _bindLocalRoutine = null;
            }
        }

        private void Start()
        {
            EnsureHudAttached();

            if (_bindLocalRoutine != null)
                StopCoroutine(_bindLocalRoutine);

            _bindLocalRoutine = StartCoroutine(BindLocalPlayerWhenReady());
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            StartCoroutine(ReattachHudNextFrame());
        }

        private IEnumerator ReattachHudNextFrame()
        {
            yield return null; // let scene UI instantiate/enable
            EnsureHudAttached();
        }

        private void EnsureHudAttached()
        {
            var canvas = FindHudCanvas();
            if (!canvas) return;

            EnsureCanvasRaycaster(canvas);

            if (hudRoot == null)
                hudRoot = transform as RectTransform;

            if (hudRoot != null && hudRoot.parent != canvas.transform)
                hudRoot.SetParent(canvas.transform, worldPositionStays: false);
        }

        private Canvas FindHudCanvas()
        {
            var marker = FindFirstObjectByType<HudCanvasMarker>(FindObjectsInactive.Include);
            if (marker != null)
                return marker.GetComponent<Canvas>();

            var canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var c in canvases)
                if (c != null && c.name.Contains("HUDCanvas"))
                    return c;

            return null;
        }

        private static void EnsureCanvasRaycaster(Canvas canvas)
        {
            if (canvas == null) return;
            if (canvas.GetComponent<GraphicRaycaster>() == null)
                canvas.gameObject.AddComponent<GraphicRaycaster>();
        }

        private IEnumerator BindLocalPlayerWhenReady()
        {
            GameObject owned = null;

            while (owned == null)
            {
                owned = FindOwnedPlayer();
                if (owned == null)
                    yield return null;
            }

            if (playerFrame != null)
            {
                Color tint = TargetingColorPalette.FromLayer(owned.layer);
                playerFrame.Bind(owned, showXp: true, tint: tint);
            }
        }

        private GameObject FindOwnedPlayer()
        {
            var all = FindObjectsByType<PlayerPersistence>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            ulong localClientId = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;

            foreach (var pp in all)
            {
                if (pp == null) continue;
                if (localClientId != ulong.MaxValue && pp.OwnerClientId == localClientId)
                    return pp.gameObject;
            }

            foreach (var pp in all)
                if (pp != null && pp.IsOwner) return pp.gameObject;

            return null;
        }

        private void HandleSelectionChanged(GameObject target)
        {
            if (targetFrame == null) return;

            if (target == null)
            {
                targetFrame.Unbind();
                targetFrame.gameObject.SetActive(false);
                return;
            }

            Color tint = TargetingColorPalette.FromLayer(target.layer);
            targetFrame.gameObject.SetActive(true);
            targetFrame.Bind(target, showXp: false, tint: tint);
        }
    }
}

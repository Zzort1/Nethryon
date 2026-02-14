using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Riviana.Client;
using Riviana.Client.Input;
using System.Collections;

namespace Riviana.Client.UI
{
    public sealed class PartyInviteUI : MonoBehaviour
    {
        private static PartyInviteUI instance;
        private const string FallbackCanvasName = "PartyInviteCanvas";

        [Header("Layout")]
        [SerializeField] private RectTransform panelRoot;
        [SerializeField] private TextMeshProUGUI inviteText;
        [SerializeField] private Button acceptButton;
        [SerializeField] private Button declineButton;

        [SerializeField] private Vector2 anchoredPosition = new Vector2(0f, -120f);

        // IMPORTANT:
        // Host/Server has ClientId == 0, so 0 is a VALID inviter.
        // We must not use "pendingInviterClientId == 0" as a sentinel for "no invite pending".
        private bool _hasPendingInvite;

        private ulong _pendingInviterClientId;
        private string _pendingInviterName;

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;
            EnsureUI();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (instance == this)
                instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureUI();
        }

        private void Update()
        {
            if (panelRoot == null || !panelRoot.gameObject.activeSelf) return;

            var actions = InputService.I?.Actions;
            if (actions != null && actions.UI.Cancel.WasPressedThisFrame())
                RespondToInvite(false);

            if (actions != null && actions.UI.Click.WasPressedThisFrame())
                HandleFallbackClick(actions.UI.Point.ReadValue<Vector2>());
        }

        public void ShowInvite(ulong inviterClientId, string inviterName)
        {
            EnsureUI();

            _hasPendingInvite = true;
            _pendingInviterClientId = inviterClientId;
            _pendingInviterName = string.IsNullOrWhiteSpace(inviterName) ? "Unknown" : inviterName;

            if (inviteText != null)
                inviteText.text = $"{_pendingInviterName} invited you to a party.";

            if (panelRoot != null)
            {
                panelRoot.gameObject.SetActive(true);
                panelRoot.SetAsLastSibling();
            }
        }

        public static PartyInviteUI EnsureInstance()
        {
            if (instance != null)
                return instance;

            var existing = FindFirstObjectByType<PartyInviteUI>(FindObjectsInactive.Include);
            if (existing != null)
            {
                instance = existing;
                return existing;
            }

            var root = new GameObject("PartyInviteUI");
            DontDestroyOnLoad(root);
            root.hideFlags = HideFlags.DontSave;
            return root.AddComponent<PartyInviteUI>();
        }

        private void EnsureUI()
        {
            if (panelRoot != null) return;

            var canvas = FindHudCanvas();
            if (canvas == null)
                canvas = CreateFallbackCanvas();
            if (canvas == null) return;

            EnsureCanvasRaycaster(canvas);

            var panelObj = new GameObject("PartyInvitePanel");
            panelObj.transform.SetParent(canvas.transform, false);

            panelRoot = panelObj.AddComponent<RectTransform>();
            panelRoot.anchorMin = new Vector2(0.5f, 0.5f);
            panelRoot.anchorMax = new Vector2(0.5f, 0.5f);
            panelRoot.pivot = new Vector2(0.5f, 0.5f);
            panelRoot.anchoredPosition = anchoredPosition;
            panelRoot.sizeDelta = new Vector2(260f, 110f);

            var bg = panelObj.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.75f);
            bg.raycastTarget = true;

            inviteText = CreateLabel(panelObj.transform, "InviteText", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -8f), new Vector2(-20f, 48f));
            inviteText.alignment = TextAlignmentOptions.TopLeft;
            inviteText.fontSize = 16f;
            inviteText.text = string.Empty;

            acceptButton = CreateButton(panelObj.transform, "AcceptButton", "ACCEPT", new Vector2(0f, 0f), new Vector2(0.5f, 0f), new Vector2(8f, 8f));
            declineButton = CreateButton(panelObj.transform, "DeclineButton", "DECLINE", new Vector2(0.5f, 0f), new Vector2(1f, 0f), new Vector2(-8f, 8f));

            acceptButton.onClick.AddListener(OnAcceptClicked);
            declineButton.onClick.AddListener(OnDeclineClicked);

            panelRoot.gameObject.SetActive(false);
        }

        private TextMeshProUGUI CreateLabel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 sizeDelta)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            var rect = obj.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = anchorMax;
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = sizeDelta;

            var text = obj.AddComponent<TextMeshProUGUI>();
            text.color = new Color(1f, 1f, 1f, 0.95f);
            text.raycastTarget = false;
            return text;
        }

        private Button CreateButton(Transform parent, string name, string label, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            var rect = obj.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = anchorMax;
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = new Vector2(-16f, 28f);

            var img = obj.AddComponent<Image>();
            img.color = new Color(0.2f, 0.2f, 0.2f, 0.9f);
            img.raycastTarget = true;

            var button = obj.AddComponent<Button>();
            button.targetGraphic = img;

            var textObj = new GameObject("Text");
            textObj.transform.SetParent(obj.transform, false);
            var textRect = textObj.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            var text = textObj.AddComponent<TextMeshProUGUI>();
            text.text = label;
            text.alignment = TextAlignmentOptions.Center;
            text.fontSize = 16f;
            text.color = new Color(1f, 1f, 1f, 0.95f);
            text.raycastTarget = false;

            return button;
        }

        private void OnAcceptClicked()
        {
            RespondToInvite(true);
        }

        private void OnDeclineClicked()
        {
            RespondToInvite(false);
        }

        private void RespondToInvite(bool accept)
        {
            // Do NOT treat inviterClientId==0 as invalid (host == 0).
            if (!_hasPendingInvite)
                return;

            StartCoroutine(RespondWhenReady(accept));
        }

        private IEnumerator RespondWhenReady(bool accept)
        {
            float timeout = Time.unscaledTime + 2f;
            while (Time.unscaledTime < timeout)
            {
                var localPlayer = Unity.Netcode.NetworkManager.Singleton?.SpawnManager?.GetLocalPlayerObject();
                if (localPlayer != null)
                {
                    var persistence = localPlayer.GetComponent<PlayerPersistence>();
                    if (persistence != null)
                    {
                        persistence.RespondToPartyInviteServerRpc(_pendingInviterClientId, accept);
                        HidePanel();
                        yield break;
                    }
                }

                yield return null;
            }

            Debug.LogWarning("[PartyInvite] Unable to respond to invite: local player not ready.");
            HidePanel();
        }

        private void HandleFallbackClick(Vector2 screenPos)
        {
            if (panelRoot == null || !panelRoot.gameObject.activeSelf) return;

            var canvas = panelRoot.GetComponentInParent<Canvas>();
            var cam = (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                ? canvas.worldCamera
                : null;

            if (acceptButton != null)
            {
                var rect = acceptButton.GetComponent<RectTransform>();
                if (rect != null && RectTransformUtility.RectangleContainsScreenPoint(rect, screenPos, cam))
                {
                    RespondToInvite(true);
                    return;
                }
            }

            if (declineButton != null)
            {
                var rect = declineButton.GetComponent<RectTransform>();
                if (rect != null && RectTransformUtility.RectangleContainsScreenPoint(rect, screenPos, cam))
                {
                    RespondToInvite(false);
                }
            }
        }

        private void HidePanel()
        {
            _hasPendingInvite = false;
            _pendingInviterClientId = 0;
            _pendingInviterName = null;

            if (panelRoot != null)
                panelRoot.gameObject.SetActive(false);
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

        private Canvas CreateFallbackCanvas()
        {
            var existing = GameObject.Find(FallbackCanvasName);
            if (existing != null)
                return existing.GetComponent<Canvas>();

            var canvasObj = new GameObject(FallbackCanvasName);
            DontDestroyOnLoad(canvasObj);
            canvasObj.hideFlags = HideFlags.DontSave;

            var canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;

            canvasObj.AddComponent<CanvasScaler>();
            canvasObj.AddComponent<GraphicRaycaster>();

            return canvas;
        }

        private static void EnsureCanvasRaycaster(Canvas canvas)
        {
            if (canvas == null) return;
            if (canvas.GetComponent<GraphicRaycaster>() == null)
                canvas.gameObject.AddComponent<GraphicRaycaster>();
        }

    }
}

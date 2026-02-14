using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Riviana.Client.Input;
using Riviana.Client.Targeting;
using Riviana.Input;
using Riviana.Client.UI;

namespace Riviana.Client.UI
{
    public sealed class SystemMenuController : MonoBehaviour
    {
        private static SystemMenuController _instance;

        [Header("Scene Visibility")]
        [SerializeField] private string loginSceneName = "Login";
        [SerializeField] private string characterSelectSceneName = "CharacterSelect";
        [SerializeField] private string bootstrapSceneName = "Bootstrap";

        [Header("Audio")]
        [SerializeField] private AudioClip menuOpenClip;
        [SerializeField] private AudioClip menuCloseClip;
        [SerializeField] private AudioClip logoutClip;
        [SerializeField] private float menuOpenVolume = 1f;
        [SerializeField] private float menuCloseVolume = 1f;
        [SerializeField] private float logoutVolume = 1f;
        [SerializeField] private float fadeSeconds = 0.25f;

        private Canvas _canvas;
        private RectTransform _buttonRoot;
        private RectTransform _panelRoot;
        private RectTransform _fadeRoot;
        private CanvasGroup _fadeGroup;
        private Button _menuButton;
        private Button _logoutButton;
        private Button _exitButton;
        private Button _settingsButton;
        private AudioSource _audio;
        private Coroutine _logoutRoutine;
        private PlayerInputActions _inputs;
        private TargetingManager _targeting;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            DontDestroyOnLoad(gameObject);

            EnsureCanvas();
            EnsureEventSystem();
            EnsureAudio();
            EnsureMenuUI();

            SceneManager.sceneLoaded += OnSceneLoaded;
            RefreshForScene(SceneManager.GetActiveScene().name);
        }

        private void OnDestroy()
        {
            if (_instance == this)
                _instance = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            RefreshForScene(scene.name);
            if (scene.name.Equals(loginSceneName, System.StringComparison.OrdinalIgnoreCase))
                HideFadeInstant();
        }

        private void Update()
        {
            if (_inputs == null)
                _inputs = InputService.I?.Actions;
            if (_inputs == null)
                return;

            bool escPressed = _inputs.UI.Cancel.WasPressedThisFrame() || _inputs.Player.ClearTarget.WasPressedThisFrame();
            if (!escPressed)
                return;

            if (InventoryBagToggleUI.IsBagOpen)
                return;
            if (InventoryBagToggleUI.LastEscConsumeFrame == Time.frameCount)
                return;

            HandleEscPressed();
        }

        private void RefreshForScene(string sceneName)
        {
            bool show = ShouldShowForScene(sceneName);
            if (_buttonRoot != null)
                _buttonRoot.gameObject.SetActive(show);
            if (_panelRoot != null)
                _panelRoot.gameObject.SetActive(false);
        }

        private bool ShouldShowForScene(string sceneName)
        {
            if (string.IsNullOrWhiteSpace(sceneName)) return false;

            if (sceneName.Equals(loginSceneName, System.StringComparison.OrdinalIgnoreCase)) return false;
            if (sceneName.Equals(characterSelectSceneName, System.StringComparison.OrdinalIgnoreCase)) return false;
            if (sceneName.Equals(bootstrapSceneName, System.StringComparison.OrdinalIgnoreCase)) return false;

            return true;
        }

        private void EnsureCanvas()
        {
            if (_canvas != null) return;

            var canvasGo = new GameObject("SystemMenuCanvas");
            DontDestroyOnLoad(canvasGo);

            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 1000;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            canvasGo.AddComponent<GraphicRaycaster>();
        }

        private void EnsureEventSystem()
        {
            var existing = FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include);
            if (existing != null) return;

            var go = new GameObject("EventSystem");
            DontDestroyOnLoad(go);
            var es = go.AddComponent<EventSystem>();

            var inputModule = go.AddComponent<InputSystemUIInputModule>();
            var actions = InputService.I != null ? InputService.I.Actions : null;
            if (actions != null)
            {
                inputModule.actionsAsset = actions.asset;
            }

            es.firstSelectedGameObject = null;
        }

        private void EnsureAudio()
        {
            if (_audio != null) return;
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 0f;

            if (menuOpenClip == null)
                menuOpenClip = Resources.Load<AudioClip>("Audio/UI/menu_open");
            if (menuCloseClip == null)
                menuCloseClip = Resources.Load<AudioClip>("Audio/UI/menu_close");
            if (logoutClip == null)
                logoutClip = Resources.Load<AudioClip>("Audio/UI/logout");
        }

        private void EnsureMenuUI()
        {
            if (_buttonRoot != null && _panelRoot != null) return;

            var root = _canvas.transform as RectTransform;

            _buttonRoot = new GameObject("SystemMenuButtonRoot").AddComponent<RectTransform>();
            _buttonRoot.SetParent(root, false);
            _buttonRoot.anchorMin = new Vector2(1f, 0f);
            _buttonRoot.anchorMax = new Vector2(1f, 0f);
            _buttonRoot.pivot = new Vector2(1f, 0f);
            _buttonRoot.anchoredPosition = new Vector2(-24f, 24f);
            _buttonRoot.sizeDelta = new Vector2(160f, 48f);

            var buttonImage = _buttonRoot.gameObject.AddComponent<Image>();
            buttonImage.color = new Color(0f, 0f, 0f, 0.75f);

            _menuButton = _buttonRoot.gameObject.AddComponent<Button>();
            _menuButton.onClick.AddListener(TogglePanel);

            var buttonText = new GameObject("Text").AddComponent<TextMeshProUGUI>();
            buttonText.transform.SetParent(_buttonRoot, false);
            buttonText.text = "MENU";
            buttonText.fontSize = 24;
            buttonText.alignment = TextAlignmentOptions.Center;
            buttonText.color = Color.white;
            var buttonTextRect = buttonText.rectTransform;
            buttonTextRect.anchorMin = Vector2.zero;
            buttonTextRect.anchorMax = Vector2.one;
            buttonTextRect.offsetMin = Vector2.zero;
            buttonTextRect.offsetMax = Vector2.zero;

            _panelRoot = new GameObject("SystemMenuPanel").AddComponent<RectTransform>();
            _panelRoot.SetParent(root, false);
            _panelRoot.anchorMin = new Vector2(0.5f, 0.5f);
            _panelRoot.anchorMax = new Vector2(0.5f, 0.5f);
            _panelRoot.pivot = new Vector2(0.5f, 0.5f);
            _panelRoot.sizeDelta = new Vector2(420f, 320f);

            var panelImage = _panelRoot.gameObject.AddComponent<Image>();
            panelImage.color = new Color(0f, 0f, 0f, 0.85f);

            var layout = _panelRoot.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(24, 24, 24, 24);
            layout.spacing = 16f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;

            var contentFitter = _panelRoot.gameObject.AddComponent<ContentSizeFitter>();
            contentFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            contentFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _settingsButton = CreatePanelButton(_panelRoot, "SETTINGS");

            _logoutButton = CreatePanelButton(_panelRoot, "LOG OUT");
            _logoutButton.onClick.AddListener(HandleLogoutClicked);

            _exitButton = CreatePanelButton(_panelRoot, "EXIT GAME");
            _exitButton.onClick.AddListener(HandleExitClicked);

            _panelRoot.gameObject.SetActive(false);

            EnsureFadeOverlay();
        }

        private void EnsureFadeOverlay()
        {
            if (_fadeRoot != null) return;

            var root = _canvas.transform as RectTransform;
            _fadeRoot = new GameObject("SystemMenuFade").AddComponent<RectTransform>();
            _fadeRoot.SetParent(root, false);
            _fadeRoot.anchorMin = Vector2.zero;
            _fadeRoot.anchorMax = Vector2.one;
            _fadeRoot.offsetMin = Vector2.zero;
            _fadeRoot.offsetMax = Vector2.zero;

            var img = _fadeRoot.gameObject.AddComponent<Image>();
            img.color = Color.black;
            img.raycastTarget = false;

            _fadeGroup = _fadeRoot.gameObject.AddComponent<CanvasGroup>();
            _fadeGroup.alpha = 0f;
            _fadeRoot.gameObject.SetActive(false);
        }

        private static Button CreatePanelButton(RectTransform parent, string label)
        {
            var go = new GameObject(label.Replace(" ", "") + "Button");
            var rect = go.AddComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(0f, 52f);

            var image = go.AddComponent<Image>();
            image.color = new Color(1f, 1f, 1f, 0.08f);

            var button = go.AddComponent<Button>();

            var layoutElement = go.AddComponent<LayoutElement>();
            layoutElement.minHeight = 52f;
            layoutElement.preferredHeight = 52f;

            var text = new GameObject("Text").AddComponent<TextMeshProUGUI>();
            text.transform.SetParent(rect, false);
            text.text = label;
            text.fontSize = 22;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.enableWordWrapping = false;
            text.raycastTarget = false;
            var textRect = text.rectTransform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            return button;
        }

        private void TogglePanel()
        {
            if (_panelRoot == null) return;

            bool next = !_panelRoot.gameObject.activeSelf;
            _panelRoot.gameObject.SetActive(next);

            if (next)
                PlayClip(menuOpenClip, menuOpenVolume);
            else
                PlayClip(menuCloseClip, menuCloseVolume);
        }

        private void HandleLogoutClicked()
        {
            if (_logoutRoutine != null)
                StopCoroutine(_logoutRoutine);

            _panelRoot.gameObject.SetActive(false);
            PlayClip(menuCloseClip, menuCloseVolume);
            _logoutRoutine = StartCoroutine(LogoutRoutine());
        }

        private IEnumerator LogoutRoutine()
        {
            float delay = 0f;
            if (logoutClip != null)
            {
                PlayClip(logoutClip, logoutVolume);
                delay = Mathf.Max(0f, logoutClip.length);
            }

            EnsureFadeOverlay();
            if (delay > 0f || fadeSeconds > 0f)
                yield return StartCoroutine(FadeToBlack(Mathf.Max(fadeSeconds, 0f), delay));

            if (ServerApi.I != null)
                ServerApi.I.ClearPlayerAuth();
            GameSession.Clear();

            if (Unity.Netcode.NetworkManager.Singleton != null)
                Unity.Netcode.NetworkManager.Singleton.Shutdown();

            var bootstrap = NetworkBootstrap.Instance;
            if (bootstrap != null)
                bootstrap.RestartLoginFlow();
            else
                SceneManager.LoadScene(loginSceneName, LoadSceneMode.Single);
        }

        private void HandleExitClicked()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void PlayClip(AudioClip clip, float volume)
        {
            if (clip == null || _audio == null) return;
            _audio.PlayOneShot(clip, volume);
        }

        private void HandleEscPressed()
        {
            bool menuOpen = _panelRoot != null && _panelRoot.gameObject.activeSelf;
            var targeting = GetTargetingManager();
            bool hasTarget = targeting != null && targeting.SelectedTarget != null;

            if (menuOpen)
            {
                TargetingManager.SuppressClearThisFrame = true;
                _panelRoot.gameObject.SetActive(false);
                PlayClip(menuCloseClip, menuCloseVolume);
                return;
            }

            if (hasTarget)
            {
                TargetingManager.SuppressClearThisFrame = true;
                targeting.ClearSelectionWithAudio();
                return;
            }

            if (!ShouldShowForScene(SceneManager.GetActiveScene().name))
                return;

            _panelRoot.gameObject.SetActive(true);
            PlayClip(menuOpenClip, menuOpenVolume);
        }

        private TargetingManager GetTargetingManager()
        {
            if (_targeting == null)
                _targeting = FindFirstObjectByType<TargetingManager>(FindObjectsInactive.Include);
            return _targeting;
        }

        private IEnumerator FadeToBlack(float fadeTime, float holdTime)
        {
            if (_fadeGroup == null || _fadeRoot == null)
                yield break;

            _fadeRoot.gameObject.SetActive(true);
            float t = 0f;
            float start = _fadeGroup.alpha;
            while (t < fadeTime)
            {
                t += Time.unscaledDeltaTime;
                float lerp = fadeTime > 0f ? Mathf.Clamp01(t / fadeTime) : 1f;
                _fadeGroup.alpha = Mathf.Lerp(start, 1f, lerp);
                yield return null;
            }
            _fadeGroup.alpha = 1f;

            if (holdTime > 0f)
                yield return new WaitForSecondsRealtime(holdTime);
        }

        private void HideFadeInstant()
        {
            if (_fadeGroup == null || _fadeRoot == null) return;
            _fadeGroup.alpha = 0f;
            _fadeRoot.gameObject.SetActive(false);
        }
    }
}

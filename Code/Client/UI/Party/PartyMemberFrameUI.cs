using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Riviana.Client;
using Riviana.Client.Chat;

namespace Riviana.Client.UI
{
    public sealed class PartyMemberFrameUI : MonoBehaviour, IPointerDownHandler
    {
        [Header("Labels")]
        [SerializeField] private TextMeshProUGUI nameLabel;
        [SerializeField] private TextMeshProUGUI levelLabel;
        [SerializeField] private TextMeshProUGUI statusIconLabel;
        [SerializeField] private TextMeshProUGUI statusLabel;

        [Header("Health")]
        [SerializeField] private Image healthFill;
        [SerializeField] private TextMeshProUGUI healthValue;
        [SerializeField] private Image background;

        private GameObject _boundTarget;
        private Health _health;
        private PlayerExperience _experience;
        private PlayerPersistence _persistence;
        private Targeting.TargetingManager _targetingManager;
        private bool _isOffline;
        private string _offlineName;
        private int _offlineLevel;
        private string _offlineCharacterId;
        private Color _onlineBackgroundColor;
        private static readonly Color OfflineBackgroundColor = new Color(0.15f, 0.05f, 0.05f, 0.7f);

        // ---- Tuning ----
        private const float FrameWidth = 240f;
        private const float FrameHeight = 52f;

        private const float NameFontSize = 18f;
        private const float LevelFontSize = 18f;

        private const float TopRowHeight = 22f;
        private static readonly Vector2 NamePos = new Vector2(8f, -8f);
        private static readonly Vector2 LevelPos = new Vector2(-8f, -8f);

        private const float BarHeight = 16f;
        private const float BarLeftRightPadding = 8f;  // total = 16
        private const float BarBottomPadding = 8f;     // distance from bottom of frame

        private const float HealthValueFontSize = 15f;
        private const float StatusFontSize = 14f;
        private const float StatusIconFontSize = 16f;
        private static readonly Vector2 StatusIconPos = new Vector2(8f, -30f);
        private static readonly Vector2 StatusTextPos = new Vector2(24f, -30f);

        private void Awake()
        {
            EnsureLayout();
        }

        public void Bind(PartyHudController.PartyMemberSnapshot snapshot)
        {
            if (snapshot == null)
            {
                Unbind();
                gameObject.SetActive(false);
                return;
            }

            if (snapshot.IsOnline && snapshot.BoundObject != null)
            {
                Bind(snapshot.BoundObject);
                return;
            }

            BindOffline(snapshot);
        }

        public void Bind(GameObject target)
        {
            Unbind();

            _boundTarget = target;
            if (_boundTarget == null)
            {
                gameObject.SetActive(false);
                return;
            }

            gameObject.SetActive(true);

            _isOffline = false;
            _offlineName = null;
            _offlineLevel = 0;
            _offlineCharacterId = null;

            _health = _boundTarget.GetComponentInChildren<Health>(true);
            _experience = _boundTarget.GetComponentInChildren<PlayerExperience>(true);
            _persistence = _boundTarget.GetComponentInChildren<PlayerPersistence>(true);

            if (_health != null) _health.OnHealthChanged += OnHealthChanged;
            if (_experience != null) _experience.OnProgressChanged += OnProgressChanged;
            if (_persistence != null) _persistence.OnCharacterNameChanged += OnNameChanged;

            UpdateStaticLabels();
            EnsureHealthFillConfigured();
            UpdateHealth();
            UpdateStatusUI();
        }

        public void Unbind()
        {
            if (_health != null) _health.OnHealthChanged -= OnHealthChanged;
            if (_experience != null) _experience.OnProgressChanged -= OnProgressChanged;
            if (_persistence != null) _persistence.OnCharacterNameChanged -= OnNameChanged;

            _health = null;
            _experience = null;
            _persistence = null;
            _boundTarget = null;
            _isOffline = false;
            _offlineName = null;
            _offlineLevel = 0;
            _offlineCharacterId = null;

            UpdateStatusUI();
        }

        private void UpdateStaticLabels()
        {
            if (_isOffline)
            {
                if (nameLabel != null)
                    nameLabel.text = _offlineName ?? string.Empty;

                if (levelLabel != null)
                    levelLabel.text = _offlineLevel > 0 ? _offlineLevel.ToString() : string.Empty;

                return;
            }

            if (nameLabel != null)
            {
                if (_persistence != null && !string.IsNullOrWhiteSpace(_persistence.CharacterName))
                    nameLabel.text = _persistence.CharacterName;
                else if (_boundTarget != null)
                    nameLabel.text = _boundTarget.name;
                else
                    nameLabel.text = string.Empty;
            }

            if (levelLabel != null)
            {
                int level = 1;
                if (_experience != null) level = _experience.Level;
                levelLabel.text = level.ToString();
            }
        }

        private void UpdateHealth()
        {
            if (_health == null) return;

            float max = Mathf.Max(1f, _health.Max);
            float cur = Mathf.Clamp(_health.Current, 0f, max);

            if (healthFill != null)
                SetHealthFill(cur / max);

            if (healthValue != null)
                healthValue.text = $"{Mathf.RoundToInt(cur)}/{Mathf.RoundToInt(max)}";
        }

        public void SetHealthFillSprite(Sprite sprite)
        {
            if (healthFill == null) return;

            healthFill.sprite = sprite;
            if (sprite == null) return;

            healthFill.type = Image.Type.Filled;
            healthFill.fillMethod = Image.FillMethod.Horizontal;
            healthFill.fillOrigin = (int)Image.OriginHorizontal.Left;
        }

        private void EnsureHealthFillConfigured()
        {
            if (healthFill == null) return;

            if (healthFill.type != Image.Type.Filled)
                healthFill.type = Image.Type.Filled;
            if (healthFill.fillMethod != Image.FillMethod.Horizontal)
                healthFill.fillMethod = Image.FillMethod.Horizontal;
            if (healthFill.fillOrigin != (int)Image.OriginHorizontal.Left)
                healthFill.fillOrigin = (int)Image.OriginHorizontal.Left;
        }

        private void SetHealthFill(float fraction)
        {
            if (healthFill == null) return;

            fraction = Mathf.Clamp01(fraction);

            if (healthFill.type == Image.Type.Filled && healthFill.sprite != null)
            {
                healthFill.fillAmount = fraction;
                return;
            }

            var rect = healthFill.rectTransform;
            if (rect == null) return;

            rect.anchorMin = new Vector2(0f, rect.anchorMin.y);
            rect.anchorMax = new Vector2(fraction, rect.anchorMax.y);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private void OnHealthChanged(float cur, float max) => UpdateHealth();
        private void OnProgressChanged(int level, int xp, int xpToNext) => UpdateStaticLabels();
        private void OnNameChanged(string name) => UpdateStaticLabels();

        private void OnDisable() => Unbind();

        private void EnsureLayout()
        {
            var rect = GetComponent<RectTransform>();
            if (rect == null) rect = gameObject.AddComponent<RectTransform>();

            // Always enforce our intended size (prevents tight stacking in runtime-created objects).
            rect.sizeDelta = new Vector2(FrameWidth, FrameHeight);

            if (background == null)
                background = gameObject.GetComponent<Image>();
            if (background == null)
                background = gameObject.AddComponent<Image>();

            background.color = new Color(0f, 0f, 0f, 0.55f);
            background.raycastTarget = true;
            _onlineBackgroundColor = background.color;

            if (nameLabel == null)
            {
                nameLabel = CreateLabel(
                    "Name",
                    new Vector2(0f, 1f),
                    new Vector2(0f, 1f),
                    NamePos,
                    new Vector2(170f, TopRowHeight),
                    TextAlignmentOptions.Left,
                    NameFontSize);
            }
            else
            {
                nameLabel.fontSize = NameFontSize;
            }

            if (levelLabel == null)
            {
                levelLabel = CreateLabel(
                    "Level",
                    new Vector2(1f, 1f),
                    new Vector2(1f, 1f),
                    LevelPos,
                    new Vector2(50f, TopRowHeight),
                    TextAlignmentOptions.Right,
                    LevelFontSize);
            }
            else
            {
                levelLabel.fontSize = LevelFontSize;
            }

            if (statusIconLabel == null)
            {
                statusIconLabel = CreateLabel(
                    "StatusIcon",
                    new Vector2(0f, 1f),
                    new Vector2(0f, 1f),
                    StatusIconPos,
                    new Vector2(14f, TopRowHeight),
                    TextAlignmentOptions.Left,
                    StatusIconFontSize);
            }
            else
            {
                statusIconLabel.fontSize = StatusIconFontSize;
            }

            if (statusLabel == null)
            {
                statusLabel = CreateLabel(
                    "Status",
                    new Vector2(0f, 1f),
                    new Vector2(0f, 1f),
                    StatusTextPos,
                    new Vector2(120f, TopRowHeight),
                    TextAlignmentOptions.Left,
                    StatusFontSize);
            }
            else
            {
                statusLabel.fontSize = StatusFontSize;
            }

            // Health bar (create if missing). If it already exists, just nudge it into the new layout.
            if (healthFill == null)
            {
                var barRoot = new GameObject("HealthBar");
                barRoot.transform.SetParent(transform, false);
                var barRect = barRoot.AddComponent<RectTransform>();

                // Anchor to bottom stretch; use offsets for padding.
                barRect.anchorMin = new Vector2(0f, 0f);
                barRect.anchorMax = new Vector2(1f, 0f);
                barRect.pivot = new Vector2(0.5f, 0f);

                // Place bar above bottom with padding, leaving more room under the label row.
                barRect.anchoredPosition = new Vector2(0f, BarBottomPadding);
                barRect.sizeDelta = new Vector2(-(BarLeftRightPadding * 2f), BarHeight);

                var barBg = barRoot.AddComponent<Image>();
                barBg.color = new Color(0.1f, 0.1f, 0.1f, 0.75f);
                barBg.raycastTarget = false;

                var fillObj = new GameObject("Fill");
                fillObj.transform.SetParent(barRoot.transform, false);
                var fillRect = fillObj.AddComponent<RectTransform>();
                fillRect.anchorMin = Vector2.zero;
                fillRect.anchorMax = Vector2.one;
                fillRect.offsetMin = Vector2.zero;
                fillRect.offsetMax = Vector2.zero;

                healthFill = fillObj.AddComponent<Image>();
                healthFill.color = new Color(0.2f, 0.85f, 0.2f, 0.95f);
                healthFill.type = Image.Type.Filled;
                healthFill.fillMethod = Image.FillMethod.Horizontal;
                healthFill.fillOrigin = (int)Image.OriginHorizontal.Left;
                healthFill.fillAmount = 1f;
                healthFill.raycastTarget = false;

                var hpText = new GameObject("HealthValue");
                hpText.transform.SetParent(barRoot.transform, false);
                var hpRect = hpText.AddComponent<RectTransform>();
                hpRect.anchorMin = Vector2.zero;
                hpRect.anchorMax = Vector2.one;
                hpRect.offsetMin = Vector2.zero;
                hpRect.offsetMax = Vector2.zero;

                healthValue = hpText.AddComponent<TextMeshProUGUI>();
                healthValue.fontSize = HealthValueFontSize;
                healthValue.alignment = TextAlignmentOptions.Center;
                healthValue.color = new Color(1f, 1f, 1f, 0.9f);
                healthValue.raycastTarget = false;
            }
            else
            {
                // If healthFill exists (e.g., prefab case), try to reposition its parent bar root.
                var barRoot = healthFill.transform.parent != null ? healthFill.transform.parent.GetComponent<RectTransform>() : null;
                if (barRoot != null)
                {
                    barRoot.anchorMin = new Vector2(0f, 0f);
                    barRoot.anchorMax = new Vector2(1f, 0f);
                    barRoot.pivot = new Vector2(0.5f, 0f);
                    barRoot.anchoredPosition = new Vector2(0f, BarBottomPadding);
                    barRoot.sizeDelta = new Vector2(-(BarLeftRightPadding * 2f), BarHeight);
                }

                if (healthValue != null)
                    healthValue.fontSize = HealthValueFontSize;
            }

            UpdateStatusUI();
        }

        private TextMeshProUGUI CreateLabel(
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 anchoredPos,
            Vector2 size,
            TextAlignmentOptions alignment,
            float fontSize)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(transform, false);

            var rect = obj.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = anchorMax;
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            var text = obj.AddComponent<TextMeshProUGUI>();
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = new Color(1f, 1f, 1f, 0.95f);
            text.raycastTarget = false;
            text.text = string.Empty;
            return text;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_isOffline)
            {
                if (eventData.button != PointerEventData.InputButton.Right) return;
                if (string.IsNullOrWhiteSpace(_offlineCharacterId)) return;

                var offlineChatUI = FindFirstObjectByType<Chat.ChatUIController>(FindObjectsInactive.Include);
                if (offlineChatUI == null) return;

                offlineChatUI.TryShowContextMenuForOfflinePartyMember(_offlineName ?? string.Empty, _offlineCharacterId, _offlineLevel, eventData.position);
                return;
            }
            if (_boundTarget == null) return;

            if (eventData.button == PointerEventData.InputButton.Left)
            {
                if (_targetingManager == null)
                    _targetingManager = FindFirstObjectByType<Targeting.TargetingManager>(FindObjectsInactive.Include);

                _targetingManager?.SelectTarget(_boundTarget);
                return;
            }

            if (eventData.button != PointerEventData.InputButton.Right) return;

            var persistence = _boundTarget.GetComponentInParent<PlayerPersistence>();
            if (persistence == null) return;

            var chatUI = FindFirstObjectByType<ChatUIController>(FindObjectsInactive.Include);
            if (chatUI == null) return;

            chatUI.TryShowContextMenuForTarget(_boundTarget, eventData.position);
        }

        private void BindOffline(PartyHudController.PartyMemberSnapshot snapshot)
        {
            Unbind();

            _isOffline = true;
            _offlineName = snapshot != null ? snapshot.Name : string.Empty;
            _offlineLevel = snapshot != null ? snapshot.Level : 0;
            _offlineCharacterId = snapshot != null ? snapshot.CharacterId : null;

            gameObject.SetActive(true);
            UpdateStaticLabels();

            if (healthFill != null)
                SetHealthFill(0f);

            if (healthValue != null)
                healthValue.text = string.Empty;

            UpdateStatusUI();
        }

        private void UpdateStatusUI()
        {
            if (background != null)
                background.color = _isOffline ? OfflineBackgroundColor : _onlineBackgroundColor;

            if (statusIconLabel != null)
            {
                statusIconLabel.gameObject.SetActive(_isOffline);
                statusIconLabel.text = _isOffline ? "!" : string.Empty;
                statusIconLabel.color = new Color(1f, 0.35f, 0.2f, 0.95f);
            }

            if (statusLabel != null)
            {
                statusLabel.gameObject.SetActive(_isOffline);
                statusLabel.text = _isOffline ? "Offline" : string.Empty;
                statusLabel.color = new Color(1f, 0.5f, 0.3f, 0.95f);
            }
        }
    }
}

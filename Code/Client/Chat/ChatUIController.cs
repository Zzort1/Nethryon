using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Riviana.Client;
using Riviana.Client.Targeting;
using Riviana.Client.Party;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Riviana.Client.Chat
{
    [DefaultExecutionOrder(2000)]
    public sealed partial class ChatUIController : MonoBehaviour
    {
        private static readonly Regex LinkRegex =
            new Regex(@"(https?://[^\s]+|www\.[^\s]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex WhoRangeRegex =
            new Regex(@"^(?<min>\d{1,3})\s*-\s*(?<max>\d{1,3})$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        [Header("Settings")]
        [SerializeField] private int maxMessages = 5000;

        [SerializeField] private Color sayColor = Color.white;
        [SerializeField] private Color yellColor = new Color(0.95f, 0.2f, 0.2f);
        [SerializeField] private Color zoneColor = new Color(0.6f, 0.8f, 1f);
        [SerializeField] private Color whisperColor = new Color(0.75f, 0.4f, 1f);
        [SerializeField] private Color partyColor = new Color(1f, 0.9f, 0.2f);
        [SerializeField] private Color systemColor = new Color(1f, 0.85f, 0.4f);
        [SerializeField] private Color linkColor = new Color(0.35f, 0.7f, 1f);

        [Header("Input Visuals")]
        [SerializeField] private Color inputSayTextColor = new Color(1f, 1f, 1f, 0.95f);
        [SerializeField] private Color inputYellTextColor = new Color(1f, 0.35f, 0.35f, 0.98f);
        [SerializeField] private Color inputZoneTextColor = new Color(0.65f, 0.85f, 1f, 0.98f);
        [SerializeField] private Color inputWhisperTextColor = new Color(0.85f, 0.55f, 1f, 0.98f);
        [SerializeField] private Color inputPartyTextColor = new Color(1f, 0.9f, 0.2f, 0.98f);

        [SerializeField] private Color badgeBgColor = new Color(0f, 0f, 0f, 0.55f);
        [SerializeField] private Color badgeTextColor = new Color(1f, 1f, 1f, 0.9f);

        [Header("Scene Gating")]
        [Tooltip("If enabled, the chat UI will only be created/shown in the scene names below.")]
        [SerializeField] private bool onlyShowInListedScenes = true;

        [Tooltip("Gameplay scenes where chat should be enabled (case-sensitive).")]
        [SerializeField] private string[] enabledSceneNames = { "World1" };

        [Header("UI (optional if you want to assign in inspector)")]
        [SerializeField] private TMP_InputField historyField;
        [SerializeField] private TMP_InputField inputField;
        [SerializeField] private Scrollbar historyScrollbar;

        [Header("UI Skin (optional)")]
        [SerializeField] private Sprite defaultButtonSprite; // assign in Inspector

        private readonly List<string> _lines = new();
        private readonly StringBuilder _builder = new();
        private TargetingManager _targetingManager;

        private PlayerChatNet _chatNet;

        private bool _scrollToBottomPending;

#if ENABLE_INPUT_SYSTEM
        private InputAction _pageUpAction;
        private InputAction _pageDownAction;
#endif

        private Canvas _chatCanvas;
        private RectTransform _chatPanel;
        private Image _chatPanelImage;

        [SerializeField] private RectTransform _chatCanvasRoot; // drag ChatCanvas here
        private RectTransform _chatContentRoot;

        // Runtime-created input visuals
        private Image _inputBgImage;
        [SerializeField] private TextMeshProUGUI _channelBadgeText;
        [SerializeField] private Image _channelBadgeBg;
        private TextMeshProUGUI _inputPlaceholder;
        private Color _inputPlaceholderColor;

        // Pending channel for next send
        private ChatChannel _pendingChannel = ChatChannel.Say;

        // typing state sync
        private bool _lastFocused;

        // sender metadata for ignore/menu
        private readonly Dictionary<ulong, SenderMeta> _senderByNetId = new();
        private readonly Dictionary<string, ulong> _lastNetIdByNameLower = new(StringComparer.OrdinalIgnoreCase);

        // context menu
        private RectTransform _contextMenuRoot;
        private Button _btnIgnore;
        private Button _btnUnignore;
        private Button _btnWhisper;
        private Button _btnInvite;
        private TextMeshProUGUI _contextTitle;
        private ulong _contextNetId;
        private string _contextCharacterId;
        private string _contextSenderName;
        private ulong _contextOwnerClientId;
        private PartyContextAction _contextPartyAction = PartyContextAction.Invite;



        private RectTransform _chatHeader;
        private Button _clearHistoryButton;
        private Button _toggleChatButton;
        private Button _showChatButton;
        private bool _chatCollapsed;

        private RectTransform _ignoredListPanel;
        private TMP_InputField _ignoredListField;
        private Scrollbar _ignoredListScrollbar;
        private Button _ignoredListCloseButton;

        private TextMeshProUGUI _ignoredListHintText;

        private RectTransform _whoListPanel;
        private TMP_InputField _whoListField;
        private Scrollbar _whoListScrollbar;
        private Button _whoListCloseButton;
        private TextMeshProUGUI _whoListTitle;
        private TextMeshProUGUI _whoListHintText;

        private readonly Dictionary<string, WhoEntry> _whoEntries = new();
        private bool _hasWhoQuery;
        private WhoQuery _lastWhoQuery;
        private bool _hasWhoListPosition;
        private Vector2 _whoListAnchoredPosition;
        private bool _hasWhoListSize;
        private Vector2 _whoListSize;

        // TMP multiline submit interception
        private bool _suppressValueChanged;
        private bool _submitQueuedFromNewline;

        // context menu lifecycle
        private int _contextMenuOpenedFrame = -1;

        private enum PartyContextAction
        {
            Invite,
            Leave,
            Kick
        }

        [Header("Context Menu (editor-built)")]
        [SerializeField] private RectTransform contextMenuRoot; // assign ChatContextMenu here
        [SerializeField] private TextMeshProUGUI contextTitle;
        [SerializeField] private Button ignoreButton;
        [SerializeField] private Button unignoreButton;
        [SerializeField] private Button whisperButton;
        [SerializeField] private Button inviteButton;

        private ulong _whisperTargetNetId;
        private string _whisperTargetName;
        private ulong _lastWhisperSenderNetId;
        private string _lastWhisperSenderName;

        private readonly Dictionary<ulong, string> _ignoredNameByNetId = new();
        private readonly Dictionary<string, string> _ignoredNameByCharacterId = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, IgnoredEntry> _ignoredEntries = new();

        public static bool IsChatTyping { get; private set; }
        public static bool IsPointerInteractingWithChatUi { get; private set; }

        private const float HISTORY_FONT_SIZE = 18f;
        private const float INPUT_FONT_SIZE = 18f;

        [SerializeField] private int uiPixelDragThreshold = 1; // 0 or 1 = “immediate” feel

        // --- UI drag lock (prevents 1-frame bleed-through into gameplay input) ---
        private int _uiDragLockCount;

        // Optional: you can also create a screen-sized raycast shield if you want,
        // but the core fix is the lock itself.
        private RectTransform _uiDragShield;

    }
}

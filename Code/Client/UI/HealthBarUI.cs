using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.InputSystem;
using System.Collections.Generic;

namespace Riviana.Client
{
    public sealed class HealthBarUI : MonoBehaviour
    {
        public enum VisibilityState
        {
            NameOnly = 0,
            NameAndBar = 1,
            Hidden = 2,
        }

        private static readonly List<HealthBarUI> Instances = new List<HealthBarUI>(64);
        private static VisibilityState GlobalVisibility = VisibilityState.NameAndBar;

        // ===== Level coloring (local-player relative) =====
        [Header("Level Display")]
        [Tooltip("If true, appends the target's level to the name label.")]
        public bool showLevel = true;

        [Tooltip("Format appended to the name. Example: \" [{0}]\" -> Name [12]")]
        public string levelAppendFormat = " [{0}]";

        [Tooltip("Text used instead of a number when target is >= 10 levels higher.")]
        public string skullText = "☠";

        [Tooltip("If true, only the level portion is colored using TMP rich text.")]
        public bool colorOnlyLevelText = true;

        [Header("Level Colors")]
        public Color levelGreyVeryLow = new Color(0.65f, 0.65f, 0.65f, 1f);     // <= -4
        public Color levelDarkGreenLow = new Color(0.10f, 0.60f, 0.10f, 1f);    // -3
        public Color levelGreenSlightLow = new Color(0.25f, 0.85f, 0.25f, 1f);  // -2..-1
        public Color levelPaleBlueEqualOrUp1 = new Color(0.65f, 0.85f, 1.00f, 1f); // 0..+1
        public Color levelDarkBlueUp2to3 = new Color(0.20f, 0.45f, 1.00f, 1f);  // +2..+3
        public Color levelOrangeUp4to5 = new Color(1.00f, 0.70f, 0.10f, 1f);    // +4..+5
        public Color levelRedUp6to9 = new Color(1.00f, 0.20f, 0.20f, 1f);       // +6..+9
        public Color levelSkullDark = new Color(0.15f, 0.00f, 0.00f, 1f);       // >= +10

        // ===== Local player level cache (shared) =====
        private static PlayerExperience _localXP;
        private static bool _localSubscribed;
        private static int _localLevel = 1;

        [Header("Level Badge (optional UI)")]
        public GameObject levelBadgeRoot;      // the LevelBadge object (enable/disable)
        public Image levelBadgeBackground;     // optional: color/tint the badge bg

        public Image healthFillBg;
        public TextMeshProUGUI levelBadgeLabel; // the LevelText TMP

        public Vector2 levelBadgePadding = new Vector2(8f, 2f); // if you want spacing in bg


        // ===== Name coloring by tag =====
        [Header("Name Colors (by Tag)")]
        [Tooltip("If true, tints the name label based on the target's GameObject tag (searches parents too).")]
        public bool colorNameByTag = true;

        public Color defaultNameColor = Color.white;
        public Color enemyNameColor = new Color(1.00f, 0.20f, 0.20f, 1f);      // red
        public Color neutralNameColor = new Color(1.00f, 0.85f, 0.10f, 1f);    // yellow
        public Color friendlyNameColor = new Color(0.25f, 0.85f, 0.25f, 1f);   // green
        public Color playerNameColor = new Color(0.65f, 0.85f, 1.00f, 1f);     // pale blue


        static void EnsureLocalLevelBound()
        {
            // If we already have a valid XP, keep it.
            if (_localXP != null)
            {
                if (!_localSubscribed)
                {
                    _localXP.OnProgressChanged -= OnLocalProgressChanged;
                    _localXP.OnProgressChanged += OnLocalProgressChanged;
                    _localSubscribed = true;
                    _localLevel = Mathf.Max(1, _localXP.Level);
                }
                return;
            }

            // Find owner XP (client-side).
            var all = Object.FindObjectsOfType<PlayerExperience>(true);
            for (int i = 0; i < all.Length; i++)
            {
                var xp = all[i];
                if (xp == null) continue;
                if (!xp.IsOwner) continue; // "my" character
                _localXP = xp;
                _localLevel = Mathf.Max(1, xp.Level);
                xp.OnProgressChanged -= OnLocalProgressChanged;
                xp.OnProgressChanged += OnLocalProgressChanged;
                _localSubscribed = true;
                break;
            }
        }

        static void OnLocalProgressChanged(int level, int _, int __)
        {
            int newLevel = Mathf.Max(1, level);
            if (newLevel == _localLevel) return;
            _localLevel = newLevel;

            // Refresh all displayed level colors/text.
            for (int i = 0; i < Instances.Count; i++)
            {
                var ui = Instances[i];
                if (ui != null)
                    ui.RefreshLevelNow();
            }
        }

        // ===== Existing fields =====
        [Header("Bindings")]
        public Health target;
        public Slider slider;

        [Header("Name")]
        public TextMeshProUGUI nameLabel;
        public PlayerPersistence nameSource;
        public string nameFallback = "";

        [Header("Health Text")]
        public TextMeshProUGUI hpLabel;
        public TextMeshProUGUI percentLabel;
        public string hpFormat = "{0:0}/{1:0}";
        public string percentFormat = "{0:0}%";

        [Header("Placement")]
        public Vector3 worldOffset = new Vector3(0, 0f, 0);
        public Transform anchor;
        public Vector3 anchorLocalOffset = new Vector3(0f, 1.25f, 0f);

        [Header("Visibility")]
        [Tooltip("If true, hide the bar when target is dead (HP <= 0).")]
        public bool hideWhenDead = true;

        [Tooltip("If true, disable the whole GameObject. If false, just disable the slider/canvas.")]
        public bool disableGameObjectOnHide = true;

        [Tooltip("If true, forces the bar hidden regardless of other visibility rules.")]
        public bool forceHidden = false;

        Camera _cam;
        bool _subscribed;
        bool _nameSubscribed;
        bool _ownerChecked;
        bool _isOwner;
        bool _useSelfOverride;
        VisibilityState _selfVisibility = VisibilityState.NameAndBar;
        float _cur;
        float _max;
        bool _alive;

        // ===== Level/name caching =====
        string _baseName = "";
        int _cachedTargetLevel = -1;
        int _cachedLocalLevel = -1;
        float _nextLevelPollAt = 0f;

        void Start()
        {
            _cam = Camera.main;

            EnsureLocalLevelBound();

            if (slider)
            {
                slider.minValue = 0f;
                slider.maxValue = 1f;
            }

            TryBind(target);
            if (!nameLabel)
                nameLabel = GetComponentInChildren<TextMeshProUGUI>(true);

            var source = nameSource;
            if (!source && target)
                source = target.GetComponentInParent<PlayerPersistence>();
            if (!source)
                source = GetComponentInParent<PlayerPersistence>();
            TryBindName(source);

            EnsureOwnerCached();
            RefreshNow();
            RefreshLevelNow(true);
        }

        void LateUpdate()
        {
            if (!_cam) _cam = Camera.main;
            if (!_cam || !target) return;

            if (anchor)
            {
                transform.position = anchor.TransformPoint(anchorLocalOffset);
            }
            else if (target)
            {
                transform.position = target.transform.position + worldOffset;
            }
            transform.forward = _cam.transform.forward; // billboard
        }

        void Update()
        {
            if (!EnsureOwnerCached()) return;

            EnsureLocalLevelBound();

            // Poll target level occasionally (enemy init might populate after us)
            if (showLevel && Time.time >= _nextLevelPollAt)
            {
                _nextLevelPollAt = Time.time + 0.5f;
                RefreshLevelNow();
            }

            var kb = Keyboard.current;
            if (kb == null) return;

            if (kb.vKey.wasPressedThisFrame)
            {
                if (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed)
                {
                    CycleSelfVisibility();
                }
                else
                {
                    CycleGlobalVisibility();
                }
            }
        }

        public void TryBind(Health newTarget)
        {
            if (target == newTarget && _subscribed) return;

            // unbind old
            if (target != null && _subscribed)
                target.OnHealthChanged -= OnHP;

            target = newTarget;
            _subscribed = false;

            if (target != null)
            {
                target.OnHealthChanged += OnHP;
                _subscribed = true;

                // initial sync
                OnHP(target.Current, target.Max);
            }
            else
            {
                _cur = 0f;
                _max = 0f;
                _alive = false;
                UpdateHealthText();
                ApplyVisibility();
            }

            var source = nameSource;
            if (!source && target)
                source = target.GetComponentInParent<PlayerPersistence>();
            TryBindName(source);

            _ownerChecked = false;
            EnsureOwnerCached();

            // reset cached level so it refreshes for the new target
            _cachedTargetLevel = -1;
            _nextLevelPollAt = 0f;
            RefreshLevelNow(true);
        }

        void OnHP(float cur, float max)
        {
            if (slider)
                slider.value = max > 0f ? (cur / max) : 0f;

            _cur = cur;
            _max = max;
            _alive = cur > 0f;
            UpdateHealthText();
            ApplyVisibility();
        }

        void UpdateHealthText()
        {
            if (hpLabel)
                hpLabel.text = string.Format(hpFormat, Mathf.RoundToInt(_cur), Mathf.RoundToInt(_max));

            if (percentLabel)
            {
                float pct = (_max > 0f) ? (_cur / _max) * 100f : 0f;
                percentLabel.text = string.Format(percentFormat, Mathf.RoundToInt(pct));
            }
        }

        void ApplyVisibility()
        {
            bool shouldHideAll = forceHidden || (hideWhenDead && !_alive);

            if (shouldHideAll)
            {
                SetUiActive(false, false);
                return;
            }

            var state = GetEffectiveVisibility();
            switch (state)
            {
                case VisibilityState.NameOnly:
                    SetUiActive(true, false);
                    break;
                case VisibilityState.NameAndBar:
                    SetUiActive(true, true);
                    break;
                case VisibilityState.Hidden:
                    SetUiActive(false, false);
                    break;
            }
        }

        void SetUiActive(bool showName, bool showBar)
        {
            if (nameLabel && nameLabel.gameObject.activeSelf != showName)
                nameLabel.gameObject.SetActive(showName);

            if (slider && slider.gameObject.activeSelf != showBar)
                slider.gameObject.SetActive(showBar);
        }

        public void RefreshNow()
        {
            if (target != null)
            {
                OnHP(target.Current, target.Max);
            }
            else
            {
                _cur = 0f;
                _max = 0f;
                _alive = false;
                UpdateHealthText();
                ApplyVisibility();
            }

            RefreshLevelNow();
        }

        public void TryBindName(PlayerPersistence newSource)
        {
            if (nameSource == newSource && _nameSubscribed) return;

            if (nameSource != null && _nameSubscribed)
                nameSource.OnCharacterNameChanged -= OnNameChanged;

            nameSource = newSource;
            _ownerChecked = false;
            _nameSubscribed = false;

            if (nameSource != null)
            {
                nameSource.OnCharacterNameChanged += OnNameChanged;
                _nameSubscribed = true;
                OnNameChanged(nameSource.CharacterName);
            }
            else
            {
                OnNameChanged(nameFallback);
            }
        }

        void OnNameChanged(string newName)
        {
            if (!nameLabel) return;

            if (string.IsNullOrWhiteSpace(newName))
                _baseName = nameFallback;
            else
                _baseName = newName;

            ApplyNameAndLevelText();
        }

        void RefreshLevelNow(bool force = false)
        {
            if (!showLevel || !nameLabel) return;

            EnsureLocalLevelBound();
            int localLvl = Mathf.Max(1, _localLevel);

            int targetLvl = TryGetTargetLevel();
            if (targetLvl <= 0) targetLvl = -1;

            if (!force && targetLvl == _cachedTargetLevel && localLvl == _cachedLocalLevel)
                return;

            _cachedTargetLevel = targetLvl;
            _cachedLocalLevel = localLvl;

            ApplyNameAndLevelText();
        }

        int TryGetTargetLevel()
        {
            if (!target) return -1;

            // Player
            var pInit = target.GetComponentInParent<PlayerInit>();
            if (pInit != null)
                return Mathf.Max(1, pInit.Snapshot.level);

            // Enemy
            var eInit = target.GetComponentInParent<EnemyInit>();
            if (eInit != null)
                return Mathf.Max(1, eInit.Snapshot.level);

            // Fallback: try XP if it exists
            var xp = target.GetComponentInParent<PlayerExperience>();
            if (xp != null)
                return Mathf.Max(1, xp.Level);

            return -1;
        }

        void ApplyNameAndLevelText()
        {
            if (!nameLabel) return;

            ApplyNameColorNow();

            // Name stays clean & centered
            nameLabel.text = _baseName;

            if (!showLevel || levelBadgeLabel == null)
            {
                if (levelBadgeRoot) levelBadgeRoot.SetActive(false);
                return;
            }

            int lvl = _cachedTargetLevel;
            if (lvl <= 0)
            {
                if (levelBadgeRoot) levelBadgeRoot.SetActive(false);
                return;
            }

            int localLvl = Mathf.Max(1, _cachedLocalLevel > 0 ? _cachedLocalLevel : _localLevel);
            int diff = lvl - localLvl;

            bool skull = diff >= 10;
            string levelText = skull ? skullText : lvl.ToString();
            Color c = GetLevelColor(diff);

            // Show badge
            if (levelBadgeRoot) levelBadgeRoot.SetActive(true);

            // Color the text (recommended)
            levelBadgeLabel.text = levelText;
            levelBadgeLabel.color = c;

            // Optional: tint badge background too (subtle), or keep bg fixed and only color text
            if (levelBadgeBackground)
            {
                // Option A: keep bg constant, only color text (comment this out)
                // levelBadgeBackground.color = Color.black;

                // Option B: tint bg slightly towards level color
                var bg = c; bg.a = 1f;
                levelBadgeBackground.color = bg;
            }

            // Optional: tint badge background too (subtle), or keep bg fixed and only color text
            if (healthFillBg)
            {
                // Option A: keep bg constant, only color text (comment this out)
                // levelBadgeBackground.color = Color.black;

                // Option B: tint bg slightly towards level color
                var bg = c; bg.a = 0.55f;
                healthFillBg.color = bg;
            }
        }

        Color GetLevelColor(int diff)
        {
            // diff = targetLevel - localLevel
            // Very low: more than 3 levels under (<= -4)
            if (diff <= -4) return levelGreyVeryLow;

            // Exactly 3 under
            if (diff == -3) return levelDarkGreenLow;

            // Slightly under (-2..-1)
            if (diff <= -1) return levelGreenSlightLow;

            // Equal or 1 up (0..+1)
            if (diff <= 1) return levelPaleBlueEqualOrUp1;

            // 2-3 up
            if (diff <= 3) return levelDarkBlueUp2to3;

            // 4-5 up
            if (diff <= 5) return levelOrangeUp4to5;

            // 6-9 up
            if (diff <= 9) return levelRedUp6to9;

            // 10+ up (skull)
            return levelSkullDark;
        }

        void ApplyNameColorNow()
        {
            if (!nameLabel) return;

            if (!colorNameByTag)
            {
                nameLabel.color = defaultNameColor;
                return;
            }

            nameLabel.color = GetNameColorForTarget();
        }

        Color GetNameColorForTarget()
        {
            // Walk up the hierarchy from the Health component, since tags are often set on the root.
            Transform cur = target ? target.transform : null;

            while (cur != null)
            {
                string t = cur.gameObject.tag;

                // NOTE: use string comparisons to avoid CompareTag() throwing if tags are not defined.
                if (t == "Enemy") return enemyNameColor;
                if (t == "Neutral") return neutralNameColor;
                if (t == "Friendly") return friendlyNameColor;
                if (t == "Player") return playerNameColor;

                cur = cur.parent;
            }

            return defaultNameColor;
        }


        static string ColorToHexRGB(Color c)
        {
            Color32 cc = c;
            return $"{cc.r:X2}{cc.g:X2}{cc.b:X2}";
        }

        VisibilityState GetEffectiveVisibility()
        {
            if (_isOwner && _useSelfOverride)
                return _selfVisibility;
            return GlobalVisibility;
        }

        void CycleGlobalVisibility()
        {
            GlobalVisibility = (VisibilityState)(((int)GlobalVisibility + 1) % 3);
            _useSelfOverride = false;
            ApplyVisibilityAll();
        }

        void CycleSelfVisibility()
        {
            _useSelfOverride = true;
            _selfVisibility = (VisibilityState)(((int)_selfVisibility + 1) % 3);
            ApplyVisibility();
        }

        static void ApplyVisibilityAll()
        {
            for (int i = 0; i < Instances.Count; i++)
            {
                var ui = Instances[i];
                if (ui != null)
                    ui.ApplyVisibility();
            }
        }

        bool EnsureOwnerCached()
        {
            if (_ownerChecked) return _isOwner;
            _ownerChecked = true;

            PlayerPersistence pp = nameSource;
            if (!pp && target)
                pp = target.GetComponentInParent<PlayerPersistence>();
            if (!pp)
                pp = GetComponentInParent<PlayerPersistence>();

            _isOwner = pp != null && pp.IsOwner;
            return _isOwner;
        }

        void OnValidate()
        {
            if (!Application.isPlaying) return;
            RefreshNow();
        }

        void OnEnable()
        {
            if (!Instances.Contains(this))
                Instances.Add(this);

            EnsureLocalLevelBound();
            RefreshLevelNow(true);
        }

        void OnDisable()
        {
            Instances.Remove(this);
        }

        void OnDestroy()
        {
            if (target != null && _subscribed)
                target.OnHealthChanged -= OnHP;

            if (nameSource != null && _nameSubscribed)
                nameSource.OnCharacterNameChanged -= OnNameChanged;
        }
    }
}

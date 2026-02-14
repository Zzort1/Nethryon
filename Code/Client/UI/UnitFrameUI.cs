using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Riviana.Client;
using System;
using Riviana.Client.Targeting;
using Riviana.Systems;
using Riviana.Client.Chat;
using Unity.Netcode;

namespace Riviana.Client.UI
{
    /// <summary>
    /// Manually-authored Unit Frame. Create the hierarchy in prefab/scene and wire references below.
    /// Portrait uses a CLONE rendered on the PortraitStage via PortraitCameraRig (stable, decoupled from live motion).
    /// </summary>
    public sealed class UnitFrameUI : MonoBehaviour, IPointerDownHandler
    {
        [Header("Portrait")]
        [SerializeField] private RawImage portraitImage;
        [SerializeField] private Image portraitFrame;



        [Header("Portrait Border")]
        [SerializeField] private Image portraitBorder;

        // Border sprites (author these in the project)
        [SerializeField] private Sprite friendlyBorder;
        [SerializeField] private Sprite neutralBorder;
        [SerializeField] private Sprite enemyBorder;
        [SerializeField] private Sprite eliteBorder;   // optional now
        [SerializeField] private Sprite rareBorder;    // optional now


        [Header("Labels")]
        [SerializeField] private TextMeshProUGUI nameLabel;
        [SerializeField] private TextMeshProUGUI levelLabel;

        [Header("Health")]
        [SerializeField] private Image healthFill;
        [SerializeField] private TextMeshProUGUI healthValue;

        [Header("XP (optional)")]
        [SerializeField] private GameObject xpRoot;
        [SerializeField] private Image xpFill;
        [SerializeField] private TextMeshProUGUI xpValue;

        [Header("Interaction")]
        [SerializeField] private Image background;

        [Header("Status Effects (Target)")]
        [SerializeField] private string statusEffectId = "spark_of_chaos";
        [SerializeField] private GameObject statusEffectRoot;
        [SerializeField] private Image statusEffectIcon;
        [SerializeField] private Image statusEffectRadial;
        [SerializeField] private TextMeshProUGUI statusEffectTimer;
        [SerializeField] private Vector2 statusEffectOffset = new Vector2(16f, 0f);
        [SerializeField] private Vector2 statusEffectSize = new Vector2(44f, 44f);

        [Header("Portrait Clone Rig (runtime)")]
        [SerializeField] private PortraitStage.Studio portraitStudio = PortraitStage.Studio.Player;
        [SerializeField] private float portraitBindTimeoutSeconds = 3f;

        private PortraitCameraRig _portraitRig;
        private Coroutine _portraitBindRoutine;

        private GameObject _boundTarget;
        private Health _health;
        private PlayerExperience _experience;
        private PlayerPersistence _persistence;
        private EnemyInit _enemyInit;
        private PlayerLifeCycle _lifeCycle;
        private Sprite _statusEffectSpriteCache;

        private void Awake()
        {
            EnsureBackgroundRaycastTarget();
        }

        public void Bind(GameObject target, bool showXp, Color tint)
        {
            Unbind();

            Debug.Log("BIND CALLED");

            _boundTarget = target;
            if (_boundTarget == null)
            {
                gameObject.SetActive(false);
                return;
            }

            gameObject.SetActive(true);

            _health = _boundTarget.GetComponentInParent<Health>()
                      ?? _boundTarget.GetComponentInChildren<Health>(true);
            _experience = _boundTarget.GetComponentInParent<PlayerExperience>()
                          ?? _boundTarget.GetComponentInChildren<PlayerExperience>(true);
            _persistence = _boundTarget.GetComponentInParent<PlayerPersistence>()
                           ?? _boundTarget.GetComponentInChildren<PlayerPersistence>(true);
            _enemyInit = _boundTarget.GetComponentInParent<EnemyInit>()
                         ?? _boundTarget.GetComponentInChildren<EnemyInit>(true);

            if (_health != null) _health.OnHealthChanged += OnHealthChanged;
            if (_health != null) _health.OnStatusEffectsChanged += OnStatusEffectsChanged;
            if (_experience != null) _experience.OnProgressChanged += OnProgressChanged;
            if (_persistence != null) _persistence.OnCharacterNameChanged += OnNameChanged;

            if (xpRoot != null)
                xpRoot.SetActive(showXp);

            ApplyTint(tint);
            UpdateStaticLabels();
            EnsureHealthFillConfigured();
            UpdateBars();
            EnsureStatusEffectUI();
            UpdateStatusEffectVisuals();
            SetupPortrait();
        }

        private void ApplyTint(Color tint)
        {
            // Keep your label tint behavior
            if (nameLabel != null) nameLabel.color = tint;
            if (levelLabel != null) levelLabel.color = tint;

            ApplyBorderVisuals();
        }

        private void ApplyBorderVisuals()
        {
            if (portraitBorder == null) return;

            // Default fallback
            Sprite chosen = friendlyBorder;

             Debug.Log("ApplyBorderVisuals");

            // 1) Elite/rare overrides (future-proof)
            var rarity = GetRarityTag(); // see helper below
            if (rarity == RarityTag.Elite && eliteBorder != null) chosen = eliteBorder;
            else if (rarity == RarityTag.Rare && rareBorder != null) chosen = rareBorder;

            // 2) Otherwise base disposition
            else
            {
                switch (GetDisposition())
                {
                    case Disposition.Enemy:
                        if (enemyBorder != null) chosen = enemyBorder;
                        break;
                    case Disposition.Neutral:
                        if (neutralBorder != null) chosen = neutralBorder;
                        break;
                    default:
                        if (friendlyBorder != null) chosen = friendlyBorder;
                        break;
                }
            }

            portraitBorder.sprite = chosen;
            portraitBorder.enabled = (chosen != null);
        }

        private enum Disposition { Friendly, Neutral, Enemy }
        private enum RarityTag { None, Rare, Elite }

        private Disposition GetDisposition()
        {
            if (_boundTarget == null) return Disposition.Friendly;

            // You already have a palette/layer concept. Use that if it’s reliable.
            // Example: enemy layer => enemy
            // If you have a Neutral layer, map that too.
            int layer = _boundTarget.layer;
            if (TargetingColorPalette.IsEnemyLayer(layer)) return Disposition.Enemy;
            if (TargetingColorPalette.IsFriendlyLayer(layer)) return Disposition.Friendly;
            Debug.Log("DISPOSITION CHECK");
            if (TargetingColorPalette.IsNeutralLayer(layer)) return Disposition.Neutral;
            return Disposition.Friendly;
        }

        private RarityTag GetRarityTag()
        {
            // Implement this using whatever you already have for enemy metadata.
            // Since I don't know your exact fields, below are safe defaults.

            if (_enemyInit == null) return RarityTag.None;

            // Option A: if EnemyInit exposes flags/enum (ideal)
            // if (_enemyInit.Snapshot.isElite) return RarityTag.Elite;
            // if (_enemyInit.Snapshot.isRare) return RarityTag.Rare;

            // Option B: tag/name convention (cheap, replace later)
            // string id = _enemyInit.enemyId ?? _boundTarget.name;
            // if (id.Contains("Elite", StringComparison.OrdinalIgnoreCase)) return RarityTag.Elite;
            // if (id.Contains("Rare", StringComparison.OrdinalIgnoreCase)) return RarityTag.Rare;

            return RarityTag.None;
        }
        private void UpdateStaticLabels()
        {
            if (nameLabel != null)
            {
                if (_persistence != null)
                    nameLabel.text = _persistence.CharacterName;
                else if (_enemyInit != null)
                {
                    string displayName = null;
                    string enemyId = _enemyInit.enemyId;
                    if (!string.IsNullOrEmpty(enemyId))
                    {
                        var db = JsonGameDatabase.Instance;
                        var cfg = db ? db.EnemyOrNull(enemyId) : null;
                        if (!string.IsNullOrEmpty(cfg?.name))
                            displayName = cfg.name;
                    }

                    if (string.IsNullOrEmpty(displayName))
                    {
                        var rawName = string.IsNullOrEmpty(enemyId) ? _boundTarget.name : enemyId;
                        displayName = rawName.Replace('_', ' ');
                    }

                    nameLabel.text = displayName;
                }
                else
                    nameLabel.text = _boundTarget.name;
            }

            if (levelLabel != null)
            {
                int level = 1;
                if (_experience != null) level = _experience.Level;
                else if (_enemyInit != null) level = _enemyInit.Snapshot.level;
                levelLabel.text = level.ToString();
            }
        }

        private void UpdateBars()
        {
            EnsureHealthFillConfigured();
            if (_health != null && healthFill != null)
            {
                float max = Mathf.Max(1f, _health.Max);
                float cur = Mathf.Clamp(_health.Current, 0f, max);
                SetHealthFill(cur / max);

                if (healthValue != null)
                    healthValue.text = $"{Mathf.RoundToInt(cur)}/{Mathf.RoundToInt(max)}";
            }

            if (_experience != null && xpFill != null)
            {
                float xpMax = Mathf.Max(1f, _experience.XpToNext);
                float xp = Mathf.Clamp(_experience.Xp, 0f, xpMax);
                xpFill.fillAmount = xp / xpMax;

                if (xpValue != null)
                {
                    int pct = Mathf.RoundToInt((xp / xpMax) * 100f);
                    xpValue.text = $"{Mathf.RoundToInt(xp)}/{Mathf.RoundToInt(xpMax)} ({pct}%)";
                }
            }
        }

        private void Update()
        {
            if (_boundTarget == null || statusEffectRoot == null)
                return;

            UpdateStatusEffectVisuals();
        }

        private void EnsureStatusEffectUI()
        {
            if (statusEffectRoot != null || portraitStudio != PortraitStage.Studio.Target)
                return;

            statusEffectRoot = new GameObject("StatusEffect_SparkOfChaos");
            statusEffectRoot.transform.SetParent(transform, false);
            var rootRect = statusEffectRoot.AddComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(1f, 0.5f);
            rootRect.anchorMax = new Vector2(1f, 0.5f);
            rootRect.pivot = new Vector2(0f, 0.5f);
            rootRect.anchoredPosition = statusEffectOffset;
            rootRect.sizeDelta = statusEffectSize;

            var iconObj = new GameObject("Icon");
            iconObj.transform.SetParent(statusEffectRoot.transform, false);
            var iconRect = iconObj.AddComponent<RectTransform>();
            iconRect.anchorMin = Vector2.zero;
            iconRect.anchorMax = Vector2.one;
            iconRect.offsetMin = Vector2.zero;
            iconRect.offsetMax = Vector2.zero;
            statusEffectIcon = iconObj.AddComponent<Image>();
            statusEffectIcon.raycastTarget = false;

            var radialObj = new GameObject("CooldownRadial");
            radialObj.transform.SetParent(statusEffectRoot.transform, false);
            var radialRect = radialObj.AddComponent<RectTransform>();
            radialRect.anchorMin = Vector2.zero;
            radialRect.anchorMax = Vector2.one;
            radialRect.offsetMin = Vector2.zero;
            radialRect.offsetMax = Vector2.zero;
            statusEffectRadial = radialObj.AddComponent<Image>();
            statusEffectRadial.raycastTarget = false;
            statusEffectRadial.type = Image.Type.Filled;
            statusEffectRadial.fillMethod = Image.FillMethod.Radial360;
            statusEffectRadial.fillOrigin = 2;
            statusEffectRadial.fillClockwise = false;
            statusEffectRadial.color = new Color(0f, 0f, 0f, 0.55f);

            var timerObj = new GameObject("Timer");
            timerObj.transform.SetParent(statusEffectRoot.transform, false);
            var timerRect = timerObj.AddComponent<RectTransform>();
            timerRect.anchorMin = Vector2.zero;
            timerRect.anchorMax = Vector2.one;
            timerRect.offsetMin = Vector2.zero;
            timerRect.offsetMax = Vector2.zero;
            statusEffectTimer = timerObj.AddComponent<TextMeshProUGUI>();
            statusEffectTimer.alignment = TextAlignmentOptions.Center;
            statusEffectTimer.fontSize = 18f;
            statusEffectTimer.raycastTarget = false;
            if (TMP_Settings.defaultFontAsset != null)
                statusEffectTimer.font = TMP_Settings.defaultFontAsset;
        }

        private void UpdateStatusEffectVisuals()
        {
            if (statusEffectRoot == null)
                return;

            if (_health == null || string.IsNullOrWhiteSpace(statusEffectId))
            {
                statusEffectRoot.SetActive(false);
                return;
            }

            if (!_health.TryGetStatusEffect(statusEffectId, out var status))
            {
                statusEffectRoot.SetActive(false);
                return;
            }

            statusEffectRoot.SetActive(true);

            if (_statusEffectSpriteCache == null)
            {
                var cfg = JsonGameDatabase.Instance != null
                    ? JsonGameDatabase.Instance.AbilityOrNull(statusEffectId)
                    : null;
                if (cfg != null && !string.IsNullOrWhiteSpace(cfg.iconResourcePath))
                    _statusEffectSpriteCache = Resources.Load<Sprite>(cfg.iconResourcePath);
            }

            if (statusEffectIcon != null)
            {
                statusEffectIcon.sprite = _statusEffectSpriteCache;
                statusEffectIcon.enabled = _statusEffectSpriteCache != null;
            }

            if (statusEffectRadial != null && _statusEffectSpriteCache != null && statusEffectRadial.sprite == null)
                statusEffectRadial.sprite = _statusEffectSpriteCache;

            double now = NowServerTime();
            float remaining = Mathf.Max(0f, (float)(status.EndTime - now));
            float duration = Mathf.Max(0.05f, status.Duration);
            float fraction = Mathf.Clamp01(remaining / duration);

            if (statusEffectRadial != null)
                statusEffectRadial.fillAmount = fraction;

            if (statusEffectTimer != null)
            {
                statusEffectTimer.enabled = true;
                statusEffectTimer.text = remaining >= 1f
                    ? Mathf.CeilToInt(remaining).ToString()
                    : remaining.ToString("0.0");
            }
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

        private void SetupPortrait()
        {
            if (portraitImage == null || _boundTarget == null) return;

            PortraitStage.Ensure();

            if (_portraitRig == null)
            {
                // Create rig under the chosen studio (NOT under the UI transform)
                var rigObj = new GameObject($"{name}_PortraitRig");
                rigObj.hideFlags = HideFlags.DontSave;
                rigObj.transform.SetParent(PortraitStage.GetRigsRoot(portraitStudio), false);

                _portraitRig = rigObj.AddComponent<PortraitCameraRig>();
                _portraitRig.SetStudio(portraitStudio);
            }
            else
            {
                _portraitRig.SetStudio(portraitStudio);
            }

            if (_portraitBindRoutine != null)
                StopCoroutine(_portraitBindRoutine);

            _portraitBindRoutine = StartCoroutine(BindPortraitWhenReady());
        }


        private IEnumerator BindPortraitWhenReady()
        {
            float timeout = Mathf.Max(0.25f, portraitBindTimeoutSeconds);
            float start = Time.unscaledTime;
            var life = _boundTarget != null
                ? _boundTarget.GetComponentInParent<PlayerLifeCycle>()
                  ?? _boundTarget.GetComponentInChildren<PlayerLifeCycle>(true)
                : null;
            bool waitingForReady = life != null && !life.Ready.Value;
            _lifeCycle = life;
            if (_lifeCycle != null)
                _lifeCycle.State.OnValueChanged += OnLifeStateChanged;

            while (Time.unscaledTime - start < timeout)
            {
                if (_boundTarget == null) yield break;

                if (life != null && !life.Ready.Value)
                {
                    waitingForReady = true;
                    yield return null;
                    continue;
                }

                if (waitingForReady)
                {
                    start = Time.unscaledTime;
                    waitingForReady = false;
                }

                // Wait until the visual model we will clone is ready and has an enabled renderer.
                bool allowInactiveModel = life != null && life.State.Value == PlayerLifeCycle.LifeState.Ghost;
                Transform portraitRoot = ResolvePortraitRoot(life);
                Transform modelRoot = FindModelRoot(portraitRoot, allowInactiveModel);
                if (modelRoot != null && HasAnyEnabledRenderer(modelRoot, allowInactiveModel))
                {
                    _portraitRig.Bind(portraitRoot);
                    UpdatePortraitGhostState(_lifeCycle != null ? _lifeCycle.State.Value : PlayerLifeCycle.LifeState.Alive);

                    portraitImage.texture = _portraitRig.RenderTexture;
                    portraitImage.color = Color.white;
                    yield break;
                }

                yield return null;
            }

            Debug.LogWarning($"[UnitFrameUI] Portrait bind timed out for '{_boundTarget.name}'. Model not ready/active.");
        }

        private Transform ResolvePortraitRoot(PlayerLifeCycle life)
        {
            if (life != null && life.PortraitSourceRoot != null)
                return life.PortraitSourceRoot;

            return _boundTarget != null ? _boundTarget.transform : null;
        }

        private Transform FindModelRoot(Transform root, bool allowInactive)
        {
            // Prefer exact names you already use in PortraitCameraRig.
            Transform m =
                FindByExactName(root, "BaseModel") ??
                FindByExactName(root, "EnemyModel");

            if (m != null && (allowInactive || m.gameObject.activeInHierarchy))
                return m;

            // Fallback: if skinned mesh exists and is active
            var smr = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr != null && (allowInactive || smr.gameObject.activeInHierarchy))
                return smr.transform.root;

            return null;
        }

        private static Transform FindByExactName(Transform root, string name)
        {
            if (root == null || string.IsNullOrWhiteSpace(name)) return null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t != null && string.Equals(t.name, name, StringComparison.Ordinal))
                    return t;
            return null;
        }

        private static bool HasAnyEnabledRenderer(Transform root, bool allowInactive)
        {
            if (root == null) return false;
            var rs = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++)
                if (rs[i] != null && rs[i].enabled && (allowInactive || rs[i].gameObject.activeInHierarchy))
                    return true;
            return false;
        }

        private void OnLifeStateChanged(PlayerLifeCycle.LifeState previous, PlayerLifeCycle.LifeState current)
        {
            UpdatePortraitGhostState(current);
        }

        private void UpdatePortraitGhostState(PlayerLifeCycle.LifeState state)
        {
            if (_portraitRig == null) return;

            bool isGhost = state == PlayerLifeCycle.LifeState.Ghost;
            if (_lifeCycle != null && _lifeCycle.GhostVisualsEnabled)
                _portraitRig.SetGhostVisuals(isGhost, _lifeCycle.GhostVisualAlpha);
            else
                _portraitRig.SetGhostVisuals(isGhost);
        }


        private void OnHealthChanged(float cur, float max) => UpdateBars();
        private void OnProgressChanged(int level, int xp, int xpToNext)
        {
            UpdateStaticLabels();
            UpdateBars();
        }
        private void OnNameChanged(string name) => UpdateStaticLabels();
        private void OnStatusEffectsChanged() => UpdateStatusEffectVisuals();

        public void Unbind()
        {
            if (_lifeCycle != null)
                _lifeCycle.State.OnValueChanged -= OnLifeStateChanged;

            if (_health != null) _health.OnHealthChanged -= OnHealthChanged;
            if (_health != null) _health.OnStatusEffectsChanged -= OnStatusEffectsChanged;
            if (_experience != null) _experience.OnProgressChanged -= OnProgressChanged;
            if (_persistence != null) _persistence.OnCharacterNameChanged -= OnNameChanged;

            _health = null;
            _experience = null;
            _persistence = null;
            _enemyInit = null;
            _lifeCycle = null;
            _boundTarget = null;

            if (xpRoot != null)
                xpRoot.SetActive(false);

            if (_portraitBindRoutine != null)
            {
                StopCoroutine(_portraitBindRoutine);
                _portraitBindRoutine = null;
            }

            // Clear clone (keeps RT/camera alive; avoids warning)
            if (_portraitRig != null)
                _portraitRig.Clear();

            if (portraitImage != null)
                portraitImage.texture = null;
        }

        private double NowServerTime()
        {
            return NetworkManager.Singleton != null
                ? NetworkManager.Singleton.ServerTime.Time
                : Time.unscaledTimeAsDouble;
        }


        private void OnDisable() => Unbind();

        private void OnDestroy()
        {
            // Rig lives under PortraitStage. Clean it up when this frame is destroyed.
            if (_portraitRig != null)
                Destroy(_portraitRig.gameObject);
        }

        private void EnsureBackgroundRaycastTarget()
        {
            if (background == null)
                background = GetComponent<Image>();
            if (background == null)
                background = gameObject.AddComponent<Image>();

            background.color = new Color(0f, 0f, 0f, 0f);
            background.raycastTarget = true;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Right) return;
            if (_boundTarget == null) return;

            var persistence = _boundTarget.GetComponentInParent<PlayerPersistence>();
            if (persistence == null) return;

            var chatUI = FindFirstObjectByType<ChatUIController>(FindObjectsInactive.Include);
            if (chatUI == null) return;

            chatUI.TryShowContextMenuForTarget(_boundTarget, eventData.position);
        }
    }
}

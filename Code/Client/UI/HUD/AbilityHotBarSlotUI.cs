using System;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Riviana.Systems;   // JsonGameDatabase
using Riviana.Domain;    // AbilityConfig

namespace Riviana.Client.UI
{
    public sealed class AbilityHotBarSlotUI :
        MonoBehaviour,
        IPointerClickHandler,
        IPointerEnterHandler,
        IPointerExitHandler
    {
        [Header("Identity")]
        [SerializeField] private AbilityTrigger trigger;
        [SerializeField] private string abilityId; // e.g. "lightning_bolt"

        [Header("UI Refs")]
        [SerializeField] private Image iconImage;
        [SerializeField] private Image cooldownFillImage;          // Image Type = Filled
        [SerializeField] private Image cooldownProgressCircle;     // Image Type = Filled (Radial 360)
        [SerializeField] private TMP_Text cooldownText;            // optional

        [Header("Click")]
        [SerializeField] private bool allowClickToCast = true;

        [Header("Tooltip")]
        [SerializeField] private bool enableTooltip = true;
        [SerializeField] private float tooltipHoverDelaySeconds = 0.01f;

        [Header("Target Range")]
        [SerializeField] private bool greyOutWhenOutOfRange = true;
        [SerializeField] private Color inRangeColor = Color.white;
        [SerializeField] private Color outOfRangeColor = new Color(1f, 1f, 1f, 0.35f);

        [Header("Binding (fix first-keyboard-cast issue)")]
        [SerializeField] private float rebindIntervalSeconds = 0.25f;

        private PlayerAbilityNet _net;
        private AbilityLoadout _loadout;

        private bool _cooldownActive;
        private double _readyAtServerTime;
        private float _cooldownSeconds;

        private float _nextRebindAtUnscaled;

        private bool _hovering;
        private Coroutine _hoverCo;

        public string AbilityId => abilityId;
        public AbilityTrigger Trigger => trigger;
        public Image IconImage => iconImage;

        private void Start()
        {
            TryBindOwnerNet();
            ApplyCooldownVisuals(0f, 0f, active: false);
            ForceCooldownFillSettings();
            ApplyRangeVisuals();
        }

        private void ForceCooldownFillSettings()
        {
            if (cooldownFillImage != null)
                cooldownFillImage.fillClockwise = false;

            if (cooldownProgressCircle != null)
                cooldownProgressCircle.fillClockwise = false;
        }

        private void OnEnable()
        {
            TryBindOwnerNet();
            ForceCooldownFillSettings();
        }

        private void OnDisable()
        {
            if (_net != null)
                _net.OwnerCooldownReadyAt -= OnOwnerCooldownReadyAt;

            StopHoverCoroutine();
            HideTooltip();
        }

        private void Update()
        {
            // Rebind until found
            if (_net == null || !_net.IsOwner || !_net.IsClient)
            {
                if (Time.unscaledTime >= _nextRebindAtUnscaled)
                {
                    _nextRebindAtUnscaled = Time.unscaledTime + Mathf.Max(0.05f, rebindIntervalSeconds);
                    TryBindOwnerNet();
                }
            }

            // Catch-up pull if we missed first event
            if (!_cooldownActive && _net != null && !string.IsNullOrWhiteSpace(abilityId))
            {
                if (_net.TryGetOwnerCooldown(abilityId, out var readyAt, out var cdSec))
                {
                    double rem = readyAt - NowServerTime();
                    if (rem > 0.001)
                    {
                        _readyAtServerTime = readyAt;
                        _cooldownSeconds = Mathf.Max(0.01f, cdSec);
                        _cooldownActive = true;
                    }
                }
            }

            ApplyRangeVisuals();

            if (!_cooldownActive)
                return;

            double now = NowServerTime();
            double remaining = _readyAtServerTime - now;

            if (remaining <= 0.001)
            {
                _cooldownActive = false;
                ApplyCooldownVisuals(0f, 0f, active: false);
                return;
            }

            float remF = (float)remaining;
            float fractionRemaining01 =
                (_cooldownSeconds > 0.0001f) ? Mathf.Clamp01(remF / _cooldownSeconds) : 1f;

            ApplyCooldownVisuals(remF, fractionRemaining01, active: true);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (!allowClickToCast)
                return;

            if (eventData.button != PointerEventData.InputButton.Left)
                return;

            // If this slot is "empty", do not cast.
            if (trigger == AbilityTrigger.None || string.IsNullOrWhiteSpace(abilityId))
                return;

            TryBindOwnerNet();
            if (_net == null)
                return;

            _net.LocalRequestCast(trigger);
        }


        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!enableTooltip) return;

            _hovering = true;
            StopHoverCoroutine();
            _hoverCo = StartCoroutine(HoverDelayThenShow(eventData));
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovering = false;
            StopHoverCoroutine();
            HideTooltip();
        }

        private System.Collections.IEnumerator HoverDelayThenShow(PointerEventData eventData)
        {
            float t = 0f;
            while (t < tooltipHoverDelaySeconds)
            {
                if (!_hovering) yield break;
                t += Time.unscaledDeltaTime;
                yield return null;
            }

            if (!_hovering) yield break;

            string tip = BuildTooltipText();
            if (AbilityTooltipUI.Instance != null)
                // AbilityTooltipUI.Instance.Show(tip, eventData.position);
                AbilityTooltipUI.Instance.Show(tip);
        }

        private void StopHoverCoroutine()
        {
            if (_hoverCo != null)
            {
                StopCoroutine(_hoverCo);
                _hoverCo = null;
            }
        }

        private void HideTooltip()
        {
            if (AbilityTooltipUI.Instance != null)
                AbilityTooltipUI.Instance.Hide();
        }

        private string BuildTooltipText()
        {
            // ---- base from JSON ----
            AbilityConfig cfg = JsonGameDatabase.Instance != null
                ? JsonGameDatabase.Instance.AbilityOrNull(abilityId)
                : null;

            string name = cfg != null && !string.IsNullOrWhiteSpace(cfg.name) ? cfg.name : abilityId;

            string dmgType = cfg != null ? cfg.damageType : "?";
            float baseDmg = cfg != null ? cfg.baseDamage : 0f;
            float apScale = cfg != null ? cfg.apScale : 0f;
            float critBonus = cfg != null ? cfg.critChanceBonus : 0f;
            float projSpeed = cfg != null ? cfg.projectileSpeed : 0f;
            float cd = cfg != null ? cfg.cooldown : 0f;

            // ---- extras from handler fields (reflection) ----
            // Looks for Vector2 fields named critRandMulRange / nonCritRandMulRange (public or private)
            Vector2? critMul = TryGetVector2FieldFromHandler("critRandMulRange");
            Vector2? nonCritMul = TryGetVector2FieldFromHandler("nonCritRandMulRange");

            // TMP rich text
            string s =
                $"<b>{name}</b>\n" +
                $"<color=#B0B0B0>{dmgType}</color>\n\n" +
                $"<b>Base Damage:</b> {baseDmg:0.##}\n" +
                $"<b>AP Scale:</b> {apScale:0.##}\n" +
                $"<b>Crit Bonus:</b> {critBonus * 100f:0.#}%\n" +
                $"<b>Projectile Speed:</b> {projSpeed:0.##}\n" +
                $"<b>Cooldown:</b> {cd:0.##}s";

            if (nonCritMul.HasValue || critMul.HasValue)
            {
                s += "\n\n<b>Damage Variance:</b>\n";
                if (nonCritMul.HasValue)
                    s += $"Non-crit: {nonCritMul.Value.x:0.##}–{nonCritMul.Value.y:0.##}x\n";
                if (critMul.HasValue)
                    s += $"Crit: {critMul.Value.x:0.##}–{critMul.Value.y:0.##}x\n";
            }

            return s;
        }

        private Vector2? TryGetVector2FieldFromHandler(string fieldName)
        {
            TryBindOwnerNet();
            if (_net == null) return null;

            // We want the handler for THIS abilityId.
            // Easiest: ask loadout slots on the net instance.
            var loadout = _net.GetComponentInChildren<AbilityLoadout>(true);
            if (loadout == null) return null;

            var slots = loadout.Slots;
            for (int i = 0; i < slots.Count; i++)
            {
                if (!string.Equals(slots[i].abilityId, abilityId, StringComparison.Ordinal))
                    continue;

                var mb = slots[i].handler;
                if (mb == null) return null;

                var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var f = mb.GetType().GetField(fieldName, flags);
                if (f == null || f.FieldType != typeof(Vector2)) return null;

                return (Vector2)f.GetValue(mb);
            }

            return null;
        }

        private void OnOwnerCooldownReadyAt(string id, double readyAtServerTime, float cooldownSeconds)
        {
            if (!string.Equals(id, abilityId, StringComparison.Ordinal))
                return;

            _readyAtServerTime = readyAtServerTime;
            _cooldownSeconds = Mathf.Max(0.01f, cooldownSeconds);
            _cooldownActive = true;
        }

        private void TryBindOwnerNet()
        {
            if (_net != null && _net.IsOwner && _net.IsClient)
                return;

            var found = FindOwnerNet();
            if (found == null)
                return;

            if (_net != null)
                _net.OwnerCooldownReadyAt -= OnOwnerCooldownReadyAt;

            _net = found;
            _net.OwnerCooldownReadyAt -= OnOwnerCooldownReadyAt;
            _net.OwnerCooldownReadyAt += OnOwnerCooldownReadyAt;
            _loadout = null;

            // Pull current state if already in cooldown
            if (!string.IsNullOrWhiteSpace(abilityId) &&
                _net.TryGetOwnerCooldown(abilityId, out var readyAt, out var cdSec))
            {
                _readyAtServerTime = readyAt;
                _cooldownSeconds = Mathf.Max(0.01f, cdSec);

                double rem = _readyAtServerTime - NowServerTime();
                _cooldownActive = rem > 0.001;
            }
        }

        private PlayerAbilityNet FindOwnerNet()
        {
#if UNITY_2023_1_OR_NEWER || UNITY_2022_2_OR_NEWER
            var all = UnityEngine.Object.FindObjectsByType<PlayerAbilityNet>(FindObjectsSortMode.None);
#else
            var all = UnityEngine.Object.FindObjectsOfType<PlayerAbilityNet>();
#endif
            for (int i = 0; i < all.Length; i++)
            {
                var n = all[i];
                if (n != null && n.IsOwner && n.IsClient)
                    return n;
            }
            return null;
        }

        private double NowServerTime()
        {
            return (Unity.Netcode.NetworkManager.Singleton != null)
                ? Unity.Netcode.NetworkManager.Singleton.ServerTime.Time
                : Time.unscaledTimeAsDouble;
        }

        private AbilityLoadout GetLoadout()
        {
            if (_loadout != null)
                return _loadout;

            if (_net == null)
                return null;

            _loadout = _net.GetComponentInChildren<AbilityLoadout>(true);
            return _loadout;
        }

        private void ApplyRangeVisuals()
        {
            if (!greyOutWhenOutOfRange || iconImage == null)
                return;

            if (string.IsNullOrWhiteSpace(abilityId))
            {
                iconImage.color = inRangeColor;
                return;
            }

            TryBindOwnerNet();
            var loadout = GetLoadout();
            if (loadout == null)
            {
                iconImage.color = inRangeColor;
                return;
            }

            bool inRange = loadout.ClientHasSelectedTargetInRangeForTrigger(trigger);
            iconImage.color = inRange ? inRangeColor : outOfRangeColor;
        }

        private void ApplyCooldownVisuals(float remainingSeconds, float fractionRemaining01, bool active)
        {
            if (cooldownFillImage != null)
            {
                cooldownFillImage.enabled = active;
                cooldownFillImage.fillAmount = active ? Mathf.Clamp01(fractionRemaining01) : 0f;
            }

            if (cooldownProgressCircle != null)
            {
                cooldownProgressCircle.enabled = active;
                cooldownProgressCircle.fillAmount = active ? Mathf.Clamp01(fractionRemaining01) : 0f;
            }

            if (cooldownText != null)
            {
                if (!active)
                {
                    cooldownText.enabled = false;
                    cooldownText.text = "";
                }
                else
                {
                    cooldownText.enabled = true;
                    cooldownText.text = (remainingSeconds < 1f)
                        ? remainingSeconds.ToString("0.0")
                        : Mathf.CeilToInt(remainingSeconds).ToString();
                }
            }
        }

        public void SetAbilityId(string newAbilityId)
        {
            // If ability changes (or cleared), hard reset cooldown UI/state first.
            if (!string.Equals(abilityId, newAbilityId, StringComparison.Ordinal))
                ResetCooldownStateAndUI();

            abilityId = newAbilityId;

            // If now empty, keep visuals cleared and do not do range/cooldown logic.
            if (string.IsNullOrWhiteSpace(abilityId))
            {
                ApplyRangeVisuals(); // will restore inRangeColor etc if you want; optional
                return;
            }

            // If we already have owner net, pull current cooldown state for the new ability immediately.
            TryBindOwnerNet();
            if (_net != null && _net.TryGetOwnerCooldown(abilityId, out var readyAt, out var cdSec))
            {
                _readyAtServerTime = readyAt;
                _cooldownSeconds = Mathf.Max(0.01f, cdSec);
                double rem = _readyAtServerTime - NowServerTime();
                _cooldownActive = rem > 0.001;
                if (_cooldownActive)
                {
                    float remF = (float)rem;
                    float frac = (_cooldownSeconds > 0.0001f) ? Mathf.Clamp01(remF / _cooldownSeconds) : 1f;
                    ApplyCooldownVisuals(remF, frac, active: true);
                }
                else
                {
                    ApplyCooldownVisuals(0f, 0f, active: false);
                }
            }

            ApplyRangeVisuals();
        }

        private void ResetCooldownStateAndUI()
        {
            _cooldownActive = false;
            _readyAtServerTime = 0;
            _cooldownSeconds = 0;
            ApplyCooldownVisuals(0f, 0f, active: false);
        }


        public void SetTrigger(AbilityTrigger newTrigger)
        {
            trigger = newTrigger;
            ApplyRangeVisuals();
        }

        public void ConfigureSlot(string newAbilityId, AbilityTrigger newTrigger)
        {
            abilityId = newAbilityId;
            trigger = newTrigger;
            ApplyRangeVisuals();
        }

        public void ConfigureUI(Image iconImage, Image cooldownFillImage, Image cooldownProgressCircle, TMP_Text cooldownText)
        {
            this.iconImage = iconImage;
            this.cooldownFillImage = cooldownFillImage;
            this.cooldownProgressCircle = cooldownProgressCircle;
            this.cooldownText = cooldownText;
        }
    }
}

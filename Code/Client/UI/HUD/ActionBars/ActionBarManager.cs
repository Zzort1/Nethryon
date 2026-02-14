using System;
using System.Collections.Generic;
using TMPro;
using Riviana.Client;
using Riviana.Client.Input;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Riviana.Client.UI
{
    public sealed class ActionBarManager : MonoBehaviour
    {
        [Header("Layout")]
        [SerializeField] private RectTransform barsRoot;
        [SerializeField] private ActionBarRowUI barRowPrefab;
        [SerializeField] private ActionBarSlotUI slotPrefab;
        [SerializeField, Range(1, 15)] private int maxBars = 15;
        [SerializeField, Range(1, 10)] private int slotsPerBar = 10;
        [SerializeField] private Sprite emptySlotSprite;
        [SerializeField] private bool buildOnAwake = true;

        [Header("Drag Visuals")]
        [SerializeField] private Canvas dragCanvas;
        [SerializeField] private Image dragGhostImage;

        private readonly List<ActionBarRowUI> _bars = new();
        private readonly Dictionary<string, ActionBarSlotUI> _keybindLookup = new(StringComparer.Ordinal);

        private ActionBarSlotUI _hoveredSlot;
        private ActionBarSlotUI _draggingSlot;

        private RectTransform _dragGhostRect;
        private CanvasGroup _dragGhostGroup;
        private Canvas _ghostCanvas; // ensures ghost is always on top

        private PlayerAbilityNet _net;
        private AbilityLoadout _loadout;

        private readonly List<AbilityTrigger> _defaultTriggerOrder = new();
        private bool _applyDefaultTriggerOrder;

        private bool _layoutWindowOpen;

        public bool IsLocked { get; private set; } = true;
        public bool RebindModeEnabled { get; private set; }
        public ActionBarSlotUI DraggingSlot => _draggingSlot;

        public IReadOnlyList<ActionBarRowUI> Bars => _bars;
        public int CurrentBarCount => _bars.Count;

        public event Action BarsChanged;

        private bool _seededDefaultBar1;

        // AbilityId -> Sprite (cached from JSON iconResourcePath -> Resources.Load)
        private readonly Dictionary<string, Sprite> _abilityIconCache = new(StringComparer.OrdinalIgnoreCase);

        // Input block snapshots (restore only what we changed)
        private bool _layoutBlockActive;

        private struct CameraActionSnapshot
        {
            public bool look, orbit, aim, zoom;
        }

        [Header("Drag Lock")]
        [SerializeField] private bool requireShiftToDrag = true;

        private bool _shiftDown;
        private bool _dragInProgress;


        private CameraActionSnapshot _cameraBeforeLayout;

        // UI pointer capture (block camera whenever a click starts on action bar UI)
        private bool _uiPointerCaptureActive;

        // Unified camera block (ref-counted) so UI-capture and drag don't stomp each other
        private int _cameraBlockRefs;
        private CameraActionSnapshot _cameraBeforeAnyBlock;
        private bool _cameraSnapshotValid;

        private void Awake()
        {
            if (buildOnAwake)
                BuildBars();
        }

        private void Start()
        {
            EnsureBarsInitialized();
            TrySeedDefaultBar1();

            TryBindOwner();
            EnsureDragGhost();
        }

        private void Update()
        {
            EnsureBarsInitialized();
            TryBindOwner();

            // If user pressed on the action bar and released outside UI, we may not get PointerUp.
            // This ensures camera unlocks as soon as LMB is actually released.
            if (_uiPointerCaptureActive)
            {
                var mouse = Mouse.current;
                if (mouse == null || mouse.leftButton == null || !mouse.leftButton.isPressed)
                    EndUiPointerCapture();
            }

            UpdateShiftLockState();

            UpdateDragGhostPosition();

            if (RebindModeEnabled)
            {
                HandleRebindInput();
                return;
            }

            HandleKeybindCasts();
        }


        public void Configure(
            RectTransform barsRoot,
            ActionBarRowUI rowPrefab,
            ActionBarSlotUI slotPrefab,
            Sprite emptySprite,
            Canvas dragCanvas,
            int maxBarsOverride,
            int slotsPerBarOverride)
        {
            this.barsRoot = barsRoot;
            this.barRowPrefab = rowPrefab;
            this.slotPrefab = slotPrefab;
            this.emptySlotSprite = emptySprite;
            this.dragCanvas = dragCanvas;

            maxBars = Mathf.Clamp(maxBarsOverride, 1, 15);
            slotsPerBar = Mathf.Clamp(slotsPerBarOverride, 1, 10);

            buildOnAwake = false;
            BuildBars();
        }

        private void UpdateShiftLockState()
        {
            if (!requireShiftToDrag)
            {
                if (IsLocked) SetLocked(false);
                return;
            }

            bool shiftHeld =
                (Keyboard.current?.leftShiftKey?.isPressed ?? false) ||
                (Keyboard.current?.rightShiftKey?.isPressed ?? false);

            if (_dragInProgress)
                return;

            if (shiftHeld != _shiftDown)
            {
                _shiftDown = shiftHeld;
                SetLocked(!shiftHeld); // Shift held => unlocked => drag allowed
            }

        }

        private Sprite GetIconForAbility(string abilityId)
        {
            if (string.IsNullOrWhiteSpace(abilityId))
                return null;

            if (_abilityIconCache.TryGetValue(abilityId, out var cached))
                return cached;

            var db = Riviana.Systems.JsonGameDatabase.Instance;
            var cfg = db != null ? db.AbilityOrNull(abilityId) : null;

            if (cfg == null || string.IsNullOrWhiteSpace(cfg.iconResourcePath))
            {
                _abilityIconCache[abilityId] = null;
                return null;
            }

            var sprite = Resources.Load<Sprite>(cfg.iconResourcePath);
            _abilityIconCache[abilityId] = sprite;
            return sprite;
        }

        public void BeginUiPointerCapture()
        {
            if (_uiPointerCaptureActive)
                return;

            _uiPointerCaptureActive = true;

            // Block camera immediately so leaving UI doesn't rotate
            AcquireCameraBlock();
        }

        public void EndUiPointerCapture()
        {
            if (!_uiPointerCaptureActive)
                return;

            _uiPointerCaptureActive = false;

            // Only restore if nothing else is holding a camera block
            ReleaseCameraBlock();
        }

        private void AcquireCameraBlock()
        {
            if (_layoutBlockActive) // layout owns camera blocking
                return;

            var svc = InputService.I;
            if (svc == null || svc.Actions == null)
                return;

            var player = svc.Actions.Player;

            if (_cameraBlockRefs == 0)
            {
                _cameraBeforeAnyBlock = new CameraActionSnapshot
                {
                    look = player.Look?.enabled ?? false,
                    orbit = player.CameraOrbit?.enabled ?? false,
                    aim = player.CameraAim?.enabled ?? false,
                    zoom = player.Zoom?.enabled ?? false
                };
                _cameraSnapshotValid = true;

                player.Look?.Disable();
                player.CameraOrbit?.Disable();
                player.CameraAim?.Disable();
                player.Zoom?.Disable();
            }

            _cameraBlockRefs++;
        }

        private void ReleaseCameraBlock()
        {
            if (_layoutBlockActive)
                return;

            if (_cameraBlockRefs <= 0)
            {
                _cameraBlockRefs = 0;
                return;
            }

            _cameraBlockRefs--;
            if (_cameraBlockRefs > 0)
                return;

            var svc = InputService.I;
            if (svc == null || svc.Actions == null || !_cameraSnapshotValid)
                return;

            var player = svc.Actions.Player;

            if (_cameraBeforeAnyBlock.look) player.Look?.Enable();
            if (_cameraBeforeAnyBlock.orbit) player.CameraOrbit?.Enable();
            if (_cameraBeforeAnyBlock.aim) player.CameraAim?.Enable();
            if (_cameraBeforeAnyBlock.zoom) player.Zoom?.Enable();

            _cameraSnapshotValid = false;
        }


        public void EnsureBarsInitialized()
        {
            if (_bars.Count > 0)
                return;

            // If bars are already in the scene (prebuilt), adopt them.
            if (barsRoot != null)
            {
                var existing = barsRoot.GetComponentsInChildren<ActionBarRowUI>(true);
                if (existing != null && existing.Length > 0)
                {
                    _bars.Clear();
                    _bars.AddRange(existing);

                    RefreshKeybindLookup();
                    BarsChanged?.Invoke();
                    return;
                }
            }

            BuildBars();
            BarsChanged?.Invoke();
        }

        public void SetBarCount(int desiredCount)
        {
            desiredCount = Mathf.Clamp(desiredCount, 1, maxBars);

            EnsureBarsInitialized();

            if (desiredCount == _bars.Count)
                return;

            while (_bars.Count < desiredCount)
            {
                if (barsRoot == null || barRowPrefab == null || slotPrefab == null)
                    break;

                int index = _bars.Count;
                var row = Instantiate(barRowPrefab, barsRoot);
                row.name = $"ActionBar_{index + 1}";
                row.gameObject.SetActive(true);
                row.Initialize(this, index, slotPrefab, slotsPerBar, emptySlotSprite);
                row.SetEnabled(index < 2);
                _bars.Add(row);
            }

            while (_bars.Count > desiredCount)
            {
                int last = _bars.Count - 1;
                var row = _bars[last];
                _bars.RemoveAt(last);

                if (row != null)
                    Destroy(row.gameObject);
            }

            RefreshKeybindLookup();
            BarsChanged?.Invoke();
        }

        public void BuildBars()
        {
            if (barsRoot == null || barRowPrefab == null || slotPrefab == null)
                return;

            ClearBars();

            int count = Mathf.Clamp(maxBars, 1, 15);
            for (int i = 0; i < count; i++)
            {
                var row = Instantiate(barRowPrefab, barsRoot);
                row.name = $"ActionBar_{i + 1}";
                row.gameObject.SetActive(true);
                row.Initialize(this, i, slotPrefab, slotsPerBar, emptySlotSprite);
                row.SetEnabled(i < 2);
                _bars.Add(row);
            }

            RefreshKeybindLookup();
            BarsChanged?.Invoke();
        }

        public void ClearBars()
        {
            if (barsRoot != null)
            {
                var existing = barsRoot.GetComponentsInChildren<ActionBarRowUI>(true);
                for (int i = 0; i < existing.Length; i++)
                {
                    if (existing[i] != null)
                        Destroy(existing[i].gameObject);
                }
            }

            _bars.Clear();
            _keybindLookup.Clear();
            _seededDefaultBar1 = false;

            _abilityIconCache.Clear();
        }

        private void TrySeedDefaultBar1()
        {
            if (_seededDefaultBar1)
                return;

            EnsureBarsInitialized();

            if (_bars.Count == 0 || _bars[0] == null)
                return;

            _bars[0].SetEnabled(true);
            if (_bars.Count > 1 && _bars[1] != null)
                _bars[1].SetEnabled(true);

            var bar1 = _bars[0];
            var bar2 = (_bars.Count > 1) ? _bars[1] : null;

            if (bar1.Slots == null || bar1.Slots.Count < slotsPerBar)
                return;

            if (HasAnyUserSetup(bar1) || (bar2 != null && HasAnyUserSetup(bar2)))
            {
                _seededDefaultBar1 = true;
                return;
            }

            string[] bar1Binds = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };
            ApplyDefaultKeybindsIfEmpty(bar1, bar1Binds);

            if (bar1.Slots.Count >= 5)
            {
                SeedSlot(bar1.Slots[0], "1", AbilityTrigger.GeneralSkill1, "sword_swing_1h");
                SeedSlot(bar1.Slots[1], "2", AbilityTrigger.GeneralSkill2, "sword_swing_up_1h");
                SeedSlot(bar1.Slots[2], "3", AbilityTrigger.Primary, "fireball_basic");
                SeedSlot(bar1.Slots[3], "4", AbilityTrigger.Secondary, "lightning_bolt");
                SeedSlot(bar1.Slots[4], "5", AbilityTrigger.Ultimate, "ground_shockwave");
                SeedSlot(bar1.Slots[5], "6", AbilityTrigger.GeneralSkill3, "spark_of_chaos");
                // SeedSlot(bar1.Slots[6], "7", AbilityTrigger.GeneralSkill4, "blink");  // TODO rest of of this spell.
            }

            if (bar2 != null && bar2.Slots != null && bar2.Slots.Count >= slotsPerBar)
            {
                string[] bar2Binds = { "q", "e", "r", "t", "f", "z", "x", "Mouse5", "Mouse4", "`" };
                ApplyDefaultKeybindsIfEmpty(bar2, bar2Binds);
                SeedSlot(bar2.Slots[0], "q", AbilityTrigger.GeneralSkill4, "blink");  // TODO rest of of this spell.
            }

            RefreshKeybindLookup();
            BarsChanged?.Invoke();
            _seededDefaultBar1 = true;
        }

        private static bool HasAnyUserSetup(ActionBarRowUI bar)
        {
            if (bar == null || bar.Slots == null)
                return false;

            foreach (var slot in bar.Slots)
            {
                if (slot == null)
                    continue;

                if (!string.IsNullOrWhiteSpace(slot.AbilityId))
                    return true;

                if (!string.IsNullOrWhiteSpace(slot.Keybind))
                    return true;
            }

            return false;
        }

        private void ApplyDefaultKeybindsIfEmpty(ActionBarRowUI bar, string[] binds)
        {
            if (bar == null || bar.Slots == null || binds == null)
                return;

            int count = Mathf.Min(bar.Slots.Count, binds.Length);

            for (int i = 0; i < count; i++)
            {
                var slot = bar.Slots[i];
                if (slot == null)
                    continue;

                if (!string.IsNullOrWhiteSpace(slot.Keybind))
                    continue;

                AssignKeybind(slot, binds[i]);
            }
        }

        private void SeedSlot(ActionBarSlotUI slot, string keybind, AbilityTrigger trigger, string abilityId)
        {
            if (slot == null)
                return;

            slot.AssignAbility(abilityId);
            slot.SetTrigger(trigger);

            AssignKeybind(slot, keybind);
            UpdateSlotIcon(slot, abilityId);
        }

        public void SetBarEnabled(int barIndex, bool enabled)
        {
            if (!TryGetBar(barIndex, out var bar))
                return;

            bar.SetEnabled(enabled);
            RefreshKeybindLookup();
        }

        public void SetBarOrientation(int barIndex, ActionBarOrientation orientation)
        {
            if (!TryGetBar(barIndex, out var bar))
                return;

            bar.SetOrientation(orientation);
        }

        public void SetLocked(bool locked)
        {
            IsLocked = locked;
        }

        public void SetRebindMode(bool enabled)
        {
            RebindModeEnabled = enabled;
            UpdateGameplayInputBlock();
        }

        public void SetLayoutWindowOpen(bool open)
        {
            _layoutWindowOpen = open;
            UpdateGameplayInputBlock();
        }

        public void SetHoveredSlot(ActionBarSlotUI slot)
        {
            _hoveredSlot = slot;
        }

        public void BeginSlotDrag(ActionBarSlotUI slot, Sprite iconSprite)
        {
            if (IsLocked || slot == null)
                return;

            _dragInProgress = true;
            _draggingSlot = slot;

            EnsureDragGhost();

            if (dragGhostImage != null)
            {
                dragGhostImage.sprite = iconSprite;
                dragGhostImage.enabled = (iconSprite != null);
            }

            if (_dragGhostRect != null)
                _dragGhostRect.sizeDelta = new Vector2(48f, 48f);

            if (_dragGhostGroup != null)
                _dragGhostGroup.alpha = 1f;

            AcquireCameraBlock();

            // snap immediately
            UpdateDragGhostPosition();
        }

        public void EndSlotDrag()
        {
            _draggingSlot = null;
            _dragInProgress = false;

            if (_dragGhostGroup != null)
                _dragGhostGroup.alpha = 0f;

            ReleaseCameraBlock();
        }

        public void TryMoveAbility(ActionBarSlotUI source, ActionBarSlotUI target)
        {

            if (IsLocked)
                return;

            if (source == null || target == null || source == target)
                return;


            string srcAbility = source.AbilityId;
            if (string.IsNullOrWhiteSpace(srcAbility))
                return;

            string dstAbility = target.AbilityId;

            target.AssignAbility(srcAbility);
            UpdateSlotTriggerFromLoadout(target, srcAbility);
            UpdateSlotIcon(target, srcAbility);

            if (!string.IsNullOrWhiteSpace(dstAbility))
            {
                source.AssignAbility(dstAbility);
                UpdateSlotTriggerFromLoadout(source, dstAbility);
                UpdateSlotIcon(source, dstAbility);
            }
            else
            {
                source.AssignAbility(string.Empty);
                source.SetTrigger(AbilityTrigger.None);
                UpdateSlotIcon(source, string.Empty);
            }

            RefreshKeybindLookup();
        }

        public void UpdateDragGhostPosition(Vector2 screenPos)
        {
            if (_draggingSlot == null || _dragGhostRect == null || dragCanvas == null)
                return;

            var canvasRect = dragCanvas.transform as RectTransform;
            if (canvasRect == null)
                return;

            var cam = (dragCanvas.renderMode == RenderMode.ScreenSpaceOverlay) ? null : dragCanvas.worldCamera;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPos, cam, out var local))
                _dragGhostRect.anchoredPosition = local;
        }

        public void AssignKeybind(ActionBarSlotUI slot, string keybind)
        {
            if (slot == null)
                return;

            keybind = NormalizeKeybindString(keybind);
            if (string.IsNullOrWhiteSpace(keybind))
                return;

            ClearKeybind(keybind);
            slot.AssignKeybind(keybind);
            RefreshKeybindLookup();
        }

        private void ClearKeybind(string keybind)
        {
            for (int i = 0; i < _bars.Count; i++)
            {
                foreach (var slot in _bars[i].Slots)
                {
                    if (slot == null) continue;
                    if (string.Equals(slot.Keybind, keybind, StringComparison.Ordinal))
                        slot.AssignKeybind(string.Empty);
                }
            }
        }

        private bool TryGetBar(int barIndex, out ActionBarRowUI bar)
        {
            bar = null;
            if (barIndex < 0 || barIndex >= _bars.Count)
                return false;

            bar = _bars[barIndex];
            return bar != null;
        }

        private void RefreshKeybindLookup()
        {
            _keybindLookup.Clear();
            for (int i = 0; i < _bars.Count; i++)
            {
                var bar = _bars[i];
                if (bar == null || !bar.gameObject.activeInHierarchy)
                    continue;

                foreach (var slot in bar.Slots)
                {
                    if (slot == null || string.IsNullOrWhiteSpace(slot.Keybind))
                        continue;

                    _keybindLookup[slot.Keybind] = slot;
                }
            }
        }

        private void TryCastSlot(ActionBarSlotUI slot)
        {
            if (slot == null || string.IsNullOrWhiteSpace(slot.AbilityId))
                return;

            TryBindOwner();
            if (_net == null)
                return;

            _net.LocalRequestCastByAbilityId(slot.AbilityId);
        }

        private void UpdateDragGhostPosition()
        {
            if (_draggingSlot == null || _dragGhostRect == null)
                return;

            var ptr = Pointer.current;
            if (ptr == null)
                return;

            UpdateDragGhostPosition(ptr.position.ReadValue());
        }

        private static string NormalizeKeybindString(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            raw = raw.Trim();

            if (raw.StartsWith("Digit", StringComparison.OrdinalIgnoreCase))
            {
                var tail = raw.Substring("Digit".Length);
                if (tail.Length == 1 && char.IsDigit(tail[0]))
                    return tail;
            }

            if (raw.StartsWith("Numpad", StringComparison.OrdinalIgnoreCase))
            {
                var tail = raw.Substring("Numpad".Length);
                if (tail.Length == 1 && char.IsDigit(tail[0]))
                    return tail;
            }

            if (string.Equals(raw, "MMB", StringComparison.OrdinalIgnoreCase)) return "Mouse3";
            if (string.Equals(raw, "M3", StringComparison.OrdinalIgnoreCase)) return "Mouse3";
            if (string.Equals(raw, "M4", StringComparison.OrdinalIgnoreCase)) return "Mouse4";
            if (string.Equals(raw, "M5", StringComparison.OrdinalIgnoreCase)) return "Mouse5";

            if (raw.Length == 1)
                return raw;

            return raw;
        }

        private void EnsureDragGhost()
        {
            if (dragCanvas == null)
                dragCanvas = GetComponentInParent<Canvas>();

            if (dragCanvas == null)
                return;

            // If not wired, create a dedicated ghost canvas on top of dragCanvas.
            if (dragGhostImage == null)
            {
                var ghostCanvasObj = new GameObject("ActionBarDragGhostCanvas");
                ghostCanvasObj.transform.SetParent(dragCanvas.transform, false);

                _ghostCanvas = ghostCanvasObj.AddComponent<Canvas>();
                _ghostCanvas.overrideSorting = true;
                _ghostCanvas.sortingLayerID = dragCanvas.sortingLayerID;
                _ghostCanvas.sortingOrder = dragCanvas.sortingOrder + 5000;

                // Create the image under that canvas
                var ghostImageObj = new GameObject("ActionBarDragGhost");
                ghostImageObj.transform.SetParent(ghostCanvasObj.transform, false);

                dragGhostImage = ghostImageObj.AddComponent<Image>();
            }
            else
            {
                // Ensure it renders above most UI even if it was placed manually.
                _ghostCanvas = dragGhostImage.GetComponentInParent<Canvas>();
                if (_ghostCanvas != null)
                {
                    _ghostCanvas.overrideSorting = true;
                    _ghostCanvas.sortingOrder = Mathf.Max(_ghostCanvas.sortingOrder, dragCanvas.sortingOrder + 5000);
                }
            }

            _dragGhostRect = dragGhostImage.rectTransform;
            _dragGhostRect.SetAsLastSibling();
            _dragGhostRect.sizeDelta = new Vector2(48f, 48f);

            dragGhostImage.raycastTarget = false;
            dragGhostImage.preserveAspect = true;

            _dragGhostGroup = dragGhostImage.GetComponent<CanvasGroup>();
            if (_dragGhostGroup == null)
                _dragGhostGroup = dragGhostImage.gameObject.AddComponent<CanvasGroup>();

            _dragGhostGroup.alpha = 0f;
            _dragGhostGroup.blocksRaycasts = false;
            _dragGhostGroup.interactable = false;
        }

        private void TryBindOwner()
        {
            if (_net != null && _net.IsOwner && _net.IsClient)
                return;

            _net = FindOwnerNet();
            _loadout = _net != null ? _net.GetComponentInChildren<AbilityLoadout>(true) : null;

            if (_loadout != null)
            {
                RefreshSlotsFromLoadout();
                TryApplyDefaultTriggerOrder();
            }
        }

        private void RefreshSlotsFromLoadout()
        {
            if (_loadout == null)
                return;

            foreach (var bar in _bars)
            {
                if (bar == null) continue;
                foreach (var slot in bar.Slots)
                {
                    if (slot == null || string.IsNullOrWhiteSpace(slot.AbilityId))
                        continue;

                    UpdateSlotTriggerFromLoadout(slot, slot.AbilityId);
                    UpdateSlotIcon(slot, slot.AbilityId);
                }
            }
        }

        private void UpdateSlotTriggerFromLoadout(ActionBarSlotUI slot, string abilityId)
        {
            if (_loadout == null || slot == null || string.IsNullOrWhiteSpace(abilityId))
                return;

            if (_loadout.TryGetSlotByAbilityId(abilityId, out var abilitySlot, out _))
                slot.SetTrigger(abilitySlot.trigger);
        }

        private void UpdateSlotIcon(ActionBarSlotUI slot, string abilityId)
        {
            if (slot == null)
                return;

            if (string.IsNullOrWhiteSpace(abilityId))
            {
                slot.SetIconSprite(null);
                return;
            }

            slot.SetIconSprite(GetIconForAbility(abilityId));
        }

        private void TryApplyDefaultTriggerOrder()
        {
            if (!_applyDefaultTriggerOrder || _loadout == null || _bars.Count == 0)
                return;

            var bar = _bars[0];
            if (bar == null)
                return;

            for (int i = 0; i < _defaultTriggerOrder.Count && i < bar.Slots.Count; i++)
            {
                var slot = bar.Slots[i];
                if (slot == null || !string.IsNullOrWhiteSpace(slot.AbilityId))
                    continue;

                if (_loadout.TryGetAbilityIdForTrigger(_defaultTriggerOrder[i], out var abilityId))
                {
                    slot.AssignAbility(abilityId);
                    slot.SetTrigger(_defaultTriggerOrder[i]);
                    UpdateSlotIcon(slot, abilityId);
                }
            }

            _applyDefaultTriggerOrder = false;
        }

        public void SetDefaultTriggerOrder(IEnumerable<AbilityTrigger> triggers)
        {
            _defaultTriggerOrder.Clear();
            if (triggers != null)
                _defaultTriggerOrder.AddRange(triggers);

            _applyDefaultTriggerOrder = _defaultTriggerOrder.Count > 0;
            TryApplyDefaultTriggerOrder();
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

        private static bool IsTypingIntoInput()
        {
            if (EventSystem.current == null)
                return false;

            var current = EventSystem.current.currentSelectedGameObject;
            if (current == null)
                return false;

            return current.GetComponent<TMP_InputField>() != null;
        }

        private void UpdateGameplayInputBlock()
        {
            bool shouldBlock = RebindModeEnabled || _layoutWindowOpen;
            SetGameplayInputBlocked(shouldBlock);
        }

        private void SetGameplayInputBlocked(bool blocked)
        {
            var svc = InputService.I;
            if (svc == null || svc.Actions == null)
                return;

            var player = svc.Actions.Player;

            if (blocked)
            {
                if (_layoutBlockActive)
                    return;

                _layoutBlockActive = true;

                _cameraBeforeLayout = new CameraActionSnapshot
                {
                    look = player.Look?.enabled ?? false,
                    orbit = player.CameraOrbit?.enabled ?? false,
                    aim = player.CameraAim?.enabled ?? false,
                    zoom = player.Zoom?.enabled ?? false
                };

                // Block camera + common gameplay while in layout/rebind
                player.Move?.Disable();
                player.Jump?.Disable();
                player.AutoRunToggle?.Disable();
                player.Crouch?.Disable();
                player.ClearTarget?.Disable();

                player.Look?.Disable();
                player.CameraOrbit?.Disable();
                player.CameraAim?.Disable();
                player.Zoom?.Disable();

                // UI stays enabled (InputService does this already)
                svc.Actions.UI.Enable();
            }
            else
            {
                if (!_layoutBlockActive)
                    return;

                _layoutBlockActive = false;

                if (_cameraBeforeLayout.look) player.Look?.Enable();
                if (_cameraBeforeLayout.orbit) player.CameraOrbit?.Enable();
                if (_cameraBeforeLayout.aim) player.CameraAim?.Enable();
                if (_cameraBeforeLayout.zoom) player.Zoom?.Enable();

                // Re-enable the whole Player map is simplest, but you may not want that.
                // This matches your earlier approach of "normal play".
                player.Enable();
                svc.Actions.UI.Enable();
            }
        }


        // ------------------------------------------------------------
        // INPUT SYSTEM (new system only)
        // ------------------------------------------------------------
        private void HandleRebindInput()
        {
            if (_hoveredSlot == null)
                return;

            if (TryGetMouseBindPressedThisFrame(out var mouseBind))
            {
                AssignKeybind(_hoveredSlot, mouseBind);
                return;
            }

            if (TryGetKeyboardBindPressedThisFrame(out var keyBind))
                AssignKeybind(_hoveredSlot, keyBind);
        }

        private void HandleKeybindCasts()
        {
            if (_draggingSlot != null)
                return;

            if (IsTypingIntoInput())
                return;

            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                return;

            if (TryGetMouseBindPressedThisFrame(out var mouseBind))
            {
                if (_keybindLookup.TryGetValue(mouseBind, out var slot))
                    TryCastSlot(slot);
                return;
            }

            if (TryGetKeyboardBindPressedThisFrame(out var keyBind))
            {
                if (_keybindLookup.TryGetValue(keyBind, out var slot))
                    TryCastSlot(slot);
            }
        }

        private static bool TryGetMouseBindPressedThisFrame(out string bind)
        {
            bind = null;

            var mouse = Mouse.current;
            if (mouse == null)
                return false;

            if (mouse.middleButton != null && mouse.middleButton.wasPressedThisFrame)
            {
                bind = "Mouse3";
                return true;
            }

            if (mouse.backButton != null && mouse.backButton.wasPressedThisFrame)
            {
                bind = "Mouse4";
                return true;
            }

            if (mouse.forwardButton != null && mouse.forwardButton.wasPressedThisFrame)
            {
                bind = "Mouse5";
                return true;
            }

            return false;
        }

        private static bool TryGetKeyboardBindPressedThisFrame(out string bind)
        {
            bind = null;

            var kb = Keyboard.current;
            if (kb == null)
                return false;

            bool shiftHeld = (kb.leftShiftKey?.isPressed ?? false) || (kb.rightShiftKey?.isPressed ?? false);

            foreach (var keyControl in kb.allKeys)
            {
                if (keyControl == null || !keyControl.wasPressedThisFrame)
                    continue;

                var key = keyControl.keyCode;

                if (IsDisallowedBindKey(key))
                    return false;

                bind = GetBindableDisplayForKey(key, shiftHeld);
                bind = NormalizeKeybindString(bind);

                return !string.IsNullOrWhiteSpace(bind);
            }

            return false;
        }

        private static bool IsDisallowedBindKey(Key k)
        {
            if (k == Key.W || k == Key.A || k == Key.S || k == Key.D) return true;
            if (k == Key.UpArrow || k == Key.DownArrow || k == Key.LeftArrow || k == Key.RightArrow) return true;

            if (k == Key.Space) return true;
            if (k == Key.Tab) return true;
            if (k == Key.Escape) return true;

            if (k == Key.LeftCtrl || k == Key.RightCtrl) return true;

            if (k == Key.LeftShift || k == Key.RightShift) return true;
            if (k == Key.LeftAlt || k == Key.RightAlt) return true;
            if (k == Key.LeftMeta || k == Key.RightMeta) return true;

            return false;
        }

        private static string GetBindableDisplayForKey(Key key, bool shiftHeld)
        {
            if (key >= Key.A && key <= Key.Z)
            {
                char c = (char)('a' + ((int)key - (int)Key.A));
                return shiftHeld ? char.ToUpperInvariant(c).ToString() : c.ToString();
            }

            switch (key)
            {
                case Key.Digit1: return shiftHeld ? "!" : "1";
                case Key.Digit2: return shiftHeld ? "@" : "2";
                case Key.Digit3: return shiftHeld ? "#" : "3";
                case Key.Digit4: return shiftHeld ? "$" : "4";
                case Key.Digit5: return shiftHeld ? "%" : "5";
                case Key.Digit6: return shiftHeld ? "^" : "6";
                case Key.Digit7: return shiftHeld ? "&" : "7";
                case Key.Digit8: return shiftHeld ? "*" : "8";
                case Key.Digit9: return shiftHeld ? "(" : "9";
                case Key.Digit0: return shiftHeld ? ")" : "0";

                case Key.Numpad1: return "1";
                case Key.Numpad2: return "2";
                case Key.Numpad3: return "3";
                case Key.Numpad4: return "4";
                case Key.Numpad5: return "5";
                case Key.Numpad6: return "6";
                case Key.Numpad7: return "7";
                case Key.Numpad8: return "8";
                case Key.Numpad9: return "9";
                case Key.Numpad0: return "0";

                case Key.Backquote: return shiftHeld ? "~" : "`";
                case Key.Minus: return shiftHeld ? "_" : "-";
                case Key.Equals: return shiftHeld ? "+" : "=";

                case Key.LeftBracket: return shiftHeld ? "{" : "[";
                case Key.RightBracket: return shiftHeld ? "}" : "]";
                case Key.Backslash: return shiftHeld ? "|" : "\\";

                case Key.Semicolon: return shiftHeld ? ":" : ";";
                case Key.Quote: return shiftHeld ? "\"" : "'";

                case Key.Comma: return shiftHeld ? "<" : ",";
                case Key.Period: return shiftHeld ? ">" : ".";
                case Key.Slash: return shiftHeld ? "?" : "/";

                case Key.Enter: return "Enter";
                case Key.Backspace: return "Back";
                case Key.Delete: return "Del";
                case Key.Insert: return "Ins";
                case Key.Home: return "Home";
                case Key.End: return "End";
                case Key.PageUp: return "PgUp";
                case Key.PageDown: return "PgDn";
                case Key.CapsLock: return "Caps";
                case Key.F1: return "F1";
                case Key.F2: return "F2";
                case Key.F3: return "F3";
                case Key.F4: return "F4";
                case Key.F5: return "F5";
                case Key.F6: return "F6";
                case Key.F7: return "F7";
                case Key.F8: return "F8";
                case Key.F9: return "F9";
                case Key.F10: return "F10";
                case Key.F11: return "F11";
                case Key.F12: return "F12";
            }

            return null;
        }
        // ------------------------------------------------------------
    }
}

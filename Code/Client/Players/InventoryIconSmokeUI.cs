using System;
using System.Collections;
using System.Collections.Generic;
using Riviana.Client.Players;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Riviana.Client.UI
{
    [DisallowMultipleComponent]
    public sealed class InventoryIconSmokeUI : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private ServerApi serverApi;              // optional; will fallback to ServerApi.I
        [SerializeField] private RectTransform contentRoot;        // should have GridLayoutGroup
        [SerializeField] private RectTransform inventoryDropRoot;  // optional; used for drag-drop bounds
        [SerializeField] private RectTransform walletRoot;         // optional; wallet row under inventory
        [SerializeField] private GameObject slotPrefab;            // prefab with children: Icon(Image), Label(TMP)

        [Header("Inventory Query")]
        [SerializeField] private string containerCode = "BAG_MAIN";
        [SerializeField] private int limit = 200;

        [Header("Grid Layout (auto-config)")]
        [SerializeField] private bool autoConfigureGrid = true;
        [SerializeField] private int columns = 10;
        [SerializeField] private Vector2 cellSize = new(75, 75);
        [SerializeField] private Vector2 spacing = new(4, 4);

        [SerializeField] private int capacity = 60; // 10 wide -> 6 rows
        [SerializeField] private bool autoConfigureWalletGrid = true;
        [SerializeField] private int walletColumns = 6;
        [SerializeField] private int walletCapacity = 6;

        private GameObject[] _slots;
        private GameObject[] _walletSlots;

        [Header("Debug (optional)")]
        [SerializeField] private string devCharacterId = ""; // if you want to test without PlayerPersistence

        private PlayerPersistence _pp;
        private string _characterId;
        private Coroutine _loadRoutine;

        public RectTransform InventoryDropRoot => inventoryDropRoot != null ? inventoryDropRoot : contentRoot;

        private void Awake()
        {
            if (serverApi == null) serverApi = FindAnyObjectByType<ServerApi>();

            if (autoConfigureGrid)
                EnsureGridLayout();
            if (autoConfigureWalletGrid)
                EnsureWalletGridLayout();
        }

        private Coroutine _hookRoutine;

        private void OnEnable()
        {
            // Keep trying until the owner PP exists
            if (_hookRoutine != null) StopCoroutine(_hookRoutine);
            _hookRoutine = StartCoroutine(HookWhenReady());

            // Optional dev shortcut
            if (string.IsNullOrWhiteSpace(_characterId) && !string.IsNullOrWhiteSpace(devCharacterId))
                SetCharacterId(devCharacterId);

            InventoryEvents.InventoryChanged += OnInventoryChanged;
        }

        private void OnDisable()
        {
            if (_hookRoutine != null)
            {
                StopCoroutine(_hookRoutine);
                _hookRoutine = null;
            }

            UnhookPlayerPersistence();

            if (_loadRoutine != null)
            {
                StopCoroutine(_loadRoutine);
                _loadRoutine = null;
            }
            InventoryEvents.InventoryChanged -= OnInventoryChanged;
        }

        private void OnInventoryChanged(string characterId, string reason)
        {
            if (characterId != _characterId)
                return;

            Debug.Log($"[InventoryUI] Refresh due to inventory change ({reason})");
            Refresh(); // or Reload(), or Rebuild(), whatever your method is
        }

        private IEnumerator HookWhenReady()
        {
            // wait until owner PP exists
            while (_pp == null)
            {
                _pp = FindOwnerPlayerPersistence();
                if (_pp == null) yield return null;
            }

            Debug.Log("[InventoryIconSmokeUI] Found owner PlayerPersistence, subscribing.");

            _pp.OnCharacterReady -= HandleCharacterReady;
            _pp.OnCharacterReady += HandleCharacterReady;

            // If the character id is already known, pull it immediately
            if (!string.IsNullOrWhiteSpace(_pp.CharacterId))
                HandleCharacterReady(_pp.CharacterId);
        }

        // private void TryHookPlayerPersistence()
        // {
        //     _pp = FindOwnerPlayerPersistence();
        //     if (_pp == null)
        //     {
        //         Debug.LogWarning("[InventoryIconSmokeUI] No owner PlayerPersistence found yet.");
        //         return;
        //     }

        //     _pp.OnCharacterReady -= HandleCharacterReady;
        //     _pp.OnCharacterReady += HandleCharacterReady;

        //     if (!string.IsNullOrWhiteSpace(_pp.CharacterId))
        //         HandleCharacterReady(_pp.CharacterId);
        // }

        private PlayerPersistence FindOwnerPlayerPersistence()
        {
            var all = FindObjectsByType<PlayerPersistence>(FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].IsOwner)
                    return all[i];
            }
            return null;
        }

        private void UnhookPlayerPersistence()
        {
            if (_pp != null)
                _pp.OnCharacterReady -= HandleCharacterReady;

            _pp = null;
        }

        private void HandleCharacterReady(string characterId)
        {
            SetCharacterId(characterId);
        }

        public void SetCharacterId(string id)
        {
            _characterId = id;
            Refresh();
        }

        public void Refresh()
        {
            if (string.IsNullOrWhiteSpace(_characterId))
            {
                Debug.LogWarning("[InventoryIconSmokeUI] No characterId set yet.");
                return;
            }

            if (_loadRoutine != null) StopCoroutine(_loadRoutine);
            _loadRoutine = StartCoroutine(LoadAndRender());
        }

        private IEnumerator LoadAndRender()
        {
            EnsureGridLayout();
            EnsureCapacitySlots();     // <-- create empty background slots first
            EnsureWalletSlots();

            var api = serverApi != null ? serverApi : ServerApi.I;
            ServerApi.InventoryPageDto page = null;
            string err = null;

            yield return api.Player.GetInventoryPage(_characterId, containerCode, null, limit,
                ok: p => page = p,
                fail: e => err = e
            );

            if (page == null)
            {
                Debug.LogWarning("[InventoryIconSmokeUI] Inventory load failed: " + err);
                yield break;
            }

            ClearSlotContentsOnly();   // keep backgrounds, clear icons/qty
            var items = page.items ?? Array.Empty<ServerApi.InventoryItemDto>();

            for (int i = 0; i < items.Length; i++)
                ApplyItemToSlot(items[i]);

            if (walletRoot == null)
                yield break;

            List<ServerApi.WalletBalanceDto> balances = null;
            string walletErr = null;

            yield return api.Player.GetWallet(_characterId,
                ok: b => balances = b,
                fail: e => walletErr = e
            );

            if (balances == null)
            {
                Debug.LogWarning("[InventoryIconSmokeUI] Wallet load failed: " + walletErr);
                yield break;
            }

            ClearWalletContentsOnly();
            balances.Sort((a, b) => a.sortOrder.CompareTo(b.sortOrder));

            int count = Mathf.Min(walletCapacity, balances.Count);
            for (int i = 0; i < count; i++)
                ApplyWalletToSlot(balances[i], i);
        }

        private void EnsureCapacitySlots()
        {
            if (_slots != null && _slots.Length == capacity && contentRoot.childCount == capacity)
                return;

            // rebuild
            ClearSlots();
            _slots = new GameObject[capacity];

            for (int i = 0; i < capacity; i++)
            {
                var go = Instantiate(slotPrefab, contentRoot);
                go.name = $"Slot_{i}";
                _slots[i] = go;

                // make sure it's empty visuals
                SetSlotEmpty(go);
            }
        }

        private void ClearSlotContentsOnly()
        {
            if (_slots == null) return;
            for (int i = 0; i < _slots.Length; i++)
                SetSlotEmpty(_slots[i]);
        }

        private void ApplyItemToSlot(ServerApi.InventoryItemDto item)
        {
            int slotIndex = (int)item.positionId; // assuming positionId is 0..capacity-1
            if (_slots == null || slotIndex < 0 || slotIndex >= _slots.Length)
                return;

            var go = _slots[slotIndex];

            var iconTf = go.transform.Find("Icon") ?? go.transform.Find("InventorySlot/Icon");
            var qtyTf = go.transform.Find("Qty") ?? go.transform.Find("InventorySlot/Qty");

            var icon = iconTf ? iconTf.GetComponent<Image>() : null;
            var qty = qtyTf ? qtyTf.GetComponent<TextMeshProUGUI>() : null;

            if (icon != null)
            {
                var sprite = Resources.Load<Sprite>(item.iconAddress);
                icon.sprite = sprite;
                icon.enabled = sprite != null;
                icon.preserveAspect = true;
            }

            if (qty != null)
            {
                if (item.quantity <= 1) qty.enabled = false;
                else { qty.enabled = true; qty.text = FormatStack(item.quantity); }
            }

            // optional tooltip bind
            var hover = go.GetComponent<InventorySlotHover>() ?? go.AddComponent<InventorySlotHover>();
            hover.Bind(item);

            var drag = go.GetComponent<InventorySlotDrag>() ?? go.AddComponent<InventorySlotDrag>();
            drag.Bind(this, item);
        }

        private void SetSlotEmpty(GameObject go)
        {
            if (!go) return;

            var iconTf = go.transform.Find("Icon") ?? go.transform.Find("InventorySlot/Icon");
            var qtyTf = go.transform.Find("Qty") ?? go.transform.Find("InventorySlot/Qty");

            var icon = iconTf ? iconTf.GetComponent<Image>() : null;
            var qty = qtyTf ? qtyTf.GetComponent<TextMeshProUGUI>() : null;

            if (icon != null) { icon.sprite = null; icon.enabled = false; }
            if (qty != null) { qty.text = ""; qty.enabled = false; }

            // if you have a hover component, clear it / disable it
            var hover = go.GetComponent<InventorySlotHover>();
            if (hover != null) hover.Clear(); // implement Clear() to Hide tooltip / no item

            var walletHover = go.GetComponent<WalletSlotHover>();
            if (walletHover != null) walletHover.Clear();

            var drag = go.GetComponent<InventorySlotDrag>();
            if (drag != null) drag.Clear();
        }

        public void ConsumeItem(ServerApi.InventoryItemDto item, long amount)
        {
            if (item == null) return;
            if (string.IsNullOrWhiteSpace(_characterId))
            {
                Debug.LogWarning("[InventoryIconSmokeUI] ConsumeItem: No characterId set yet.");
                return;
            }

            var api = serverApi != null ? serverApi : ServerApi.I;
            var req = new ServerApi.InventoryConsumeRequest
            {
                containerCode = containerCode,
                positionId = item.positionId,
                amount = amount
            };

            StartCoroutine(api.Player.InventoryConsume(_characterId, req,
                ok: Refresh,
                fail: err => Debug.LogWarning("[InventoryIconSmokeUI] Consume failed: " + err)));
        }

        private void EnsureWalletSlots()
        {
            if (walletRoot == null)
                return;

            if (_walletSlots != null && _walletSlots.Length == walletCapacity && walletRoot.childCount == walletCapacity)
                return;

            ClearWalletSlots();
            _walletSlots = new GameObject[walletCapacity];

            for (int i = 0; i < walletCapacity; i++)
            {
                var go = Instantiate(slotPrefab, walletRoot);
                go.name = $"WalletSlot_{i}";
                _walletSlots[i] = go;
                SetSlotEmpty(go);
            }
        }

        private void ClearWalletContentsOnly()
        {
            if (_walletSlots == null) return;
            for (int i = 0; i < _walletSlots.Length; i++)
                SetSlotEmpty(_walletSlots[i]);
        }

        private void ApplyWalletToSlot(ServerApi.WalletBalanceDto bal, int slotIndex)
        {
            if (_walletSlots == null || slotIndex < 0 || slotIndex >= _walletSlots.Length)
                return;

            var go = _walletSlots[slotIndex];

            var iconTf = go.transform.Find("Icon") ?? go.transform.Find("InventorySlot/Icon");
            var qtyTf = go.transform.Find("Qty") ?? go.transform.Find("InventorySlot/Qty");

            var icon = iconTf ? iconTf.GetComponent<Image>() : null;
            var qty = qtyTf ? qtyTf.GetComponent<TextMeshProUGUI>() : null;

            if (icon != null)
            {
                var sprite = Resources.Load<Sprite>(bal.iconAddress);
                icon.sprite = sprite;
                icon.enabled = sprite != null;
                icon.preserveAspect = true;
            }

            if (qty != null)
            {
                qty.enabled = true;
                qty.text = FormatStack(bal.amount);
            }

            var hover = go.GetComponent<WalletSlotHover>() ?? go.AddComponent<WalletSlotHover>();
            hover.Bind(bal);
        }

        private void ClearWalletSlots()
        {
            if (walletRoot == null) return;
            for (int i = walletRoot.childCount - 1; i >= 0; i--)
                Destroy(walletRoot.GetChild(i).gameObject);
        }


        private void SpawnSlot(ServerApi.InventoryItemDto item)
        {
            if (slotPrefab == null || contentRoot == null) return;

            var go = Instantiate(slotPrefab, contentRoot);
            go.name = $"InvSlot_{item.positionId}_{item.itemId}";

            // Ensure the slot is 50x50 in the grid (GridLayoutGroup will drive this anyway)
            var rt = go.GetComponent<RectTransform>();
            if (rt != null) rt.sizeDelta = cellSize;

            // var icon = go.transform.Find("Icon")?.GetComponent<Image>();
            // Try direct, then nested (because prefab has InventorySlot/InventorySlot/Icon)
            Transform root = go.transform;
            Transform iconTf = root.Find("Icon") ?? root.Find("InventorySlot/Icon");
            Transform qtyTf = root.Find("Qty") ?? root.Find("InventorySlot/Qty");

            var icon = iconTf ? iconTf.GetComponent<Image>() : null;
            var qtyText = qtyTf ? qtyTf.GetComponent<TextMeshProUGUI>() : null;
            // var qtyText = go.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();

            // Icon
            if (icon != null)
            {
                var sprite = !string.IsNullOrWhiteSpace(item.iconAddress)
                    ? Resources.Load<Sprite>(item.iconAddress)
                    : null;

                if (sprite == null)
                {
                    icon.enabled = false;
                    Debug.LogWarning($"[InventoryIconSmokeUI] Sprite not found: '{item.iconAddress}' (Resources path, no .png)");
                }
                else
                {
                    icon.enabled = true;
                    icon.sprite = sprite;
                    icon.preserveAspect = true;
                }
            }

            // Quantity overlay (hide when 1)
            if (qtyText != null)
            {
                if (item.quantity <= 1)
                {
                    qtyText.text = "";
                    qtyText.enabled = false;
                }
                else
                {
                    qtyText.enabled = true;
                    qtyText.text = FormatStack(item.quantity);

                    // Make it feel like a corner “micro number”
                    qtyText.alignment = TextAlignmentOptions.BottomRight;
                    qtyText.fontSize = 18; // tweak as you like
                    qtyText.margin = new Vector4(0, 0, 6, 4); // right/bottom inset
                }
            }

            // Hover tooltip
            var hover = go.GetComponent<InventorySlotHover>() ?? go.AddComponent<InventorySlotHover>();
            hover.Bind(item);
        }

        private static string FormatStack(long qty)
        {
            if (qty < 1000) return qty.ToString();
            if (qty < 1_000_000) return (qty / 1000f).ToString("0.#") + "k";
            return (qty / 1_000_000f).ToString("0.#") + "m";
        }

        private void ClearSlots()
        {
            if (contentRoot == null) return;
            for (int i = contentRoot.childCount - 1; i >= 0; i--)
                Destroy(contentRoot.GetChild(i).gameObject);
        }

        private void EnsureGridLayout()
        {
            if (contentRoot == null)
            {
                Debug.LogError("[InventoryIconSmokeUI] EnsureGridLayout called but contentRoot is null.");
                return;
            }

            var grid = contentRoot.GetComponent<GridLayoutGroup>();
            if (grid == null) grid = contentRoot.gameObject.AddComponent<GridLayoutGroup>();

            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = Mathf.Max(1, columns);
            grid.cellSize = cellSize;
            grid.spacing = spacing;
            grid.startCorner = GridLayoutGroup.Corner.UpperLeft;
            grid.startAxis = GridLayoutGroup.Axis.Horizontal;
            grid.childAlignment = TextAnchor.UpperRight;

            var fitter = contentRoot.GetComponent<ContentSizeFitter>();
            if (fitter == null) fitter = contentRoot.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        private void EnsureWalletGridLayout()
        {
            if (walletRoot == null)
                return;

            var grid = walletRoot.GetComponent<GridLayoutGroup>();
            if (grid == null) grid = walletRoot.gameObject.AddComponent<GridLayoutGroup>();

            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = Mathf.Max(1, walletColumns);
            grid.cellSize = cellSize;
            grid.spacing = spacing;
            grid.startCorner = GridLayoutGroup.Corner.UpperLeft;
            grid.startAxis = GridLayoutGroup.Axis.Horizontal;
            grid.childAlignment = TextAnchor.UpperRight;

            var fitter = walletRoot.GetComponent<ContentSizeFitter>();
            if (fitter == null) fitter = walletRoot.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }
    }
}

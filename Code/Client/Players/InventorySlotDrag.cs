using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Riviana.Client.UI
{
    [RequireComponent(typeof(RectTransform))]
    public sealed class InventorySlotDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private InventoryIconSmokeUI _owner;
        private ServerApi.InventoryItemDto _item;
        private RectTransform _rt;
        private Image _iconImage;

        private static Canvas _ghostCanvas;
        private static Image _ghostImage;
        private static RectTransform _ghostRect;
        private static CanvasGroup _ghostGroup;

        public void Bind(InventoryIconSmokeUI owner, ServerApi.InventoryItemDto item)
        {
            _owner = owner;
            _item = item;
        }

        public void Clear()
        {
            _item = null;
            _owner = null;
        }

        private void Awake()
        {
            _rt = GetComponent<RectTransform>();
            var iconTf = transform.Find("Icon") ?? transform.Find("InventorySlot/Icon");
            _iconImage = iconTf ? iconTf.GetComponent<Image>() : null;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (_item == null || _owner == null) return;

            var sprite = _iconImage != null ? _iconImage.sprite : null;
            if (sprite == null) return;

            EnsureGhost();
            _ghostImage.sprite = sprite;
            _ghostRect.sizeDelta = _rt != null ? _rt.sizeDelta : new Vector2(64f, 64f);
            _ghostGroup.alpha = 1f;
            UpdateGhostPosition(eventData.position);
            InventoryTooltipUI.SetPointerOverInventory(true);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_item == null || _owner == null || _ghostRect == null) return;
            UpdateGhostPosition(eventData.position);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (_item == null || _owner == null) return;

            HideGhost();

            var dropRoot = _owner.InventoryDropRoot;
            bool inside = dropRoot != null &&
                          RectTransformUtility.RectangleContainsScreenPoint(
                              dropRoot,
                              eventData.position,
                              eventData.pressEventCamera);

            if (!inside)
            {
                var tip = InventoryTooltipUI.GetOrFind();
                if (tip != null) tip.Hide();
                InventoryTooltipUI.SetPointerOverInventory(false);

                var confirm = InventoryDeleteConfirmUI.GetOrFind();
                if (confirm == null)
                {
                    Debug.LogWarning("[InventorySlotDrag] No InventoryDeleteConfirmUI found.");
                    return;
                }

                var itemName = string.IsNullOrWhiteSpace(_item.name) ? $"Item {_item.itemId}" : _item.name;
                long amount = _item.quantity > 0 ? _item.quantity : 1;
                confirm.Show(itemName, amount, () => _owner.ConsumeItem(_item, amount));
            }
        }

        private void EnsureGhost()
        {
            if (_ghostImage != null) return;

            var canvas = GetComponentInParent<Canvas>();
            if (canvas == null) return;

            var ghostCanvasObj = new GameObject("InventoryDragGhostCanvas");
            ghostCanvasObj.transform.SetParent(canvas.transform, false);
            var layout = ghostCanvasObj.AddComponent<LayoutElement>();
            layout.ignoreLayout = true;

            _ghostCanvas = ghostCanvasObj.AddComponent<Canvas>();
            _ghostCanvas.overrideSorting = true;
            _ghostCanvas.sortingLayerID = canvas.sortingLayerID;
            _ghostCanvas.sortingOrder = canvas.sortingOrder + 5000;

            var ghostImageObj = new GameObject("InventoryDragGhost");
            ghostImageObj.transform.SetParent(ghostCanvasObj.transform, false);

            _ghostImage = ghostImageObj.AddComponent<Image>();
            _ghostImage.raycastTarget = false;
            _ghostImage.preserveAspect = true;

            _ghostRect = _ghostImage.rectTransform;
            _ghostRect.SetAsLastSibling();

            _ghostGroup = _ghostImage.GetComponent<CanvasGroup>();
            if (_ghostGroup == null)
                _ghostGroup = _ghostImage.gameObject.AddComponent<CanvasGroup>();

            _ghostGroup.blocksRaycasts = false;
            _ghostGroup.interactable = false;
            _ghostGroup.alpha = 0f;
        }

        private static void UpdateGhostPosition(Vector2 screenPos)
        {
            if (_ghostRect == null || _ghostCanvas == null) return;

            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _ghostCanvas.transform as RectTransform,
                screenPos,
                _ghostCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _ghostCanvas.worldCamera,
                out var local);

            _ghostRect.anchoredPosition = local;
        }

        private static void HideGhost()
        {
            if (_ghostGroup != null)
                _ghostGroup.alpha = 0f;
        }
    }
}

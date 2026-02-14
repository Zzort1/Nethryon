using UnityEngine;
using UnityEngine.EventSystems;
using Riviana.Client.UI;

namespace Riviana.Client.UI
{
    [RequireComponent(typeof(RectTransform))]
    public sealed class InventorySlotHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private ServerApi.InventoryItemDto _item;
        private RectTransform _rt;

        public void Bind(ServerApi.InventoryItemDto item)
        {
            _item = item;
        }

        private void Awake()
        {
            _rt = GetComponent<RectTransform>();
        }

        // ✅ Called when slot becomes empty / reused
        public void Clear()
        {
            _item = null;

            // If the mouse is currently over this slot, ensure tooltip is not left visible.
            var tip = InventoryTooltipUI.GetOrFind();
            if (tip != null)
                tip.Hide();

            InventoryTooltipUI.SetPointerOverInventory(false);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_item == null) return;

            var tip = InventoryTooltipUI.GetOrFind();
            if (tip == null) return;

            if (_rt == null)
                _rt = eventData.pointerEnter != null ? eventData.pointerEnter.GetComponentInParent<RectTransform>() : null;

            tip.Show(BuildTooltip(_item), _rt);
            InventoryTooltipUI.SetPointerOverInventory(true);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            var tip = InventoryTooltipUI.GetOrFind();
            if (tip == null) return;
            tip.Hide();
            InventoryTooltipUI.SetPointerOverInventory(false);
        }

        private static string BuildTooltip(ServerApi.InventoryItemDto it)
        {
            return
                $"<b>{it.name}</b>\n" +
                $"Qty: {it.quantity}\n\n" +
                $"ItemId: {it.itemId}\n" +
                $"Description: {it.description}\n" +
                $"RarityId: {it.rarityId}\n" +
                $"TypeId: {it.itemTypeId}\n" +
                $"SubtypeId: {it.itemSubtypeId}\n" +
                $"EquipSlotId: {it.equipSlotId}\n" +
                $"Stackable: {it.stackable} (max {it.maxStackSize})\n" +
                $"Consumable: {it.consumable}\n" +
                $"Bind: {it.bindType}\n" +
                $"Level Req: {it.levelReq}\n" +
                $"Item Level: {it.itemLevel}\n" +
                $"Icon: {it.iconAddress}";
        }
    }
}

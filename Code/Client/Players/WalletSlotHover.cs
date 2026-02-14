using UnityEngine;
using UnityEngine.EventSystems;
using Riviana.Client.UI;

namespace Riviana.Client.UI
{
    [RequireComponent(typeof(RectTransform))]
    public sealed class WalletSlotHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private ServerApi.WalletBalanceDto _bal;
        private RectTransform _rt;

        public void Bind(ServerApi.WalletBalanceDto bal)
        {
            _bal = bal;
        }

        private void Awake()
        {
            _rt = GetComponent<RectTransform>();
        }

        public void Clear()
        {
            _bal = null;
            var tip = InventoryTooltipUI.GetOrFind();
            if (tip != null)
                tip.Hide();
            InventoryTooltipUI.SetPointerOverInventory(false);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_bal == null) return;

            var tip = InventoryTooltipUI.GetOrFind();
            if (tip == null) return;

            if (_rt == null)
                _rt = eventData.pointerEnter != null ? eventData.pointerEnter.GetComponentInParent<RectTransform>() : null;

            tip.Show(BuildTooltip(_bal), _rt);
            InventoryTooltipUI.SetPointerOverInventory(true);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            var tip = InventoryTooltipUI.GetOrFind();
            if (tip == null) return;
            tip.Hide();
            InventoryTooltipUI.SetPointerOverInventory(false);
        }

        private static string BuildTooltip(ServerApi.WalletBalanceDto bal)
        {
            return
                $"<b>{bal.name}</b>\n" +
                $"Description: {bal.description}\n" +
                $"Qty: {bal.amount}\n\n" +
                $"CurrencyCode: {bal.currencyCode}\n" +
                $"CurrencyItemId: {bal.currencyItemId}\n" +
                $"Icon: {bal.iconAddress}";
        }
    }
}

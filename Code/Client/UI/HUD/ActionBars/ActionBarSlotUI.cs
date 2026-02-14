using TMPro;
using Riviana.Client;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Riviana.Client.UI
{
    public sealed class ActionBarSlotUI : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerDownHandler,
        IPointerUpHandler,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler,
        IDropHandler
    {
        [SerializeField] private AbilityHotBarSlotUI abilitySlotUI;
        [SerializeField] private Image iconImage;
        [SerializeField] private Image backgroundImage;
        [SerializeField] private TMP_Text keybindLabel;

        private ActionBarManager _manager;
        private int _barIndex;
        private int _slotIndex;
        private string _abilityId;
        private string _keybind;

        public string AbilityId => _abilityId;
        public string Keybind => _keybind;

        public void Configure(AbilityHotBarSlotUI abilitySlotUI, Image iconImage, Image backgroundImage, TMP_Text keybindLabel)
        {
            this.abilitySlotUI = abilitySlotUI;
            this.iconImage = iconImage;
            this.backgroundImage = backgroundImage;
            this.keybindLabel = keybindLabel;
        }

        public void Initialize(ActionBarManager manager, int barIndex, int slotIndex, Sprite emptySprite)
        {
            _manager = manager;
            _barIndex = barIndex;
            _slotIndex = slotIndex;

            if (abilitySlotUI == null)
                abilitySlotUI = GetComponentInChildren<AbilityHotBarSlotUI>(true);

            if (iconImage == null && abilitySlotUI != null)
                iconImage = abilitySlotUI.IconImage;

            if (backgroundImage != null && emptySprite != null)
                backgroundImage.sprite = emptySprite;

            _abilityId = string.Empty;

            if (abilitySlotUI != null)
            {
                abilitySlotUI.SetAbilityId(string.Empty);
                abilitySlotUI.SetTrigger(AbilityTrigger.None);
            }

            SetIconSprite(null);
            AssignKeybind(string.Empty);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;

            _manager?.BeginUiPointerCapture();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;

            _manager?.EndUiPointerCapture();
        }

        public void AssignAbility(string abilityId)
        {
            _abilityId = abilityId;

            if (abilitySlotUI != null)
                abilitySlotUI.SetAbilityId(abilityId);

            if (string.IsNullOrWhiteSpace(abilityId))
                SetIconSprite(null);
        }

        public void SetIconSprite(Sprite sprite)
        {
            if (iconImage == null)
                return;

            iconImage.sprite = sprite;
            iconImage.enabled = (sprite != null);
        }

        public void AssignKeybind(string keybind)
        {
            _keybind = keybind;

            if (keybindLabel != null)
            {
                keybindLabel.text = keybind;
                keybindLabel.alignment = TextAlignmentOptions.TopRight;
            }
        }

        public void SetTrigger(AbilityTrigger trigger)
        {
            if (abilitySlotUI != null)
                abilitySlotUI.SetTrigger(trigger);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _manager?.SetHoveredSlot(this);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _manager?.SetHoveredSlot(null);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (_manager == null || _manager.IsLocked)
                return;

            if (eventData.button != PointerEventData.InputButton.Left)
                return;

            if (string.IsNullOrWhiteSpace(_abilityId))
                return;

            _manager.BeginSlotDrag(this, iconImage != null ? iconImage.sprite : null);
            _manager.UpdateDragGhostPosition(eventData.position);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_manager == null)
                return;

            if (_manager.DraggingSlot != this)
                return;

            _manager.UpdateDragGhostPosition(eventData.position);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (_manager == null)
                return;

            if (_manager.DraggingSlot == this)
                _manager.EndSlotDrag();
        }

        public void OnDrop(PointerEventData eventData)
        {
            if (_manager == null || _manager.IsLocked)
                return;

            // Prefer the manager's dragging slot so we only allow drops that started properly.
            var dragging = _manager.DraggingSlot;

            // Fallback to pointerDrag only if you really want it; otherwise omit this.
            if (dragging == null && eventData.pointerDrag != null)
                dragging = eventData.pointerDrag.GetComponent<ActionBarSlotUI>();

            if (dragging != null)
                _manager.TryMoveAbility(dragging, this);
        }
    }
}

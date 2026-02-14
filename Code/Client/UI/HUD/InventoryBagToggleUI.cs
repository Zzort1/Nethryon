using UnityEngine;
using UnityEngine.InputSystem;
using Riviana.Client.Input;

namespace Riviana.Client.UI
{
    [DisallowMultipleComponent]
    public sealed class InventoryBagToggleUI : MonoBehaviour
    {
        public static bool IsBagOpen { get; private set; }
        public static int LastEscConsumeFrame { get; private set; } = -1;

        [Header("Refs")]
        [SerializeField] private GameObject inventoryRoot; // inventory panel root to show/hide
        [SerializeField] private GameObject walletRoot; // wallet panel root to show/hide

        [Header("Input")]
        [SerializeField] private Key toggleKey = Key.B;
        [SerializeField] private bool useUIPageDownAction = true;

        private InputAction _toggleAction;
        private InputAction _cancelAction;
        private int _bindingIndex = -1;
        private bool _bound;

        private void OnEnable()
        {
            TryHookInput();
            SyncOpenStateFromRoots();
        }

        private void OnDisable()
        {
            UnhookInput();
        }

        private void TryHookInput()
        {
            if (_toggleAction != null) return;

            var service = InputService.I;
            if (service == null || service.Actions == null)
                return;

            if (useUIPageDownAction)
            {
                _toggleAction = service.Actions.UI.PageDown;
                if (_toggleAction != null && !_bound)
                {
                    var binding = _toggleAction.AddBinding($"<Keyboard>/{toggleKey.ToString().ToLower()}");
                    _bindingIndex = binding.bindingIndex;
                    _bound = true;
                }
            }
            else
            {
                _toggleAction = new InputAction("InventoryToggle", InputActionType.Button, $"<Keyboard>/{toggleKey.ToString().ToLower()}");
            }

            if (_toggleAction == null) return;

            _toggleAction.performed += OnTogglePerformed;
            _toggleAction.Enable();

            _cancelAction = service.Actions.UI.Cancel;
            if (_cancelAction != null)
            {
                _cancelAction.performed += OnCancelPerformed;
                _cancelAction.Enable();
            }
        }

        private void UnhookInput()
        {
            if (_toggleAction == null) return;

            _toggleAction.performed -= OnTogglePerformed;

            if (!_bound)
                _toggleAction.Disable();

            if (_cancelAction != null)
            {
                _cancelAction.performed -= OnCancelPerformed;
                _cancelAction = null;
            }

            _toggleAction = null;
            _bindingIndex = -1;
            _bound = false;
        }

        private void OnTogglePerformed(InputAction.CallbackContext _)
        {
            if (inventoryRoot == null || walletRoot == null) return;
            bool newState = !inventoryRoot.activeSelf;
            SetOpenState(newState);

            if (!newState)
                HideInventoryTooltip();
        }

        private void OnCancelPerformed(InputAction.CallbackContext _)
        {
            if (inventoryRoot == null || walletRoot == null) return;
            if (!inventoryRoot.activeSelf && !walletRoot.activeSelf) return;

            SetOpenState(false);
            HideInventoryTooltip();
            LastEscConsumeFrame = Time.frameCount;
        }

        private void SetOpenState(bool open)
        {
            inventoryRoot.SetActive(open);
            walletRoot.SetActive(open);
            IsBagOpen = open;
        }

        private void SyncOpenStateFromRoots()
        {
            if (inventoryRoot == null || walletRoot == null) return;
            IsBagOpen = inventoryRoot.activeSelf || walletRoot.activeSelf;
        }

        private static void HideInventoryTooltip()
        {
            var tip = InventoryTooltipUI.GetOrFind();
            if (tip != null)
                tip.Hide();

            InventoryTooltipUI.SetPointerOverInventory(false);
        }
    }
}

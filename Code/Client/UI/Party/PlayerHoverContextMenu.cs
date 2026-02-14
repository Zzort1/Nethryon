using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using Riviana.Client.Chat;
using Riviana.Client.Input;
using Riviana.Client.Targeting;
using Riviana.Client;

namespace Riviana.Client.UI
{
    public sealed class PlayerHoverContextMenu : MonoBehaviour
    {
        private static PlayerHoverContextMenu instance;

        [SerializeField] private TargetingManager targetingManager;
        [SerializeField] private ChatUIController chatUI;

        private static readonly List<RaycastResult> UiHits = new List<RaycastResult>(16);

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
        }

        private void Update()
        {
            var inputs = InputService.I?.Actions;
            if (inputs == null) return;

            if (!inputs.UI.RIghtClick.WasPressedThisFrame())
                return;

            Vector2 pointerPos = inputs.UI.Point.ReadValue<Vector2>();
            if (IsPointerOverUI(pointerPos))
                return;

            if (targetingManager == null)
                targetingManager = FindFirstObjectByType<TargetingManager>(FindObjectsInactive.Include);

            if (chatUI == null)
                chatUI = FindFirstObjectByType<ChatUIController>(FindObjectsInactive.Include);

            if (targetingManager == null || chatUI == null)
                return;

            var target = targetingManager.HoveredTarget;
            if (target == null) return;

            if (target.GetComponentInParent<PlayerPersistence>() == null)
                return;

            chatUI.TryShowContextMenuForTarget(target, pointerPos);
        }

        private bool IsPointerOverUI(Vector2 pointerPos)
        {
            if (EventSystem.current == null) return false;

            var ped = new PointerEventData(EventSystem.current) { position = pointerPos };
            UiHits.Clear();
            EventSystem.current.RaycastAll(ped, UiHits);
            return UiHits.Count > 0;
        }
    }
}

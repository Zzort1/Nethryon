using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Riviana.Client
{
    public sealed class CorpseInteract : NetworkBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
    {
        [Header("Click Filter")]
        [SerializeField] private float maxDragPixels = 10f;

        [Header("Debug")]
        [SerializeField] private bool debugLogs = true;

        private Vector2 _downPos;
        public void OnPointerDown(PointerEventData eventData)
        {
            _downPos = eventData.position;
            if (debugLogs) Debug.Log($"[CorpseClick] Down {name} pos={_downPos}", this);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (debugLogs) Debug.Log($"[CorpseClick] Up {name} pos={eventData.position}", this);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (debugLogs) Debug.Log($"[CorpseClick] Click {name} button={eventData.button} netId={NetworkObjectId}", this);

            if (eventData.button != PointerEventData.InputButton.Left)
                return;

            // Ignore orbit-drag clicks (mouse moved too far)
            if ((_downPos - eventData.position).sqrMagnitude > maxDragPixels * maxDragPixels)
            {
                if (debugLogs) Debug.Log("[CorpseClick] Ignored: drag detected.", this);
                return;
            }

            if (!IsSpawned || NetworkManager.Singleton == null)
            {
                if (debugLogs) Debug.LogWarning("[CorpseClick] Not spawned or no NetworkManager.", this);
                return;
            }

            var localPlayer = NetworkManager.Singleton.SpawnManager.GetLocalPlayerObject();
            if (!localPlayer)
            {
                if (debugLogs) Debug.LogWarning("[CorpseClick] No local player object.", this);
                return;
            }

            var life = localPlayer.GetComponent<PlayerLifeCycle>();
            if (!life)
            {
                if (debugLogs) Debug.LogWarning("[CorpseClick] Local player has no PlayerLifeCycle.", this);
                return;
            }

            if (debugLogs) Debug.Log($"[CorpseClick] Sending resurrect request for corpseNetId={NetworkObjectId}", this);
            life.RequestResurrectAtCorpseServerRpc(NetworkObjectId);
        }
    }
}

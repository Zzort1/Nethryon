using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Unity.Netcode;

namespace Riviana.Client.UI
{
    /// <summary>
    /// XP bar / label for *the local player*.
    /// 
    /// - At runtime, we look for a PlayerExperience whose parent player
    ///   belongs to *this* client (OwnerClientId == LocalClientId).
    /// - Once we find it, we subscribe to its events and drive the UI.
    /// - Works for host and for normal clients.
    /// - No need to drag PlayerExperience in the inspector.
    /// </summary>
    public sealed class XPBarUI : MonoBehaviour
    {
        [Header("Wiring")]
        public Slider slider;
        public TextMeshProUGUI label;
        
        [Tooltip("Leave empty in prefab. We'll auto-bind at runtime.")]
        public PlayerExperience player;

        [Header("Animation")]
        public float smoothTime = 0.15f;
        public float gainFlashScale = 1.15f;
        public float gainFlashTime = 0.12f;

        float _target01 = 1f;
        float _vel;
        bool _bound; // did we successfully hook into a local PlayerExperience?

        void Awake()
        {
            if (!slider) slider = GetComponentInChildren<Slider>(true);
            if (!label)  label  = GetComponentInChildren<TextMeshProUGUI>(true);

        }

        void OnEnable()
        {
            TryAutoBindLocalPlayer();
            // if we didn't find it yet (because player hasn't spawned),
            // Update() will keep trying each frame until we do.
        }

        void OnDisable()
        {
            UnsubscribeFromPlayer();
        }

        void Update()
        {
            // If we haven't found / bound the local player yet, keep trying.
            if (!_bound || player == null)
            {
                TryAutoBindLocalPlayer();
            }

            // Smooth the slider towards the latest _target01
            if (slider)
            {
                slider.value = Mathf.SmoothDamp(slider.value, _target01, ref _vel, smoothTime);
            }
        }

        // -------------------------------------------------------
        // Binding logic
        // -------------------------------------------------------

        void TryAutoBindLocalPlayer()
        {
            // already bound? cool
            if (_bound && player != null)
                return;

            // if someone dragged a reference manually in a dev scene,
            // just honor that.
            if (player != null)
            {
                SubscribeToPlayer(player);
                return;
            }

            // otherwise we discover the correct local player.
            // we look for a PlayerExperience whose parent has a NetworkObject
            // owned by *our* LocalClientId.
            ulong localId = 0;
            if (NetworkManager.Singleton != null)
            {
                localId = NetworkManager.Singleton.LocalClientId;
            }

            var all = FindObjectsByType<PlayerExperience>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                var pxp = all[i];
                if (!pxp) continue;

                var no = pxp.GetComponentInParent<NetworkObject>();
                if (!no) continue;

                // This is the magic: only bind to the player WE own.
                if (no.OwnerClientId == localId)
                {
                    SubscribeToPlayer(pxp);
                    break;
                }
            }
        }

        void SubscribeToPlayer(PlayerExperience pxp)
        {
            // clean old first, just in case
            UnsubscribeFromPlayer();

            player = pxp;
            if (player == null)
                return;

            player.OnProgressChanged += OnProgress;

            // seed UI immediately with current values
            OnProgress(player.Level, player.Xp, player.XpToNext);

            _bound = true;
        }

        void UnsubscribeFromPlayer()
        {
            if (player != null)
            {
                player.OnProgressChanged -= OnProgress;
            }
        }

        // -------------------------------------------------------
        // Event handlers from PlayerExperience
        // -------------------------------------------------------

        void OnProgress(int level, int xp, int xpToNext)
        {
            _target01 = xpToNext > 0 ? (float)xp / xpToNext : 1f;

            if (!label) return;

            if (xpToNext > 0)
            {
                int pct = Mathf.RoundToInt(_target01 * 100f);
                label.text = $"<b>Level {level}</b>  —  {xp} / {xpToNext}  ({pct}%)";
            }
            else
            {
                label.text = $"<b>Level {level}</b>  —  MAX";
            }
        }

    }
}

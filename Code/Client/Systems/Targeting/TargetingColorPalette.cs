using UnityEngine;

namespace Riviana.Client.Targeting
{
    public static class TargetingColorPalette
    {
        public static readonly Color Enemy   = new Color(1f, 0.2f, 0.2f, 1f);
        public static readonly Color Friend  = new Color(0.2f, 1f, 0.2f, 1f);
        public static readonly Color Neutral = new Color(1f, 0.85f, 0.2f, 1f);
        public static readonly Color Default = new Color(0.2f, 0.9f, 1f, 1f);

        // Optional: cache layer IDs to avoid LayerToName calls (recommended).
        // If a layer doesn't exist, NameToLayer returns -1 and the checks still work.
        private static readonly int EnemyLayerId   = LayerMask.NameToLayer("Enemy");
        private static readonly int FriendLayerId  = LayerMask.NameToLayer("Friend");
        private static readonly int NeutralLayerId = LayerMask.NameToLayer("Neutral");
        private static readonly int PlayerLayerId  = LayerMask.NameToLayer("Player");

        public static Color FromLayer(int layer)
        {
            // Use cached IDs when possible (fast path).
            if (IsEnemyLayer(layer)) return Enemy;
            if (IsFriendLayer(layer)) return Friend;
            if (IsNeutralLayer(layer)) return Neutral;

            // Preserve your existing behavior: "Player" is treated as Friend.
            if (IsPlayerLayer(layer)) return Friend;

            return Default;
        }

        public static bool IsEnemyLayer(int layer)
        {
            if (EnemyLayerId >= 0) return layer == EnemyLayerId;

            // Fallback if layer wasn't found at startup for some reason.
            return string.Equals(LayerMask.LayerToName(layer), "Enemy", System.StringComparison.Ordinal);
        }

        public static bool IsFriendLayer(int layer)
        {
            if (FriendLayerId >= 0) return layer == FriendLayerId;
            return string.Equals(LayerMask.LayerToName(layer), "Friend", System.StringComparison.Ordinal);
        }

        public static bool IsNeutralLayer(int layer)
        {
            if (NeutralLayerId >= 0) return layer == NeutralLayerId;
            return string.Equals(LayerMask.LayerToName(layer), "Neutral", System.StringComparison.Ordinal);
        }

        public static bool IsPlayerLayer(int layer)
        {
            if (PlayerLayerId >= 0) return layer == PlayerLayerId;
            Debug.Log("PlayerLayerLOLOLOLO");
            return string.Equals(LayerMask.LayerToName(layer), "Player", System.StringComparison.Ordinal);
        }

        /// <summary>
        /// Convenience: "friendly" in UI terms = Friend OR Player.
        /// </summary>
        public static bool IsFriendlyLayer(int layer) => IsFriendLayer(layer) || IsPlayerLayer(layer);

        /// <summary>
        /// Convenience: targetable by your palette rules (Enemy/Friend/Neutral/Player).
        /// </summary>
        public static bool IsTargetableLayer(int layer) =>
            IsEnemyLayer(layer) || IsNeutralLayer(layer) || IsFriendlyLayer(layer);

        public static LayerMask DefaultTargetMask =>
            LayerMask.GetMask("Player", "Enemy", "Neutral", "Friend");
    }
}

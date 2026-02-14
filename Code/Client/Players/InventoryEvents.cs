using System;

namespace Riviana.Client.Players
{
    /// <summary>
    /// Global event hub for inventory mutations.
    /// Any system that changes inventory MUST raise this.
    /// </summary>
    public static class InventoryEvents
    {
        /// <param name="characterId">Character whose inventory changed</param>
        /// <param name="reason">Optional debug reason</param>
        public static event Action<string, string> InventoryChanged;

        public static void RaiseInventoryChanged(string characterId, string reason = null)
        {
            InventoryChanged?.Invoke(characterId, reason);
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Riviana.Client;
using Riviana.Client.Targeting;
using Riviana.Client.Party;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Riviana.Client.Chat
{
    public sealed partial class ChatUIController : MonoBehaviour
    {
        private void RequestPartyInviteByName(string targetName)
        {
            string trimmedName = targetName?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                AddSystemMessage("Usage: /invite <playerName>");
                return;
            }

            // Optional: avoid inviting yourself
            if (TryGetLocalIdentity(out _, out _, out var localName)
                && !string.IsNullOrWhiteSpace(localName)
                && string.Equals(localName, trimmedName, StringComparison.OrdinalIgnoreCase))
            {
                AddSystemMessage("You cannot invite yourself.");
                return;
            }

            // IMPORTANT: only show “Inviting …” if we can resolve a real player locally
            if (!TryFindAnyPlayerByName(trimmedName, out _))
            {
                AddSystemMessage($"Player \"{trimmedName}\" not found.");
                return;
            }

            var localPlayer = NetworkManager.Singleton?.SpawnManager?.GetLocalPlayerObject();
            if (localPlayer == null)
            {
                AddSystemMessage("Party invite failed: no local player.");
                return;
            }

            var persistence = localPlayer.GetComponent<Riviana.Client.PlayerPersistence>();
            if (persistence == null)
            {
                AddSystemMessage("Party invite failed: no player persistence.");
                return;
            }

            persistence.InviteToPartyServerRpc(trimmedName);
            AddSystemMessage($"Inviting {trimmedName} to your party...");
        }


        private void RequestLeaveParty()
        {
            if (!PartyService.TryGetLocalPartyId(out _))
            {
                AddSystemMessage("You are not in a party.");
                return;
            }

            var localPlayer = NetworkManager.Singleton?.SpawnManager?.GetLocalPlayerObject();
            if (localPlayer == null)
            {
                AddSystemMessage("Leave party failed: no local player.");
                return;
            }

            var persistence = localPlayer.GetComponent<PlayerPersistence>();
            if (persistence == null)
            {
                AddSystemMessage("Leave party failed: no player persistence.");
                return;
            }

            persistence.LeavePartyServerRpc();
        }

        private void RequestKickFromParty()
        {
            // If there is no context at all, fail early (prevents default 0 from being misread as "host").
            if (_contextNetId == 0
                && string.IsNullOrWhiteSpace(_contextCharacterId)
                && string.IsNullOrWhiteSpace(_contextSenderName))
            {
                AddSystemMessage("Kick failed: missing target.");
                return;
            }

            // Re-resolve only if currently unknown sentinel.
            if (_contextOwnerClientId == ulong.MaxValue)
                _contextOwnerClientId = ResolveContextOwnerClientId(_contextNetId, _contextCharacterId, _contextSenderName);

            if (_contextOwnerClientId == ulong.MaxValue)
            {
                AddSystemMessage("Kick failed: missing target.");
                return;
            }

            var localPlayer = NetworkManager.Singleton?.SpawnManager?.GetLocalPlayerObject();
            if (localPlayer == null)
            {
                AddSystemMessage("Kick failed: no local player.");
                return;
            }

            var persistence = localPlayer.GetComponent<PlayerPersistence>();
            if (persistence == null)
            {
                AddSystemMessage("Kick failed: no player persistence.");
                return;
            }

            persistence.KickFromPartyServerRpc(_contextOwnerClientId);
        }

    }
}

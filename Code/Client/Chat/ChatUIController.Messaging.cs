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
using Riviana.Client.UI;
using Riviana.Client.Targeting;
using Riviana.Client.Party;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Riviana.Client.Chat
{
    public sealed partial class ChatUIController : MonoBehaviour
    {

        private const float TargetCommandMaxRangeMeters = 150f;
        private void SubmitInput()
        {
            if (inputField == null) return;

            string raw = inputField.text;

            if (string.IsNullOrWhiteSpace(raw))
            {
                inputField.SetTextWithoutNotify(string.Empty);
                ResetPendingChannel();
                ApplyChannelVisuals();
                UpdatePlaceholderVisibility(focused: inputField.isFocused);
                return;
            }

            // Local-only commands
            if (TryHandleLocalCommand(raw, out bool resetChannel))
            {
                if (resetChannel)
                {
                    inputField.SetTextWithoutNotify(string.Empty);
                    ResetPendingChannel();
                    ApplyChannelVisuals();
                }
                UpdatePlaceholderVisibility(focused: inputField.isFocused);
                return;
            }

            // If user didn’t prefix, use pending channel
            string text = raw.Trim();

            // Also allow inline prefixes on submit if they pasted “/y hello”
            var submitChannel = _pendingChannel;
            if (text.StartsWith("/"))
            {
                // ParseCommand will strip known prefixes and return channel if present.
                var tmp = text;
                var parsed = ParseCommand(ref tmp);
                if (!string.IsNullOrWhiteSpace(tmp))
                {
                    submitChannel = parsed;
                    text = tmp;
                }
            }

            if (_chatNet == null)
                _chatNet = FindLocalChatNet();

            if (submitChannel == ChatChannel.Whisper && _whisperTargetNetId == 0)
            {
                AddSystemMessage("Whisper requires a target. Right-click a name or use /r.");
                UpdatePlaceholderVisibility(focused: inputField.isFocused);
                return;
            }

            if (submitChannel == ChatChannel.Party && !PartyService.TryGetLocalPartyId(out _))
            {
                // var msg = EscapeText();
                AddSystemMessage("Party chat requires a party. Invite someone with /invite {name}.");
                UpdatePlaceholderVisibility(focused: inputField.isFocused);
                return;
            }

            if (submitChannel == ChatChannel.Whisper)
            {
                ulong localNetId = GetLocalPlayerNetId();
                if (_whisperTargetNetId != 0 && localNetId != 0 && _whisperTargetNetId == localNetId)
                {
                    AddSystemMessage("You cannot whisper yourself.");
                    UpdatePlaceholderVisibility(focused: inputField.isFocused);
                    return;
                }

                if (TryResolveSenderMeta(_whisperTargetNetId, out var targetMeta)
                    && ChatIgnoreService.IsIgnored(targetMeta.CharacterId, _whisperTargetNetId, targetMeta.SenderName))
                {
                    string targetName = string.IsNullOrWhiteSpace(targetMeta.SenderName) ? "that player" : targetMeta.SenderName;
                    AddSystemMessage($"{targetName} is ignoring you.");
                    UpdatePlaceholderVisibility(focused: inputField.isFocused);
                    return;
                }
            }

            if (_chatNet != null)
            {
                _chatNet.ClearAwayStatusForActivity(showMessage: true);
                _chatNet.SendChatServerRpc(text, (byte)submitChannel, _whisperTargetNetId);
            }
            else
                AddSystemMessage("Chat unavailable: no local player chat component.");

            inputField.SetTextWithoutNotify(string.Empty);

            // Reset pending channel after send
            if (submitChannel != ChatChannel.Whisper && submitChannel != ChatChannel.Party)
                ResetPendingChannel();
            ApplyChannelVisuals();

            if (inputField.isActiveAndEnabled)
            {
                inputField.Select();
                inputField.ActivateInputField();
            }

            UpdatePlaceholderVisibility(focused: inputField.isFocused);
        }

        private PlayerChatNet FindLocalChatNet()
        {
            var localPlayer = NetworkManager.Singleton?.SpawnManager?.GetLocalPlayerObject();
            if (localPlayer == null) return null;
            return localPlayer.GetComponent<PlayerChatNet>();
        }

        private void HandleChatMessage(ChatMessage message)
        {
            // Treat any sender called "System" as a system message (independent of net id / host / client).
            bool isSystem = IsSystemTarget(message.SenderName);

            if (!isSystem)
            {
                _senderByNetId[message.SenderNetId] = new SenderMeta(
                    message.SenderName,
                    message.CharacterId,
                    message.SenderLevel);

                if (!string.IsNullOrWhiteSpace(message.SenderName))
                    _lastNetIdByNameLower[message.SenderName.Trim()] = message.SenderNetId;

                CacheIgnoredName(message.SenderNetId, message.CharacterId, message.SenderName);
            }

            if (ChatIgnoreService.IsIgnored(message.CharacterId, message.SenderNetId, message.SenderName))
                return;

            if (IsLocalWhisperTarget(message))
            {
                _lastWhisperSenderNetId = message.SenderNetId;
                _lastWhisperSenderName = message.SenderName;
            }

            string formattedMessage = FormatMessageWithLinks(message.Message);
            string time = message.Timestamp.ToLocalTime().ToString("HH:mm");

            if (isSystem)
            {
                // Do NOT show [Lv X] for system messages, and do not make the sender clickable.
                string sysHex = ColorToHex(systemColor);
                string safeName = EscapeText(message.SenderName);

                string line = $"<color={sysHex}>[{time}] {safeName}: {formattedMessage}</color>";
                _lines.Add(line);
            }
            else
            {
                var channelColorHex = ChannelColor(message.Channel);

                string lvlHex = LevelToHex(message.SenderLevel);
                string lvlTag = $"<color={lvlHex}>[Lv {Mathf.Clamp(message.SenderLevel, 1, 100)}]</color>";

                string safeName = EscapeText(message.SenderName);
                string nameLink = $"<link=p:{message.SenderNetId}><u>{safeName}</u></link>";

                string line = $"<color={channelColorHex}>[{time}] {lvlTag} {nameLink}: {formattedMessage}</color>";
                _lines.Add(line);
            }

            if (_lines.Count > maxMessages)
                _lines.RemoveAt(0);

            _builder.Clear();
            for (int i = 0; i < _lines.Count; i++)
                _builder.AppendLine(_lines[i]);

            if (historyField != null)
            {
                historyField.SetTextWithoutNotify(_builder.ToString());
                _scrollToBottomPending = true;
            }
        }

        private void AddSystemMessage(string message)
        {
            var time = DateTime.Now.ToString("HH:mm");
            string line = $"<color={ColorToHex(systemColor)}>[{time}] {EscapeText(message)}</color>";
            _lines.Add(line);
            if (_lines.Count > maxMessages)
                _lines.RemoveAt(0);

            _builder.Clear();
            for (int i = 0; i < _lines.Count; i++)
                _builder.AppendLine(_lines[i]);

            if (historyField != null)
            {
                historyField.SetTextWithoutNotify(_builder.ToString());
                _scrollToBottomPending = true;
            }
        }

        private string ChannelColor(ChatChannel channel)
        {
            return channel switch
            {
                ChatChannel.Yell => ColorToHex(yellColor),
                ChatChannel.Zone => ColorToHex(zoneColor),
                ChatChannel.Whisper => ColorToHex(whisperColor),
                ChatChannel.Party => ColorToHex(partyColor),
                _ => ColorToHex(sayColor)
            };
        }

        private ChatChannel ParseCommand(ref string text)
        {
            var trimmed = text.Trim();
            if (!trimmed.StartsWith("/")) return ChatChannel.Say;

            var lower = trimmed.ToLowerInvariant();

            if (lower.StartsWith("/r "))
                return StripCommand(ref text, 3, ChatChannel.Whisper);
            if (lower.StartsWith("/y "))
                return StripCommand(ref text, 3, ChatChannel.Yell);
            if (lower.StartsWith("/z "))
                return StripCommand(ref text, 3, ChatChannel.Zone);
            if (lower.StartsWith("/p "))
                return StripCommand(ref text, 3, ChatChannel.Party);
            if (lower.StartsWith("/c ") || lower.StartsWith("/s "))
                return StripCommand(ref text, 3, ChatChannel.Say);

            return ChatChannel.Say;
        }

        private static ChatChannel StripCommand(ref string text, int commandLength, ChatChannel channel)
        {
            text = text.Substring(commandLength).TrimStart();
            return channel;
        }

        private bool TryHandleLocalCommand(string raw, out bool resetChannel)
        {
            resetChannel = true;
            string trimmed = raw.Trim();
            if (!trimmed.StartsWith("/")) return false;

            // /target and /tar (alias)
            if (trimmed.StartsWith("/target", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("/tar", StringComparison.OrdinalIgnoreCase))
            {
                // Accept "/target ..." or "/tar ..." only when the command is exact or followed by whitespace.
                // Prevents matching "/targeting" or "/tardy".
                bool isTarget = trimmed.StartsWith("/target", StringComparison.OrdinalIgnoreCase);
                int cmdLen = isTarget ? 7 : 4; // "/target" length=7, "/tar" length=4

                if (trimmed.Length > cmdLen && !char.IsWhiteSpace(trimmed[cmdLen]))
                    return false; // not actually the command, treat as normal chat

                string args = trimmed.Length > cmdLen ? trimmed.Substring(cmdLen).Trim() : string.Empty;

                if (args.Equals("none", StringComparison.OrdinalIgnoreCase)
                    || args.Equals("-1", StringComparison.OrdinalIgnoreCase)
                    || args.Equals("clear", StringComparison.OrdinalIgnoreCase))
                {
                    ClearSelectedTarget();
                    return true;
                }

                if (string.IsNullOrWhiteSpace(args))
                {
                    AddSystemMessage("Usage: /target <name> or /tar <name> or /target none");
                    return true;
                }

                if (TrySelectTargetByName(args, out string matchedName))
                {
                    if (!string.IsNullOrWhiteSpace(matchedName))
                        AddSystemMessage($"Targeting {matchedName}.");
                    return true;
                }

                AddSystemMessage($"Target \"{args}\" not found.");
                return true;
            }

            if (trimmed.Equals("/layout", StringComparison.OrdinalIgnoreCase))
            {
                ActionBarLayoutWindow layoutWindow = null;
#if UNITY_2023_1_OR_NEWER
                layoutWindow = FindFirstObjectByType<ActionBarLayoutWindow>(FindObjectsInactive.Include);
#else
                var all = Resources.FindObjectsOfTypeAll<ActionBarLayoutWindow>();
                if (all != null && all.Length > 0)
                    layoutWindow = all[0];
#endif
                if (layoutWindow != null)
                    layoutWindow.ToggleWindow();
                else
                    AddSystemMessage("Layout window not found.");

                return true;
            }

            if (trimmed.StartsWith("/kick", StringComparison.OrdinalIgnoreCase))
            {
                string name = trimmed.Length > 5 ? trimmed.Substring(5).Trim() : string.Empty;
                if (string.IsNullOrWhiteSpace(name))
                {
                    AddSystemMessage("Usage: /kick <playerName>");
                    return true;
                }

                RequestKickFromPartyByName(name);
                return true;
            }

            if (trimmed.Equals("/ignored", StringComparison.OrdinalIgnoreCase))
            {
                ShowIgnoredListPanel();
                return true;
            }

            if (trimmed.StartsWith("/r", StringComparison.OrdinalIgnoreCase))
            {
                resetChannel = false;
                string replyText = trimmed.Length > 2 ? trimmed.Substring(2).TrimStart() : string.Empty;

                if (!TryActivateWhisperReply(replyText))
                {
                    AddSystemMessage("No recent whisper to reply to.");
                    resetChannel = true;
                }

                return true;
            }

            if (trimmed.StartsWith("/invite", StringComparison.OrdinalIgnoreCase))
            {
                string name = trimmed.Length > 7 ? trimmed.Substring(7).Trim() : string.Empty;
                if (string.IsNullOrWhiteSpace(name))
                {
                    AddSystemMessage("Usage: /invite <playerName>");
                    return true;
                }

                if (TryGetLocalIdentity(out _, out _, out var localName)
                    && !string.IsNullOrWhiteSpace(localName)
                    && string.Equals(localName, name, StringComparison.OrdinalIgnoreCase))
                {
                    AddSystemMessage("You cannot invite yourself.");
                    return true;
                }

                RequestPartyInviteByName(name);
                return true;
            }

            if (trimmed.StartsWith("/ignore ", StringComparison.OrdinalIgnoreCase))
            {
                string name = trimmed.Substring(8).Trim();
                if (string.IsNullOrWhiteSpace(name))
                {
                    AddSystemMessage("Usage: /ignore <playerName>");
                    return true;
                }

                if (TryGetLocalIdentity(out _, out _, out var localName)
                    && !string.IsNullOrWhiteSpace(localName)
                    && string.Equals(localName, name, StringComparison.OrdinalIgnoreCase))
                {
                    AddSystemMessage("You cannot ignore yourself.");
                    return true;
                }

                RequestIgnoreByName(name);

                return true;
            }

            if (trimmed.StartsWith("/unignore ", StringComparison.OrdinalIgnoreCase))
            {
                string name = trimmed.Substring(10).Trim();
                if (string.IsNullOrWhiteSpace(name))
                {
                    AddSystemMessage("Usage: /unignore <playerName>");
                    return true;
                }

                RequestUnignoreByName(name);

                return true;
            }

            if (trimmed.Equals("/afk", StringComparison.OrdinalIgnoreCase))
            {
                ToggleAwayStatus("AFK");
                return true;
            }

            if (trimmed.Equals("/away", StringComparison.OrdinalIgnoreCase))
            {
                ToggleAwayStatus("away");
                return true;
            }

            if (trimmed.Equals("/dnd", StringComparison.OrdinalIgnoreCase))
            {
                ToggleDndStatus();
                return true;
            }

            if (trimmed.StartsWith("/brb", StringComparison.OrdinalIgnoreCase))
            {
                string args = trimmed.Length > 4 ? trimmed.Substring(4).Trim() : string.Empty;
                if (string.IsNullOrWhiteSpace(args))
                {
                    ToggleBrbStatus();
                    return true;
                }

                if (!int.TryParse(args, out int minutes) || minutes <= 0)
                {
                    AddSystemMessage("Usage: /brb <minutes>");
                    return true;
                }

                SetBrbTimer(minutes);
                return true;
            }

            if (trimmed.StartsWith("/who", StringComparison.OrdinalIgnoreCase))
            {
                string args = trimmed.Length > 4 ? trimmed.Substring(4).Trim() : string.Empty;
                if (!TryBuildWhoQuery(args, out var query, out var error))
                {
                    AddSystemMessage(error ?? "Usage: /who or /who <name> or /who <min>-<max>");
                    return true;
                }

                ShowWhoListPanel(query);
                return true;
            }

            return false;
        }

        private void ToggleAwayStatus(string label)
        {
            if (!TryGetLocalChatNet(out var chatNet))
                return;

            if (chatNet.CurrentAwayStatus == ChatAwayStatus.Away)
            {
                chatNet.SetAwayStatus(ChatAwayStatus.None, 0);
                AddSystemMessage($"{label} cleared.");
                return;
            }

            if (chatNet.CurrentAwayStatus == ChatAwayStatus.Brb)
            {
                chatNet.SetAwayStatus(ChatAwayStatus.None, 0);
                AddSystemMessage("BRB cleared.");
            }

            chatNet.SetAwayStatus(ChatAwayStatus.Away, 0);
            AddSystemMessage($"You are now {label}.");
        }

        private void ToggleBrbStatus()
        {
            if (!TryGetLocalChatNet(out var chatNet))
                return;

            if (chatNet.CurrentAwayStatus == ChatAwayStatus.Brb)
            {
                chatNet.SetAwayStatus(ChatAwayStatus.None, 0);
                AddSystemMessage("BRB cleared.");
                return;
            }

            if (chatNet.CurrentAwayStatus == ChatAwayStatus.Away)
            {
                chatNet.SetAwayStatus(ChatAwayStatus.None, 0);
                AddSystemMessage("Away status cleared.");
            }

            chatNet.SetAwayStatus(ChatAwayStatus.Brb, 0);
            AddSystemMessage("BRB enabled.");
        }

        private void SetBrbTimer(int minutes)
        {
            if (!TryGetLocalChatNet(out var chatNet))
                return;

            int seconds = Mathf.Max(1, minutes) * 60;
            if (chatNet.CurrentAwayStatus == ChatAwayStatus.Away)
            {
                chatNet.SetAwayStatus(ChatAwayStatus.None, 0);
                AddSystemMessage("Away status cleared.");
            }
            chatNet.SetAwayStatus(ChatAwayStatus.Brb, seconds);
            AddSystemMessage($"BRB set for {minutes} minute{(minutes == 1 ? string.Empty : "s")}.");
        }

        private void ToggleDndStatus()
        {
            if (!TryGetLocalChatNet(out var chatNet))
                return;

            if (chatNet.CurrentAwayStatus != ChatAwayStatus.None)
            {
                chatNet.SetAwayStatus(ChatAwayStatus.None, 0);
                AddSystemMessage("Away status cleared.");
            }

            if (chatNet.IsDndActive)
            {
                chatNet.SetDndStatus(false);
                AddSystemMessage("Do Not Disturb cleared.");
                return;
            }

            chatNet.SetDndStatus(true);
            AddSystemMessage("Do Not Disturb enabled.");
        }

        private bool TryGetLocalChatNet(out PlayerChatNet chatNet)
        {
            chatNet = _chatNet != null ? _chatNet : FindLocalChatNet();
            if (chatNet == null)
            {
                AddSystemMessage("Chat unavailable: no local player chat component.");
                return false;
            }

            _chatNet = chatNet;
            return true;
        }

        private void RequestKickFromPartyByName(string targetName)
        {
            string trimmedName = targetName?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                AddSystemMessage("Usage: /kick <playerName>");
                return;
            }

            if (!PartyService.TryGetLocalPartyId(out int localPartyId) || localPartyId == 0)
            {
                AddSystemMessage("Kick requires a party.");
                return;
            }

            // Don’t allow /kick self (use context menu leave)
            if (TryGetLocalIdentity(out _, out _, out var localName)
                && !string.IsNullOrWhiteSpace(localName)
                && string.Equals(localName, trimmedName, StringComparison.OrdinalIgnoreCase))
            {
                AddSystemMessage("You cannot kick yourself. Use LEAVE PARTY.");
                return;
            }

            if (!TryFindPartyMemberByName(trimmedName, localPartyId, out var targetPersistence))
            {
                AddSystemMessage($"Player \"{trimmedName}\" is not in your party.");
                return;
            }

            var localPlayer = NetworkManager.Singleton?.SpawnManager?.GetLocalPlayerObject();
            if (localPlayer == null)
            {
                AddSystemMessage("Kick failed: no local player.");
                return;
            }

            var localPersistence = localPlayer.GetComponent<PlayerPersistence>();
            if (localPersistence == null)
            {
                AddSystemMessage("Kick failed: no player persistence.");
                return;
            }

            localPersistence.KickFromPartyServerRpc(targetPersistence.OwnerClientId);
            AddSystemMessage($"Kicking {trimmedName} from your party...");
        }

        private void RequestKickFromPartyByCharacterId(string characterId, string displayName)
        {
            if (string.IsNullOrWhiteSpace(characterId))
            {
                AddSystemMessage("Kick failed: missing character id.");
                return;
            }

            if (!PartyService.TryGetLocalPartyId(out int localPartyId) || localPartyId == 0)
            {
                AddSystemMessage("Kick requires a party.");
                return;
            }

            if (TryGetLocalIdentity(out _, out var localCharacterId, out _)
                && !string.IsNullOrWhiteSpace(localCharacterId)
                && string.Equals(localCharacterId, characterId, StringComparison.OrdinalIgnoreCase))
            {
                AddSystemMessage("You cannot kick yourself. Use LEAVE PARTY.");
                return;
            }

            var localPlayer = NetworkManager.Singleton?.SpawnManager?.GetLocalPlayerObject();
            if (localPlayer == null)
            {
                AddSystemMessage("Kick failed: no local player.");
                return;
            }

            var localPersistence = localPlayer.GetComponent<PlayerPersistence>();
            if (localPersistence == null)
            {
                AddSystemMessage("Kick failed: no player persistence.");
                return;
            }

            localPersistence.KickPartyMemberByCharacterIdServerRpc(characterId);
            string name = string.IsNullOrWhiteSpace(displayName) ? "that player" : displayName.Trim();
            AddSystemMessage($"Kicking {name} from your party...");
        }

        private bool TryFindPartyMemberByName(string name, int partyId, out PlayerPersistence found)
        {
            found = null;
            if (string.IsNullOrWhiteSpace(name) || partyId == 0) return false;

            var all = FindObjectsByType<PlayerPersistence>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var p in all)
            {
                if (p == null) continue;
                if (p.PartyId != partyId) continue;

                if (!string.IsNullOrWhiteSpace(p.CharacterName)
                    && string.Equals(p.CharacterName, name, StringComparison.OrdinalIgnoreCase))
                {
                    found = p;
                    return true;
                }
            }

            return false;
        }

        // Used by /invite gating: “does this player exist in-world right now?”
        private bool TryFindAnyPlayerByName(string name, out PlayerPersistence found)
        {
            found = null;
            if (string.IsNullOrWhiteSpace(name)) return false;

            var all = FindObjectsByType<PlayerPersistence>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var p in all)
            {
                if (p == null) continue;
                if (!string.IsNullOrWhiteSpace(p.CharacterName)
                    && string.Equals(p.CharacterName, name, StringComparison.OrdinalIgnoreCase))
                {
                    found = p;
                    return true;
                }
            }

            return false;
        }


        private void ClearSelectedTarget()
        {
            var manager = ResolveTargetingManager();
            if (manager != null)
                manager.ClearSelection();
        }

        private struct TargetCandidate
        {
            public readonly GameObject Target;
            public readonly string DisplayName;
            public readonly float Distance;

            public TargetCandidate(GameObject target, string displayName, float distance)
            {
                Target = target;
                DisplayName = displayName;
                Distance = distance;
            }
        }

        private bool TrySelectTargetByName(string rawName, out string matchedName)
        {
            matchedName = null;
            if (string.IsNullOrWhiteSpace(rawName))
                return false;

            var manager = ResolveTargetingManager();
            if (manager == null)
            {
                AddSystemMessage("Targeting unavailable.");
                return false;
            }

            string name = TrimSurroundingQuotes(rawName.Trim());
            if (string.IsNullOrWhiteSpace(name))
                return false;

            bool hasLocal = TryGetLocalPlayerPosition(out var localPos);
            var candidates = new List<TargetCandidate>(32);
            var seen = new HashSet<GameObject>();

            CollectPlayerCandidates(candidates, seen, localPos, hasLocal);
            CollectEnemyCandidates(candidates, seen, localPos, hasLocal);
            CollectGenericHealthCandidates(candidates, seen, localPos, hasLocal);

            if (candidates.Count == 0)
                return false;

            // Find the best match anywhere (used for "not found" vs "out of range" messaging).
            if (!TryFindBestCandidate(candidates, name, out var bestAny))
                return false;

            // If we can't resolve local position, we can't enforce distance safely.
            if (!hasLocal)
            {
                matchedName = bestAny.DisplayName;
                manager.SelectTarget(bestAny.Target);
                return true;
            }

            // Enforce range: prefer a best match within range if possible.
            float maxRange = TargetCommandMaxRangeMeters;

            if (bestAny.Distance <= maxRange)
            {
                matchedName = bestAny.DisplayName;
                manager.SelectTarget(bestAny.Target);
                return true;
            }

            // Try again but only among in-range candidates (in case the "bestAny" is out of range
            // but another match is in range).
            var inRange = new List<TargetCandidate>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (c.Distance <= maxRange)
                    inRange.Add(c);
            }

            if (inRange.Count > 0 && TryFindBestCandidate(inRange, name, out var bestInRange))
            {
                matchedName = bestInRange.DisplayName;
                manager.SelectTarget(bestInRange.Target);
                return true;
            }

            // Match exists, but none are within range -> emit specific message and treat as handled.
            int meters = Mathf.RoundToInt(maxRange);
            string display = string.IsNullOrWhiteSpace(bestAny.DisplayName) ? name : bestAny.DisplayName;
            AddSystemMessage($"Target \"{display}\" is out of range ({meters}m).");

            // Return true so caller doesn't also print "not found".
            matchedName = null;
            return true;
        }


        private static string TrimSurroundingQuotes(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            if (text.Length < 2) return text;
            char first = text[0];
            char last = text[text.Length - 1];
            if ((first == '"' && last == '"') || (first == '\'' && last == '\''))
                return text.Substring(1, text.Length - 2).Trim();
            return text;
        }

        private static bool TryFindBestCandidate(List<TargetCandidate> candidates, string name, out TargetCandidate best)
        {
            best = default;
            bool found = false;

            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (string.IsNullOrWhiteSpace(c.DisplayName)) continue;
                if (!string.Equals(c.DisplayName, name, StringComparison.OrdinalIgnoreCase)) continue;

                if (!found || c.Distance < best.Distance)
                {
                    best = c;
                    found = true;
                }
            }

            if (found) return true;

            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (string.IsNullOrWhiteSpace(c.DisplayName)) continue;
                if (c.DisplayName.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) continue;

                if (!found || c.Distance < best.Distance)
                {
                    best = c;
                    found = true;
                }
            }

            return found;
        }

        private void CollectPlayerCandidates(
            List<TargetCandidate> candidates,
            HashSet<GameObject> seen,
            Vector3 localPos,
            bool hasLocal)
        {
            var all = FindObjectsByType<PlayerPersistence>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var p in all)
            {
                if (p == null) continue;
                if (!p.gameObject.activeInHierarchy) continue;

                string name = !string.IsNullOrWhiteSpace(p.CharacterName) ? p.CharacterName : p.gameObject.name;
                AddCandidate(p.gameObject, name, candidates, seen, localPos, hasLocal);
            }
        }

        private void CollectEnemyCandidates(
            List<TargetCandidate> candidates,
            HashSet<GameObject> seen,
            Vector3 localPos,
            bool hasLocal)
        {
            var all = FindObjectsByType<Riviana.Client.EnemyInit>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var e in all)
            {
                if (e == null) continue;
                if (!e.gameObject.activeInHierarchy) continue;

                var health = e.GetComponentInParent<Riviana.Client.Health>()
                             ?? e.GetComponentInChildren<Riviana.Client.Health>(true);
                if (health != null && health.IsDead) continue;

                string displayName = ResolveEnemyDisplayName(e);
                AddCandidate(e.gameObject, displayName, candidates, seen, localPos, hasLocal);
            }
        }

        private void CollectGenericHealthCandidates(
            List<TargetCandidate> candidates,
            HashSet<GameObject> seen,
            Vector3 localPos,
            bool hasLocal)
        {
            var all = FindObjectsByType<Riviana.Client.Health>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var h in all)
            {
                if (h == null || h.IsDead) continue;

                if (h.GetComponentInParent<PlayerPersistence>() != null) continue;
                if (h.GetComponentInParent<Riviana.Client.EnemyInit>() != null) continue;

                var root = h.gameObject;
                if (root == null || !root.activeInHierarchy) continue;

                string name = root.name;
                AddCandidate(root, name, candidates, seen, localPos, hasLocal);
            }
        }

        private static void AddCandidate(
            GameObject target,
            string displayName,
            List<TargetCandidate> candidates,
            HashSet<GameObject> seen,
            Vector3 localPos,
            bool hasLocal)
        {
            if (target == null) return;
            if (string.IsNullOrWhiteSpace(displayName)) return;
            if (!seen.Add(target)) return;

            float distance = hasLocal ? Vector3.Distance(localPos, target.transform.position) : 0f;
            candidates.Add(new TargetCandidate(target, displayName.Trim(), distance));
        }

        private static string ResolveEnemyDisplayName(Riviana.Client.EnemyInit enemy)
        {
            if (enemy == null) return null;

            string displayName = null;
            string enemyId = enemy.enemyId;
            if (!string.IsNullOrEmpty(enemyId))
            {
                var db = Riviana.Systems.JsonGameDatabase.Instance;
                var cfg = db != null ? db.EnemyOrNull(enemyId) : null;
                if (!string.IsNullOrEmpty(cfg?.name))
                    displayName = cfg.name;
            }

            if (string.IsNullOrEmpty(displayName))
            {
                var rawName = string.IsNullOrEmpty(enemyId) ? enemy.gameObject.name : enemyId;
                displayName = rawName.Replace('_', ' ');
            }

            return displayName;
        }

        private bool TryGetLocalPlayerPosition(out Vector3 position)
        {
            var localPlayer = NetworkManager.Singleton?.SpawnManager?.GetLocalPlayerObject();
            if (localPlayer != null)
            {
                position = localPlayer.transform.position;
                return true;
            }

            position = Vector3.zero;
            return false;
        }

        private TargetingManager ResolveTargetingManager()
        {
            if (_targetingManager != null)
                return _targetingManager;

            _targetingManager = FindFirstObjectByType<TargetingManager>(FindObjectsInactive.Include);
            return _targetingManager;
        }

        private bool TryResolveSender(string name, out ResolvedSender resolved)
        {
            resolved = default;

            if (string.IsNullOrWhiteSpace(name))
                return false;

            if (_lastNetIdByNameLower.TryGetValue(name.Trim(), out var netId))
            {
                if (_senderByNetId.TryGetValue(netId, out var meta))
                {
                    resolved = new ResolvedSender
                    {
                        SenderNetId = netId,
                        CharacterId = meta.CharacterId,
                        SenderName = meta.SenderName,
                        SenderLevel = meta.SenderLevel
                    };
                    return true;
                }

                resolved = new ResolvedSender
                {
                    SenderNetId = netId,
                    CharacterId = null,
                    SenderName = name,
                    SenderLevel = 1
                };
                return true;
            }

            return false;
        }

        private bool TryResolveSenderMeta(ulong netId, out SenderMeta meta)
        {
            if (netId != 0 && _senderByNetId.TryGetValue(netId, out meta))
                return true;

            meta = default;
            return false;
        }

        private void CacheIgnoredName(ulong netId, string characterId, string senderName)
        {
            if (!string.IsNullOrWhiteSpace(senderName))
            {
                if (netId != 0)
                    _ignoredNameByNetId[netId] = senderName;
                if (!string.IsNullOrWhiteSpace(characterId))
                    _ignoredNameByCharacterId[characterId] = senderName;
            }
        }

        private void RemoveIgnoredNameCache(ulong netId, string characterId)
        {
            if (netId != 0)
                _ignoredNameByNetId.Remove(netId);
            if (!string.IsNullOrWhiteSpace(characterId))
                _ignoredNameByCharacterId.Remove(characterId);
        }

        private bool IsLocalSender(ResolvedSender resolved)
        {
            return IsSelfTarget(resolved.SenderNetId, resolved.CharacterId, resolved.SenderName);
        }

        private bool IsSelfTarget(ulong netId, string characterId, string senderName)
        {
            if (!TryGetLocalIdentity(out var localNetId, out var localCharacterId, out var localName))
                return false;

            if (localNetId != 0 && netId != 0 && localNetId == netId)
                return true;

            if (!string.IsNullOrWhiteSpace(localCharacterId)
                && !string.IsNullOrWhiteSpace(characterId)
                && string.Equals(localCharacterId, characterId, StringComparison.OrdinalIgnoreCase))
                return true;

            if (!string.IsNullOrWhiteSpace(localName)
                && !string.IsNullOrWhiteSpace(senderName)
                && string.Equals(localName, senderName, StringComparison.OrdinalIgnoreCase))
                return true;

            return false;
        }

        private static bool IsSystemTarget(string senderName)
        {
            return !string.IsNullOrWhiteSpace(senderName)
                && senderName.Trim().Equals("System", StringComparison.OrdinalIgnoreCase);
        }

        private bool TryGetLocalIdentity(out ulong netId, out string characterId, out string name)
        {
            netId = GetLocalPlayerNetId();
            characterId = null;
            name = null;

            var localPlayer = NetworkManager.Singleton?.SpawnManager?.GetLocalPlayerObject();
            if (localPlayer == null)
                return netId != 0;

            var persistence = localPlayer.GetComponent<Riviana.Client.PlayerPersistence>();
            if (persistence != null)
            {
                characterId = persistence.CharacterId;
                name = persistence.CharacterName;
            }

            return netId != 0 || !string.IsNullOrWhiteSpace(characterId) || !string.IsNullOrWhiteSpace(name);
        }

        private ulong GetLocalPlayerNetId()
        {
            return NetworkManager.Singleton?.SpawnManager?.GetLocalPlayerObject()?.NetworkObjectId ?? 0;
        }

        private bool IsLocalWhisperTarget(ChatMessage message)
        {
            if (message == null || message.Channel != ChatChannel.Whisper)
                return false;

            ulong localNetId = GetLocalPlayerNetId();
            return localNetId != 0 && message.WhisperTargetNetId == localNetId;
        }
    }
}

using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Riviana.Client.Party;

namespace Riviana.Client.Chat
{
    public sealed class PlayerChatNet : NetworkBehaviour
    {
        private const int MaxMessageLength = 256;
        private const float SayRange = 50f;
        private const float YellRange = 200f;

        [SerializeField] private Color sayBubbleColor = Color.white;
        [SerializeField] private Color yellBubbleColor = new Color(0.95f, 0.2f, 0.2f);
        [SerializeField] private Color zoneBubbleColor = new Color(0.6f, 0.8f, 1f);
        [SerializeField] private Color whisperBubbleColor = new Color(0.75f, 0.4f, 1f);
        [SerializeField] private Color partyBubbleColor = new Color(1f, 0.9f, 0.2f);

        [SerializeField] private ChatBubbleAnchor bubbleAnchor;
        [SerializeField] private ChatStatusAnchor statusAnchor;
        [SerializeField] private Sprite afkSprite;
        [SerializeField] private Sprite dndSprite;
        [SerializeField] private Sprite brbSprite;
        [SerializeField] private float autoReplyCooldownSeconds = 10f;

        // Prevent immediate auto-clear from micro jitter right after manually setting AFK/BRB.
        private float _suppressAutoClearUntilUnscaled;
        private const float ManualStatusGraceSeconds = 0.15f;

        private readonly NetworkVariable<byte> _awayStatus = new(
            (byte)ChatAwayStatus.None,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> _dndStatus = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<long> _awayStatusEndUtcSeconds = new(
            0L,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _awayStatusDurationSeconds = new(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly Dictionary<ulong, float> _lastAutoReplyBySender = new();
        private Vector3 _lastPosition;
        private bool _hasPosition;

        public ChatAwayStatus CurrentAwayStatus => (ChatAwayStatus)_awayStatus.Value;
        public long CurrentAwayEndUtcSeconds => _awayStatusEndUtcSeconds.Value;
        public int CurrentAwayDurationSeconds => _awayStatusDurationSeconds.Value;
        public bool IsDndActive => _dndStatus.Value;

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (bubbleAnchor == null)
                bubbleAnchor = GetComponent<ChatBubbleAnchor>();
            if (statusAnchor == null)
                statusAnchor = GetComponent<ChatStatusAnchor>();
            if (statusAnchor == null)
                statusAnchor = gameObject.AddComponent<ChatStatusAnchor>();
            statusAnchor.SetTargetRoot(transform);

            if (afkSprite == null)
                afkSprite = Resources.Load<Sprite>("StateIcons/AfkSprite");
            if (dndSprite == null)
                dndSprite = Resources.Load<Sprite>("StateIcons/DnDSprite");
            if (brbSprite == null)
                brbSprite = Resources.Load<Sprite>("StateIcons/BrbSprite");

            _awayStatus.OnValueChanged += HandleAwayStatusChanged;
            _awayStatusEndUtcSeconds.OnValueChanged += HandleAwayStatusEndChanged;
            _awayStatusDurationSeconds.OnValueChanged += HandleAwayStatusDurationChanged;
            _dndStatus.OnValueChanged += HandleDndStatusChanged;

            ApplyAwayStatus();
        }

        public override void OnNetworkDespawn()
        {
            _awayStatus.OnValueChanged -= HandleAwayStatusChanged;
            _awayStatusEndUtcSeconds.OnValueChanged -= HandleAwayStatusEndChanged;
            _awayStatusDurationSeconds.OnValueChanged -= HandleAwayStatusDurationChanged;
            _dndStatus.OnValueChanged -= HandleDndStatusChanged;
            base.OnNetworkDespawn();
        }

        private void Update()
        {
            if (!IsOwner) return;

            AutoClearAwayOnMovement();

            if (CurrentAwayStatus == ChatAwayStatus.Brb && _awayStatusEndUtcSeconds.Value > 0)
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (now >= _awayStatusEndUtcSeconds.Value)
                    SetAwayStatus(ChatAwayStatus.None, 0);
            }
        }

        public void ClearAwayStatusForActivity(bool showMessage = false)
        {
            if (!IsOwner) return;

            var status = CurrentAwayStatus;
            if (status == ChatAwayStatus.None)
                return;

            SetAwayStatus(ChatAwayStatus.None, 0);
            if (showMessage)
                EmitLocalSystemMessage(status == ChatAwayStatus.Brb ? "BRB cleared." : "Away status cleared.");
        }

        private void AutoClearAwayOnMovement()
        {
            Vector3 currentPosition = transform.position;

            // Always keep a baseline, even when not away, so we never compare against stale positions.
            if (!_hasPosition)
            {
                _lastPosition = currentPosition;
                _hasPosition = true;
                return;
            }

            // If not away, just keep tracking the baseline.
            if (CurrentAwayStatus == ChatAwayStatus.None)
            {
                _lastPosition = currentPosition;
                return;
            }

            // Grace window after manually setting AFK/BRB to avoid immediate clears from tiny drift/jitter.
            if (Time.unscaledTime < _suppressAutoClearUntilUnscaled)
            {
                _lastPosition = currentPosition;
                return;
            }

            if ((currentPosition - _lastPosition).sqrMagnitude > 0.0001f)
                ClearAwayStatusForActivity(showMessage: true);

            _lastPosition = currentPosition;
        }


        public void SetAwayStatus(ChatAwayStatus status, int brbSeconds)
        {
            if (!IsOwner) return;

            // When manually enabling a status, reset movement baseline and suppress auto-clear briefly.
            if (status != ChatAwayStatus.None)
            {
                _lastPosition = transform.position;
                _hasPosition = true;
                _suppressAutoClearUntilUnscaled = Time.unscaledTime + ManualStatusGraceSeconds;
            }

            long endUtcSeconds = brbSeconds > 0
                ? DateTimeOffset.UtcNow.AddSeconds(brbSeconds).ToUnixTimeSeconds()
                : 0;

            SetAwayStatusServerRpc((byte)status, endUtcSeconds, brbSeconds);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SetAwayStatusServerRpc(byte statusValue, long endUtcSeconds, int durationSeconds, RpcParams rpcParams = default)
        {
            _awayStatus.Value = statusValue;
            _awayStatusEndUtcSeconds.Value = endUtcSeconds;
            _awayStatusDurationSeconds.Value = durationSeconds;
        }

        public void SetDndStatus(bool enabled)
        {
            if (!IsOwner) return;
            SetDndStatusServerRpc(enabled);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SetDndStatusServerRpc(bool enabled, RpcParams rpcParams = default)
        {
            _dndStatus.Value = enabled;
        }

        private void HandleAwayStatusChanged(byte previousValue, byte newValue)
        {
            ApplyAwayStatus();
        }

        private void HandleAwayStatusEndChanged(long previousValue, long newValue)
        {
            ApplyAwayStatus();
        }

        private void HandleAwayStatusDurationChanged(int previousValue, int newValue)
        {
            ApplyAwayStatus();
        }

        private void HandleDndStatusChanged(bool previousValue, bool newValue)
        {
            ApplyAwayStatus();
        }

        private void ApplyAwayStatus()
        {
            if (statusAnchor == null)
                return;

            var status = (ChatAwayStatus)_awayStatus.Value;
            if (status == ChatAwayStatus.None && !_dndStatus.Value)
            {
                statusAnchor.ClearStatus();
                return;
            }

            Sprite icon = status switch
            {
                ChatAwayStatus.Brb => brbSprite,
                _ => afkSprite
            };

            bool showText = status == ChatAwayStatus.Brb && _awayStatusEndUtcSeconds.Value > 0;

            statusAnchor.ShowStatuses(
                status == ChatAwayStatus.None ? null : icon,
                showText,
                _awayStatusEndUtcSeconds.Value,
                _dndStatus.Value ? dndSprite : null);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void SendChatServerRpc(string message, byte channelValue, ulong whisperTargetNetId = 0, RpcParams rpcParams = default)
        {
            if (string.IsNullOrWhiteSpace(message)) return;

            var cleaned = CleanMessage(message);
            if (string.IsNullOrWhiteSpace(cleaned)) return;

            var channel = ParseChannel(channelValue);
            var senderClientId = rpcParams.Receive.SenderClientId;

            var senderObject = NetworkManager.Singleton?.ConnectedClients[senderClientId]?.PlayerObject;
            if (senderObject == null) return;

            var senderTransform = senderObject.transform;
            var senderPersistence = senderObject.GetComponent<PlayerPersistence>();

            string senderName =
                senderPersistence != null && !string.IsNullOrWhiteSpace(senderPersistence.CharacterName)
                    ? senderPersistence.CharacterName
                    : $"Player {senderClientId}";

            string characterId = senderPersistence != null ? senderPersistence.CharacterId : null;
            int senderLevel = TryResolveLevel(senderObject.gameObject);

            string sceneName = senderObject.gameObject.scene.name;

            TryLogAudit(senderClientId, senderName, characterId, cleaned, channel, sceneName, whisperTargetNetId);

            var recipients = CollectRecipients(senderClientId, senderTransform.position, sceneName, channel, whisperTargetNetId);
            if (recipients.Count == 0) return;

            long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var sendParams = new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = recipients.ToArray() }
            };

            ReceiveChatClientRpc(
                senderName,
                characterId,
                senderLevel,
                cleaned,
                (byte)channel,
                NetworkObjectId,
                timestamp,
                sceneName,
                whisperTargetNetId,
                sendParams);
        }

        [ClientRpc]
        private void ReceiveChatClientRpc(
            string senderName,
            string characterId,
            int senderLevel,
            string message,
            byte channelValue,
            ulong senderNetId,
            long timestamp,
            string sceneName,
            ulong whisperTargetNetId,
            ClientRpcParams rpcParams = default)
        {
            var channel = ParseChannel(channelValue);
            var time = DateTimeOffset.FromUnixTimeSeconds(timestamp);

            ChatEvents.Raise(new ChatMessage(
                senderName,
                message,
                channel,
                senderNetId,
                time,
                sceneName,
                characterId,
                senderLevel,
                whisperTargetNetId));

            if (bubbleAnchor != null)
            {

                bool isIgnored = ChatIgnoreService.IsIgnored(characterId, senderNetId, senderName);
                // If this is a whisper to me AND I am ignoring the sender
                if (channel == ChatChannel.Whisper
                    && IsLocalWhisperTarget(whisperTargetNetId)
                    && isIgnored)
                {
                    // Notify the sender (client-only feedback)
                    // Ask server to notify the sender (Client B)
                    NotifyIgnoredServerRpc(
                        senderNetId,
                        GetLocalCharacterName()
                    );
                    return; // swallow message entirely
                }

                if (channel == ChatChannel.Whisper
                    && IsLocalWhisperTarget(whisperTargetNetId)
                    && !isIgnored)
                {
                    TrySendStatusAutoReplyFromLocal(senderNetId);
                }

                if (!isIgnored && (channel != ChatChannel.Whisper || IsLocalWhisperTarget(whisperTargetNetId)))
                {
                    var bubbleColor = channel switch
                    {
                        ChatChannel.Yell => yellBubbleColor,
                        ChatChannel.Zone => zoneBubbleColor,
                        ChatChannel.Whisper => whisperBubbleColor,
                        ChatChannel.Party => partyBubbleColor,
                        _ => sayBubbleColor
                    };

                    bubbleAnchor.ShowMessage(message, bubbleColor);
                }
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void NotifyIgnoredServerRpc(ulong senderNetId, string ignoringPlayerName)
        {
            if (NetworkManager.Singleton == null)
                return;

            if (!NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(senderNetId, out var senderObj))
                return;

            ulong senderClientId = senderObj.OwnerClientId;

            // Build a runtime target: send ONLY to that one client
            var target = RpcTarget.Single(senderClientId, RpcTargetUse.Temp);

            // Because NotifyIgnoredClientRpc is SendTo.SpecifiedInParams, we pass the target via RpcParams
            NotifyIgnoredClientRpc(ignoringPlayerName, target);
        }

        [Rpc(SendTo.SpecifiedInParams)]
        private void NotifyIgnoredClientRpc(string ignoringPlayerName, RpcParams rpcParams = default)
        {
            string msg = string.IsNullOrWhiteSpace(ignoringPlayerName)
                ? "This player is ignoring you."
                : $"{ignoringPlayerName} is ignoring you.";

            ChatEvents.Raise(new ChatMessage(
                senderName: "System",
                message: msg,
                channel: ChatChannel.Whisper,
                senderNetId: 0,
                timestamp: DateTimeOffset.UtcNow,
                sceneName: string.Empty,
                characterId: null,
                senderLevel: 0,
                whisperTargetNetId: 0
            ));
        }

        private static void TrySendStatusAutoReplyFromLocal(ulong senderNetId)
        {
            if (senderNetId == 0 || NetworkManager.Singleton == null) return;

            var localPlayer = NetworkManager.Singleton.SpawnManager?.GetLocalPlayerObject();
            if (localPlayer == null) return;

            var localChatNet = localPlayer.GetComponent<PlayerChatNet>();
            if (localChatNet == null || !localChatNet.IsOwner) return;

            localChatNet.TrySendStatusAutoReply(senderNetId);
        }

        private void TrySendStatusAutoReply(ulong senderNetId)
        {
            if (!IsOwner) return;
            if (senderNetId == 0 || senderNetId == NetworkObjectId) return;

            var status = CurrentAwayStatus;
            bool dndActive = _dndStatus.Value;
            if (status == ChatAwayStatus.None && !dndActive) return;

            if (_lastAutoReplyBySender.TryGetValue(senderNetId, out var lastTime)
                && Time.unscaledTime - lastTime < autoReplyCooldownSeconds)
            {
                return;
            }

            string reply = BuildStatusAutoReply(status, dndActive);
            if (string.IsNullOrWhiteSpace(reply)) return;

            _lastAutoReplyBySender[senderNetId] = Time.unscaledTime;

            SendChatServerRpc(reply, (byte)ChatChannel.Whisper, senderNetId);
        }

        private string BuildStatusAutoReply(ChatAwayStatus status, bool dndActive)
        {
            string localName = GetLocalCharacterName();
            string namePrefix = string.IsNullOrWhiteSpace(localName) ? string.Empty : $"{localName} is ";

            string awayMessage = status switch
            {
                ChatAwayStatus.Away => $"{namePrefix}away from keyboard.",
                ChatAwayStatus.Brb => BuildBrbAutoReply(localName),
                _ => string.Empty
            };

            string dndMessage = dndActive
                ? $"{namePrefix}in Do Not Disturb mode."
                : string.Empty;

            if (!string.IsNullOrWhiteSpace(awayMessage) && !string.IsNullOrWhiteSpace(dndMessage))
                return $"{awayMessage} {dndMessage}";

            return !string.IsNullOrWhiteSpace(awayMessage) ? awayMessage : dndMessage;
        }

        private string BuildBrbAutoReply(string localName)
        {
            int durationSeconds = _awayStatusDurationSeconds.Value;
            long endUtcSeconds = _awayStatusEndUtcSeconds.Value;

            if (durationSeconds <= 0 || endUtcSeconds <= 0)
                return string.IsNullOrWhiteSpace(localName)
                    ? "Be Right Back."
                    : $"{localName} is BRB. Be Right Back.";

            string durationLabel = FormatDurationMinutes(durationSeconds);
            string remainingLabel = FormatRemainingTime(endUtcSeconds);
            string brbMessage = $"Be Right Back: {durationLabel} | {remainingLabel} remain";

            return string.IsNullOrWhiteSpace(localName)
                ? brbMessage
                : $"{localName} is BRB. {brbMessage}";
        }

        private void EmitLocalSystemMessage(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;

            ChatEvents.Raise(new ChatMessage(
                senderName: "System",
                message: message,
                channel: ChatChannel.Say,
                senderNetId: 0,
                timestamp: DateTimeOffset.UtcNow,
                sceneName: string.Empty,
                characterId: null,
                senderLevel: 0,
                whisperTargetNetId: 0
            ));
        }

        private static string FormatDurationMinutes(int durationSeconds)
        {
            int minutes = Mathf.Max(1, Mathf.CeilToInt(durationSeconds / 60f));
            return minutes == 1 ? "1 minute" : $"{minutes} minutes";
        }

        private static string FormatRemainingTime(long endUtcSeconds)
        {
            long remaining = endUtcSeconds - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (remaining <= 0)
                return "less than a minute";

            long minutes = remaining / 60;
            long seconds = remaining % 60;

            if (minutes > 0)
                return $"{minutes} mins {seconds} seconds";

            return $"{seconds} seconds";
        }

        private string GetLocalCharacterName()
        {
            var local = NetworkManager.Singleton?
                .SpawnManager?.GetLocalPlayerObject();

            var persistence = local != null
                ? local.GetComponent<PlayerPersistence>()
                : null;

            return persistence?.CharacterName;
        }



        private static string CleanMessage(string message)
        {
            if (message == null) return string.Empty;

            var cleaned = message.Replace("\r", " ").Replace("\n", " ").Trim();
            if (cleaned.Length > MaxMessageLength)
                cleaned = cleaned.Substring(0, MaxMessageLength);

            return cleaned;
        }

        private static ChatChannel ParseChannel(byte channelValue)
        {
            return channelValue switch
            {
                (byte)ChatChannel.Yell => ChatChannel.Yell,
                (byte)ChatChannel.Zone => ChatChannel.Zone,
                (byte)ChatChannel.Whisper => ChatChannel.Whisper,
                (byte)ChatChannel.Party => ChatChannel.Party,
                _ => ChatChannel.Say
            };
        }

        private List<ulong> CollectRecipients(ulong senderClientId, Vector3 senderPos, string sceneName, ChatChannel channel, ulong whisperTargetNetId)
        {
            var recipients = new List<ulong>();

            if (NetworkManager.Singleton == null) return recipients;

            if (channel == ChatChannel.Whisper)
            {
                if (!TryResolveWhisperTargetClientId(whisperTargetNetId, out var targetClientId))
                    return recipients;

                recipients.Add(senderClientId);
                if (targetClientId != senderClientId)
                    recipients.Add(targetClientId);

                return recipients;
            }

            if (channel == ChatChannel.Party)
            {
                var members = PartyService.GetPartyMembersForClient(senderClientId);
                foreach (var member in members)
                {
                    if (member == null) continue;
                    var netObj = member.GetComponent<NetworkObject>();
                    if (netObj != null)
                        recipients.Add(netObj.OwnerClientId);
                }

                return recipients;
            }

            float range = channel switch
            {
                ChatChannel.Yell => YellRange,
                ChatChannel.Zone => float.MaxValue,
                _ => SayRange
            };

            foreach (var kv in NetworkManager.Singleton.ConnectedClients)
            {
                var client = kv.Value;
                if (client?.PlayerObject == null) continue;

                var go = client.PlayerObject.gameObject;
                if (go.scene.name != sceneName) continue;

                if (channel == ChatChannel.Zone)
                {
                    recipients.Add(client.ClientId);
                    continue;
                }

                float dist = Vector3.Distance(senderPos, client.PlayerObject.transform.position);
                if (dist <= range)
                    recipients.Add(client.ClientId);
            }

            return recipients;
        }

        private static bool TryResolveWhisperTargetClientId(ulong targetNetId, out ulong targetClientId)
        {
            targetClientId = 0;

            if (targetNetId == 0 || NetworkManager.Singleton == null) return false;

            if (!NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(targetNetId, out var obj))
                return false;

            targetClientId = obj.OwnerClientId;
            return true;
        }

        private static bool IsLocalWhisperTarget(ulong whisperTargetNetId)
        {
            if (whisperTargetNetId == 0 || NetworkManager.Singleton == null)
                return false;

            var localPlayer = NetworkManager.Singleton.SpawnManager?.GetLocalPlayerObject();
            return localPlayer != null && localPlayer.NetworkObjectId == whisperTargetNetId;
        }

        private static int TryResolveLevel(GameObject playerRoot)
        {
            // We know PlayerExperience exists in your project (PlayerPersistence references it),
            // but we avoid hard-coding the property name by using reflection.
            try
            {
                var pxp = playerRoot.GetComponentInChildren<PlayerExperience>(true);
                if (pxp == null) return 1;

                var t = pxp.GetType();
                foreach (var propName in new[] { "Level", "CurrentLevel", "level", "currentLevel" })
                {
                    var p = t.GetProperty(propName);
                    if (p != null && p.PropertyType == typeof(int))
                        return Mathf.Max(1, (int)p.GetValue(pxp));
                }

                foreach (var fieldName in new[] { "Level", "CurrentLevel", "level", "currentLevel" })
                {
                    var f = t.GetField(fieldName);
                    if (f != null && f.FieldType == typeof(int))
                        return Mathf.Max(1, (int)f.GetValue(pxp));
                }
            }
            catch
            {
                // ignore, fallback
            }

            return 1;
        }

        private void TryLogAudit(
            ulong senderClientId,
            string senderName,
            string characterId,
            string msg,
            ChatChannel channel,
            string sceneName,
            ulong whisperTargetNetId)
        {
            if (!IsServer || ServerApi.I == null || string.IsNullOrWhiteSpace(msg))
                return;

            string accountId = null;
            string resolvedCharacterId = characterId;

            if (NetworkBootstrap.ApprovedClients.TryGetValue(senderClientId, out var payload) && payload != null)
            {
                accountId = payload.accountId;

                if (string.IsNullOrWhiteSpace(resolvedCharacterId))
                    resolvedCharacterId = payload.characterId;
            }

            // Resolve whisper target fields (recipient)
            string targetCharacterId = null;
            string targetCharacterName = null;

            if (channel == ChatChannel.Whisper && whisperTargetNetId != 0 && NetworkManager.Singleton != null)
            {
                if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(whisperTargetNetId, out var targetObj)
                    && targetObj != null)
                {
                    var targetPersistence = targetObj.GetComponent<PlayerPersistence>();
                    if (targetPersistence != null)
                    {
                        targetCharacterId = targetPersistence.CharacterId;
                        targetCharacterName = !string.IsNullOrWhiteSpace(targetPersistence.CharacterName)
                            ? targetPersistence.CharacterName
                            : $"Player {targetObj.OwnerClientId}";
                    }
                    else
                    {
                        // Fallback (still helps investigations if persistence is missing)
                        targetCharacterName = $"Player {targetObj.OwnerClientId}";
                    }
                }
            }

            var dto = new ServerApi.ChatAuditDto
            {
                accountId = accountId,
                characterId = resolvedCharacterId,
                characterName = senderName,
                message = msg,
                channel = channel.ToString().ToLowerInvariant(),
                scene = sceneName,
                sentAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),

                // NEW
                targetCharacterId = targetCharacterId,
                targetCharacterName = targetCharacterName
            };

            ServerApi.I.StartCoroutine(ServerApi.I.Server.PostChatAudit(
                dto,
                ok: () => { },
                fail: e => Debug.LogWarning($"[ChatAudit] {e}")
            ));
        }
    }
}

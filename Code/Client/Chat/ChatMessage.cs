using System;

namespace Riviana.Client.Chat
{
    public sealed class ChatMessage
    {
        public ChatMessage(
            string senderName,
            string message,
            ChatChannel channel,
            ulong senderNetId,
            DateTimeOffset timestamp,
            string sceneName,
            string characterId,
            int senderLevel,
            ulong whisperTargetNetId)
        {
            SenderName = senderName ?? string.Empty;
            Message = message ?? string.Empty;
            Channel = channel;
            SenderNetId = senderNetId;
            Timestamp = timestamp;
            SceneName = sceneName ?? string.Empty;

            CharacterId = string.IsNullOrWhiteSpace(characterId) ? null : characterId;
            SenderLevel = senderLevel <= 0 ? 1 : senderLevel;
            WhisperTargetNetId = whisperTargetNetId;
        }

        // Backwards-compatible constructor (if any older call sites still exist)
        public ChatMessage(
            string senderName,
            string message,
            ChatChannel channel,
            ulong senderNetId,
            DateTimeOffset timestamp,
            string sceneName)
            : this(senderName, message, channel, senderNetId, timestamp, sceneName, null, 1, 0)
        {
        }

        public string SenderName { get; }
        public string Message { get; }
        public ChatChannel Channel { get; }
        public ulong SenderNetId { get; }
        public DateTimeOffset Timestamp { get; }
        public string SceneName { get; }

        // Phase 1/2 fields
        public string CharacterId { get; }
        public int SenderLevel { get; }
        public ulong WhisperTargetNetId { get; }
    }
}

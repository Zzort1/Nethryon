using System;

namespace Riviana.Client.Chat
{
    public static class ChatEvents
    {
        public static event Action<ChatMessage> OnChatMessage;

        public static void Raise(ChatMessage message)
        {
            OnChatMessage?.Invoke(message);
        }
    }
}

using System;
using System.Collections.Generic;

namespace Riviana.Client.Chat
{
    /// <summary>
    /// Client-side ignore state. Used by BOTH ChatUIController (log) and PlayerChatNet (bubbles).
    /// Not persisted yet (easy to add PlayerPrefs later).
    /// </summary>
    public static class ChatIgnoreService
    {
        public readonly struct IgnoreSource
        {
            public readonly string SourceCharacterId;
            public readonly string SourceCharacterName;
            public readonly string IgnoredAccountId;

            public IgnoreSource(string sourceCharacterId, string sourceCharacterName, string ignoredAccountId)
            {
                SourceCharacterId = sourceCharacterId;
                SourceCharacterName = sourceCharacterName;
                IgnoredAccountId = ignoredAccountId;
            }
        }

        private static readonly HashSet<string> IgnoredCharacterIds = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<ulong> IgnoredSenderNetIds = new();
        private static readonly List<IgnoreSource> SourceIgnores = new();

        public static bool IsIgnored(string characterId, ulong senderNetId, string senderName)
        {
            if (!string.IsNullOrWhiteSpace(characterId) && IgnoredCharacterIds.Contains(characterId))
                return true;

            if (senderNetId != 0 && IgnoredSenderNetIds.Contains(senderNetId))
                return true;

            // NOTE: We intentionally do NOT ignore by name as a primary key because names can collide/change.
            // Name-based ignore in UI resolves to characterId/netId if we have seen the sender recently.
            return false;
        }

        public static void Ignore(string characterId, ulong senderNetId)
        {
            if (!string.IsNullOrWhiteSpace(characterId))
                IgnoredCharacterIds.Add(characterId);

            if (senderNetId != 0)
                IgnoredSenderNetIds.Add(senderNetId);
        }

        public static void Unignore(string characterId, ulong senderNetId)
        {
            if (!string.IsNullOrWhiteSpace(characterId))
                IgnoredCharacterIds.Remove(characterId);

            if (senderNetId != 0)
                IgnoredSenderNetIds.Remove(senderNetId);
        }

        public static void ReplaceIgnoredCharacterIds(IEnumerable<string> characterIds)
        {
            IgnoredCharacterIds.Clear();

            if (characterIds == null)
                return;

            foreach (var id in characterIds)
            {
                if (!string.IsNullOrWhiteSpace(id))
                    IgnoredCharacterIds.Add(id.Trim());
            }
        }

        public static void SetSourceIgnores(IEnumerable<IgnoreSource> sources)
        {
            SourceIgnores.Clear();

            if (sources == null)
                return;

            SourceIgnores.AddRange(sources);
        }

        public static void AddSourceIgnore(string sourceCharacterId, string sourceCharacterName, string ignoredAccountId)
        {
            // Prefer ID-based uniqueness
            if (!string.IsNullOrWhiteSpace(sourceCharacterId))
            {
                if (SourceIgnores.Exists(s =>
                        string.Equals(s.SourceCharacterId, sourceCharacterId, StringComparison.OrdinalIgnoreCase)))
                    return;
            }
            else if (!string.IsNullOrWhiteSpace(sourceCharacterName))
            {
                // Best-effort uniqueness by name only when no id exists
                if (SourceIgnores.Exists(s =>
                        string.IsNullOrWhiteSpace(s.SourceCharacterId) &&
                        string.Equals(s.SourceCharacterName, sourceCharacterName, StringComparison.OrdinalIgnoreCase)))
                    return;
            }

            SourceIgnores.Add(new IgnoreSource(sourceCharacterId, sourceCharacterName, ignoredAccountId));
        }

        public static void RemoveSourceIgnore(string sourceCharacterId, string sourceCharacterName)
        {
            if (!string.IsNullOrWhiteSpace(sourceCharacterId))
            {
                SourceIgnores.RemoveAll(source =>
                    string.Equals(source.SourceCharacterId, sourceCharacterId, StringComparison.OrdinalIgnoreCase));
                return;
            }

            if (string.IsNullOrWhiteSpace(sourceCharacterName))
                return;

            SourceIgnores.RemoveAll(source =>
                string.Equals(source.SourceCharacterName, sourceCharacterName, StringComparison.OrdinalIgnoreCase));
        }

        public static void ApplyServerIgnoreResponse(ServerApi.IgnoredCharactersResponse response)
        {
            ReplaceIgnoredCharacterIds(response?.ignoredCharacterIds);

            var sources = new List<IgnoreSource>();
            if (response?.sourceIgnores != null)
            {
                foreach (var source in response.sourceIgnores)
                    sources.Add(new IgnoreSource(source.sourceCharacterId, source.sourceCharacterName, source.ignoredAccountId));
            }

            SetSourceIgnores(sources);
        }

        public static IReadOnlyList<IgnoreSource> GetSourceIgnores() => SourceIgnores;
        public static bool HasSourceIgnores => SourceIgnores.Count > 0;

        public static IReadOnlyCollection<string> GetIgnoredCharacterIds() => IgnoredCharacterIds;
        public static IReadOnlyCollection<ulong> GetIgnoredSenderNetIds() => IgnoredSenderNetIds;
    }
}

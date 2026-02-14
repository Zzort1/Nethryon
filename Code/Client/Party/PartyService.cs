using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Unity.Collections;
using Riviana.Client;

namespace Riviana.Client.Party
{
    public static class PartyService
    {
        public const int MaxPartySize = 5;
        private static int _nextPartyId = 1;
        private static readonly Dictionary<ulong, PendingInvite> PendingInvites = new();
        private static readonly Dictionary<int, PartyRoster> Parties = new();
        private static readonly Dictionary<string, int> CharacterToPartyId = new();
        private static readonly Dictionary<ulong, string> ClientToCharacterId = new();
        private static readonly Dictionary<int, Dictionary<string, PartyRosterEntry>> ClientRosters = new();

        private readonly struct PendingInvite
        {
            public PendingInvite(ulong inviterClientId, string inviterName)
            {
                InviterClientId = inviterClientId;
                InviterName = inviterName;
            }

            public ulong InviterClientId { get; }
            public string InviterName { get; }
        }

        private sealed class PartyRoster
        {
            public PartyRoster(int partyId)
            {
                PartyId = partyId;
            }

            public int PartyId { get; }
            public readonly Dictionary<string, PartyMemberRecord> Members = new();
        }

        private sealed class PartyMemberRecord
        {
            public PartyMemberRecord(string characterId)
            {
                CharacterId = characterId;
            }

            public string CharacterId { get; }
            public string Name;
            public int Level;
            public ulong ClientId;
            public bool IsOnline;
        }

        public struct PartyRosterEntry : INetworkSerializable
        {
            public FixedString64Bytes CharacterId;
            public FixedString64Bytes Name;
            public int Level;
            public bool IsOnline;
            public ulong ClientId;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref CharacterId);
                serializer.SerializeValue(ref Name);
                serializer.SerializeValue(ref Level);
                serializer.SerializeValue(ref IsOnline);
                serializer.SerializeValue(ref ClientId);
            }
        }

        public static bool TryInviteByName(ulong inviterClientId, string targetName)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer) return false;
            if (string.IsNullOrWhiteSpace(targetName)) return false;

            if (!TryGetPlayer(inviterClientId, out var inviter)) return false;
            if (!TryFindByName(targetName, out var target))
            {
                inviter.SendSystemMessageClient($"Player \"{targetName}\" not found.");
                return false;
            }

            if (inviter == target)
                return false;

            int inviterParty = inviter.PartyId;
            int targetParty = target.PartyId;

            if (targetParty != 0)
            {
                inviter.SendSystemMessageClient($"{GetDisplayName(target)} is already in a party.");
                return false;
            }

            if (inviterParty == 0)
            {
                var inviterName = GetDisplayName(inviter);
                PendingInvites[target.OwnerClientId] = new PendingInvite(inviterClientId, inviterName);
                target.SendPartyInviteClient(inviterName, inviterClientId);
                inviter.SendSystemMessageClient($"Party invite sent to {GetDisplayName(target)}.");
                return true;
            }

            int partySize = GetPartySize(inviterParty);
            if (partySize >= MaxPartySize)
            {
                inviter.SendSystemMessageClient("Your party is already full.");
                return false;
            }

            var inviterDisplay = GetDisplayName(inviter);
            PendingInvites[target.OwnerClientId] = new PendingInvite(inviterClientId, inviterDisplay);
            target.SendPartyInviteClient(inviterDisplay, inviterClientId);
            inviter.SendSystemMessageClient($"Party invite sent to {GetDisplayName(target)}.");
            return true;
        }

        public static bool TryRespondToInvite(ulong inviteeClientId, ulong inviterClientId, bool accept)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer) return false;

            if (!PendingInvites.TryGetValue(inviteeClientId, out var pending) || pending.InviterClientId != inviterClientId)
            {
                if (TryGetPlayer(inviteeClientId, out var invitee))
                    invitee.SendSystemMessageClient("That party invite is no longer available.");
                return false;
            }

            PendingInvites.Remove(inviteeClientId);

            if (!TryGetPlayer(inviteeClientId, out var inviteePlayer))
                return false;

            string inviteeName = GetDisplayName(inviteePlayer);

            if (!accept)
            {
                inviteePlayer.SendSystemMessageClient("Party invite declined.");
                if (TryGetPlayer(inviterClientId, out var inviterDecline))
                    inviterDecline.SendSystemMessageClient($"{inviteeName} declined your party invite.");
                return true;
            }

            if (!TryGetPlayer(inviterClientId, out var inviter))
            {
                inviteePlayer.SendSystemMessageClient("Party invite failed: inviter is no longer online.");
                return false;
            }

            if (inviteePlayer.PartyId != 0)
            {
                inviteePlayer.SendSystemMessageClient("Party invite failed: you are already in a party.");
                return false;
            }

            int inviterPartyId = inviter.PartyId;
            if (inviterPartyId == 0)
            {
                int newPartyId = _nextPartyId++;
                inviter.SetPartyIdServer(newPartyId);
                inviteePlayer.SetPartyIdServer(newPartyId);
                RegisterMember(inviter, newPartyId);
                RegisterMember(inviteePlayer, newPartyId);
                BroadcastPartyRoster(newPartyId);
                inviter.SendSystemMessageClient($"{inviteeName} joined your party.");
                inviteePlayer.SendSystemMessageClient($"You joined {GetDisplayName(inviter)}'s party.");
                return true;
            }

            int partySize = GetPartySize(inviterPartyId);
            if (partySize >= MaxPartySize)
            {
                inviteePlayer.SendSystemMessageClient("Party invite failed: the party is full.");
                inviter.SendSystemMessageClient("Party invite failed: your party is full.");
                return false;
            }

            inviteePlayer.SetPartyIdServer(inviterPartyId);
            RegisterMember(inviter, inviterPartyId);
            RegisterMember(inviteePlayer, inviterPartyId);
            BroadcastPartyRoster(inviterPartyId);
            inviter.SendSystemMessageClient($"{inviteeName} joined your party.");
            inviteePlayer.SendSystemMessageClient($"You joined {GetDisplayName(inviter)}'s party.");
            return true;
        }

        public static bool TryLeaveParty(ulong clientId)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer) return false;
            if (!TryGetPlayer(clientId, out var player)) return false;

            int partyId = player.PartyId;
            if (partyId == 0)
            {
                player.SendSystemMessageClient("You are not in a party.");
                return false;
            }

            string name = GetDisplayName(player);
            player.SetPartyIdServer(0);
            player.SendSystemMessageClient("You left the party.");

            foreach (var member in GetPartyMembers(partyId))
            {
                if (member == null || member == player) continue;
                member.SendSystemMessageClient($"{name} left your party.");
            }

            RemoveMember(player, partyId);
            BroadcastPartyRoster(partyId);
            DisbandIfSolo(partyId);
            return true;
        }

        public static bool TryKickFromParty(ulong requesterClientId, ulong targetClientId)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer) return false;
            if (!TryGetPlayer(requesterClientId, out var requester)) return false;
            if (!TryGetPlayer(targetClientId, out var target)) return false;

            if (requester == target)
            {
                requester.SendSystemMessageClient("You cannot kick yourself.");
                return false;
            }

            int partyId = requester.PartyId;
            if (partyId == 0 || target.PartyId != partyId)
            {
                requester.SendSystemMessageClient("Kick failed: player is not in your party.");
                return false;
            }

            string targetName = GetDisplayName(target);
            target.SetPartyIdServer(0);
            target.SendSystemMessageClient("You were removed from the party.");
            requester.SendSystemMessageClient($"{targetName} was removed from the party.");

            foreach (var member in GetPartyMembers(partyId))
            {
                if (member == null || member == requester || member == target) continue;
                member.SendSystemMessageClient($"{targetName} was removed from the party.");
            }

            RemoveMember(target, partyId);
            BroadcastPartyRoster(partyId);
            DisbandIfSolo(partyId);
            return true;
        }

        public static bool TryKickFromPartyByCharacterId(ulong requesterClientId, string targetCharacterId)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer) return false;
            if (string.IsNullOrWhiteSpace(targetCharacterId)) return false;
            if (!TryGetPlayer(requesterClientId, out var requester)) return false;

            int partyId = requester.PartyId;
            if (partyId == 0)
            {
                requester.SendSystemMessageClient("Kick failed: you are not in a party.");
                return false;
            }

            if (!CharacterToPartyId.TryGetValue(targetCharacterId, out var targetPartyId) || targetPartyId != partyId)
            {
                requester.SendSystemMessageClient("Kick failed: player is not in your party.");
                return false;
            }

            if (Parties.TryGetValue(partyId, out var roster) && roster.Members.TryGetValue(targetCharacterId, out var record))
            {
                string targetName = !string.IsNullOrWhiteSpace(record.Name) ? record.Name : targetCharacterId;

                if (record.IsOnline && record.ClientId != 0 && TryGetPlayer(record.ClientId, out var onlineTarget))
                {
                    onlineTarget.SetPartyIdServer(0);
                    onlineTarget.SendSystemMessageClient("You were removed from the party.");
                }

                foreach (var member in GetPartyMembers(partyId))
                {
                    if (member == null || member == requester) continue;
                    member.SendSystemMessageClient($"{targetName} was removed from the party.");
                }

                requester.SendSystemMessageClient($"{targetName} was removed from the party.");

                if (record.IsOnline && record.ClientId != 0 && ClientToCharacterId.TryGetValue(record.ClientId, out var cid) && cid == targetCharacterId)
                    ClientToCharacterId.Remove(record.ClientId);

                CharacterToPartyId.Remove(targetCharacterId);
                roster.Members.Remove(targetCharacterId);

                BroadcastPartyRoster(partyId);
                DisbandIfSolo(partyId);
                return true;
            }

            requester.SendSystemMessageClient("Kick failed: player not found.");
            return false;
        }

        private static void DisbandIfSolo(int partyId)
        {
            if (partyId == 0) return;

            int rosterCount = GetRosterMemberCount(partyId);
            if (rosterCount < 0)
            {
                var remaining = GetPartyMembers(partyId);
                if (remaining.Count > 1) return;
                foreach (var member in remaining)
                {
                    if (member == null) continue;
                    member.SetPartyIdServer(0);
                    member.SendSystemMessageClient("Your party was disbanded.");
                }
                return;
            }

            if (rosterCount > 1) return;
            DisbandParty(partyId);
        }

        public static int GetPartySizeForClient(ulong clientId)
        {
            if (!TryGetPlayer(clientId, out var player)) return 0;
            return GetPartySize(player.PartyId);
        }

        public static int GetPartySize(int partyId)
        {
            if (partyId == 0) return 0;

            int count = 0;
            foreach (var entry in GetPartyMembers(partyId))
                if (entry != null) count++;

            return count;
        }

        public static List<PlayerPersistence> GetPartyMembersForClient(ulong clientId)
        {
            if (!TryGetPlayer(clientId, out var player)) return new List<PlayerPersistence>();
            return GetPartyMembers(player.PartyId);
        }

        public static List<PlayerPersistence> GetPartyMembers(int partyId)
        {
            var members = new List<PlayerPersistence>();
            if (partyId == 0) return members;
            if (NetworkManager.Singleton == null) return members;

            foreach (var kv in NetworkManager.Singleton.ConnectedClients)
            {
                var client = kv.Value;
                if (client?.PlayerObject == null) continue;

                var persistence = client.PlayerObject.GetComponent<PlayerPersistence>();
                if (persistence != null && persistence.PartyId == partyId)
                    members.Add(persistence);
            }

            return members;
        }

        public static void RegisterOnlinePlayer(PlayerPersistence player)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer) return;
            if (!TryGetCharacterId(player, out var characterId)) return;

            ClientToCharacterId[player.OwnerClientId] = characterId;

            if (CharacterToPartyId.TryGetValue(characterId, out var partyId) && partyId != 0)
            {
                var roster = GetOrCreateRoster(partyId);
                if (!roster.Members.TryGetValue(characterId, out var record))
                    record = new PartyMemberRecord(characterId);

                record.IsOnline = true;
                record.ClientId = player.OwnerClientId;
                record.Name = GetDisplayName(player);
                record.Level = GetLevel(player);
                roster.Members[characterId] = record;

                player.SetPartyIdServer(partyId);
                BroadcastPartyRoster(partyId);
            }
        }

        public static void HandleClientDisconnected(ulong clientId)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer) return;

            if (!ClientToCharacterId.TryGetValue(clientId, out var characterId))
                return;

            ClientToCharacterId.Remove(clientId);

            if (!CharacterToPartyId.TryGetValue(characterId, out var partyId) || partyId == 0)
                return;

            if (!Parties.TryGetValue(partyId, out var roster))
                return;

            if (!roster.Members.TryGetValue(characterId, out var record))
                return;

            record.IsOnline = false;
            record.ClientId = 0;
            roster.Members[characterId] = record;

            BroadcastPartyRoster(partyId);
        }

        public static bool TryGetPartyId(ulong clientId, out int partyId)
        {
            partyId = 0;
            if (!TryGetPlayer(clientId, out var player)) return false;
            partyId = player.PartyId;
            return partyId != 0;
        }

        public static bool TryGetLocalPartyId(out int partyId)
        {
            partyId = 0;
            if (NetworkManager.Singleton == null) return false;

            var local = NetworkManager.Singleton.SpawnManager?.GetLocalPlayerObject();
            if (local == null) return false;

            var persistence = local.GetComponent<PlayerPersistence>();
            if (persistence == null) return false;

            partyId = persistence.PartyId;
            return partyId != 0;
        }

        public static void ApplyClientRoster(int partyId, PartyRosterEntry[] entries)
        {
            if (partyId <= 0) return;
            if (entries == null)
            {
                ClientRosters.Remove(partyId);
                return;
            }

            var map = new Dictionary<string, PartyRosterEntry>(System.StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                string characterId = entry.CharacterId.ToString();
                if (string.IsNullOrWhiteSpace(characterId)) continue;
                map[characterId] = entry;
            }

            ClientRosters[partyId] = map;
        }

        public static List<PartyRosterEntry> GetClientRosterEntries(int partyId)
        {
            if (partyId <= 0) return null;
            if (!ClientRosters.TryGetValue(partyId, out var map)) return null;
            return new List<PartyRosterEntry>(map.Values);
        }

        public static void ClearClientRoster(int partyId)
        {
            if (partyId <= 0) return;
            ClientRosters.Remove(partyId);
        }

        private static void RegisterMember(PlayerPersistence player, int partyId)
        {
            if (!TryGetCharacterId(player, out var characterId)) return;
            if (partyId == 0) return;

            var roster = GetOrCreateRoster(partyId);
            if (!roster.Members.TryGetValue(characterId, out var record))
                record = new PartyMemberRecord(characterId);

            record.IsOnline = true;
            record.ClientId = player.OwnerClientId;
            record.Name = GetDisplayName(player);
            record.Level = GetLevel(player);
            roster.Members[characterId] = record;

            CharacterToPartyId[characterId] = partyId;
            ClientToCharacterId[player.OwnerClientId] = characterId;
        }

        private static void RemoveMember(PlayerPersistence player, int partyId)
        {
            if (!TryGetCharacterId(player, out var characterId)) return;

            CharacterToPartyId.Remove(characterId);
            if (ClientToCharacterId.TryGetValue(player.OwnerClientId, out var stored) && stored == characterId)
                ClientToCharacterId.Remove(player.OwnerClientId);

            if (!Parties.TryGetValue(partyId, out var roster)) return;

            roster.Members.Remove(characterId);
            if (roster.Members.Count == 0)
                Parties.Remove(partyId);
        }

        private static int GetRosterMemberCount(int partyId)
        {
            if (partyId == 0) return -1;
            return Parties.TryGetValue(partyId, out var roster) ? roster.Members.Count : -1;
        }

        private static void DisbandParty(int partyId)
        {
            if (!Parties.TryGetValue(partyId, out var roster))
                return;

            foreach (var kvp in roster.Members)
                CharacterToPartyId.Remove(kvp.Key);

            Parties.Remove(partyId);
            ClientRosters.Remove(partyId);

            var remainingOnline = GetPartyMembers(partyId);
            foreach (var member in remainingOnline)
            {
                if (member == null) continue;
                member.SetPartyIdServer(0);
                member.SendSystemMessageClient("Your party was disbanded.");
            }
        }

        private static PartyRoster GetOrCreateRoster(int partyId)
        {
            if (!Parties.TryGetValue(partyId, out var roster))
            {
                roster = new PartyRoster(partyId);
                Parties[partyId] = roster;
            }

            return roster;
        }

        private static void BroadcastPartyRoster(int partyId)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer) return;
            if (!Parties.TryGetValue(partyId, out var roster)) return;

            var entries = BuildRosterEntries(roster);
            if (entries == null) return;

            var onlineMembers = GetPartyMembers(partyId);
            foreach (var member in onlineMembers)
            {
                if (member == null) continue;
                member.SendPartyRosterClient(partyId, entries);
            }
        }

        private static PartyRosterEntry[] BuildRosterEntries(PartyRoster roster)
        {
            if (roster == null) return null;

            var list = new List<PartyRosterEntry>(roster.Members.Count);
            var updates = new List<PartyMemberRecord>(roster.Members.Count);

            foreach (var kvp in roster.Members)
            {
                var record = kvp.Value;
                if (record == null) continue;

                if (record.IsOnline && record.ClientId != 0 && TryGetPlayer(record.ClientId, out var online))
                {
                    record.Name = GetDisplayName(online);
                    record.Level = GetLevel(online);
                    updates.Add(record);
                }

                var entry = new PartyRosterEntry
                {
                    CharacterId = record.CharacterId ?? string.Empty,
                    Name = record.Name ?? string.Empty,
                    Level = Mathf.Max(1, record.Level),
                    IsOnline = record.IsOnline,
                    ClientId = record.ClientId
                };

                list.Add(entry);
            }

            if (updates.Count > 0)
            {
                for (int i = 0; i < updates.Count; i++)
                {
                    var record = updates[i];
                    if (record == null) continue;
                    roster.Members[record.CharacterId] = record;
                }
            }

            return list.ToArray();
        }

        private static bool TryGetPlayer(ulong clientId, out PlayerPersistence player)
        {
            player = null;
            if (NetworkManager.Singleton == null) return false;

            if (!NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out var client))
                return false;

            if (client?.PlayerObject == null) return false;

            player = client.PlayerObject.GetComponent<PlayerPersistence>();
            return player != null;
        }

        private static bool TryFindByName(string name, out PlayerPersistence player)
        {
            player = null;
            if (NetworkManager.Singleton == null) return false;

            foreach (var kv in NetworkManager.Singleton.ConnectedClients)
            {
                var client = kv.Value;
                if (client?.PlayerObject == null) continue;

                var persistence = client.PlayerObject.GetComponent<PlayerPersistence>();
                if (persistence == null) continue;

                if (!string.IsNullOrWhiteSpace(persistence.CharacterName)
                    && string.Equals(persistence.CharacterName, name, System.StringComparison.OrdinalIgnoreCase))
                {
                    player = persistence;
                    return true;
                }
            }

            return false;
        }

        private static string GetDisplayName(PlayerPersistence player)
        {
            if (player == null) return "Unknown";
            if (!string.IsNullOrWhiteSpace(player.CharacterName)) return player.CharacterName;
            return $"Player {player.OwnerClientId}";
        }

        private static int GetLevel(PlayerPersistence player)
        {
            if (player == null) return 1;
            var xp = player.GetComponentInChildren<PlayerExperience>(true);
            return xp != null ? Mathf.Max(1, xp.Level) : 1;
        }

        private static bool TryGetCharacterId(PlayerPersistence player, out string characterId)
        {
            characterId = null;
            if (player == null) return false;
            if (string.IsNullOrWhiteSpace(player.CharacterId)) return false;
            characterId = player.CharacterId;
            return true;
        }
    }
}

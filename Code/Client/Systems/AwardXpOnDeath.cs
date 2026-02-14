using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Riviana.Client.Party;

namespace Riviana.Client
{
    [RequireComponent(typeof(Health))]
    public sealed class AwardXpOnDeath : MonoBehaviour
    {
        [Header("Floating XP text placement")]
        [SerializeField] private Vector3 xpTextOffset = new Vector3(0f, 1.6f, 0f);

        private Health _health;
        private EnemyInit _enemy;
        private bool _awardGrantedForThisCorpse;

        void Awake()
        {
            _health = GetComponent<Health>();
            _enemy  = GetComponent<EnemyInit>();
            if (_health) _health.OnDeath += HandleDeath;
        }

        void OnDestroy()
        {
            if (_health) _health.OnDeath -= HandleDeath;
        }

        // SERVER ONLY
        private void HandleDeath()
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer) return;
            if (_awardGrantedForThisCorpse) return;
            _awardGrantedForThisCorpse = true;

            if (_health == null) return;

            ulong taggerId = _health.HasXpTag ? _health.XpTaggerClientId : _health.LastHitByClientId;
            if (taggerId == ulong.MaxValue) return;

            if (!TryGetPlayerObject(taggerId, out var taggerObj))
            {
                ulong fallbackId = _health.LastHitByClientId;
                if (fallbackId == ulong.MaxValue || !TryGetPlayerObject(fallbackId, out taggerObj)) return;
                taggerId = fallbackId;
            }

            var taggerXp = taggerObj.GetComponentInChildren<PlayerExperience>(true);
            int taggerLevel = taggerXp ? Mathf.Max(1, taggerXp.Level) : 1;
            int enemyLevel = _enemy ? Mathf.Max(1, _enemy.Snapshot.level) : taggerLevel;
            Vector3 xpTextPos = transform.position + xpTextOffset;

            int partyId = 0;
            PartyService.TryGetPartyId(taggerId, out partyId);

            List<PlayerPersistence> members = partyId != 0
                ? PartyService.GetPartyMembers(partyId)
                : GetSoloMemberList(taggerId);

            if (members.Count == 0) return;

            int highestLevel = 1;
            foreach (var member in members)
            {
                if (member == null) continue;
                int level = GetMemberLevel(member);
                if (level > highestLevel) highestLevel = level;
            }

            int basePool = ComputeAwardApprox(highestLevel, enemyLevel);
            float groupBonus = GetGroupBonusMultiplier(members.Count);
            float partyDamageFraction = ComputePartyDamageFraction(taggerId, partyId);
            int pool = Mathf.FloorToInt(basePool * groupBonus * partyDamageFraction);
            if (pool <= 0) return;

            var awards = new List<MemberAward>(members.Count);
            float totalWeight = 0f;

            foreach (var member in members)
            {
                if (member == null) continue;
                int level = GetMemberLevel(member);
                float weight = Mathf.Max(1f, ComputeAwardApprox(level, enemyLevel));
                totalWeight += weight;
                awards.Add(new MemberAward(member, level, weight));
            }

            if (awards.Count == 0 || totalWeight <= 0f) return;

            int distributed = 0;
            for (int i = 0; i < awards.Count; i++)
            {
                var entry = awards[i];
                int share = Mathf.FloorToInt(pool * (entry.Weight / totalWeight));
                entry.Share = share;
                awards[i] = entry;
                distributed += share;
            }

            int remainder = pool - distributed;
            if (remainder > 0)
            {
                awards.Sort((a, b) =>
                {
                    int weightCmp = b.Weight.CompareTo(a.Weight);
                    if (weightCmp != 0) return weightCmp;
                    int levelCmp = a.Level.CompareTo(b.Level);
                    if (levelCmp != 0) return levelCmp;
                    return a.Member.OwnerClientId.CompareTo(b.Member.OwnerClientId);
                });

                for (int i = 0; i < remainder; i++)
                {
                    int idx = i % awards.Count;
                    var entry = awards[idx];
                    entry.Share += 1;
                    awards[idx] = entry;
                }
            }

            foreach (var entry in awards)
            {
                if (entry.Share <= 0) continue;
                var progBridge = entry.Member.GetComponentInChildren<PlayerProgressServer>(true);
                if (!progBridge)
                {
                    Debug.LogWarning("[XP-DEBUG] No PlayerProgressServer on party member; cannot award.");
                    continue;
                }

                progBridge.AwardFromServer(entry.Share, enemyLevel, elite: false, xpTextPos);
            }
        }

        // Simple placeholder formula; replace with your real one
        private int ComputeAwardApprox(int playerLvl, int enemyLevel)
        {
            int basePerLevel = 1000 * Mathf.Max(1, playerLvl);
            int baseAward    = Mathf.Clamp(Mathf.RoundToInt(basePerLevel / 20f), 5, 99999);
            int delta        = enemyLevel - playerLvl;
            float mult       = (delta >= 0) ? (1f + 0.15f * Mathf.Min(delta, 5)) : (1f / Mathf.Pow(1.4f, -delta));
            return Mathf.Max(1, Mathf.RoundToInt(baseAward * mult));
        }

        private static bool TryGetPlayerObject(ulong clientId, out NetworkObject playerObj)
        {
            playerObj = null;
            if (NetworkManager.Singleton == null) return false;
            if (!NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out var client)) return false;
            playerObj = client.PlayerObject;
            return playerObj != null;
        }

        private static bool TryGetPlayerPersistence(ulong clientId, out PlayerPersistence player)
        {
            player = null;
            if (!TryGetPlayerObject(clientId, out var obj)) return false;
            player = obj.GetComponent<PlayerPersistence>();
            return player != null;
        }

        private static List<PlayerPersistence> GetSoloMemberList(ulong taggerId)
        {
            var members = new List<PlayerPersistence>(1);
            if (TryGetPlayerPersistence(taggerId, out var tagger))
                members.Add(tagger);
            return members;
        }

        private static int GetMemberLevel(PlayerPersistence member)
        {
            if (member == null) return 1;
            var xp = member.GetComponentInChildren<PlayerExperience>(true);
            return xp ? Mathf.Max(1, xp.Level) : 1;
        }

        private float ComputePartyDamageFraction(ulong taggerId, int partyId)
        {
            if (_health == null) return 0f;

            int maxHp = Mathf.Max(1, _health.Max);
            var damage = _health.GetDamageByAttackersSnapshot();
            if (damage.Count == 0) return 0f;

            int partyDamage = 0;
            foreach (var kv in damage)
            {
                if (kv.Value <= 0) continue;
                if (kv.Key == taggerId)
                {
                    partyDamage += kv.Value;
                    continue;
                }

                if (partyId != 0 && PartyService.TryGetPartyId(kv.Key, out var attackerParty) && attackerParty == partyId)
                    partyDamage += kv.Value;
            }

            partyDamage = Mathf.Clamp(partyDamage, 0, maxHp);
            return Mathf.Clamp01(partyDamage / (float)maxHp);
        }

        private static float GetGroupBonusMultiplier(int partySize)
        {
            return partySize switch
            {
                2 => 1.15f,
                3 => 1.20f,
                4 => 1.25f,
                5 => 1.30f,
                _ => 1f
            };
        }

        private struct MemberAward
        {
            public MemberAward(PlayerPersistence member, int level, float weight)
            {
                Member = member;
                Level = level;
                Weight = weight;
                Share = 0;
            }

            public PlayerPersistence Member { get; }
            public int Level { get; }
            public float Weight { get; }
            public int Share { get; set; }
        }
    }
}

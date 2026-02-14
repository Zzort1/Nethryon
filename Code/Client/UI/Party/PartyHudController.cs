using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Riviana.Client;
using Riviana.Client.Party;

namespace Riviana.Client.UI
{
    public sealed class PartyHudController : MonoBehaviour
    {
        [Header("Layout")]
        [SerializeField] private RectTransform hudRoot;
        [SerializeField] private RectTransform partyRoot;
        [SerializeField] private PartyMemberFrameUI memberPrefab;
        [SerializeField] private int maxMembers = 5;

        [SerializeField] private float topMargin = 240f;
        [SerializeField] private float leftMargin = 40f;

        [SerializeField] private float frameSpacing = 6f;
        [SerializeField] private float refreshIntervalSeconds = 0.5f;

        [Header("Health Bar Sprite")]
        [SerializeField] private Sprite partyHealthFillSprite;

        // Resources path relative to Assets/Resources/, without extension.
        // File should be at: Assets/Resources/Art/UI/bars/healthbar2.png
        [SerializeField] private string partyHealthFillSpriteResourcesPath = "Art/UI/Bars/healthbar2";

#if UNITY_EDITOR
        // Editor-only fallback (optional). Not used in player builds.
        [SerializeField] private string partyHealthFillSpritePath = "Assets/Resources/Art/UI/bars/healthbar2.png";
#endif

        public sealed class PartyMemberSnapshot
        {
            public ulong ClientId;
            public string Name;
            public int Level;
            public bool IsOnline;
            public GameObject BoundObject;
            public string CharacterId;
        }

        private readonly List<PartyMemberFrameUI> _frames = new();
        private readonly Dictionary<ulong, PartyMemberSnapshot> _roster = new();
        private readonly List<PartyMemberSnapshot> _sortedRoster = new();
        private readonly List<ulong> _rosterRemoveBuffer = new();
        private int _cachedPartyId;
        private float _nextRefreshTime;

        private void Awake()
        {
            EnsureHudAttached();
            EnsurePartyRoot();
            LoadPartyHealthFillSprite();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnEnable()
        {
            ForceRefresh();
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextRefreshTime) return;
            RefreshPartyMembers();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureHudAttached();
            EnsurePartyRoot();
            LoadPartyHealthFillSprite();
            ForceRefresh();
        }

        private void ForceRefresh()
        {
            _nextRefreshTime = 0f;
            RefreshPartyMembers();
        }

        private void RefreshPartyMembers()
        {
            _nextRefreshTime = Time.unscaledTime + refreshIntervalSeconds;

            var localPlayer = NetworkManager.Singleton?.SpawnManager?.GetLocalPlayerObject();
            if (localPlayer == null)
            {
                ClearRoster();
                HideAllFrames();
                return;
            }

            var localPersistence = localPlayer.GetComponent<PlayerPersistence>();
            if (localPersistence == null || localPersistence.PartyId == 0)
            {
                ClearRoster();
                HideAllFrames();
                return;
            }

            int partyId = localPersistence.PartyId;
            if (_cachedPartyId != partyId)
                ResetRosterForParty(partyId);

            RefreshRosterFromScene(partyId);
            AddOfflineMembersFromClientRoster(partyId);
            BuildSortedRoster();

            PruneDestroyedFrames();
            int count = Mathf.Min(maxMembers, _sortedRoster.Count);
            EnsureFrameCount(count);

            for (int i = 0; i < _frames.Count; i++)
            {
                if (i < count)
                {
                    // Ensure sprite is applied even if frames were created before load succeeded.
                    ApplyHealthFillSprite(_frames[i]);

                    _frames[i].Bind(_sortedRoster[i]);
                    _frames[i].gameObject.SetActive(true);
                }
                else
                {
                    _frames[i].Unbind();
                    _frames[i].gameObject.SetActive(false);
                }
            }
        }

        private void EnsureFrameCount(int desired)
        {
            while (_frames.Count < desired)
            {
                var frame = CreateFrame();
                _frames.Add(frame);

                // Apply immediately for newly-created frames.
                ApplyHealthFillSprite(frame);
            }

            UpdateFrameLayout();
        }

        private void PruneDestroyedFrames()
        {
            for (int i = _frames.Count - 1; i >= 0; i--)
            {
                if (_frames[i] == null)
                    _frames.RemoveAt(i);
            }
        }

        private PartyMemberFrameUI CreateFrame()
        {
            PartyMemberFrameUI frame;
            if (memberPrefab != null)
            {
                frame = Instantiate(memberPrefab, partyRoot != null ? partyRoot : transform);
            }
            else
            {
                var obj = new GameObject("PartyMember");
                obj.transform.SetParent(partyRoot != null ? partyRoot : transform, false);
                obj.AddComponent<RectTransform>();
                frame = obj.AddComponent<PartyMemberFrameUI>();
            }

            var layout = frame.GetComponent<LayoutElement>();
            if (layout == null)
                layout = frame.gameObject.AddComponent<LayoutElement>();

            layout.preferredHeight = 60f;
            layout.minHeight = 60f;

            return frame;
        }

        private void ResetRosterForParty(int partyId)
        {
            _cachedPartyId = partyId;
            _roster.Clear();
            _sortedRoster.Clear();
            _rosterRemoveBuffer.Clear();
        }

        private void ClearRoster()
        {
            _cachedPartyId = 0;
            _roster.Clear();
            _sortedRoster.Clear();
            _rosterRemoveBuffer.Clear();
        }

        private void RefreshRosterFromScene(int partyId)
        {
            var members = FindObjectsByType<PlayerPersistence>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            _rosterRemoveBuffer.Clear();
            foreach (var entry in _roster.Values)
            {
                entry.IsOnline = false;
                entry.BoundObject = null;
            }

            for (int i = 0; i < members.Length; i++)
            {
                var member = members[i];
                if (member == null) continue;

                ulong clientId = member.OwnerClientId;
                bool inParty = member.PartyId == partyId;

                if (!inParty)
                {
                    if (_roster.ContainsKey(clientId))
                        _rosterRemoveBuffer.Add(clientId);
                    continue;
                }

                string memberName = !string.IsNullOrWhiteSpace(member.CharacterName) ? member.CharacterName : member.gameObject.name;
                MarkOfflineDuplicatesForRemoval(memberName, clientId);
                MarkOfflineDuplicatesForRemovalByCharacterId(member.CharacterId, clientId);

                var snapshot = GetOrCreateSnapshot(clientId);
                snapshot.IsOnline = true;
                snapshot.BoundObject = member.gameObject;
                snapshot.Name = memberName;
                snapshot.Level = GetLevel(member);
                snapshot.CharacterId = member.CharacterId;
            }

            for (int i = 0; i < _rosterRemoveBuffer.Count; i++)
                _roster.Remove(_rosterRemoveBuffer[i]);
        }

        private PartyMemberSnapshot GetOrCreateSnapshot(ulong clientId)
        {
            if (_roster.TryGetValue(clientId, out var snapshot))
                return snapshot;

            snapshot = new PartyMemberSnapshot
            {
                ClientId = clientId,
                Name = $"Player {clientId}",
                Level = 1,
                IsOnline = false,
                BoundObject = null,
                CharacterId = null
            };

            _roster[clientId] = snapshot;
            return snapshot;
        }

        private void MarkOfflineDuplicatesForRemoval(string name, ulong currentClientId)
        {
            if (string.IsNullOrWhiteSpace(name)) return;

            foreach (var kvp in _roster)
            {
                if (kvp.Key == currentClientId) continue;
                var entry = kvp.Value;
                if (entry == null || entry.IsOnline) continue;
                if (!string.Equals(entry.Name, name, System.StringComparison.OrdinalIgnoreCase)) continue;

                _rosterRemoveBuffer.Add(kvp.Key);
            }
        }

        private static int GetLevel(PlayerPersistence member)
        {
            if (member == null) return 1;
            var xp = member.GetComponentInChildren<PlayerExperience>(true);
            return xp != null ? Mathf.Max(1, xp.Level) : 1;
        }

        private void BuildSortedRoster()
        {
            _sortedRoster.Clear();
            foreach (var entry in _roster.Values)
                _sortedRoster.Add(entry);

            _sortedRoster.Sort((a, b) =>
            {
                string aName = a != null ? a.Name : string.Empty;
                string bName = b != null ? b.Name : string.Empty;
                return string.Compare(aName, bName, System.StringComparison.OrdinalIgnoreCase);
            });
        }

        private void AddOfflineMembersFromClientRoster(int partyId)
        {
            var rosterEntries = PartyService.GetClientRosterEntries(partyId);
            if (rosterEntries == null || rosterEntries.Count == 0)
            {
                RemoveStaleOfflineSnapshots(null, null);
                return;
            }

            var rosterIds = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            var rosterNames = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rosterEntries.Count; i++)
            {
                var entry = rosterEntries[i];
                string characterId = entry.CharacterId.ToString();
                if (!string.IsNullOrWhiteSpace(characterId))
                    rosterIds.Add(characterId);

                string name = entry.Name.ToString();
                if (!string.IsNullOrWhiteSpace(name))
                    rosterNames.Add(name);
            }

            for (int i = 0; i < rosterEntries.Count; i++)
            {
                var entry = rosterEntries[i];
                if (entry.IsOnline) continue;

                string characterId = entry.CharacterId.ToString();
                string name = entry.Name.ToString();
                int level = Mathf.Max(1, entry.Level);

                if (HasOnlineMember(characterId, name))
                    continue;

                if (TryFindSnapshot(characterId, name, out var existingKey, out var existingSnapshot))
                {
                    if (existingSnapshot != null && existingSnapshot.IsOnline)
                        continue;

                    if (existingSnapshot != null)
                    {
                        existingSnapshot.Name = name;
                        existingSnapshot.Level = level;
                        existingSnapshot.IsOnline = false;
                        existingSnapshot.BoundObject = null;
                        existingSnapshot.CharacterId = characterId;
                        RemoveDuplicateOfflineEntries(existingKey, characterId, name);
                        continue;
                    }
                }

                ulong key = ComputeOfflineRosterKey(characterId);
                if (!_roster.TryGetValue(key, out var snapshot))
                {
                    snapshot = new PartyMemberSnapshot
                    {
                        ClientId = key,
                        Name = name,
                        Level = level,
                        IsOnline = false,
                        BoundObject = null,
                        CharacterId = characterId
                    };
                    _roster[key] = snapshot;
                }
                else
                {
                    snapshot.Name = name;
                    snapshot.Level = level;
                    snapshot.IsOnline = false;
                    snapshot.BoundObject = null;
                    snapshot.CharacterId = characterId;
                }

                RemoveDuplicateOfflineEntries(key, characterId, name);
            }

            if (_rosterRemoveBuffer.Count > 0)
            {
                for (int i = 0; i < _rosterRemoveBuffer.Count; i++)
                    _roster.Remove(_rosterRemoveBuffer[i]);
                _rosterRemoveBuffer.Clear();
            }

            RemoveStaleOfflineSnapshots(rosterIds, rosterNames);
        }

        private void MarkOfflineDuplicatesForRemovalByCharacterId(string characterId, ulong currentClientId)
        {
            if (string.IsNullOrWhiteSpace(characterId)) return;
            ulong offlineKey = ComputeOfflineRosterKey(characterId);
            if (offlineKey == 0 || offlineKey == currentClientId) return;

            if (_roster.TryGetValue(offlineKey, out var snapshot) && snapshot != null && !snapshot.IsOnline)
                _rosterRemoveBuffer.Add(offlineKey);
        }

        private bool HasOnlineMember(string characterId, string name)
        {
            foreach (var entry in _roster.Values)
            {
                if (entry == null || !entry.IsOnline) continue;
                if (!string.IsNullOrWhiteSpace(characterId) &&
                    !string.IsNullOrWhiteSpace(entry.CharacterId) &&
                    string.Equals(entry.CharacterId, characterId, System.StringComparison.OrdinalIgnoreCase))
                    return true;

                if (!string.IsNullOrWhiteSpace(name) &&
                    !string.IsNullOrWhiteSpace(entry.Name) &&
                    string.Equals(entry.Name, name, System.StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private bool TryFindSnapshot(string characterId, string name, out ulong key, out PartyMemberSnapshot snapshot)
        {
            key = 0;
            snapshot = null;

            foreach (var kvp in _roster)
            {
                var entry = kvp.Value;
                if (entry == null) continue;

                if (!string.IsNullOrWhiteSpace(characterId) &&
                    !string.IsNullOrWhiteSpace(entry.CharacterId) &&
                    string.Equals(entry.CharacterId, characterId, System.StringComparison.OrdinalIgnoreCase))
                {
                    key = kvp.Key;
                    snapshot = entry;
                    return true;
                }

                if (!string.IsNullOrWhiteSpace(name) &&
                    !string.IsNullOrWhiteSpace(entry.Name) &&
                    string.Equals(entry.Name, name, System.StringComparison.OrdinalIgnoreCase))
                {
                    key = kvp.Key;
                    snapshot = entry;
                    return true;
                }
            }

            return false;
        }

        private void RemoveDuplicateOfflineEntries(ulong keepKey, string characterId, string name)
        {
            foreach (var kvp in _roster)
            {
                if (kvp.Key == keepKey) continue;
                var entry = kvp.Value;
                if (entry == null || entry.IsOnline) continue;

                if (!string.IsNullOrWhiteSpace(characterId) &&
                    !string.IsNullOrWhiteSpace(entry.CharacterId) &&
                    string.Equals(entry.CharacterId, characterId, System.StringComparison.OrdinalIgnoreCase))
                {
                    _rosterRemoveBuffer.Add(kvp.Key);
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(name) &&
                    !string.IsNullOrWhiteSpace(entry.Name) &&
                    string.Equals(entry.Name, name, System.StringComparison.OrdinalIgnoreCase))
                {
                    _rosterRemoveBuffer.Add(kvp.Key);
                }
            }
        }

        private static ulong ComputeOfflineRosterKey(string characterId)
        {
            if (string.IsNullOrWhiteSpace(characterId)) return 0;

            const ulong offset = 1469598103934665603UL;
            const ulong prime = 1099511628211UL;
            ulong hash = offset;
            for (int i = 0; i < characterId.Length; i++)
            {
                hash ^= characterId[i];
                hash *= prime;
            }

            return hash;
        }

        private void RemoveStaleOfflineSnapshots(HashSet<string> rosterIds, HashSet<string> rosterNames)
        {
            _rosterRemoveBuffer.Clear();

            foreach (var kvp in _roster)
            {
                var entry = kvp.Value;
                if (entry == null || entry.IsOnline) continue;

                bool hasRoster = rosterIds != null || rosterNames != null;
                if (!hasRoster)
                {
                    _rosterRemoveBuffer.Add(kvp.Key);
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(entry.CharacterId) &&
                    rosterIds != null &&
                    rosterIds.Contains(entry.CharacterId))
                    continue;

                if (!string.IsNullOrWhiteSpace(entry.Name) &&
                    rosterNames != null &&
                    rosterNames.Contains(entry.Name))
                    continue;

                _rosterRemoveBuffer.Add(kvp.Key);
            }

            if (_rosterRemoveBuffer.Count == 0) return;

            for (int i = 0; i < _rosterRemoveBuffer.Count; i++)
                _roster.Remove(_rosterRemoveBuffer[i]);
            _rosterRemoveBuffer.Clear();
        }

        private void LoadPartyHealthFillSprite()
        {
            // If already set (e.g., via inspector), just apply.
            if (partyHealthFillSprite == null)
            {
                if (!string.IsNullOrWhiteSpace(partyHealthFillSpriteResourcesPath))
                    partyHealthFillSprite = Resources.Load<Sprite>(partyHealthFillSpriteResourcesPath);

#if UNITY_EDITOR
                // Optional editor-only fallback
                if (partyHealthFillSprite == null && !string.IsNullOrWhiteSpace(partyHealthFillSpritePath))
                    partyHealthFillSprite = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(partyHealthFillSpritePath);
#endif
            }

            if (partyHealthFillSprite == null)
            {
                Debug.LogWarning(
                    $"PartyHudController: Could not load party health fill sprite. " +
                    $"ResourcesPath='{partyHealthFillSpriteResourcesPath}'. " +
                    $"Expected file at: Assets/Resources/{partyHealthFillSpriteResourcesPath}.png (imported as Sprite).");
                return;
            }

            foreach (var frame in _frames)
                ApplyHealthFillSprite(frame);
        }

        private void ApplyHealthFillSprite(PartyMemberFrameUI frame)
        {
            if (frame == null || partyHealthFillSprite == null) return;
            frame.SetHealthFillSprite(partyHealthFillSprite);
        }

        private void UpdateFrameLayout()
        {
            if (partyRoot == null) return;

            var layoutGroup = partyRoot.GetComponent<VerticalLayoutGroup>();
            if (layoutGroup == null)
                layoutGroup = partyRoot.gameObject.AddComponent<VerticalLayoutGroup>();

            layoutGroup.childAlignment = TextAnchor.UpperLeft;
            layoutGroup.spacing = frameSpacing;
            layoutGroup.childControlWidth = true;
            layoutGroup.childControlHeight = true;
            layoutGroup.childForceExpandWidth = true;
            layoutGroup.childForceExpandHeight = false;
        }

        private void HideAllFrames()
        {
            foreach (var frame in _frames)
            {
                if (frame == null) continue;
                frame.Unbind();
                frame.gameObject.SetActive(false);
            }
        }

        private void EnsurePartyRoot()
        {
            if (partyRoot != null)
            {
                if (hudRoot != null && partyRoot.parent != hudRoot)
                    partyRoot.SetParent(hudRoot, worldPositionStays: false);
                return;
            }

            if (hudRoot != null)
            {
                var existing = hudRoot.Find("PartyHUD") as RectTransform;
                if (existing != null)
                {
                    partyRoot = existing;
                    UpdateFrameLayout();
                    return;
                }
            }

            var rootObj = new GameObject("PartyHUD");
            var rect = rootObj.AddComponent<RectTransform>();
            rect.SetParent(hudRoot != null ? hudRoot : transform, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(leftMargin, -topMargin);
            rect.sizeDelta = new Vector2(260f, 220f);

            partyRoot = rect;
            UpdateFrameLayout();
        }

        private void EnsureHudAttached()
        {
            var canvas = FindHudCanvas();
            if (!canvas) return;

            EnsureCanvasRaycaster(canvas);

            if (hudRoot == null)
            {
                var existing = canvas.transform.Find("PartyHUDRoot") as RectTransform;
                if (existing != null)
                {
                    hudRoot = existing;
                }
                else
                {
                    var rootObj = new GameObject("PartyHUDRoot");
                    hudRoot = rootObj.AddComponent<RectTransform>();
                    hudRoot.SetParent(canvas.transform, worldPositionStays: false);
                    hudRoot.anchorMin = new Vector2(0f, 1f);
                    hudRoot.anchorMax = new Vector2(0f, 1f);
                    hudRoot.pivot = new Vector2(0f, 1f);
                }
            }

            if (hudRoot != null && hudRoot.parent != canvas.transform)
                hudRoot.SetParent(canvas.transform, worldPositionStays: false);
        }

        private Canvas FindHudCanvas()
        {
            var marker = FindFirstObjectByType<HudCanvasMarker>(FindObjectsInactive.Include);
            if (marker != null)
                return marker.GetComponent<Canvas>();

            var canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var c in canvases)
                if (c != null && c.name.Contains("HUDCanvas"))
                    return c;

            return null;
        }

        private static void EnsureCanvasRaycaster(Canvas canvas)
        {
            if (canvas == null) return;
            if (canvas.GetComponent<GraphicRaycaster>() == null)
                canvas.gameObject.AddComponent<GraphicRaycaster>();
        }
    }
}

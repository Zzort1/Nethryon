using System.Collections;
using UnityEngine;
using Unity.Netcode;
using Unity.Collections;
using Riviana.Client.Party;
using Riviana.Client.Chat;

namespace Riviana.Client
{
    [DisallowMultipleComponent]
    public sealed class PlayerPersistence : NetworkBehaviour
    {
        [Header("Identity (dev)")]
        [SerializeField] private string devCharacterId = ""; // for quick testing

        [Header("Autosave")]
        [SerializeField] private float saveIntervalSeconds = 5f;

        private string _characterId;
        public string CharacterId => _characterId;

        private readonly NetworkVariable<FixedString64Bytes> _characterName =
            new NetworkVariable<FixedString64Bytes>(
                "",
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _partyId =
            new NetworkVariable<int>(
                0,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        public string CharacterName => _characterName.Value.ToString();
        public event System.Action<string> OnCharacterNameChanged;
        public int PartyId => _partyId.Value;
        public event System.Action<int> OnPartyIdChanged;

        private Coroutine _saveLoop;

        // Refs
        private Rigidbody _rb;

        public bool HasLoadedPose { get; private set; }
        public event System.Action<string> OnCharacterReady;

        [Header("Yaw (who actually rotates visually?)")]
        [Tooltip("Assign the same object you use for facingTransform / visualToRotate (usually the 'Player' child).")]
        [SerializeField] private Transform yawSource;      // read when saving (fallback)
        [SerializeField] private Transform yawApplyTarget; // write when loading (default = yawSource)

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            Debug.Log($"[PP] OnNetworkSpawn: IsServer={IsServer}, IsClient={IsClient}, IsOwner={IsOwner}, OwnerClientId={OwnerClientId}");
            _rb = GetComponent<Rigidbody>();

            _characterName.OnValueChanged -= HandleCharacterNameChanged;
            _characterName.OnValueChanged += HandleCharacterNameChanged;
            HandleCharacterNameChanged(_characterName.Value, _characterName.Value);

            _partyId.OnValueChanged -= HandlePartyIdChanged;
            _partyId.OnValueChanged += HandlePartyIdChanged;
            HandlePartyIdChanged(_partyId.Value, _partyId.Value);

            if (yawSource == null)
            {
                var t = transform.Find("Player") ?? transform;
                yawSource = t;
            }
            if (yawApplyTarget == null) yawApplyTarget = yawSource;

            // if (IsOwner && IsClient)
            // {
            //     string chosen = GetChosenCharacterId();
            //     Debug.Log($"[PP] chosen characterId={chosen}");
            //     if (!string.IsNullOrWhiteSpace(chosen))
            //     {
            //         Debug.Log("[PP] Sending RequestLoadServerRpc...");
            //         RequestLoadServerRpc(chosen);
            //     }
            //     else
            //     {
            //         Debug.LogError("[PlayerPersistence] No characterId (Selection, -char, or devCharacterId).");
            //     }
            // }
            if (IsOwner && IsClient)
            {
                // ✅ A1: server spawns + bootstraps; owner does not request load anymore.
                Debug.Log("[PP] Owner OnNetworkSpawn: waiting for server bootstrap (no RequestLoadServerRpc).");
            }
        }

        private static float NormalizeYaw(float y)
        {
            y %= 360f; if (y < 0f) y += 360f; return y;
        }

        private void ApplyYawDegrees(float yaw)
        {
            if (yawApplyTarget != null)
                yawApplyTarget.rotation = Quaternion.Euler(0f, yaw, 0f);
            else
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        [ClientRpc]
        private void ApplyYawOwnerClientRpc(float yaw, ClientRpcParams p = default)
        {
            if (!IsOwner) return;

            var t = yawApplyTarget ? yawApplyTarget : transform;
            t.rotation = Quaternion.Euler(0f, yaw, 0f);

            var rs = GetComponent<PlayerRotationSync>();
            if (rs != null) rs.ForceSetYawLocal(yaw);
        }


        [ClientRpc]
        private void ApplyInitialPoseClientRpc(Vector3 pos, float yawDegrees, ClientRpcParams rpcParams = default)
        {
            // Only the owning client should apply this; others will get the regular replicated state.
            if (!IsOwner) return;

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[PP] ApplyInitialPoseClientRpc (owner) pos={pos} yaw={yawDegrees}");
        #endif

            // If you have a Rigidbody, align it too (prevents “sunk” interpolation visuals).
            var rb = GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.position = pos;
                rb.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
            }

            transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yawDegrees, 0f));
        }

       public void ServerBootstrapFromPreloadedDto(string characterId, ServerApi.CharacterDto dto)
        {
            if (!IsServer) return;
            if (dto == null)
            {
                Debug.LogError("[PP] ServerBootstrapFromPreloadedDto: dto is null");
                return;
            }

            Debug.Log($"[PP] ServerBootstrapFromPreloadedDto: charId={characterId} pos=({dto.posX},{dto.posY},{dto.posZ}) yaw={dto.yawDegrees}");

            _characterId = characterId;

            // Force not-ready while we restore (server authoritative)
            var life = GetComponent<PlayerLifeCycle>();
            // if (life != null) life.SetReadyServer(false);

            // Apply pose + identity immediately (already snapped by spawner)
            ApplyPoseFromDto(dto);

            if (life != null)
            {
                life.BeginRestoreFromSavedState(); // make restore mode explicit
                // DO NOT SetReadyServer(true) here
            }
            SetCharacterName(dto.name);

            PartyService.RegisterOnlinePlayer(this);

            // ✅ NEW: immediately force the final pose on the OWNER client (fixes half-sunk / late snap visuals)
            var ownerParams = new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = new[] { OwnerClientId } }
            };
            ApplyInitialPoseClientRpc(new Vector3(dto.posX, dto.posY, dto.posZ), dto.yawDegrees, ownerParams);

            // Start autosave loop
            if (_saveLoop != null)
                StopCoroutine(_saveLoop);

            _saveLoop = StartCoroutine(SaveLoop());

            // Tell owner client which char is active
            NotifyOwnerReadyClientRpc(characterId);

            // Continue the rest of your restore pipeline (progress, health/snapshot => sets Ready=true)
            StartCoroutine(ServerContinueRestoreCoroutine(characterId));
        }

        private IEnumerator ServerContinueRestoreCoroutine(string characterId)
        {
            // (optional) yield return null;

            yield return LoadProgressAndPrime(characterId);
            yield return LoadHealthAndSnapshot(characterId);
        }


        // deprecated
        private string GetChosenCharacterId()
        {
            if (!string.IsNullOrWhiteSpace(GameSession.SelectedCharacterId))
                return GameSession.SelectedCharacterId;

            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i].Equals("-char", System.StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];

            return devCharacterId;
        }

        // ---------------- Client -> Server ----------------
        [ServerRpc]
        private void RequestLoadServerRpc(string characterId, ServerRpcParams rpcParams = default)
        {
            Debug.Log($"[PP] RequestLoadServerRpc: characterId={characterId}, OwnerClientId={OwnerClientId}");

            if (!IsServer) return;

            _characterId = characterId; // server-side copy for saves

            // ✅ Important: force player into "not ready" while we load/restore
            var life = GetComponent<PlayerLifeCycle>();
            if (life != null) life.SetReadyServer(false);

            // NOTE:
            // We no longer use per-player JWTs for server-side calls.
            // ServerApi should be configured with a server/service token and used via ServerApi.I.Server.
            // ApprovedClients lookup can remain useful for other validation/logging if you want.
            if (NetworkBootstrap.ApprovedClients.TryGetValue(OwnerClientId, out var payload))
            {
                Debug.Log($"[PP] ApprovedClients hit: acc={payload.accountId}, jwtLen={(payload.jwt != null ? payload.jwt.Length : 0)}");
            }
            else
            {
                Debug.LogWarning("[PP] ApprovedClients missing entry for OwnerClientId (continuing anyway).");
            }

            StartCoroutine(LoadThenApply(characterId));
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void InviteToPartyServerRpc(string targetName, RpcParams rpcParams = default)
        {
            if (!IsServer) return;
            PartyService.TryInviteByName(rpcParams.Receive.SenderClientId, targetName);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void RespondToPartyInviteServerRpc(ulong inviterClientId, bool accept, RpcParams rpcParams = default)
        {
            if (!IsServer) return;
            PartyService.TryRespondToInvite(rpcParams.Receive.SenderClientId, inviterClientId, accept);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void LeavePartyServerRpc(RpcParams rpcParams = default)
        {
            if (!IsServer) return;
            PartyService.TryLeaveParty(rpcParams.Receive.SenderClientId);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void KickFromPartyServerRpc(ulong targetClientId, RpcParams rpcParams = default)
        {
            if (!IsServer) return;
            PartyService.TryKickFromParty(rpcParams.Receive.SenderClientId, targetClientId);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void KickPartyMemberByCharacterIdServerRpc(string targetCharacterId, RpcParams rpcParams = default)
        {
            if (!IsServer) return;
            PartyService.TryKickFromPartyByCharacterId(rpcParams.Receive.SenderClientId, targetCharacterId);
        }

        private IEnumerator LoadThenApply(string characterId)
        {
            Debug.Log($"[PP] LoadThenApply: charId={characterId}");

            if (ServerApi.I == null)
            {
                Debug.LogError("[PlayerPersistence] ServerApi missing.");
                yield break;
            }

            // -------- 1) Fetch character DTO from backend (SERVER TOKEN) --------
            ServerApi.CharacterDto dto = null;
            string err = null;

            // ✅ SERVER AUTH: server/service token
            yield return ServerApi.I.Server.GetCharacter(
                characterId,
                ok: d => dto = d,
                fail: e => err = e
            );

            if (dto == null)
            {
                Debug.LogError("[PlayerPersistence] Load failed: " + (err ?? "<no error>"));
                yield break;
            }

            Debug.Log($"[PP] Load SUCCESS: pos=({dto.posX},{dto.posY},{dto.posZ}) yaw={dto.yawDegrees}");

            // -------- 2) Apply pose (position + yaw) --------
            ApplyPoseFromDto(dto);
            SetCharacterName(dto.name);

            // -------- 3) Start autosave loop on server --------
            if (_saveLoop != null)
                StopCoroutine(_saveLoop);

            _saveLoop = StartCoroutine(SaveLoop());

            // -------- 4) Notify owner client that this char is ready (ID-wise) --------
            // (Visual readiness is controlled by PlayerLifeCycle.Ready)
            NotifyOwnerReadyClientRpc(characterId);

            // -------- 5) Load XP / progress + prime XP bridge --------
            yield return LoadProgressAndPrime(characterId);

            // -------- 6) Load health + full combat snapshot (this will finalize LifeState & Ready) --------
            yield return LoadHealthAndSnapshot(characterId);
        }

        private void ApplyPoseFromDto(ServerApi.CharacterDto dto)
        {
            Vector3 pos = new Vector3(dto.posX, dto.posY, dto.posZ);

            if (_rb != null)
            {
                _rb.position = pos;
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
                transform.position = pos;
            }
            else
            {
                transform.position = pos;
            }

            Debug.Log(
                $"[PP] ApplyPose: dtoPos={pos}, transform={transform.position}" +
                (_rb != null ? $" rb={_rb.position}" : " (no rb)")
            );

            var yaw = NormalizeYaw(dto.yawDegrees);
            ApplyYawDegrees(yaw);
            ApplyYawOwnerClientRpc(yaw);
        }

        private void SetCharacterName(string name)
        {
            if (!IsServer) return;

            _characterName.Value = string.IsNullOrWhiteSpace(name) ? "" : name.Trim();
        }

        internal void SetPartyIdServer(int partyId)
        {
            if (!IsServer) return;
            _partyId.Value = Mathf.Max(0, partyId);
        }

        private void HandleCharacterNameChanged(FixedString64Bytes previous, FixedString64Bytes current)
        {
            OnCharacterNameChanged?.Invoke(current.ToString());
        }

        private void HandlePartyIdChanged(int previous, int current)
        {
            OnPartyIdChanged?.Invoke(current);
        }

        internal void SendPartyInviteClient(string inviterName, ulong inviterClientId)
        {
            if (!IsServer) return;
            var sendParams = new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = new[] { OwnerClientId } }
            };
            ReceivePartyInviteClientRpc(inviterName, inviterClientId, sendParams);
        }

        internal void SendPartyRosterClient(int partyId, Riviana.Client.Party.PartyService.PartyRosterEntry[] entries)
        {
            if (!IsServer) return;
            var sendParams = new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = new[] { OwnerClientId } }
            };
            ReceivePartyRosterClientRpc(partyId, entries, sendParams);
        }

        internal void SendSystemMessageClient(string message)
        {
            if (!IsServer) return;
            var sendParams = new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = new[] { OwnerClientId } }
            };
            ReceiveSystemMessageClientRpc(message, sendParams);
        }

        [ClientRpc]
        private void ReceivePartyInviteClientRpc(string inviterName, ulong inviterClientId, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner) return;

            var inviteUi = Riviana.Client.UI.PartyInviteUI.EnsureInstance();
            if (inviteUi == null)
            {
                Debug.LogWarning("[PartyInvite] UI missing; cannot show invite.");
                return;
            }

            inviteUi.ShowInvite(inviterClientId, inviterName);
        }

        [ClientRpc]
        private void ReceivePartyRosterClientRpc(int partyId, Riviana.Client.Party.PartyService.PartyRosterEntry[] entries, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner) return;
            Riviana.Client.Party.PartyService.ApplyClientRoster(partyId, entries);
        }

        [ClientRpc]
        private void ReceiveSystemMessageClientRpc(string message, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner) return;

            ChatEvents.Raise(new ChatMessage(
                senderName: "System",
                message: message ?? string.Empty,
                channel: ChatChannel.Say,
                senderNetId: 0,
                timestamp: System.DateTimeOffset.UtcNow,
                sceneName: string.Empty,
                characterId: null,
                senderLevel: 0,
                whisperTargetNetId: 0));
        }

        private IEnumerator LoadProgressAndPrime(string characterId)
        {
            var pxp = GetComponentInChildren<PlayerExperience>(true);
            if (pxp != null && ServerApi.I != null)
            {
                string err = null;

                // ✅ SERVER AUTH
                yield return ServerApi.I.Server.GetProgressView(
                    characterId,
                    ok: v => pxp.SetProgressFromServer(v.level, v.xp, v.xpToNext),
                    fail: e => err = e
                );

                if (!string.IsNullOrEmpty(err))
                    Debug.LogError("[Progress] progress-view failed: " + err);
            }

            var progSrv = GetComponent<PlayerProgressServer>();
            if (progSrv != null)
            {
                progSrv.Prime(characterId, pxp);
            }
        }

        private IEnumerator LoadHealthAndSnapshot(string characterId)
        {
            if (ServerApi.I == null)
                yield break;

            var health = GetComponent<Health>();
            var init = GetComponent<PlayerInit>();
            var lifeCycle = GetComponent<PlayerLifeCycle>();

            // ✅ Tell lifecycle we're restoring from DB (suppresses death logic + keeps Ready=false)
            if (lifeCycle != null)
                lifeCycle.BeginRestoreFromSavedState();

            // ----- Effective stats (HP/maxHP) -----
            if (health != null)
            {
                ServerApi.EffectiveStatsView stats = null;
                string err = null;

                // ✅ SERVER AUTH
                yield return ServerApi.I.Server.GetEffectiveStats(
                    characterId,
                    ok: x => stats = x,
                    fail: e => err = e
                );

                if (stats != null)
                {
                    health.ServerInitFromStats(stats.maxHp, stats.hpCurrent);
                    Debug.Log($"[Health] effective-stats applied: maxHp={stats.maxHp}, hpCurrent={stats.hpCurrent}");
                }
                else if (!string.IsNullOrEmpty(err))
                {
                    Debug.LogError("[Health] effective stats load failed: " + err);
                }
                else
                {
                    Debug.LogError("[Health] effective stats load failed: no data returned.");
                }
            }

            // ----- Full combat snapshot -----
            if (init != null || health != null)
            {
                ServerApi.CharacterSnapshotDto snap = null;
                string sErr = null;

                // ✅ SERVER AUTH
                yield return ServerApi.I.Server.GetSnapshot(
                    characterId,
                    ok: x => snap = x,
                    fail: e => sErr = e
                );

                if (snap == null)
                {
                    Debug.LogError("[Snapshot] load failed: " + sErr);
                    yield break;
                }
                else
                {
                    Debug.Log($"[Snapshot] load succeeded: level={snap.level} maxHp={snap.maxHp} hpCurrent={snap.hpCurrent}");
                }

                if (health != null)
                    health.ServerInitFromStats(snap.maxHp, snap.hpCurrent);

                if (init != null)
                {
                    var s = new Riviana.Domain.CombatSnapshot
                    {
                        level = snap.level,
                        baseStats = new Riviana.Domain.BaseStats
                        {
                            str = snap.baseStats.str,
                            agi = snap.baseStats.agi,
                            @int = snap.baseStats.intel,
                            vitality = snap.baseStats.vitality
                        },
                        derived = new Riviana.Domain.DerivedTuning
                        {
                            baseHpPerVit = snap.derived.baseHpPerVit,
                            baseResource = snap.derived.baseResource,
                            baseCritChance = snap.derived.baseCritChance,
                            baseAttackSpeed = snap.derived.baseAttackSpeed
                        },
                        offence = new Riviana.Domain.Offence
                        {
                            rangedPower = snap.offence.rangedPower,
                            spellPower = snap.offence.spellPower,
                            critChance = snap.offence.critChance,
                            critDamageMultiplier = snap.offence.critDamageMultiplier
                        },
                        defence = new Riviana.Domain.Defence
                        {
                            armor = snap.defence.armor,
                            resilience = snap.defence.resilience
                        }
                    };

                    init.OverrideSnapshot(s, false);
                }
            }

            // ✅ Finalize LifeState + Ready
            if (lifeCycle != null && health != null)
                lifeCycle.FinishRestoreFromSavedState(health.Current);
        }

        [ClientRpc]
        private void NotifyOwnerReadyClientRpc(string characterId, ClientRpcParams _ = default)
        {
            if (!IsOwner) return;

            _characterId = characterId;
            HasLoadedPose = true;
            OnCharacterReady?.Invoke(_characterId);

            
            // Ground loot polling + click-to-loot (owner-only) bootstrap.
            // This avoids needing to manually place a manager in every scene.
            if (FindAnyObjectByType<Riviana.Client.Loot.WorldLootManager>() == null)
            {
                var go = new GameObject("WorldLootManager");
                DontDestroyOnLoad(go);
                go.AddComponent<Riviana.Client.Loot.WorldLootManager>();
            }

            // Owner-side UI refresh should use PLAYER auth (not server token)
            if (ServerApi.I)
                StartCoroutine(ServerApi.I.Player.GetProgressView(_characterId,
                    pv =>
                    {
                        var pxp = GetComponentInChildren<PlayerExperience>(true);
                        if (pxp) pxp.SetProgressFromServer(pv.level, pv.xp, pv.xpToNext);
                    },
                    err => Debug.LogWarning("[Progress] GetProgressView failed: " + err)
                ));

            // ===== Wallet + Inventory smoke-load (owner client) =====
            if (ServerApi.I)
            {
                // Wallet
                StartCoroutine(ServerApi.I.Player.GetWallet(_characterId,
                    balances =>
                    {
                        if (balances == null) { Debug.Log("[Wallet] null balances"); return; }
                        var sb = new System.Text.StringBuilder();
                        sb.Append($"[Wallet] Loaded {balances.Count} currencies: ");
                        for (int i = 0; i < balances.Count; i++)
                        {
                            var b = balances[i];
                            sb.Append($"{b.currencyCode}={b.amount}");
                            if (i < balances.Count - 1) sb.Append(", ");
                        }
                        Debug.Log(sb.ToString());
                    },
                    err => Debug.LogWarning("[Wallet] GetWallet failed: " + err)
                ));

                // Inventory (first page)
                StartCoroutine(ServerApi.I.Player.GetInventoryPage(_characterId, "BAG_MAIN", null, 200,
                    page =>
                    {
                        int count = page?.items != null ? page.items.Length : 0;
                        Debug.Log($"[Inventory] Loaded page container={page?.containerCode} count={count} nextAfter={page?.nextAfterPositionId}");
                        if (page?.items != null)
                        {
                            for (int i = 0; i < Mathf.Min(5, page.items.Length); i++)
                            {
                                var it = page.items[i];
                                Debug.Log($"[Inventory] slot={it.positionId} itemId={it.itemId} x{it.quantity} name={it.name}");
                            }
                        }
                    },
                    err => Debug.LogWarning("[Inventory] GetInventoryPage failed: " + err)
                ));

                // Attach optional debug UI (OnGUI buttons) if present in project
                if (GetComponent<InventoryWalletSmokeTest>() == null)
                    gameObject.AddComponent<InventoryWalletSmokeTest>().Init(_characterId);
            }
        }

        private IEnumerator SaveLoop()
        {
            var wait = new WaitForSecondsRealtime(saveIntervalSeconds);
            while (IsServer)
            {
                yield return wait;
                if (string.IsNullOrEmpty(_characterId) || ServerApi.I == null) continue;

                var pose = new ServerApi.PoseDto
                {
                    scene = gameObject.scene.name,
                    posX = transform.position.x,
                    posY = transform.position.y,
                    posZ = transform.position.z,
                    yawDegrees = ReadCurrentYawDegrees(),
                    level = 1,
                    hpCurrent = ReadCurrentHp()
                };

                // ✅ SERVER AUTH (server saves pose using service token)
                yield return ServerApi.I.Server.PostPose(_characterId, pose,
                    ok: () => { },
                    fail: err => Debug.LogWarning("[PlayerPersistence] Save failed: " + err));
            }
        }

        public override void OnNetworkDespawn()
        {
            _characterName.OnValueChanged -= HandleCharacterNameChanged;
            _partyId.OnValueChanged -= HandlePartyIdChanged;
            base.OnNetworkDespawn();

            if (_saveLoop != null) { StopCoroutine(_saveLoop); _saveLoop = null; }

            if (IsServer && !string.IsNullOrEmpty(_characterId) && ServerApi.I != null)
                ServerApi.I.StartCoroutine(ServerApi.I.Server.PostPose(
                    _characterId,
                    new ServerApi.PoseDto
                    {
                        scene = gameObject.scene.name,
                        posX = transform.position.x,
                        posY = transform.position.y,
                        posZ = transform.position.z,
                        yawDegrees = ReadCurrentYawDegrees(),
                        level = 1,
                        hpCurrent = ReadCurrentHp()
                    },
                    ok: () => { },
                    fail: err => Debug.LogWarning("[PlayerPersistence] Final save failed: " + err)
                ));

            HasLoadedPose = false;
        }

        private PlayerRotationSync _rotSync;

        private float ReadCurrentYawDegrees()
        {
            if (_rotSync == null)
                _rotSync = GetComponent<PlayerRotationSync>();

            if (_rotSync != null)
                return NormalizeYaw(_rotSync.ReplicatedYaw);

            if (yawSource) return NormalizeYaw(yawSource.eulerAngles.y);
            return NormalizeYaw(transform.eulerAngles.y);
        }

        private int ReadCurrentHp()
        {
            var health = GetComponent<Health>();
            if (health == null)
                return 0;

            return health.Current;
        }
    }
}

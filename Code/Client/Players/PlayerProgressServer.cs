using Unity.Netcode;
using UnityEngine;
using System;
using System.Collections.Generic;
using System.Globalization;
using Riviana.Client.UI;
using Riviana.Domain;
using System.Collections;

namespace Riviana.Client
{
    /// <summary>
    /// Server-side XP bridge that writes to DB via ServerApi and
    /// pushes authoritative progress back to the owner client.
    /// </summary>
    public sealed class PlayerProgressServer : NetworkBehaviour
    {
        [Header("Floating XP Text")]
        [SerializeField] private DamageTextFX xpTextPrefab;
        [SerializeField] private float xpTextDuration = 4.5f;
        [SerializeField] private float xpTextRiseDistance = 1.6f;
        [SerializeField] private Vector3 xpTextFallbackOffset = new Vector3(0f, 1.6f, 0f);
        [SerializeField] private Color xpTextColor = new Color(0.72f, 0.35f, 0.95f, 1f);
        [SerializeField] private Color xpTextOutlineColor = new Color(0.12f, 0.02f, 0.18f, 1f);
        [SerializeField] private float xpTextOutlineWidth = 0.22f;
        [SerializeField] private float xpTextWobbleAmplitude = 0.08f;
        [SerializeField] private float xpTextWobbleFrequency = 0.6f;
        [SerializeField] private bool xpTextPulse = true;
        [SerializeField] private float xpTextPulseScale = 0.05f;
        [SerializeField] private float xpTextPulseFrequency = 0.7f;

        [Header("Server XP Buffer")]
        [SerializeField] private float flushIntervalSeconds = 6f;
        [SerializeField] private float flushJitterSeconds = 1.5f;

        private string _characterId;
        private PlayerExperience _xp; // server-side reference (for host) and sanity
        private string _sessionId;
        private long _nextSequence;
        private bool _flushInFlight;
        private bool _dirty;
        private Coroutine _flushLoop;
        private readonly List<PendingAward> _pendingAwards = new();

        public void Prime(string characterId, PlayerExperience xp)
        {
            _characterId = characterId;
            _xp = xp ? xp : GetComponentInChildren<PlayerExperience>(true);
            EnsureSession();
            XpDebug.Log(this, $"[XP-DEBUG] ProgressServer.Prime char={_characterId} xpRef={(_xp ? "yes" : "no")}");
        }

        /// <summary>
        /// Minimal dev/test hook (don’t use in production UIs): lets a client ask the server to award XP.
        /// Awards are applied in server memory and flushed to the DB in batches.
        /// </summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void AwardXpServerRpc(int amount)
        {
            int enemyLevel = (_xp != null) ? Mathf.Max(1, _xp.Level) : 1;
            AwardFromServer(amount, enemyLevel, elite: false, Vector3.zero);
        }

        /// <summary>
        /// Server-side award path (e.g., from AwardXpOnDeath).
        /// Applied in-memory immediately; persistence happens via buffered flushes.
        /// </summary>
        public void AwardFromServer(int amount, int enemyLevel, bool elite, Vector3 worldPos)
        {
            if (!IsServer)
            {
                XpDebug.Warn(this, "[XP-DEBUG] AwardFromServer called on non-server.");
                return;
            }
            if (string.IsNullOrEmpty(_characterId))
            {
                XpDebug.Warn(this, "[XP-DEBUG] No CharacterId; cannot award.");
                if (CanSendRpcs())
                    NotifyOwnerAwardFailedClientRpc("Character not ready", SendToOwner());
                return;
            }

            EnsureSession();
            int awardedXp = ComputeAward(amount, enemyLevel, elite);
            long sequence = ++_nextSequence;
            var award = new PendingAward(sequence, amount, enemyLevel, elite, awardedXp, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            _pendingAwards.Add(award);
            _dirty = true;

            ApplyAwardLocally(awardedXp);
            XpDebug.Log(this, $"[XP-DEBUG] Award buffered → char={_characterId} seq={sequence} base={amount} awarded={awardedXp} enemyLevel={enemyLevel} elite={elite}");
            if (CanSendRpcs())
                ShowXpGainClientRpc(amount, worldPos, SendToOwner());
        }

        private void ApplyLocalAndOwner(int level, int xp, int xpToNext)
        {
            if (_xp == null) _xp = GetComponentInChildren<PlayerExperience>(true);
            if (_xp != null) _xp.SetProgressFromServer(level, xp, xpToNext);

            if (!CanSendRpcs()) return;
            ApplyProgressToOwnerClientRpc(level, xp, xpToNext, SendToOwner());
        }

        [ClientRpc]
        public void ApplyProgressToOwnerClientRpc(int level, int xp, int xpToNext,
            Unity.Netcode.ClientRpcParams _ = default)
        {
            if (!IsOwner) return; // only owner applies
            var exp = _xp ? _xp : (_xp = GetComponentInChildren<PlayerExperience>(true));
            if (exp) exp.SetProgressFromServer(level, xp, xpToNext);
        }

        [ClientRpc]
        private void NotifyOwnerAwardFailedClientRpc(string reason, Unity.Netcode.ClientRpcParams _ = default)
        {
            if (!IsOwner) return;
            Debug.LogWarning($"[XP-DEBUG] Award failed: {reason}");
            // Optional: surface to HUD via an event/Toast system here.
        }

        [ClientRpc]
        private void ShowXpGainClientRpc(int amount, Vector3 worldPos, Unity.Netcode.ClientRpcParams _ = default)
        {
            if (!IsOwner || amount <= 0) return;
            if (!xpTextPrefab)
            {
                Debug.LogWarning("[XP-DEBUG] No xpTextPrefab assigned; cannot show XP gain.");
                return;
            }

            Vector3 basePos = worldPos == Vector3.zero ? transform.position : worldPos;
            Vector3 spawnPos = basePos + xpTextFallbackOffset;

            var parent = WorldFloatingTextRoot.Instance ? WorldFloatingTextRoot.Instance.transform : null;
            var fx = Instantiate(xpTextPrefab, spawnPos, Quaternion.identity, parent);
            if (!fx) return;

            string amountText = amount.ToString("N0", CultureInfo.InvariantCulture);
            fx.InitializeText(
                $"{amountText} xp",
                xpTextColor,
                spawnPos,
                xpTextDuration,
                xpTextRiseDistance,
                enableArc: true,
                faceCameraOverride: true,
                scaleOverride: 1f,
                arcAmplitudeOverride: xpTextWobbleAmplitude,
                arcFrequencyOverride: xpTextWobbleFrequency,
                enablePulse: xpTextPulse,
                pulseScale: xpTextPulseScale,
                pulseFrequency: xpTextPulseFrequency,
                outlineColorOverride: xpTextOutlineColor,
                outlineWidthOverride: xpTextOutlineWidth);
        }

        private Unity.Netcode.ClientRpcParams SendToOwner() => new()
        {
            Send = new Unity.Netcode.ClientRpcSendParams { TargetClientIds = new ulong[] { OwnerClientId } }
        };

        private bool CanSendRpcs()
        {
            if (!IsServer || !IsSpawned) return false;
            var manager = NetworkManager.Singleton;
            return manager != null && manager.IsListening;
        }

        private void EnsureSession()
        {
            if (!IsServer) return;
            if (string.IsNullOrEmpty(_sessionId))
                _sessionId = Guid.NewGuid().ToString("N");

            if (_flushLoop == null)
                _flushLoop = StartCoroutine(FlushLoop());
        }

        private IEnumerator FlushLoop()
        {
            while (IsServer)
            {
                float jitter = UnityEngine.Random.Range(0f, Mathf.Max(0f, flushJitterSeconds));
                float waitSeconds = Mathf.Max(1f, flushIntervalSeconds + jitter);
                yield return new WaitForSecondsRealtime(waitSeconds);
                FlushNow(force: false);
            }
        }

        private void FlushNow(bool force)
        {
            if (!IsServer || _flushInFlight) return;
            if (ServerApi.I == null || string.IsNullOrEmpty(_characterId) || _xp == null) return;
            if (!force && !_dirty) return;

            var batch = _pendingAwards.ToArray();
            _pendingAwards.Clear();
            _dirty = false;

            var dto = new ServerApi.ProgressFlushDto
            {
                sessionId = _sessionId,
                sequenceFrom = batch.Length > 0 ? batch[0].sequence : _nextSequence,
                sequenceTo = batch.Length > 0 ? batch[^1].sequence : _nextSequence,
                level = _xp.Level,
                xp = _xp.Xp,
                xpToNext = Mathf.Max(1, _xp.XpToNext),
                absoluteXp = 0,
                awards = BuildAwardDtos(batch)
            };

            _flushInFlight = true;

            StartCoroutine(ServerApi.I.Server.PostProgressFlush(
                _characterId,
                dto,
                onSuccess: view =>
                {
                    _flushInFlight = false;
                    if (view != null)
                        ApplyLocalAndOwner(view.level, view.xp, view.xpToNext);
                },
                onError: err =>
                {
                    _flushInFlight = false;
                    if (batch.Length > 0)
                        _pendingAwards.InsertRange(0, batch);
                    _dirty = _pendingAwards.Count > 0;
                    XpDebug.Warn(this, "[XP-DEBUG] Flush failed: " + err);
                }
            ));
        }

        private ServerApi.AwardEventDto[] BuildAwardDtos(PendingAward[] batch)
        {
            if (batch == null || batch.Length == 0) return Array.Empty<ServerApi.AwardEventDto>();
            var result = new ServerApi.AwardEventDto[batch.Length];
            for (int i = 0; i < batch.Length; i++)
            {
                var award = batch[i];
                result[i] = new ServerApi.AwardEventDto
                {
                    sequence = award.sequence,
                    baseAmount = award.baseAmount,
                    enemyLevel = award.enemyLevel,
                    elite = award.elite,
                    awardedXp = award.awardedXp,
                    awardedAtUnixMs = award.awardedAtUnixMs
                };
            }

            return result;
        }

        private void ApplyAwardLocally(int awardedXp)
        {
            if (_xp == null) _xp = GetComponentInChildren<PlayerExperience>(true);
            if (_xp == null) return;

            int level = Mathf.Max(1, _xp.Level);
            int xp = Mathf.Max(0, _xp.Xp);
            xp += Mathf.Max(0, awardedXp);

            int xpToNext = Mathf.Max(1, _xp.XpToNext);
            bool leveledUp = false;
            while (!leveledUp && xpToNext > 0 && xp >= xpToNext)
            {
                xp -= xpToNext;
                level++;
                leveledUp = true;
            }

            ApplyLocalAndOwner(level, xp, xpToNext);
        }

        private int ComputeAward(int baseAmount, int enemyLevel, bool elite)
        {
            float mult = 1f + 0.05f * Mathf.Max(0, enemyLevel - 1);
            if (elite) mult *= 2f;
            return Mathf.RoundToInt(baseAmount * mult);
        }

        private void OnDisable()
        {
            if (_flushLoop != null)
            {
                StopCoroutine(_flushLoop);
                _flushLoop = null;
            }
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            FlushNow(force: true);
        }

        // Inside PlayerProgressServer class
        public void PersistNow()
        {
            if (!IsServer)
            {
                XpDebug.Warn(this, "[XP-DEBUG] PersistNow skipped (not server).");
                return;
            }

            EnsureSession();
            _dirty = true;
            FlushNow(force: true);
        }

        private struct PendingAward
        {
            public long sequence;
            public int baseAmount;
            public int enemyLevel;
            public bool elite;
            public int awardedXp;
            public long awardedAtUnixMs;

            public PendingAward(long sequence, int baseAmount, int enemyLevel, bool elite, int awardedXp, long awardedAtUnixMs)
            {
                this.sequence = sequence;
                this.baseAmount = baseAmount;
                this.enemyLevel = enemyLevel;
                this.elite = elite;
                this.awardedXp = awardedXp;
                this.awardedAtUnixMs = awardedAtUnixMs;
            }
        }
    }

}

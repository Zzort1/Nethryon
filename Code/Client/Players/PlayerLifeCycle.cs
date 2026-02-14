using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.Rendering;
using Cinemachine;
using UnityEngine.Audio;
using Riviana.Client.AI;

namespace Riviana.Client
{
    public sealed class PlayerLifeCycle : NetworkBehaviour
    {
        public enum LifeState : byte { Alive, Dead, Ghost }

        // camera stays behind when player falls below the world: 

        [Header("Out Of World Camera Freeze (Owner Only)")]
        [SerializeField] private bool outOfWorldFreezeCameraTransform = true;

        public static event Action<bool> OnOwnerOutOfWorldFollowToggle;

        [Tooltip("Optional explicit ref. If null, we find it in children.")]
        [SerializeField] private CinemachineVirtualCamera ownerVcam;

        [Tooltip("Optional: list of behaviours to disable while frozen (eg CM_OrbitGateAndAlign, CM_Zoom...). If empty, we'll auto-disable common ones by name.")]
        [SerializeField] private Behaviour[] disableWhileCameraFrozen;

        private bool _cameraFrozen;
        private Transform _vcamPrevParent;
        private Vector3 _vcamPrevLocalPos;
        private Quaternion _vcamPrevLocalRot;
        private Vector3 _vcamPrevLocalScale;
        private Transform _cachedVcamFollow;
        private Transform _cachedVcamLookAt;

        // Aim swapping (so LookAt actually works while frozen)
        // private CinemachinePOV _pov;
        // private CinemachineHardLookAt _hardLookAt;
        // private bool _povWasEnabled;
        // private bool _hardWasEnabled;
        // private bool _aimSwapPrepared;

        // Death audio
        [Header("Death Audio")]
        [SerializeField] private AudioMixerGroup deathMixerGroup;
        [SerializeField] private AudioClip deathClip;

        [SerializeField, Range(0f, 1f)] private float deathVolume = 1f;
        [SerializeField] private float deathPitch = 1f;
        [SerializeField] private float deathMinDist = 2f;
        [SerializeField] private float deathMaxDist = 25f;

        [Tooltip("If true, only the owning client hears their death.")]
        [SerializeField] private bool deathAudioOwnerOnly = false;

        [Tooltip("Optional: use the same 'boomy' FX chain as lightning.")]
        [SerializeField] private bool deathAddReverb = false;
        [SerializeField] private bool deathAddEcho = false;
        [SerializeField] private bool deathAddLowpass = false;

        [Header("Death Audio - Local Bell (Owner Only, 2D)")]
        [SerializeField] private AudioMixerGroup deathBellMixerGroup;
        [SerializeField] private AudioClip deathBellClip;

        [SerializeField, Range(0f, 1f)] private float deathBellVolume = 0.9f;
        [SerializeField] private float deathBellPitch = 1.0f;


        private Transform _lookTargetWhileFrozen;
        private Behaviour[] _autoDisabledBehaviours;

        // end of stuff to do with camera staying behind as player falls


        [Header("Refs")]
        [SerializeField] private Health health;
        [SerializeField] private PlayerControlGate controlGate;
        [SerializeField] private PlayerPersistence persistence;

        [Tooltip("Colliders disabled while Ghost (optional).")]
        [SerializeField] private Collider[] disableCollidersWhenGhost;

        [Tooltip("Alive model root. Should remain visible while Dead so death animation is visible.")]
        [SerializeField] private GameObject aliveVisualRoot;

        [Tooltip("Ghost visuals root (optional). If null, you will just keep alive visuals while Ghost too.")]
        [SerializeField] private GameObject ghostVisualRoot;

        [Tooltip("Optional: hides weapon while dead/ghost.")]
        [SerializeField] private PlayerWeaponAttacher weaponAttacher;

        [Header("Animation")]
        [SerializeField] private Animator animator; // fallback ref
        [SerializeField] private string deathTrigger = "Death";
        [SerializeField] private string resurrectTrigger = "Resurrect";
        [SerializeField] private string ghostTrigger = "Ghost";

        [Header("Corpse")]
        [SerializeField] private NetworkObject corpsePrefab;
        [SerializeField] private float resurrectRange = 3.0f;

        [Header("Corpse Ground Snap (Server)")]
        [SerializeField] private LayerMask groundMask = ~0;
        [SerializeField] private float groundRayUp = 10f;
        [SerializeField] private float groundRayDown = 40f;
        [SerializeField] private float groundLift = 0.02f;

        [Header("Ghost")]
        [SerializeField] private float ghostMoveSpeedMultiplier = 1.25f;

        [Header("Ghost Visuals (All Clients)")]
        [SerializeField] private bool ghostVisualsEnabled = true;

        [SerializeField, Range(0.05f, 1f)] private float ghostVisualAlpha = 0.2f;

        [SerializeField] private bool ghostDisableShadows = true;

        [Tooltip("When true, ghost materials still write depth so you don't see internal meshes through the body.")]
        [SerializeField] private bool ghostDepthWrite = true;

        [Header("Ghost Physics (Server Only)")]
        [SerializeField] private bool ghostOverrideRigidbody = true;

        [Range(0f, 1f)]
        [SerializeField] private float ghostGravityScale = 0f;

        [SerializeField] private float ghostDrag = 2.5f;
        [SerializeField] private float ghostAngularDrag = 2.5f;
        [SerializeField] private bool ghostZeroVelocityOnEnter = true;

        [Header("Debug / Testing")]
        [SerializeField] private bool autoReleaseSpiritForTesting = true;
        [SerializeField] private float autoReleaseDelaySeconds = 12.0f;

        [SerializeField] private int aliveLayer = -1;
        [SerializeField] private int ghostLayer = -1;

        [Header("Ready Gating (Login/Restore)")]
        [Tooltip("While Ready=false, visuals/colliders are hidden & player is put on this layer. Set to a layer AI ignores.")]
        [SerializeField] private int initializingLayer = -1;

        private int _defaultLayer;
        private bool _defaultLayerCaptured;

        [Header("Out Of World Safety Net (Server)")]
        [Tooltip("If player Y drops below this, start the out-of-world sequence.")]
        [SerializeField] private float outOfWorldKillY = -500f;

        [Tooltip("How long the player keeps falling after crossing the threshold before we 'kill' them.")]
        [SerializeField] private float outOfWorldKillDelaySeconds = 9.0f;

        [Tooltip("When true: corpse is spawned/moved to the graveyard for easy rez.")]
        [SerializeField] private bool outOfWorldCorpseAtGraveyard = true;

        [Tooltip("When true: if this happens, we immediately go to Ghost (no death state/anim).")]
        [SerializeField] private bool outOfWorldSkipDeathAnim = true;

        public NetworkVariable<LifeState> State = new(
            LifeState.Alive,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> Ready = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private NetworkObject _corpseInstance;
        private Transform[] _graveyards;

        [Header("Resurrect Click")]
        [SerializeField] private float resurrectClickMaxRange = 15f;
        [SerializeField] private float resurrectChannelSeconds = 2f;
        [SerializeField] private bool restrictToOwnCorpse = true;

        private Coroutine _resurrectRoutine;

        private CapsuleCollider _capsule;

        [Header("Ghost World FX (Local Only)")]
        [SerializeField] private float ghostFxFadeSeconds = 0.5f;

        private Volume _ghostVolume;
        private Coroutine _ghostFxRoutine;
        private Coroutine _ghostResolveRoutine;

        private readonly List<GhostRendererEntry> _ghostRenderers = new();
        private readonly HashSet<Renderer> _ghostRendererLookup = new();
        private readonly Dictionary<Material, Material> _ghostMaterialToOriginal = new();
        private bool _ghostRenderersPrepared;

        private Rigidbody _rb;
        private NetworkTransform _nt;

        private bool _rbSnapValid;
        private bool _rbUseGravity;
        private float _rbDrag;
        private float _rbAngularDrag;

        private bool _suppressDeathFromRestore;

        private LifeState _lastLocalState = (LifeState)255;

        private bool _hasPendingState;
        private LifeState _pendingState;

        // Out-of-world routine guard
        private Coroutine _outOfWorldRoutine;

        private string CharacterIdServer =>
            (persistence != null && !string.IsNullOrWhiteSpace(persistence.CharacterId))
                ? persistence.CharacterId
                : null;

        void Awake()
        {

            if (!health) health = GetComponent<Health>();
            if (!controlGate) controlGate = GetComponent<PlayerControlGate>();
            if (!persistence) persistence = GetComponent<PlayerPersistence>();

            if (!animator) animator = GetComponentInChildren<Animator>(true);
            if (!weaponAttacher) weaponAttacher = GetComponentInChildren<PlayerWeaponAttacher>(true);

            if (!_defaultLayerCaptured)
            {
                _defaultLayer = gameObject.layer;
                _defaultLayerCaptured = true;
            }

            _capsule = GetComponentInParent<CapsuleCollider>();
            _rb = GetComponent<Rigidbody>();
            _nt = GetComponent<NetworkTransform>();

            SnapshotRigidbodyIfNeeded();
        }

        public override void OnDestroy()
        {
            base.OnDestroy();

            if (_ghostRenderers.Count == 0) return;

            foreach (var entry in _ghostRenderers)
            {
                if (entry.ghostMaterials == null) continue;
                for (int i = 0; i < entry.ghostMaterials.Length; i++)
                {
                    if (entry.ghostMaterials[i]) Destroy(entry.ghostMaterials[i]);
                }
            }
        }

        void OnTransformChildrenChanged()
        {
            if (!IsClient || !ghostVisualsEnabled) return;
            if (_lastLocalState == LifeState.Ghost)
                ApplyGhostVisuals(true);
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            LogPos("OnNetworkSpawn");

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log(
                $"[PLC][OnNetworkSpawn] IsServer={IsServer} IsClient={IsClient} IsOwner={IsOwner} " +
                $"State={State.Value} Ready={Ready.Value} layer={gameObject.layer}({LayerMask.LayerToName(gameObject.layer)}) " +
                $"ghostLayer={ghostLayer}({LayerMask.LayerToName(ghostLayer)}) aliveLayer={aliveLayer}({LayerMask.LayerToName(aliveLayer)}) defaultLayer={_defaultLayer}({LayerMask.LayerToName(_defaultLayer)})"
            );

            var cols = GetComponentsInChildren<Collider>(true);
            int enabledCount = 0;
            for (int i = 0; i < cols.Length; i++) if (cols[i] && cols[i].enabled) enabledCount++;
            Debug.Log($"[PLC][OnNetworkSpawn] Colliders found={cols.Length} enabled={enabledCount}");
        #endif

            _graveyards = GetGraveyards();

            if (IsServer && health != null)
                health.OnDeath += HandleDeathServer;

            State.OnValueChanged += OnStateChanged;
            Ready.OnValueChanged += OnReadyChanged;

            if (IsServer)
            {
                // IMPORTANT: Ready is a NetworkVariable<bool>
                Ready.Value = false;

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
                Debug.Log($"[PLC][OnNetworkSpawn] Server set Ready.Value=false");
        #endif
            }

            if (IsOwner)
            {
                TryResolveGhostVolumeOnce();
                if (_ghostVolume == null)
                    _ghostResolveRoutine = StartCoroutine(ResolveGhostVolumeUntilFound());
            }

            if (!Ready.Value)
            {
        #if UNITY_EDITOR || DEVELOPMENT_BUILD
                Debug.Log("[PLC][OnNetworkSpawn] Not ready -> ApplyNotReadyLocal()");
        #endif
                ApplyNotReadyLocal();
            }
            else
            {
        #if UNITY_EDITOR || DEVELOPMENT_BUILD
                Debug.Log("[PLC][OnNetworkSpawn] Ready already true -> ApplyStateLocal(State.Value)");
        #endif
                ApplyStateLocal(State.Value);
                if (IsOwner) ApplyGhostFxLocalInstant(State.Value);
            }

            if (IsServer)
            {
        #if UNITY_EDITOR || DEVELOPMENT_BUILD
                Debug.Log($"[PLC][OnNetworkSpawn] Server ApplyGateServer(State={State.Value})");
        #endif
                StartCoroutine(ApplyGateServerNextFrame(State.Value));
            }

            if (IsServer && !IsClient && State.Value == LifeState.Alive && !Ready.Value)
            {
                Debug.Log("[PLC] Dedicated server spawn detected; forcing Ready TRUE sync");
                SetReadyServer(true);
            }

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[PLC][OnNetworkSpawn] END Ready={Ready.Value} State={State.Value} layer={gameObject.layer}({LayerMask.LayerToName(gameObject.layer)})");
        #endif
        }


        private void PlayDeathAudioLocal(bool isInitial)
        {
            if (!IsClient) return;
            if (!Ready.Value) return;

            // Prevent late-join / restore / initial state apply from playing death audio.
            if (isInitial) return;

            if (deathAudioOwnerOnly && !IsOwner) return;
            if (!deathClip) return;

            AudioOneShot3D.PlayBoomy(
                clip: deathClip,
                position: transform.position,
                mixerGroup: deathMixerGroup,
                volume: deathVolume,
                pitch: deathPitch,
                minDist: deathMinDist,
                maxDist: deathMaxDist,
                addReverb: deathAddReverb,
                addEcho: deathAddEcho,
                addLowpass: deathAddLowpass
            );

            
            // -------- 2) Local 2D bell (owner-only) --------
            if (IsOwner && deathBellClip)
            {
                AudioOneShot2D.Play(
                    clip: deathBellClip,
                    mixerGroup: deathBellMixerGroup,
                    volume: deathBellVolume,
                    pitch: deathBellPitch
                );
            }
        }



        private IEnumerator MaintainLookAtWhileFrozen()
        {
            var vcamT = ownerVcam.transform;

            while (_cameraFrozen && _lookTargetWhileFrozen != null)
            {
                // Constantly re-aim camera toward player
                Vector3 dir = _lookTargetWhileFrozen.position - vcamT.position;
                if (dir.sqrMagnitude > 0.001f)
                {
                    Quaternion lookRot = Quaternion.LookRotation(dir.normalized, Vector3.up);
                    vcamT.rotation = Quaternion.Slerp(vcamT.rotation, lookRot, Time.deltaTime * 3f);
                }

                yield return null;
            }

        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();

            if (IsServer && health != null)
                health.OnDeath -= HandleDeathServer;

            State.OnValueChanged -= OnStateChanged;
            Ready.OnValueChanged -= OnReadyChanged;

            if (_ghostFxRoutine != null) { StopCoroutine(_ghostFxRoutine); _ghostFxRoutine = null; }
            if (_ghostResolveRoutine != null) { StopCoroutine(_ghostResolveRoutine); _ghostResolveRoutine = null; }

            if (_outOfWorldRoutine != null)
            {
                // Only cancel if this is not a temporary owner despawn (e.g. fall safety)
                // Defensive: avoid killing the routine during live world tick
                if (gameObject.activeInHierarchy)
                    StopCoroutine(_outOfWorldRoutine);

                _outOfWorldRoutine = null;
            }
        }

        public void SetReadyServer(bool ready)
        {
            if (!IsServer) return;
            Ready.Value = ready;
        }

        // -------------------------
        // Out-of-world watcher (Server)
        // -------------------------
        private void Update()
        {
            if (!IsServer) return;

            // Don’t do out-of-world logic during initial load/restore.
            if (!Ready.Value) return;

            // If we’re already handling one, ignore.
            if (_outOfWorldRoutine != null) return;

            // If the player is falling out of the world, start the sequence.
            if (transform.position.y < outOfWorldKillY)
            {
                _outOfWorldRoutine = StartCoroutine(OutOfWorldSequenceServer());
            }
        }

        private void FixedUpdate()
        {
            if (!IsServer) return;
            if (!ghostOverrideRigidbody) return;
            if (_rb == null) return;
            if (State.Value != LifeState.Ghost) return;

            if (ghostGravityScale > 0f)
                _rb.AddForce(Physics.gravity * ghostGravityScale, ForceMode.Acceleration);
        }

        // -------------------------
        // Ready gating
        // -------------------------
        private void OnReadyChanged(bool _, bool nowReady)
        {
            // NOTE: This must run on SERVER too, otherwise server-side layer/collider state never finalizes.

            if (!nowReady)
            {
                ApplyNotReadyLocal(); // now safe for server (presentation guarded inside)
                return;
            }

            var s = _hasPendingState ? _pendingState : State.Value;
            _hasPendingState = false;

            ApplyStateLocal(s); // applies physical state on server + client, presentation only on client

            // owner-only FX (client-side)
            if (IsOwner)
                ApplyGhostFxLocalInstant(s);
        }

        private void ApplyNotReadyLocal()
        {
            // PHYSICAL (server + client)
            if (initializingLayer >= 0)
                SetLayerRecursively(gameObject, initializingLayer);

            // Presentation only (client)
            if (IsClient)
            {
                if (aliveVisualRoot) aliveVisualRoot.SetActive(false);
                if (ghostVisualRoot) ghostVisualRoot.SetActive(false);
                if (weaponAttacher) weaponAttacher.SetWeaponVisible(false);
            }

            // PHYSICAL (server + client)
            // Disable colliders EXCEPT the main physics collider (capsule) so we don't fall through ground (esp Host)
            var cols = GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                var c = cols[i];
                if (!c) continue;

                if (_capsule != null && c == _capsule) continue;
                c.enabled = false;
            }

            // PHYSICAL (server + client)
            if (_rb != null)
            {
                ZeroVelocitiesIfDynamic(_rb);
                _rb.useGravity = false;
            }

            _lastLocalState = (LifeState)255;

            // Presentation only (owner client)
            if (IsOwner && IsClient && _ghostVolume != null)
                _ghostVolume.weight = 0f;
        }


        // -------------------------
        // Ghost Volume resolve / fade
        // -------------------------
        private bool TryResolveGhostVolumeOnce()
        {
            var cam = Camera.main;
            if (!cam) return false;

            var r = cam.GetComponent<GhostVolumeRef>();
            if (!r || !r.volume) return false;

            _ghostVolume = r.volume;
            _ghostVolume.weight = 0f;
            return true;
        }

        private IEnumerator ResolveGhostVolumeUntilFound()
        {
            while (_ghostVolume == null)
            {
                TryResolveGhostVolumeOnce();
                yield return null;
            }

            _ghostResolveRoutine = null;

            if (!Ready.Value)
            {
                _ghostVolume.weight = 0f;
                yield break;
            }

            ApplyGhostFxLocal(State.Value);
        }

        private void ApplyGhostFxLocal(LifeState s)
        {
            if (!IsOwner) return;
            if (!Ready.Value) return;

            if (_ghostVolume == null)
            {
                TryResolveGhostVolumeOnce();
                if (_ghostVolume == null) return;
            }

            float target = (s == LifeState.Ghost) ? 1f : 0f;

            if (_ghostFxRoutine != null)
                StopCoroutine(_ghostFxRoutine);

            _ghostFxRoutine = StartCoroutine(FadeVolumeWeight(_ghostVolume, target, ghostFxFadeSeconds));
        }

        private void ApplyGhostFxLocalInstant(LifeState s)
        {
            if (!IsOwner) return;

            if (_ghostVolume == null)
            {
                TryResolveGhostVolumeOnce();
                if (_ghostVolume == null) return;
            }

            if (_ghostFxRoutine != null)
            {
                StopCoroutine(_ghostFxRoutine);
                _ghostFxRoutine = null;
            }

            _ghostVolume.weight = (s == LifeState.Ghost) ? 1f : 0f;
        }

        private IEnumerator FadeVolumeWeight(Volume v, float target, float seconds)
        {
            if (!v) yield break;

            float start = v.weight;

            if (seconds <= 0f)
            {
                v.weight = target;
                yield break;
            }

            float t = 0f;
            while (t < 1f)
            {
                if (!v) yield break;

                t += Time.deltaTime / seconds;
                v.weight = Mathf.Lerp(start, target, t);
                yield return null;
            }

            v.weight = target;
        }

        // -------------------------
        // Out-of-world kill sequence (Server)
        // -------------------------
        private IEnumerator OutOfWorldSequenceServer()
        {
            OutOfWorldFollowToggleOwnerClientRpc(false);

            yield return new WaitForSeconds(outOfWorldKillDelaySeconds);

            if (transform.position.y >= outOfWorldKillY)
            {
                OutOfWorldFollowToggleOwnerClientRpc(true);
                _outOfWorldRoutine = null;
                yield break;
            }

            var gy = FindNearestGraveyard(transform.position);
            Vector3 gravePos = gy ? gy.position : Vector3.zero;
            Quaternion graveRot = gy ? gy.rotation : Quaternion.identity;

            if (outOfWorldCorpseAtGraveyard && corpsePrefab)
            {
                EnsureOrMoveCorpseAtServer(gravePos, graveRot, poseNormalized: 1f);
            }

            bool prevSuppress = _suppressDeathFromRestore;
            _suppressDeathFromRestore = true;
            ForceHealthZeroServer();
            _suppressDeathFromRestore = prevSuppress;

            // Go straight to ghost (skip death anim/state)
            if (outOfWorldSkipDeathAnim)
            {
                SetStateServer(LifeState.Ghost);

                var a = ResolveAnimatorForState(LifeState.Ghost);
                if (a)
                {
                    a.ResetTrigger(deathTrigger);
                    a.ResetTrigger(resurrectTrigger);
                    a.SetTrigger(ghostTrigger);
                }
            }
            else
            {
                SetStateServer(LifeState.Ghost);
            }

            TeleportServer(gravePos, graveRot);

            OutOfWorldFollowToggleOwnerClientRpc(true);

            _outOfWorldRoutine = null;
        }

        // private void EnsureOrMoveCorpseAtServer(Vector3 pos, Quaternion rot, float poseNormalized)
        // {
        //     if (!IsServer) return;
        //     if (!corpsePrefab) return;

        //     if (_corpseInstance != null && _corpseInstance.IsSpawned)
        //     {
        //         var cnt = _corpseInstance.GetComponent<NetworkTransform>();
        //         if (cnt != null)
        //             cnt.Teleport(pos, rot, _corpseInstance.transform.localScale);
        //         else
        //             _corpseInstance.transform.SetPositionAndRotation(pos, rot);

        //         PersistCorpseToDbServer(pos, rot, poseNormalized);
        //         return;
        //     }

        //     PersistCorpseToDbServer(pos, rot, poseNormalized);

        //     _corpseInstance = Instantiate(corpsePrefab, pos, rot);

        //     var corpse = _corpseInstance.GetComponentInChildren<CorpseMarker>(true);
        //     if (corpse != null)
        //         corpse.InitServer(NetworkObjectId, poseNormalized);
        //     else
        //         Debug.LogWarning("[PlayerLifeCycle] Corpse prefab missing CorpseMarker.");

        //     _corpseInstance.Spawn(true);
        // }

        private void ForceHealthZeroServer()
        {
            if (!IsServer) return;
            if (!health) return;

            int max = TryReadHealthMax(health);
            if (max <= 0)
                max = Mathf.Max(health.Current, 1);

            health.ServerInitFromStats(max, 0);
        }

        private void EnsureOwnerVcam()
        {
            if (ownerVcam) return;
            ownerVcam = GetComponentInChildren<CinemachineVirtualCamera>(true);
        }

        // private void PrepareAimSwapIfNeeded()
        // {
        //     if (_aimSwapPrepared) return;
        //     EnsureOwnerVcam();
        //     if (!ownerVcam) return;

        //     // Try "proper" CM pipeline lookup first
        //     _pov = ownerVcam.GetCinemachineComponent<CinemachinePOV>();
        //     _hardLookAt = ownerVcam.GetCinemachineComponent<CinemachineHardLookAt>();

        //     // If not found via pipeline, fall back to normal component lookup
        //     if (_pov == null) _pov = ownerVcam.GetComponent<CinemachinePOV>();
        //     if (_hardLookAt == null) _hardLookAt = ownerVcam.GetComponent<CinemachineHardLookAt>();

        //     // Create HardLookAt if missing
        //     if (_hardLookAt == null)
        //     {
        //         // Prefer pipeline add if available
        //         try { _hardLookAt = ownerVcam.AddCinemachineComponent<CinemachineHardLookAt>(); }
        //         catch { _hardLookAt = ownerVcam.gameObject.AddComponent<CinemachineHardLookAt>(); }
        //     }

        //     _aimSwapPrepared = true;
        // }

        // private void SetFrozenAimMode(bool frozen)
        // {
        //     if (!ownerVcam) return;

        //     PrepareAimSwapIfNeeded();

        //     // Ensure we always have a look-at target while frozen
        //     if (frozen)
        //     {
        //         if (ownerVcam.LookAt == null && _cachedVcamLookAt != null)
        //             ownerVcam.LookAt = _cachedVcamLookAt;
        //     }

        //     if (_pov)
        //     {
        //         if (frozen)
        //         {
        //             _povWasEnabled = _pov.enabled;
        //             _pov.enabled = false; // stop POV from “owning” rotation
        //         }
        //         else
        //         {
        //             _pov.enabled = _povWasEnabled;
        //         }
        //     }

        //     if (_hardLookAt)
        //     {
        //         if (frozen)
        //         {
        //             _hardWasEnabled = _hardLookAt.enabled;
        //             _hardLookAt.enabled = true; // now LookAt drives rotation
        //         }
        //         else
        //         {
        //             _hardLookAt.enabled = _hardWasEnabled;
        //         }
        //     }
        // }

        private static int TryReadHealthMax(Health h)
        {
            var t = h.GetType();

            int TryProp(string name)
            {
                var p = t.GetProperty(name);
                if (p != null && p.PropertyType == typeof(int))
                {
                    try { return (int)p.GetValue(h); } catch { }
                }
                return 0;
            }

            int TryField(string name)
            {
                var f = t.GetField(name);
                if (f != null && f.FieldType == typeof(int))
                {
                    try { return (int)f.GetValue(h); } catch { }
                }
                return 0;
            }

            int v;

            v = TryProp("Max"); if (v > 0) return v;
            v = TryProp("MaxHp"); if (v > 0) return v;
            v = TryProp("MaxHP"); if (v > 0) return v;
            v = TryProp("MaxHealth"); if (v > 0) return v;

            v = TryField("maxHp"); if (v > 0) return v;
            v = TryField("maxHP"); if (v > 0) return v;
            v = TryField("maxHealth"); if (v > 0) return v;
            v = TryField("_maxHp"); if (v > 0) return v;

            return 0;
        }

        [ClientRpc]
        private void OutOfWorldFollowToggleOwnerClientRpc(bool enableFollow, ClientRpcParams _ = default)
        {
            if (!IsOwner) return;
            if (!outOfWorldFreezeCameraTransform) return;

            OnOwnerOutOfWorldFollowToggle?.Invoke(enableFollow);

            if (!ownerVcam)
                ownerVcam = GetComponentInChildren<CinemachineVirtualCamera>(true);

            if (!ownerVcam) return;

            // Cache follow/lookat once
            if (_cachedVcamFollow == null) _cachedVcamFollow = ownerVcam.Follow;
            if (_cachedVcamLookAt == null) _cachedVcamLookAt = ownerVcam.LookAt;

            if (!enableFollow)
            {
                FreezeOwnerCamera(true);
            }
            else
            {
                FreezeOwnerCamera(false);
                ownerVcam.Follow = _cachedVcamFollow;
                ownerVcam.LookAt = _cachedVcamLookAt;
            }
        }

        private void FreezeOwnerCamera(bool freeze)
        {
            if (!ownerVcam) return;

            if (freeze)
            {
                if (_cameraFrozen) return;
                _cameraFrozen = true;

                DisableCameraDriverBehaviours(true);

                var vcamT = ownerVcam.transform;
                _vcamPrevParent = vcamT.parent;
                _vcamPrevLocalPos = vcamT.localPosition;
                _vcamPrevLocalRot = vcamT.localRotation;
                _vcamPrevLocalScale = vcamT.localScale;

                vcamT.SetParent(null, true);

                ownerVcam.Follow = null;

                // Cache what to look at (usually your CameraTarget on player)
                _lookTargetWhileFrozen = _cachedVcamLookAt
                    ? _cachedVcamLookAt
                    : (ownerVcam.LookAt != null ? ownerVcam.LookAt : transform);
                StartCoroutine(MaintainLookAtWhileFrozen());

                // ✅ THIS is the missing piece: POV aim ignores LookAt, so swap aim while frozen
                // SetFrozenAimMode(true);
            }
            else
            {
                if (!_cameraFrozen) return;
                _cameraFrozen = false;

                // ✅ Restore aim mode first (optional but nice)
                // SetFrozenAimMode(false);

                var vcamT = ownerVcam.transform;

                if (_vcamPrevParent != null)
                {
                    vcamT.SetParent(_vcamPrevParent, false);
                    vcamT.localPosition = _vcamPrevLocalPos;
                    vcamT.localRotation = _vcamPrevLocalRot;
                    vcamT.localScale = _vcamPrevLocalScale;
                }

                _lookTargetWhileFrozen = null;

                DisableCameraDriverBehaviours(false);
            }
        }


        private void DisableCameraDriverBehaviours(bool disable)
        {
            // If you filled disableWhileCameraFrozen in inspector, use it.
            if (disableWhileCameraFrozen != null && disableWhileCameraFrozen.Length > 0)
            {
                for (int i = 0; i < disableWhileCameraFrozen.Length; i++)
                {
                    var b = disableWhileCameraFrozen[i];
                    if (b && b.enabled == disable) b.enabled = !disable;
                }
                return;
            }

            // Otherwise, auto-disable common driver scripts by name.
            // This avoids needing compile-time references to your custom types.
            if (_autoDisabledBehaviours == null || _autoDisabledBehaviours.Length == 0)
            {
                var all = ownerVcam.GetComponents<Behaviour>();
                var list = new System.Collections.Generic.List<Behaviour>();

                for (int i = 0; i < all.Length; i++)
                {
                    var b = all[i];
                    if (!b) continue;

                    // Never disable core Cinemachine components
                    if (b is CinemachineVirtualCamera) continue;
                    if (b.GetType().Name.Contains("CinemachineInputProvider")) continue;

                    // Heuristic: your driver scripts look like CM_OrbitGateAndAlign / CM_Zoom...
                    string n = b.GetType().Name;
                    if (n.StartsWith("CM_") || n.Contains("Orbit") || n.Contains("Zoom"))
                        list.Add(b);
                }

                _autoDisabledBehaviours = list.ToArray();
            }

            for (int i = 0; i < _autoDisabledBehaviours.Length; i++)
            {
                var b = _autoDisabledBehaviours[i];
                if (b && b.enabled == disable) b.enabled = !disable;
            }
        }

        // -------------------------
        // Server-side death
        // -------------------------
        private void HandleDeathServer()
        {
            if (!IsServer) return;
            if (_suppressDeathFromRestore) return;
            if (State.Value != LifeState.Alive) return;

            SetStateServer(LifeState.Dead);
            TryRefillIdleEnemiesAfterDeath();

            var a = ResolveAnimatorForState(LifeState.Dead);
            if (a)
            {
                a.ResetTrigger(ghostTrigger);
                a.ResetTrigger(resurrectTrigger);
                a.SetTrigger(deathTrigger);
            }

            if (autoReleaseSpiritForTesting)
                StartCoroutine(AutoReleaseSpiritCoroutine());
        }

        private void TryRefillIdleEnemiesAfterDeath()
        {
            if (!IsServer) return;

            var enemies = FindObjectsByType<EnemyAgent>(FindObjectsSortMode.None);
            for (int i = 0; i < enemies.Length; i++)
            {
                var enemy = enemies[i];
                if (enemy == null) continue;
                enemy.TryRefillAfterPlayerDeath();
            }
        }

        private IEnumerator AutoReleaseSpiritCoroutine()
        {
            yield return new WaitForSeconds(Mathf.Max(0f, autoReleaseDelaySeconds));

            if (IsServer && State.Value == LifeState.Dead)
                ReleaseSpiritServer();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void ReleaseSpiritServerRpc() => ReleaseSpiritServer();

        private void ReleaseSpiritServer()
        {
            if (!IsServer) return;
            if (State.Value != LifeState.Dead) return;

            float poseNormalized = CaptureDeathPoseNormalizedServer();

            CaptureCorpseRootTransformFromAliveVisual(out var pos, out var rot);

            if (TryGetCapsuleRootToFeetYOffset(out float rootToFeetY))
                pos = SnapRootToGround(pos, rootToFeetY);
            else
                pos = SnapSimpleToGround(pos);

            EnsureCorpseSpawnedAtServer(pos, rot, poseNormalized);

            var a = ResolveAnimatorForState(LifeState.Ghost);
            if (a)
            {
                a.ResetTrigger(deathTrigger);
                a.ResetTrigger(resurrectTrigger);
                a.SetTrigger(ghostTrigger);
            }

            SetStateServer(LifeState.Ghost);

            var gy = FindNearestGraveyard(transform.position);
            if (gy != null)
                TeleportServer(gy.position, gy.rotation);
            else
                Debug.LogWarning("[PlayerLifeCycle] No GraveyardSpawn found in scene. Add one.", this);
        }

        // private void EnsureCorpseSpawnedAtServer(Vector3 pos, Quaternion rot, float poseNormalized)
        // {
        //     if (!IsServer) return;
        //     if (!corpsePrefab) return;

        //     if (_corpseInstance != null && _corpseInstance.IsSpawned)
        //         return;

        //     PersistCorpseToDbServer(pos, rot, poseNormalized);

        //     _corpseInstance = Instantiate(corpsePrefab, pos, rot);

        //     var corpse = _corpseInstance.GetComponentInChildren<CorpseMarker>(true);
        //     if (corpse != null)
        //         corpse.InitServer(NetworkObjectId, poseNormalized);
        //     else
        //         Debug.LogWarning("[PlayerLifeCycle] Corpse prefab missing CorpseMarker.");

        //     _corpseInstance.Spawn(true);
        // }

        private void PersistCorpseToDbServer(Vector3 pos, Quaternion rot, float poseNormalized)
        {
            if (!IsServer) return;
            if (ServerApi.I == null) return;

            var charId = CharacterIdServer;
            if (string.IsNullOrWhiteSpace(charId)) return;

            var dto = new ServerApi.CorpseDto
            {
                scene = gameObject.scene.name,
                posX = pos.x,
                posY = pos.y,
                posZ = pos.z,
                rotX = rot.x,
                rotY = rot.y,
                rotZ = rot.z,
                rotW = rot.w,
                poseNormalized = Mathf.Clamp01(poseNormalized)
            };

            StartCoroutine(ServerApi.I.PostCorpse(charId, dto,
                ok: () => { },
                fail: err => Debug.LogWarning("[PlayerLifeCycle] Persist corpse failed: " + err)));
        }

        private void ClearCorpseInDbServer()
        {
            if (!IsServer) return;
            if (ServerApi.I == null) return;

            var charId = CharacterIdServer;
            if (string.IsNullOrWhiteSpace(charId)) return;

            StartCoroutine(ServerApi.I.DeleteCorpse(charId,
                ok: () => { },
                fail: err => Debug.LogWarning("[PlayerLifeCycle] Clear corpse failed: " + err)));
        }

        private void EnsureCorpseServer(
            Vector3 pos,
            Quaternion rot,
            float poseNormalized,
            bool persistToDb,
            bool allowMoveIfSpawned)
        {
            if (!IsServer) return;
            if (!corpsePrefab) return;

            // If already spawned, optionally move it
            if (_corpseInstance != null && _corpseInstance.IsSpawned)
            {
                if (allowMoveIfSpawned)
                {
                    var nt = _corpseInstance.GetComponent<NetworkTransform>();
                    if (nt != null) nt.Teleport(pos, rot, _corpseInstance.transform.localScale);
                    else _corpseInstance.transform.SetPositionAndRotation(pos, rot);
                }

                if (persistToDb)
                    PersistCorpseToDbServer(pos, rot, poseNormalized);

                return;
            }

            // Not spawned yet
            if (persistToDb)
                PersistCorpseToDbServer(pos, rot, poseNormalized);

            _corpseInstance = Instantiate(corpsePrefab, pos, rot);
            _corpseInstance.Spawn(true);
            _corpseInstance.transform.SetParent(null, true); // keep it world-root

            var corpse = _corpseInstance.GetComponentInChildren<CorpseMarker>(true);
            if (corpse != null)
                corpse.InitServer(NetworkObjectId, poseNormalized);
            else
                Debug.LogWarning("[PlayerLifeCycle] Corpse prefab missing CorpseMarker.");

        }

        // ---- wrappers (clear intent) ----

        // Normal death flow: spawn once + persist
        private void EnsureCorpseSpawnedAtServer(Vector3 pos, Quaternion rot, float poseNormalized)
            => EnsureCorpseServer(pos, rot, poseNormalized, persistToDb: true, allowMoveIfSpawned: false);

        // Out-of-world: move if exists, else spawn + persist
        private void EnsureOrMoveCorpseAtServer(Vector3 pos, Quaternion rot, float poseNormalized)
            => EnsureCorpseServer(pos, rot, poseNormalized, persistToDb: true, allowMoveIfSpawned: true);

        // DB restore: spawn only (don’t re-persist)
        private void SpawnCorpseAtServer(Vector3 pos, Quaternion rot, float poseNormalized)
            => EnsureCorpseServer(pos, rot, poseNormalized, persistToDb: false, allowMoveIfSpawned: false);

        private IEnumerator EnsureCorpseFromDbCoroutine()
        {
             Debug.Log($"[PLC] EnsureCorpseFromDbCoroutine start: IsServer={IsServer}");
            if (!IsServer) yield break;
            if (_corpseInstance != null && _corpseInstance.IsSpawned) yield break;

            var charId = CharacterIdServer;
            if (string.IsNullOrWhiteSpace(charId) || ServerApi.I == null)
            {
                Debug.LogWarning("[PLC] No charId or ServerApi missing, fallback spawn");
                EnsureCorpseSpawnedFallbackServer();
                yield break;
            }
                

            ServerApi.CorpseDto dto = null;
            string err = null;

            yield return ServerApi.I.GetCorpse(charId,
                ok: d => dto = d,
                fail: e => err = e);

            if (dto == null)
            {
                if (!string.IsNullOrEmpty(err))
                    Debug.LogWarning("[PlayerLifeCycle] GetCorpse failed: " + err);

                EnsureCorpseSpawnedFallbackServer();
                yield break;
            }

            var pos = new Vector3(dto.posX, dto.posY, dto.posZ);
            var rot = new Quaternion(dto.rotX, dto.rotY, dto.rotZ, dto.rotW);
            var pose = Mathf.Clamp01(dto.poseNormalized);

            if (TryGetCapsuleRootToFeetYOffset(out float rootToFeetY))
                pos = SnapRootToGround(pos, rootToFeetY);
            else
                pos = SnapSimpleToGround(pos);

            SpawnCorpseAtServer(pos, rot, pose);
            Debug.Log($"[PLC] SpawnCorpseAtServer at {pos} yaw={rot.eulerAngles.y}");
        }

        private void EnsureCorpseSpawnedFallbackServer()
        {
            if (!IsServer) return;
            if (!corpsePrefab) return;

            if (_corpseInstance != null && _corpseInstance.IsSpawned) {
                Debug.Log("[PLC] Corpse already spawned, skipping");
                return;
            }

            CaptureCorpseRootTransformFromAliveVisual(out var pos, out var rot);

            if (TryGetCapsuleRootToFeetYOffset(out float rootToFeetY))
                pos = SnapRootToGround(pos, rootToFeetY);
            else
                pos = SnapSimpleToGround(pos);

            EnsureCorpseSpawnedAtServer(pos, rot, poseNormalized: 1f);
        }

        // private void SpawnCorpseAtServer(Vector3 pos, Quaternion rot, float poseNormalized)
        // {
        //     if (!IsServer) return;
        //     if (!corpsePrefab) return;

        //     if (_corpseInstance != null && _corpseInstance.IsSpawned)
        //         return;

        //     _corpseInstance = Instantiate(corpsePrefab, pos, rot);

        //     var corpse = _corpseInstance.GetComponentInChildren<CorpseMarker>(true);
        //     if (corpse != null)
        //         corpse.InitServer(NetworkObjectId, poseNormalized);
        //     else
        //         Debug.LogWarning("[PlayerLifeCycle] Corpse prefab missing CorpseMarker.");

        //     _corpseInstance.Spawn(true);
        // }

        public GameObject GetCorpseVisualSource()
        {
            return aliveVisualRoot != null ? aliveVisualRoot : gameObject;
        }

        public Transform PortraitSourceRoot
        {
            get
            {
                if (aliveVisualRoot != null) return aliveVisualRoot.transform;
                return transform;
            }
        }

        public float GhostVisualAlpha => ghostVisualAlpha;
        public bool GhostVisualsEnabled => ghostVisualsEnabled;

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void TryResurrectServerRpc()
        {
            if (!IsServer) return;
            if (State.Value != LifeState.Ghost) return;
            if (_corpseInstance == null || !_corpseInstance.IsSpawned) return;

            float d2 = (transform.position - _corpseInstance.transform.position).sqrMagnitude;
            if (d2 > resurrectRange * resurrectRange) return;

            TeleportServer(_corpseInstance.transform.position, _corpseInstance.transform.rotation);

            if (health) health.RefillToMax();

            _corpseInstance.Despawn(true);
            _corpseInstance = null;

            ClearCorpseInDbServer();

            SetStateServer(LifeState.Alive);

            var a = ResolveAnimatorForState(LifeState.Alive);
            if (a)
            {
                a.ResetTrigger(deathTrigger);
                a.ResetTrigger(ghostTrigger);
                a.SetTrigger(resurrectTrigger);
            }
        }

        // -------------------------
        // State + gate
        // -------------------------
        private void SetStateServer(LifeState next)
        {
            if (!IsServer) return;

            State.Value = next;
            ApplyGateServer(next);
            ApplyGhostPhysicsServer(next);
        }

        private IEnumerator ApplyGateServerNextFrame(LifeState state)
        {
            yield return null;
            ApplyGateServer(state);
        }

        private void ApplyGateServer(LifeState s)
        {
            if (!IsServer) return;
            if (!controlGate) return;

            PlayerControlGate.Mode mode = s switch
            {
                LifeState.Alive => PlayerControlGate.Mode.Alive,
                LifeState.Dead => PlayerControlGate.Mode.Dead,
                LifeState.Ghost => PlayerControlGate.Mode.Ghost,
                _ => PlayerControlGate.Mode.Alive
            };

            controlGate.NetMode.Value = mode;
        }

        private void OnStateChanged(LifeState _, LifeState next)
        {
            if (!Ready.Value)
            {
                _hasPendingState = true;
                _pendingState = next;
                return;
            }

            ApplyStateLocal(next);
        }


        // -------------------------
        // Local presentation only
        // -------------------------
        private void ApplyStateLocal(LifeState s)
        {
            int targetLayer;

            if (ghostLayer >= 0 && aliveLayer >= 0)
                targetLayer = (s == LifeState.Ghost) ? ghostLayer : aliveLayer;
            else
                targetLayer = _defaultLayer; // fallback so we never stay stuck on initializingLayer

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
            string stateStr = s.ToString();
            int beforeLayer = gameObject.layer;
            Debug.Log(
                $"[PLC][ApplyStateLocal] state={stateStr} " +
                $"IsServer={IsServer} IsClient={IsClient} IsOwner={IsOwner} " +
                $"layer(before)={beforeLayer}({LayerMask.LayerToName(beforeLayer)}) " +
                $"-> targetLayer={targetLayer}({LayerMask.LayerToName(targetLayer)}) " +
                $"ghostLayer={ghostLayer}({LayerMask.LayerToName(ghostLayer)}) aliveLayer={aliveLayer}({LayerMask.LayerToName(aliveLayer)}) defaultLayer={_defaultLayer}({LayerMask.LayerToName(_defaultLayer)})"
            );
        #endif

            SetLayerRecursively(gameObject, targetLayer);
            Physics.SyncTransforms(); // Unity 6 replacement for autoSyncTransforms

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[PLC][ApplyStateLocal] layer(after)={gameObject.layer}({LayerMask.LayerToName(gameObject.layer)})");
        #endif

            // enable colliders by default, then apply ghost-specific disabling
            var cols = GetComponentsInChildren<Collider>(true);

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
            int enabledBefore = 0;
            for (int i = 0; i < cols.Length; i++)
                if (cols[i] && cols[i].enabled) enabledBefore++;

            Debug.Log($"[PLC][ApplyStateLocal] Colliders found={cols.Length}, enabled(before)={enabledBefore}");
        #endif

            for (int i = 0; i < cols.Length; i++)
                if (cols[i]) cols[i].enabled = true;

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
            int enabledAfterAllOn = 0;
            for (int i = 0; i < cols.Length; i++)
                if (cols[i] && cols[i].enabled) enabledAfterAllOn++;

            Debug.Log($"[PLC][ApplyStateLocal] Colliders enabled(all-on pass)={enabledAfterAllOn}");
        #endif


            if (IsClient)
            {
                if (aliveVisualRoot)
                {
                    bool showAlive = (s != LifeState.Ghost) || (ghostVisualRoot == null);
                    aliveVisualRoot.SetActive(showAlive);

            #if UNITY_EDITOR || DEVELOPMENT_BUILD
                    Debug.Log($"[PLC][ApplyStateLocal] aliveVisualRoot active={aliveVisualRoot.activeSelf} (showAlive={showAlive})");
            #endif
                }

                if (ghostVisualRoot)
                {
                    ghostVisualRoot.SetActive(s == LifeState.Ghost);

            #if UNITY_EDITOR || DEVELOPMENT_BUILD
                    Debug.Log($"[PLC][ApplyStateLocal] ghostVisualRoot active={ghostVisualRoot.activeSelf}");
            #endif
                }

                if (weaponAttacher)
                {
                    weaponAttacher.SetWeaponVisible(s == LifeState.Alive);

            #if UNITY_EDITOR || DEVELOPMENT_BUILD
                    Debug.Log($"[PLC][ApplyStateLocal] weapon visible={(s == LifeState.Alive)}");
            #endif
                }

                ApplyGhostVisuals(s == LifeState.Ghost);
            }



            ApplyAnimatorForStateLocal(s);

            if (IsOwner)
                ApplyGhostFxLocal(s);

            if (disableCollidersWhenGhost != null)
            {
                bool collidersOn = (s != LifeState.Ghost);

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
                Debug.Log($"[PLC][ApplyStateLocal] disableCollidersWhenGhost count={disableCollidersWhenGhost.Length} -> set enabled={collidersOn}");
        #endif

                foreach (var c in disableCollidersWhenGhost)
                {
                    if (!c) continue;
                    c.enabled = collidersOn;

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
                    Debug.Log($"[PLC][ApplyStateLocal]   - {c.name} enabled={c.enabled}");
        #endif
                }
            }

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
            int enabledFinal = 0;
            for (int i = 0; i < cols.Length; i++)
                if (cols[i] && cols[i].enabled) enabledFinal++;

            Debug.Log($"[PLC][ApplyStateLocal] Colliders enabled(final)={enabledFinal}/{cols.Length}");
        #endif

            _lastLocalState = s;
        }

        private void ApplyGhostVisuals(bool isGhost)
        {
            if (!ghostVisualsEnabled) return;

            RefreshGhostRenderers();

            for (int i = 0; i < _ghostRenderers.Count; i++)
            {
                var entry = _ghostRenderers[i];
                if (!entry.renderer) continue;

                entry.renderer.sharedMaterials = isGhost ? entry.ghostMaterials : entry.originalMaterials;

                if (ghostDisableShadows)
                {
                    entry.renderer.shadowCastingMode = isGhost
                        ? ShadowCastingMode.Off
                        : entry.shadowCastingMode;
                    entry.renderer.receiveShadows = isGhost
                        ? false
                        : entry.receiveShadows;
                }
            }
        }

        private void RefreshGhostRenderers()
        {
            if (!_ghostRenderersPrepared)
            {
                _ghostRenderersPrepared = true;
                _ghostRendererLookup.Clear();
                _ghostRenderers.Clear();
                _ghostMaterialToOriginal.Clear();
            }

            var rendererSet = new HashSet<Renderer>();
            CollectGhostRenderers(gameObject, rendererSet);
            CollectGhostRenderers(aliveVisualRoot, rendererSet);
            CollectGhostRenderers(ghostVisualRoot, rendererSet);

            foreach (var renderer in rendererSet)
            {
                if (!renderer || _ghostRendererLookup.Contains(renderer)) continue;

                var originalMaterials = renderer.sharedMaterials;
                var ghostMaterials = new Material[originalMaterials.Length];

                for (int i = 0; i < originalMaterials.Length; i++)
                {
                    var original = originalMaterials[i];
                    if (!original)
                    {
                        ghostMaterials[i] = null;
                        continue;
                    }

                    var ghostMaterial = new Material(original);
                    ApplyGhostMaterialOverrides(ghostMaterial);
                    ghostMaterials[i] = ghostMaterial;
                    _ghostMaterialToOriginal[ghostMaterial] = original;
                }

                _ghostRendererLookup.Add(renderer);
                _ghostRenderers.Add(new GhostRendererEntry
                {
                    renderer = renderer,
                    originalMaterials = originalMaterials,
                    ghostMaterials = ghostMaterials,
                    shadowCastingMode = renderer.shadowCastingMode,
                    receiveShadows = renderer.receiveShadows
                });
            }
        }

        public GameObject CreateCorpseVisual(Transform parent)
        {
            RefreshGhostRenderers();

            var source = GetCorpseVisualSource();
            if (!source) return null;

            var built = Instantiate(source, parent);
            RestoreCorpseMaterials(built);
            return built;
        }

        private void CollectGhostRenderers(GameObject root, HashSet<Renderer> rendererSet)
        {
            if (!root) return;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (!renderer) continue;
                if (renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                    rendererSet.Add(renderer);
            }
        }

        private void ApplyGhostMaterialOverrides(Material ghostMaterial)
        {
            if (ghostMaterial.HasProperty("_Surface"))
                ghostMaterial.SetFloat("_Surface", 1f);

            if (ghostMaterial.HasProperty("_Blend"))
                ghostMaterial.SetFloat("_Blend", 0f);

            if (ghostMaterial.HasProperty("_ZWrite"))
                ghostMaterial.SetFloat("_ZWrite", ghostDepthWrite ? 1f : 0f);

            if (ghostMaterial.HasProperty("_SrcBlend"))
                ghostMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);

            if (ghostMaterial.HasProperty("_DstBlend"))
                ghostMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);

            if (ghostMaterial.HasProperty("_AlphaClip"))
                ghostMaterial.SetFloat("_AlphaClip", 0f);

            ghostMaterial.renderQueue = (int)RenderQueue.Transparent;
            ghostMaterial.SetOverrideTag("RenderType", "Transparent");
            ghostMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            ghostMaterial.DisableKeyword("_ALPHATEST_ON");

            if (ghostMaterial.HasProperty("_BaseColor"))
            {
                var color = ghostMaterial.GetColor("_BaseColor");
                color.a *= ghostVisualAlpha;
                ghostMaterial.SetColor("_BaseColor", color);
            }

            if (ghostMaterial.HasProperty("_Color"))
            {
                var color = ghostMaterial.GetColor("_Color");
                color.a *= ghostVisualAlpha;
                ghostMaterial.SetColor("_Color", color);
            }
        }

        private void RestoreCorpseMaterials(GameObject root)
        {
            if (_ghostMaterialToOriginal.Count == 0 || !root) return;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (!renderer) continue;

                var materials = renderer.sharedMaterials;
                bool replaced = false;
                for (int j = 0; j < materials.Length; j++)
                {
                    var material = materials[j];
                    if (material && _ghostMaterialToOriginal.TryGetValue(material, out var original))
                    {
                        materials[j] = original;
                        replaced = true;
                    }
                }

                if (replaced)
                    renderer.sharedMaterials = materials;
            }
        }

        private sealed class GhostRendererEntry
        {
            public Renderer renderer;
            public Material[] originalMaterials;
            public Material[] ghostMaterials;
            public ShadowCastingMode shadowCastingMode;
            public bool receiveShadows;
        }


        private Animator ResolveAnimatorForState(LifeState s)
        {
            if (s == LifeState.Ghost && ghostVisualRoot)
            {
                var ga = ghostVisualRoot.GetComponentInChildren<Animator>(true);
                if (ga) return ga;
            }

            if (aliveVisualRoot)
            {
                var aa = aliveVisualRoot.GetComponentInChildren<Animator>(true);
                if (aa) return aa;
            }

            return animator;
        }

        private void ApplyAnimatorForStateLocal(LifeState s)
        {
            if (!IsClient) return;
            if (!Ready.Value) return;

            if (_lastLocalState.Equals(s)) return;

            var a = ResolveAnimatorForState(s);
            if (!a) return;

            bool isInitial = ((byte)_lastLocalState == 255);

            a.ResetTrigger(deathTrigger);
            a.ResetTrigger(resurrectTrigger);
            a.ResetTrigger(ghostTrigger);

            switch (s)
            {
                case LifeState.Dead:
                    a.SetTrigger(deathTrigger);
                    PlayDeathAudioLocal(isInitial);
                    break;

                case LifeState.Ghost:
                    a.SetTrigger(ghostTrigger);
                    break;

                case LifeState.Alive:
                    if (!isInitial && (_lastLocalState == LifeState.Dead || _lastLocalState == LifeState.Ghost))
                        a.SetTrigger(resurrectTrigger);
                    break;
            }
        }

        private void SnapshotRigidbodyIfNeeded()
        {
            if (_rbSnapValid) return;
            if (_rb == null) return;

            _rbUseGravity = _rb.useGravity;
            _rbDrag = _rb.linearDamping;
            _rbAngularDrag = _rb.angularDamping;
            _rbSnapValid = true;
        }

        private void ApplyGhostPhysicsServer(LifeState s)
        {
            if (!IsServer) return;
            if (!ghostOverrideRigidbody) return;
            if (_rb == null) return;

            SnapshotRigidbodyIfNeeded();
            if (!_rbSnapValid) return;

            if (s == LifeState.Ghost)
            {
                if (ghostZeroVelocityOnEnter)
                {
                    _rb.linearVelocity = Vector3.zero;
                    _rb.angularVelocity = Vector3.zero;
                }

                _rb.useGravity = false;
                _rb.linearDamping = Mathf.Max(0f, ghostDrag);
                _rb.angularDamping = Mathf.Max(0f, ghostAngularDrag);
            }
            else
            {
                _rb.useGravity = _rbUseGravity;
                _rb.linearDamping = _rbDrag;
                _rb.angularDamping = _rbAngularDrag;
            }
        }

        // -------------------------
        // Graveyard
        // -------------------------
        private Transform FindNearestGraveyard(Vector3 pos)
        {
            if (_graveyards == null || _graveyards.Length == 0)
                return null;

            Transform best = null;
            float bestD2 = float.PositiveInfinity;

            for (int i = 0; i < _graveyards.Length; i++)
            {
                var t = _graveyards[i];
                if (!t) continue;

                float d2 = (t.position - pos).sqrMagnitude;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = t;
                }
            }

            return best;
        }

        private Transform[] GetGraveyards()
        {
            var spawns = FindObjectsByType<GraveyardSpawn>(FindObjectsSortMode.None);
            var arr = new Transform[spawns.Length];
            for (int i = 0; i < spawns.Length; i++) arr[i] = spawns[i].transform;
            return arr;
        }

        private void SetLayerRecursively(GameObject go, int layer)
        {
            if (!go) return;
            go.layer = layer;
            foreach (Transform child in go.transform)
                SetLayerRecursively(child.gameObject, layer);
        }

        // -------------------------
        // Ground snap helpers (server)
        // -------------------------
        private bool TryGetCapsuleRootToFeetYOffset(out float rootToFeetY)
        {
            rootToFeetY = 0f;
            if (!_capsule) return false;

            Vector3 centerW = _capsule.transform.TransformPoint(_capsule.center);

            float scaleY = Mathf.Abs(_capsule.transform.lossyScale.y);
            float scaleXZ = Mathf.Max(Mathf.Abs(_capsule.transform.lossyScale.x), Mathf.Abs(_capsule.transform.lossyScale.z));

            float radius = _capsule.radius * scaleXZ;
            float halfHeight = (_capsule.height * scaleY) * 0.5f;

            float down = Mathf.Max(0f, halfHeight - radius);

            Vector3 feetW = centerW - _capsule.transform.up * down;
            rootToFeetY = transform.position.y - feetW.y;
            return true;
        }

        private Vector3 SnapRootToGround(Vector3 rootPos, float rootToFeetY)
        {
            Vector3 feetGuess = rootPos;
            feetGuess.y -= rootToFeetY;

            Vector3 rayOrigin = feetGuess + Vector3.up * Mathf.Max(0.5f, groundRayUp);
            float rayLen = groundRayUp + groundRayDown;

            if (Physics.Raycast(rayOrigin, Vector3.down, out var hit, rayLen, groundMask, QueryTriggerInteraction.Ignore))
                rootPos.y = hit.point.y + rootToFeetY + groundLift;

            return rootPos;
        }

        private Vector3 SnapSimpleToGround(Vector3 p)
        {
            Vector3 rayOrigin = p + Vector3.up * Mathf.Max(0.5f, groundRayUp);
            float rayLen = groundRayUp + groundRayDown;

            if (Physics.Raycast(rayOrigin, Vector3.down, out var hit, rayLen, groundMask, QueryTriggerInteraction.Ignore))
                p.y = hit.point.y + groundLift;

            return p;
        }

        private static void ZeroVelocitiesIfDynamic(Rigidbody rb)
        {
            if (!rb) return;
            if (rb.isKinematic) return; // critical: avoids spam/warnings
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }

        // -------------------------
        // Restore flow entry points
        // -------------------------
        public void BeginRestoreFromSavedState()
        {
            if (!IsServer) return;
            LogPos("BeginRestore BEFORE");

            if (_rb != null)
            {
                _rb.isKinematic = true;
                ZeroVelocitiesIfDynamic(_rb);
            }
            LogPos("BeginRestore AFTER");
            _suppressDeathFromRestore = true;
            Ready.Value = false;
        }

        private void LogPos(string tag)
        {
            Debug.Log(
                $"[PLC] {tag} | IsServer={IsServer} IsOwner={IsOwner} Ready={Ready.Value} " +
                $"pos={transform.position} rbKin={(_rb ? _rb.isKinematic : false)}",
                this);
        }

        public void FinishRestoreFromSavedState(int currentHp)
        {
            
            if (IsServer && !IsClient)
                Debug.Log("[PLC] Running dedicated-server restore flow");

            if (!IsServer) return;
            LogPos("FinishRestore BEFORE");

            if (_rb != null)
            {
                _rb.isKinematic = false;
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;

                // Optional safety: re-snap to ground before enabling physics
                // if (TryGetCapsuleRootToFeetYOffset(out float rootToFeetY))
                //     transform.position = SnapRootToGround(transform.position, rootToFeetY);
            }

            LogPos("FinishRestore AFTER (before Ready=true)");

            _suppressDeathFromRestore = false;

            if (currentHp <= 0)
            {
                SetStateServer(LifeState.Ghost);
                StartCoroutine(EnsureCorpseFromDbCoroutine());
            }
            else
            {
                SetStateServer(LifeState.Alive);
            }

            if (IsServer && !Ready.Value)
            {
                Debug.Log($"[PLC] FinishRestore -> forcing Ready TRUE (server finalize)");
                StartCoroutine(FinalizeReadyNextFrame());


            }
        }

        private IEnumerator FinalizeReadyNextFrame()
        {
            yield return null; // wait one frame so NetworkObject fully registered
            if (IsServer && !Ready.Value)
            {
                Debug.Log("[PLC] Delayed Ready TRUE after restore");
                SetReadyServer(true);
            }
        }

        private void TeleportServer(Vector3 pos, Quaternion rot)
        {
            if (_rb == null) _rb = GetComponent<Rigidbody>();
            if (_nt == null) _nt = GetComponent<NetworkTransform>();

            if (_rb != null)
            {
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;

                bool wasKinematic = _rb.isKinematic;
                _rb.isKinematic = true;

                transform.SetPositionAndRotation(pos, Quaternion.identity);

                _rb.isKinematic = wasKinematic;

                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }
            else
            {
                transform.SetPositionAndRotation(pos, Quaternion.identity);
            }

            if (_nt != null)
                _nt.Teleport(pos, Quaternion.identity, transform.localScale);
        }

        private float CaptureDeathPoseNormalizedServer()
        {
            var a = ResolveAnimatorForState(LifeState.Dead);
            if (!a) return 1f;

            var st = a.GetCurrentAnimatorStateInfo(0);

            float n = st.normalizedTime;
            n = n - Mathf.Floor(n);
            return Mathf.Clamp01(n);
        }

        private void CaptureCorpseRootTransformFromAliveVisual(out Vector3 corpseRootPos, out Quaternion corpseRootRot)
        {
            if (!aliveVisualRoot)
            {
                corpseRootPos = transform.position;
                corpseRootRot = transform.rotation;
                return;
            }

            Transform model = aliveVisualRoot.transform;

            Quaternion localRot = model.localRotation;
            Vector3 localPos = model.localPosition;

            corpseRootRot = model.rotation * Quaternion.Inverse(localRot);
            corpseRootPos = model.position - (corpseRootRot * localPos);
        }

        // Backward compat RPC (kept)
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void RequestResurrectAtCorpseServerRpc(ulong corpseNetObjectId)
        {
            if (!IsServer) return;
            if (State.Value != LifeState.Ghost) return;

            var nm = NetworkManager.Singleton;
            if (nm == null || nm.SpawnManager == null) return;

            if (!nm.SpawnManager.SpawnedObjects.TryGetValue(corpseNetObjectId, out var corpseNO) || corpseNO == null)
                return;

            var marker = corpseNO.GetComponentInChildren<CorpseMarker>(true);
            if (marker == null) return;

            if (restrictToOwnCorpse && marker.SourcePlayerNetId.Value != NetworkObjectId)
                return;

            float r2 = resurrectClickMaxRange * resurrectClickMaxRange;
            float d2 = (transform.position - corpseNO.transform.position).sqrMagnitude;
            if (d2 > r2) return;

            if (_resurrectRoutine != null) return;

            _corpseInstance = corpseNO;
            _resurrectRoutine = StartCoroutine(ResurrectAfterDelayCoroutine());
        }

        private IEnumerator ResurrectAfterDelayCoroutine()
        {
            float tEnd = Time.time + Mathf.Max(0f, resurrectChannelSeconds);
            while (Time.time < tEnd)
            {
                if (State.Value != LifeState.Ghost) { _resurrectRoutine = null; yield break; }
                if (_corpseInstance == null || !_corpseInstance.IsSpawned) { _resurrectRoutine = null; yield break; }

                float r2 = resurrectClickMaxRange * resurrectClickMaxRange;
                float d2 = (transform.position - _corpseInstance.transform.position).sqrMagnitude;
                if (d2 > r2) { _resurrectRoutine = null; yield break; }

                yield return null;
            }

            ResurrectAtCorpseServer();
            _resurrectRoutine = null;
        }

        private void ResurrectAtCorpseServer()
        {
            if (!IsServer) return;
            if (State.Value != LifeState.Ghost) return;
            if (_corpseInstance == null || !_corpseInstance.IsSpawned) return;

            if (health) health.RefillToMax();

            _corpseInstance.Despawn(true);
            _corpseInstance = null;

            ClearCorpseInDbServer();

            SetStateServer(LifeState.Alive);

            if (animator)
            {
                animator.ResetTrigger(deathTrigger);
                animator.ResetTrigger(ghostTrigger);
                animator.SetTrigger(resurrectTrigger);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void RequestResurrectAtCorpseServerRpc()
        {
            if (!IsServer) return;
            TryResurrectServerRpc();
        }

        public bool HasCorpse => _corpseInstance != null && _corpseInstance.IsSpawned;
        public Vector3 CorpsePosition => HasCorpse ? _corpseInstance.transform.position : transform.position;
        public float GhostMoveSpeedMultiplier => ghostMoveSpeedMultiplier;
    }
}

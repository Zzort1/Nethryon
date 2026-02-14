using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine.SceneManagement;
using Riviana.Client;

public sealed class NetworkBootstrap : MonoBehaviour
{
    private static NetworkBootstrap _instance;
    public static NetworkBootstrap Instance => _instance;

    [SerializeField] private NetworkManager networkManager;

    [Header("Defaults (when args not provided)")]
    [SerializeField] private string defaultHostOrIp = "nethryon-1.evagames.com.au";
    [SerializeField] private ushort defaultPort = 7918;

    [Header("Entry Scenes (single build: server skips to World1)")]
    [SerializeField] private string loginSceneName = "Login";
    [SerializeField] private string worldSceneName = "World1";

    [Header("Client/Host connect timing")]
    [Tooltip("If true, client/host will wait in Login until GameSession has token/account/character, then auto-connect.")]
    [SerializeField] private bool autoConnectWhenGameSessionReady = true;

    [Tooltip("0 = wait forever. Otherwise, fail after N seconds if GameSession never becomes ready.")]
    [SerializeField] private float gameSessionWaitTimeoutSeconds = 0f;

    [Header("Transport Logging (optional)")]
    [SerializeField] private TransportLogMode transportLogMode = TransportLogMode.Off;
    [SerializeField] private float transportSummaryIntervalSeconds = 1f;

    [Header("Manual Spawn")]
    [SerializeField] private bool useManualPlayerSpawnAfterLoad = true;

    [Header("Manual Spawn Ground Snap")]
    [SerializeField] private LayerMask spawnGroundMask = ~0;
    [SerializeField] private float spawnRayUp = 10f;
    [SerializeField] private float spawnRayDown = 40f;
    [SerializeField] private float spawnLift = 0.02f;

#if UNITY_EDITOR
    [Header("Editor Behaviour")]
    [Tooltip("In the Editor, always force host/client to start at Login and require a fresh login (clears GameSession). " +
             "Useful when Domain Reload is disabled and static state persists between Play sessions.")]
    [SerializeField] private bool editorForceFreshLogin = true;
#endif

    private readonly HashSet<ulong> _spawnRequested = new HashSet<ulong>();

    private enum TransportLogMode { Off, Summary, Verbose }
    private enum StartupRole { Server, Host, Client }

    private bool _startedNetwork;
    private InstrumentedUnityTransport _attachedUtp;
    private bool _sceneEventsHooked;

    // Summary counters
    private ulong _tsBytesIn;
    private uint _tsPktsIn;
    private float _tsNextPrint;

    public static readonly Dictionary<ulong, ConnectionPayload> ApprovedClients
        = new Dictionary<ulong, ConnectionPayload>();

    [Serializable]
    public class ConnectionPayload
    {
        public string accountId;
        public string jwt;
        public string characterId;
    }

    void Awake()
    {
        // Singleton guard (prevents double bootstrap if you accidentally left one in Login/World1)
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;

        DontDestroyOnLoad(gameObject);

        if (!networkManager) networkManager = GetComponent<NetworkManager>();
        if (!networkManager) networkManager = NetworkManager.Singleton;

        if (!networkManager)
        {
            Debug.LogError("[NetworkBootstrap] No NetworkManager found on Bootstrap object.");
            return;
        }

        networkManager.OnClientConnectedCallback += HandleClientConnected;
        networkManager.OnClientDisconnectCallback += HandleClientDisconnected;

        Debug.Log("[NetworkBootstrap] Awake. Will decide networking in Start().");
    }

    void OnDestroy()
    {
        if (_instance == this) _instance = null;

        if (!networkManager) return;

        networkManager.OnClientConnectedCallback -= HandleClientConnected;
        networkManager.OnClientDisconnectCallback -= HandleClientDisconnected;

        if (_sceneEventsHooked && networkManager.SceneManager != null)
        {
            networkManager.SceneManager.OnLoadEventCompleted -= HandleLoadEventCompleted;
            _sceneEventsHooked = false;
        }

        networkManager.ConnectionApprovalCallback -= ApprovalCheck;

        if (_attachedUtp != null)
        {
            _attachedUtp.OnTransportEvent -= HandleTransportEventLogged;
            _attachedUtp = null;
        }
    }

    public void RestartLoginFlow()
    {
        StopAllCoroutines();
        StartCoroutine(RestartLoginFlowCoroutine());
    }

    private IEnumerator RestartLoginFlowCoroutine()
    {
        ApprovedClients.Clear();
        _spawnRequested.Clear();

        if (networkManager != null)
        {
            if (_sceneEventsHooked && networkManager.SceneManager != null)
            {
                networkManager.SceneManager.OnLoadEventCompleted -= HandleLoadEventCompleted;
                _sceneEventsHooked = false;
            }

            if (networkManager.IsClient || networkManager.IsServer || networkManager.IsListening)
            {
                networkManager.Shutdown();
                while (networkManager.ShutdownInProgress)
                    yield return null;

                while (networkManager.IsClient || networkManager.IsServer || networkManager.IsListening)
                    yield return null;
            }
        }

        _startedNetwork = false;
        StartCoroutine(RestartLoginFlowRoutine());
    }

    private IEnumerator RestartLoginFlowRoutine()
    {
        if (networkManager != null)
        {
            if (networkManager.ShutdownInProgress)
                yield return new WaitWhile(() => networkManager != null && networkManager.ShutdownInProgress);

            if (networkManager.IsListening)
            {
                networkManager.Shutdown();
                yield return null;
                yield return new WaitWhile(() => networkManager != null
                                                && (networkManager.ShutdownInProgress || networkManager.IsListening));
            }
        }

        yield return Start();
    }

    private IEnumerator Start()
    {
        // Let NGO settle (but DO NOT block on NetworkSceneManager here)
        yield return null;

        var nm = networkManager;
        var utp = nm ? nm.GetComponent<InstrumentedUnityTransport>() : null;
        if (!nm || !utp)
        {
            Debug.LogError("[NetworkBootstrap] Missing NetworkManager or InstrumentedUnityTransport.");
            yield break;
        }

        AttachTransportLogging(utp);

        string[] args = Environment.GetCommandLineArgs();
        Debug.Log("[NetworkBootstrap] Raw args: " + string.Join(" ", args));

        bool argClient = args.Any(a => a.Equals("-client", StringComparison.OrdinalIgnoreCase));
        bool argHost = args.Any(a => a.Equals("-host", StringComparison.OrdinalIgnoreCase));
        bool argServer = args.Any(a => a.Equals("-server", StringComparison.OrdinalIgnoreCase));

#if UNITY_EDITOR
        // Track explicit CLI flags so editor tags/defaults can't accidentally turn you into a dedicated server.
        bool explicitClientArg = argClient;
        bool explicitHostArg = argHost;
        bool explicitServerArg = argServer;
#endif

#if UNITY_SERVER
        argServer = true;
#endif

#if UNITY_EDITOR
        // Optional: detect Multiplayer Play Mode tag in Editor
        // IMPORTANT: Prefer HOST over SERVER if both appear (many MPPM tags include "server" for hosts).
        if (!argClient && !argHost && !argServer)
        {
            var tag = TryGetMppmTag();
            if (!string.IsNullOrWhiteSpace(tag))
            {
                Debug.Log($"[NetworkBootstrap] MPPM tag='{tag}'");

                if (tag.IndexOf("host", StringComparison.OrdinalIgnoreCase) >= 0)
                    argHost = true;
                else if (tag.IndexOf("client", StringComparison.OrdinalIgnoreCase) >= 0)
                    argClient = true;
                else if (tag.IndexOf("server", StringComparison.OrdinalIgnoreCase) >= 0)
                    argServer = true;
            }
        }

        // Safety: In Editor (not batchmode), never treat this instance as Dedicated Server unless explicitly requested.
        // This prevents "host (server)" style tags from forcing the dedicated server branch (which loads World1).
        if (!Application.isBatchMode && argServer && !explicitServerArg && !argHost && !argClient)
        {
            Debug.LogWarning("[NetworkBootstrap] Editor: detected 'server' via tag/default but no explicit -server and not batchmode. Forcing HOST.");
            argServer = false;
            argHost = true;
        }
#endif

        // Default role if none specified
        if (!argClient && !argHost && !argServer)
        {
#if UNITY_SERVER
            argServer = true;
#elif UNITY_EDITOR
            argHost = true;
#else
        argClient = true;
#endif
        }

        // Role selection: HOST > CLIENT > SERVER (HOST wins over SERVER if both true)
        var role = argHost ? StartupRole.Host
                 : argClient ? StartupRole.Client
                 : StartupRole.Server;

        Debug.Log($"[NetworkBootstrap] StartupRole={role} (argHost={argHost}, argClient={argClient}, argServer={argServer}, batchMode={Application.isBatchMode})");

        string ipArgStr = GetArgValue(args, "-ip");
        string portArgStr = GetArgValue(args, "-port");

        ushort portVal = defaultPort;
        if (ushort.TryParse(portArgStr, out var parsedPort))
            portVal = parsedPort;

        string serverListenAddr = "0.0.0.0";
        string clientConnectHost = string.IsNullOrWhiteSpace(ipArgStr) ? defaultHostOrIp : ipArgStr;

        Debug.Log($"[NetworkBootstrap] NM active={nm.isActiveAndEnabled} enableSceneMgmt={nm.NetworkConfig != null && nm.NetworkConfig.EnableSceneManagement}");

        // ---------------- SERVER ----------------
        if (role == StartupRole.Server)
        {
            EnsureTransport(portVal, serverListenAddr);
            utp.SetConnectionData("127.0.0.1", portVal, serverListenAddr);

            nm.NetworkConfig.ConnectionApproval = true;
            nm.ConnectionApprovalCallback -= ApprovalCheck;
            nm.ConnectionApprovalCallback += ApprovalCheck;

            Physics.simulationMode = SimulationMode.FixedUpdate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 30;

            Debug.Log($"[Server] Physics simulationMode={Physics.simulationMode}");
            Debug.Log($"[NetworkBootstrap] Dedicated server -> StartServer() on {portVal}");
            _startedNetwork = nm.StartServer();

            if (_startedNetwork)
            {
                yield return EnsureSceneEventsHooked(nm);

                if (nm.SceneManager == null)
                {
                    Debug.LogError("[NetworkBootstrap] SceneManager is null; cannot continue.");
                    yield break;
                }

                Debug.Log("[NetworkBootstrap] Server started; loading World1 via NetworkSceneManager...");
                nm.SceneManager.LoadScene(worldSceneName, LoadSceneMode.Single);

                yield return new WaitForSeconds(1f);

                var scene = SceneManager.GetActiveScene();
                var ps = scene.GetPhysicsScene();
                Debug.Log($"[Server] Scene '{scene.name}' PhysicsScene valid={ps.IsValid()} IsServer={nm.IsServer}");
            }

            Debug.Log($"[NetworkBootstrap] StartServer() -> {_startedNetwork}");
            yield break;
        }

        // ---------------- CLIENT/HOST ----------------
        // IMPORTANT: In Editor, statics can persist across Play sessions (Domain Reload disabled).
        // If GameSession is already "ready", you'll skip login and jump ahead.
        if (ShouldForceFreshLogin(role))
        {
            ForceFreshLoginState();
        }

        // Always go to Login for client/host startup (offline auth/char select happens here)
        // Only force Login if we somehow drifted into a non-login-flow scene.
        if (!IsInLoginFlowScene())
            yield return EnsureActiveScene(loginSceneName);

        if (!autoConnectWhenGameSessionReady)
        {
            Debug.Log("[NetworkBootstrap] autoConnectWhenGameSessionReady=false. Waiting for external call (not implemented).");
            yield break;
        }

        // Wait for GameSession to be populated by Login/CharacterSelect
        yield return WaitForGameSessionReady();

        // Still not ready (timeout or never set)
        var payloadBytes = BuildConnectionPayloadBytes();
        if (payloadBytes.Length == 0)
        {
            Debug.LogError("[NetworkBootstrap] GameSession still not ready; will not start networking.");
            yield break;
        }

        if (role == StartupRole.Host)
        {
            // Re-assert we are still on Login right before starting host (protects against other scripts loading World offline)
            if (!IsInLoginFlowScene())
                yield return EnsureActiveScene(loginSceneName);

            EnsureTransport(portVal, serverListenAddr, clientConnectHost);

            // Host should connect to itself unless an explicit -ip was given.
            string hostConnectTarget = string.IsNullOrWhiteSpace(ipArgStr) ? "127.0.0.1" : clientConnectHost;

            utp.SetConnectionData(hostConnectTarget, portVal, "0.0.0.0");

            nm.NetworkConfig.ConnectionApproval = true;
            nm.ConnectionApprovalCallback -= ApprovalCheck;
            nm.ConnectionApprovalCallback += ApprovalCheck;

            nm.NetworkConfig.ConnectionData = payloadBytes;

            Debug.Log($"[NetworkBootstrap] HOST -> StartHost() on {portVal} (connectHost={hostConnectTarget})");
            _startedNetwork = nm.StartHost();


            if (_startedNetwork)
            {
                yield return EnsureSceneEventsHooked(nm);

                if (nm.SceneManager == null)
                    yield break;

                // We have completed login + character selection already.
                // Now the host (server authority) transitions everyone to the world.
                Debug.Log("[NetworkBootstrap] Host started; loading World1 via NetworkSceneManager...");
                nm.SceneManager.LoadScene(worldSceneName, LoadSceneMode.Single);
            }
            // if (_startedNetwork)
            // {
            //     yield return EnsureSceneEventsHooked(nm);

            //     if (nm.SceneManager == null)
            //         yield break;

            //     // Do NOT force a scene here.
            //     // We are already in the login/character-select flow offline.
            //     // Let the login flow decide when to transition (typically to World1) using NetworkSceneManager.
            //     Debug.Log("[NetworkBootstrap] Host started; leaving current scene as-is (no forced network scene load).");
            // }

            Debug.Log($"[NetworkBootstrap] StartHost() -> {_startedNetwork}");
            yield break;
        }
        else // Client
        {
            // Re-assert we are still on Login right before starting client
            if (!IsInLoginFlowScene())
                yield return EnsureActiveScene(loginSceneName);

            EnsureTransport(portVal, serverListenAddr, clientConnectHost);
            utp.SetConnectionData(clientConnectHost, portVal);

            nm.NetworkConfig.ConnectionApproval = true;
            nm.NetworkConfig.ConnectionData = payloadBytes;

            Debug.Log($"[NetworkBootstrap] CLIENT -> StartClient() to {clientConnectHost}:{portVal}");
            _startedNetwork = nm.StartClient();
            Debug.Log($"[NetworkBootstrap] StartClient() -> {_startedNetwork}");
            yield break;
        }
    }

    // ---------------- Editor login forcing ----------------

    private bool ShouldForceFreshLogin(StartupRole role)
    {
#if UNITY_EDITOR
        if (!editorForceFreshLogin) return false;
        // Only applies to host/client startup paths.
        return role == StartupRole.Host || role == StartupRole.Client;
#else
        return false;
#endif
    }

    private void ForceFreshLoginState()
    {
        // Clear anything that could cause "already logged in" behaviour.
        Debug.Log("[NetworkBootstrap] Forcing fresh login state (clearing GameSession + bootstrap caches).");

        // Clear caches that can also persist when Domain Reload is disabled:
        ApprovedClients.Clear();
        _spawnRequested.Clear();

        // Hard reset GameSession so WaitForGameSessionReady() actually waits in Login.
        // (Assumes these are settable properties/fields; adjust if your GameSession has a Clear() method.)
        GameSession.AccessToken = null;
        GameSession.AccountId = null;
        GameSession.SelectedCharacterId = null;
    }

    // ---------------- Scene events hook (AFTER net start) ----------------

    private IEnumerator EnsureSceneEventsHooked(NetworkManager nm)
    {
        if (_sceneEventsHooked)
            yield break;

        const float timeout = 5f;
        float start = Time.realtimeSinceStartup;

        while (nm != null && nm.SceneManager == null && (Time.realtimeSinceStartup - start) < timeout)
            yield return null;

        if (nm == null)
            yield break;

        if (nm.SceneManager == null)
        {
            Debug.LogError("[NetworkBootstrap] NetworkSceneManager is still null AFTER starting networking. " +
                           "Networked scene loads/spawn-after-load will not work. Check NetworkManager config / NGO version.");
            yield break;
        }

        nm.SceneManager.OnLoadEventCompleted += HandleLoadEventCompleted;
        _sceneEventsHooked = true;
        Debug.Log("[NetworkBootstrap] Hooked NetworkSceneManager.OnLoadEventCompleted.");
    }

    // ---------------- Connect callbacks ----------------

    private void HandleClientConnected(ulong clientId)
    {
        var nm = NetworkManager.Singleton;
        if (!nm) return;

        Debug.Log($"[NetworkBootstrap] OnClientConnected (IAmServer={nm.IsServer} IAmClient={nm.IsClient}) clientId={clientId}");

        if (!nm.IsServer) return;
        if (!useManualPlayerSpawnAfterLoad) return;

        if (!_spawnRequested.Add(clientId))
            return;

        if (SceneManager.GetActiveScene().name == worldSceneName)
        {
            StartCoroutine(SpawnPlayerAfterPreloadCoroutine(clientId));
        }
        else
        {
            Debug.Log($"[Spawn] Deferring spawn for clientId={clientId} until scene '{worldSceneName}' loads.");
        }
    }

    private void HandleClientDisconnected(ulong clientId)
    {
        var nm = NetworkManager.Singleton;
        string reason = nm != null ? nm.DisconnectReason : "<null>";
        Debug.LogWarning($"[NetworkBootstrap] OnClientDisconnected (IAmServer={nm != null && nm.IsServer} IAmClient={nm != null && nm.IsClient}) clientId={clientId} reason='{reason}'");

        ApprovedClients.Remove(clientId);
        _spawnRequested.Remove(clientId);

        if (nm != null && nm.IsServer)
            Riviana.Client.Party.PartyService.HandleClientDisconnected(clientId);
    }

    private void HandleLoadEventCompleted(string sceneName, LoadSceneMode mode, List<ulong> clientsCompleted, List<ulong> clientsTimedOut)
    {
        var nm = NetworkManager.Singleton;
        if (!nm || !nm.IsServer) return;

        if (!string.Equals(sceneName, worldSceneName, StringComparison.Ordinal))
            return;

        foreach (var clientId in clientsCompleted)
        {
            if (_spawnRequested.Remove(clientId))
            {
                Debug.Log($"[Spawn] Scene '{sceneName}' loaded for clientId={clientId}. Spawning player...");
                StartCoroutine(SpawnPlayerAfterPreloadCoroutine(clientId));
            }
        }
    }

    // ---------------- Waiting ----------------

    private IEnumerator WaitForGameSessionReady()
    {
        if (IsGameSessionReady())
            yield break;

        Debug.Log("[NetworkBootstrap] Waiting for GameSession (login + character select)...");
        float start = Time.realtimeSinceStartup;

        while (!IsGameSessionReady())
        {
            if (gameSessionWaitTimeoutSeconds > 0f &&
                (Time.realtimeSinceStartup - start) >= gameSessionWaitTimeoutSeconds)
            {
                Debug.LogError($"[NetworkBootstrap] Timed out waiting for GameSession after {gameSessionWaitTimeoutSeconds:0.##}s.");
                yield break;
            }

            yield return null;
        }

        Debug.Log("[NetworkBootstrap] GameSession ready.");
    }

    private static bool IsGameSessionReady()
    {
        return !string.IsNullOrWhiteSpace(GameSession.AccessToken)
            && !string.IsNullOrWhiteSpace(GameSession.AccountId)
            && !string.IsNullOrWhiteSpace(GameSession.SelectedCharacterId);
    }

    // ---------------- Scene helpers (offline only) ----------------

    private static IEnumerator EnsureActiveScene(string sceneName)
    {
        if (string.IsNullOrWhiteSpace(sceneName))
            yield break;

        var current = SceneManager.GetActiveScene();
        if (current.IsValid() && string.Equals(current.name, sceneName, StringComparison.Ordinal))
            yield break;

        if (!Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogError($"[NetworkBootstrap] Scene '{sceneName}' is not in Build Settings / cannot be loaded.");
            yield break;
        }

        Debug.Log($"[NetworkBootstrap] Loading scene '{sceneName}' (was '{current.name}')...");
        yield return SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Single);
        Debug.Log($"[NetworkBootstrap] Active scene is now '{SceneManager.GetActiveScene().name}'.");
    }

#if UNITY_EDITOR
    private static string TryGetMppmTag()
    {
        try
        {
            var t = Type.GetType("Unity.Multiplayer.Playmode.CurrentPlayer, Unity.Multiplayer.Playmode");
            if (t == null) return null;

            var p =
                t.GetProperty("ReadOnlyTag") ??
                t.GetProperty("ReadOnlyTags") ??
                t.GetProperty("Tag") ??
                t.GetProperty("Tags");

            var v = p?.GetValue(null);
            if (v is string s) return s;

            if (v is System.Collections.IEnumerable e)
            {
                var sb = new StringBuilder();
                foreach (var item in e)
                {
                    if (item == null) continue;
                    if (sb.Length > 0) sb.Append(',');
                    sb.Append(item.ToString());
                }
                return sb.Length > 0 ? sb.ToString() : null;
            }
        }
        catch { }
        return null;
    }
#endif

    // ---------------- Transport logging ----------------

    private void AttachTransportLogging(InstrumentedUnityTransport utp)
    {
#if !UNITY_EDITOR
        if (!Debug.isDebugBuild && transportLogMode != TransportLogMode.Verbose)
            transportLogMode = TransportLogMode.Off;
#endif
        if (transportLogMode == TransportLogMode.Off)
            return;

        _tsBytesIn = 0;
        _tsPktsIn = 0;
        _tsNextPrint = Time.realtimeSinceStartup + Mathf.Max(0.25f, transportSummaryIntervalSeconds);

        _attachedUtp = utp;
        _attachedUtp.OnTransportEvent += HandleTransportEventLogged;

        Debug.Log($"[Transport] Logging enabled: {transportLogMode} (interval={transportSummaryIntervalSeconds:0.##}s)");
    }

    private void HandleTransportEventLogged(NetworkEvent evtType, ulong clientId, ArraySegment<byte> payload, float receiveTime)
    {
        if (evtType == NetworkEvent.Connect || evtType == NetworkEvent.Disconnect)
        {
            Debug.Log($"[Transport] evt={evtType} cid={clientId}");
            return;
        }

        if (evtType != NetworkEvent.Data)
            return;

        if (transportLogMode == TransportLogMode.Verbose)
        {
            Debug.Log($"[Transport] evt=Data cid={clientId} bytes={payload.Count} t={receiveTime}");
            return;
        }

        _tsBytesIn += (ulong)payload.Count;
        _tsPktsIn++;

        float now = Time.realtimeSinceStartup;
        if (now >= _tsNextPrint)
        {
            Debug.Log($"[Transport] in: {_tsPktsIn} pkts / {_tsBytesIn} bytes (last {transportSummaryIntervalSeconds:0.##}s)");
            _tsBytesIn = 0;
            _tsPktsIn = 0;
            _tsNextPrint = now + Mathf.Max(0.25f, transportSummaryIntervalSeconds);
        }
    }

    // ---------------- Approval ----------------

    private void ApprovalCheck(NetworkManager.ConnectionApprovalRequest req, NetworkManager.ConnectionApprovalResponse resp)
    {
        resp.Approved = false;
        resp.CreatePlayerObject = false; // manual spawn
        resp.Position = Vector3.zero;
        resp.Rotation = Quaternion.identity;

        var payloadBytes = req.Payload;
        int len = payloadBytes != null ? payloadBytes.Length : 0;

        Debug.Log($"[Approval] Called for clientId={req.ClientNetworkId}, payloadLen={len}");

        if (len == 0)
        {
            Debug.LogWarning("[Approval] No payload; rejecting connection.");
            return;
        }

        string json;
        try { json = Encoding.UTF8.GetString(payloadBytes, 0, len); }
        catch (Exception e)
        {
            Debug.LogError("[Approval] UTF8 decode failed: " + e);
            return;
        }

        ConnectionPayload payload = null;
        try { payload = JsonUtility.FromJson<ConnectionPayload>(json); }
        catch (Exception e) { Debug.LogError($"[Approval] Failed to parse payload JSON: {e}"); }

        if (payload == null) { Debug.LogWarning("[Approval] Payload deserialized to null; rejecting."); return; }

        bool jwtEmpty = string.IsNullOrWhiteSpace(payload.jwt);
        bool accEmpty = string.IsNullOrWhiteSpace(payload.accountId);
        bool charEmpty = string.IsNullOrWhiteSpace(payload.characterId);

        if (jwtEmpty || accEmpty || charEmpty)
        {
            Debug.LogWarning($"[Approval] Missing fields (jwtEmpty={jwtEmpty}, accEmpty={accEmpty}, charEmpty={charEmpty}). Rejecting.");
            return;
        }

        ApprovedClients[req.ClientNetworkId] = payload;
        resp.Approved = true;
    }

    // ---------------- Spawning (server/host) ----------------
    // (unchanged below)

    private IEnumerator SpawnPlayerAfterPreloadCoroutine(ulong clientId)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null) { Debug.LogError("[NetworkBootstrap] Spawn: NetworkManager missing."); yield break; }

        if (!ApprovedClients.TryGetValue(clientId, out var payload) || payload == null)
        {
            Debug.LogError($"[NetworkBootstrap] Spawn: No ApprovedClients payload for clientId={clientId}");
            yield break;
        }

        if (ServerApi.I == null)
        {
            Debug.LogError("[NetworkBootstrap] Spawn: ServerApi.I is null (cannot preload).");
            yield break;
        }

        ServerApi.CharacterDto dto = null;
        string err = null;

        Debug.Log($"[Spawn] Starting preload for clientId={clientId}");

        yield return ServerApi.I.Server.GetCharacter(
            payload.characterId,
            ok: d => { dto = d; Debug.Log($"[Spawn] DTO received for {payload.characterId}: pos=({d.posX},{d.posY},{d.posZ})"); },
            fail: e => { err = e; Debug.LogError($"[Spawn] DTO load failed: {e}"); }
        );

        if (dto == null)
        {
            Debug.LogError($"[NetworkBootstrap] Spawn: GetCharacter failed for charId={payload.characterId}. err={err}");
            yield break;
        }

        Vector3 pos = new Vector3(dto.posX, dto.posY, dto.posZ);
        float yaw = dto.yawDegrees;
        Quaternion rot = Quaternion.Euler(0f, yaw, 0f);

        var playerPrefab = nm.NetworkConfig.PlayerPrefab;
        if (playerPrefab == null)
        {
            Debug.LogError("[NetworkBootstrap] Spawn: NetworkConfig.PlayerPrefab is null.");
            yield break;
        }

        GameObject go = Instantiate(playerPrefab);
        go.name = $"Player_{clientId}_{dto.name}";

        float rootToFeetY;
        bool hasFeet = TryComputeRootToFeetYOffset(go.transform, out rootToFeetY);
        pos = SnapRootToGround(pos, hasFeet ? rootToFeetY : 0f);

        go.transform.SetPositionAndRotation(pos, rot);

        var no = go.GetComponent<NetworkObject>();
        if (no == null)
        {
            Debug.LogError("[NetworkBootstrap] Spawn: PlayerPrefab missing NetworkObject.");
            Destroy(go);
            yield break;
        }

        // --------------------------------------------------------------------
        // CRITICAL: Netcode registers NetworkBehaviours ONLY if active+enabled
        // at spawn time. Make sure we never spawn while disabled/inactive.
        // --------------------------------------------------------------------

        if (!go.activeSelf)
            go.SetActive(true); // must be active before SpawnAsPlayerObject

        // 1) Fix the exact warning you showed: disabled NetworkBehaviours
        var nbs = go.GetComponentsInChildren<NetworkBehaviour>(true);
        for (int i = 0; i < nbs.Length; i++)
        {
            var nb = nbs[i];
            if (nb == null) continue;

            // If the component is disabled, it will be excluded. Enable it now.
            if (!nb.enabled)
            {
                Debug.LogWarning($"[NetworkBootstrap] Enabling disabled NetworkBehaviour before spawn: [{go.name}][{nb.GetType().Name}]");
                nb.enabled = true;
            }

            // If its GameObject is inactive, Netcode will still exclude it.
            // Do NOT auto-activate here (can have side effects); warn loudly so you fix the prefab/setup.
            if (!nb.gameObject.activeInHierarchy)
            {
                Debug.LogError(
                    $"[NetworkBootstrap] NetworkBehaviour is on an INACTIVE object at spawn-time: " +
                    $"[{go.name}][{nb.GetType().Name}] GO='{nb.gameObject.name}'. " +
                    $"Do not spawn players under inactive hierarchies; keep this GO active and disable non-owner components instead."
                );
            }
        }

        // Now spawn
        no.SpawnAsPlayerObject(clientId, destroyWithScene: true);

        var pp = go.GetComponent<PlayerPersistence>();
        if (pp != null) pp.ServerBootstrapFromPreloadedDto(payload.characterId, dto);
        else Debug.LogWarning("[NetworkBootstrap] Spawn: spawned player missing PlayerPersistence.");

        Debug.Log($"[NetworkBootstrap] Spawned player for clientId={clientId} charId={payload.characterId} pos={pos} yaw={yaw}");
    }

    private Vector3 SnapRootToGround(Vector3 rootPos, float rootToFeetY)
    {
        Vector3 feetGuess = rootPos;
        feetGuess.y -= rootToFeetY;

        Vector3 origin = feetGuess + Vector3.up * Mathf.Max(0.5f, spawnRayUp);
        float len = spawnRayUp + spawnRayDown;

        if (Physics.Raycast(origin, Vector3.down, out var hit, len, spawnGroundMask, QueryTriggerInteraction.Ignore))
            rootPos.y = hit.point.y + rootToFeetY + spawnLift;

        return rootPos;
    }

    private static bool TryComputeRootToFeetYOffset(Transform playerRoot, out float rootToFeetY)
    {
        rootToFeetY = 0f;

        var cap = playerRoot.GetComponentInChildren<CapsuleCollider>(true);
        if (cap == null) return false;

        Vector3 centerW = cap.transform.TransformPoint(cap.center);

        float scaleY = Mathf.Abs(cap.transform.lossyScale.y);
        float scaleXZ = Mathf.Max(Mathf.Abs(cap.transform.lossyScale.x), Mathf.Abs(cap.transform.lossyScale.z));

        float radius = cap.radius * scaleXZ;
        float halfHeight = (cap.height * scaleY) * 0.5f;

        float down = Mathf.Max(0f, halfHeight - radius);
        Vector3 feetW = centerW - cap.transform.up * down;

        rootToFeetY = playerRoot.position.y - feetW.y;
        return true;
    }

    private static byte[] BuildConnectionPayloadBytes()
    {
        if (string.IsNullOrWhiteSpace(GameSession.AccessToken) ||
            string.IsNullOrWhiteSpace(GameSession.AccountId) ||
            string.IsNullOrWhiteSpace(GameSession.SelectedCharacterId))
        {
            return Array.Empty<byte>();
        }

        var payload = new ConnectionPayload
        {
            accountId = GameSession.AccountId,
            jwt = GameSession.AccessToken,
            characterId = GameSession.SelectedCharacterId
        };

        string json = JsonUtility.ToJson(payload);
        return Encoding.UTF8.GetBytes(json);
    }

    private static string GetArgValue(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }

    void EnsureTransport(ushort port, string listenAddr = "0.0.0.0", string connectAddr = "127.0.0.1")
    {
        var nm = NetworkManager.Singleton;
        if (!nm)
        {
            Debug.LogError("[EnsureTransport] NetworkManager.Singleton is null.");
            return;
        }

        if (nm.NetworkConfig.NetworkTransport != null)
        {
            Debug.Log($"[EnsureTransport] Transport already set: {nm.NetworkConfig.NetworkTransport.GetType().Name}");
            return;
        }

        var utp = nm.GetComponent<InstrumentedUnityTransport>();
        if (!utp) utp = nm.gameObject.AddComponent<InstrumentedUnityTransport>();

        utp.SetConnectionData(connectAddr, port, listenAddr);

        nm.NetworkConfig.NetworkTransport = utp;
        Debug.Log($"[EnsureTransport] Injected InstrumentedUnityTransport on {listenAddr}:{port}");
    }

    private bool IsInLoginFlowScene()
    {
        var s = SceneManager.GetActiveScene().name;
        return string.Equals(s, loginSceneName, StringComparison.Ordinal)
            || s.IndexOf("CharacterSelect", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}

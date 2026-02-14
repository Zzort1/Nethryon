#if !UNITY_SERVER
using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;

[DefaultExecutionOrder(20000)] // run after your bootstrap
public class NetAutoReconnect : MonoBehaviour
{
    [Header("Enable/Disable")]
    [SerializeField] private bool autoReconnect = true;

    [Tooltip("Allow reconnect logic when running as Host (server+client).")]
    [SerializeField] private bool runOnHost = false;

    [Header("Backoff (seconds)")]
    [SerializeField] private float[] attempts = { 1, 2, 3, 5, 8, 13, 21 };

    [Tooltip("How long to wait for StartClient() to succeed before retrying.")]
    [SerializeField] private float connectWaitSeconds = 8f;

    // Telemetry (unchanged)
    public struct ReconnectInfo { public bool Active; public int AttemptIndex; public float NextAttemptInSeconds; public string Phase; public string Address; public ushort Port; public string LastEvent; }
    private static ReconnectInfo _telemetry;
    public static ReconnectInfo GetTelemetry() => _telemetry;

    private Coroutine _loop;
    private bool _wantReconnect;
    private float _nextAttemptEta = -1f;
    private string _addr;
    private ushort _port;

    private NetworkManager _nm;
    private UnityTransport _utp;

    // NEW: what this process intends to be at runtime
    private bool _intendedClient;    // true for -client; true for -host if runOnHost
    private bool _intendedServer;    // true for -server (or UNITY_SERVER build)
    private bool _intendedHost;      // true for -host

    private void Awake()
    {
        DontDestroyOnLoad(gameObject);
        _telemetry = default;
        ParseIntentFromArgs();
    }

    private void ParseIntentFromArgs()
    {
        var args = Environment.GetCommandLineArgs();
        bool argClient = args.Any(a => a.Equals("-client", StringComparison.OrdinalIgnoreCase));
        bool argHost   = args.Any(a => a.Equals("-host",   StringComparison.OrdinalIgnoreCase));
        bool argServer = args.Any(a => a.Equals("-server", StringComparison.OrdinalIgnoreCase));
#if UNITY_SERVER
        argServer = true;
#endif
        _intendedServer = argServer;
        _intendedHost   = argHost;
        _intendedClient = argClient || (argHost && runOnHost);

        if (_intendedServer)
            Debug.Log("[NetAutoReconnect] Disabled (server mode via -server/UNITY_SERVER).");
        else if (_intendedHost && !runOnHost)
            Debug.Log("[NetAutoReconnect] Disabled on host (runOnHost=false).");
        else if (_intendedClient)
            Debug.Log("[NetAutoReconnect] Enabled (client/host mode).");
        else
            Debug.Log("[NetAutoReconnect] No explicit flags; will only arm if this process becomes a pure client.");
    }

    private void OnEnable()
    {
        StartCoroutine(Bootstrap());
    }

    private IEnumerator Bootstrap()
    {
        while ((_nm = NetworkManager.Singleton) == null)
            yield return null;

        _utp = _nm.GetComponent<UnityTransport>();
        CacheAddress();

        _nm.OnClientDisconnectCallback += OnNgoClientDisconnect;
        _nm.OnClientConnectedCallback  += OnNgoClientConnected;
        if (_utp != null) _utp.OnTransportEvent += OnTransportEvent;

        // Hard runtime gate: never run on dedicated server; don't run on host unless opted-in
        bool isDedicatedServer = _nm.IsServer && !_nm.IsClient;
        if (isDedicatedServer || (_nm.IsHost && !runOnHost) || _intendedServer)
        {
            enabled = false; // fully disable component so Update() never runs
            yield break;
        }
    }

    private void OnDisable()
    {
        if (_nm != null)
        {
            _nm.OnClientDisconnectCallback -= OnNgoClientDisconnect;
            _nm.OnClientConnectedCallback  -= OnNgoClientConnected;
        }
        if (_utp != null) _utp.OnTransportEvent -= OnTransportEvent;
        StopLoop();
        _telemetry = default;
    }

    private void Update()
    {
        if (!IsReconnectEligible())
        {
            if (_loop != null)
                StopLoop();
            return;
        }

        // keep telemetry countdown fresh for HUD
        if (_telemetry.Active && _telemetry.Phase == "Waiting" && _nextAttemptEta > 0f)
            _telemetry.NextAttemptInSeconds = Mathf.Max(0f, _nextAttemptEta - Time.realtimeSinceStartup);

        if (!_nm.IsConnectedClient && _loop == null)
        {
            CacheAddress();
            StartLoop();
        }
    }

    private void OnNgoClientConnected(ulong cid)
    {
        if (_nm == null || cid != _nm.LocalClientId) return;
        StopLoop();
        _telemetry.LastEvent = "Connected";
    }

    private void OnNgoClientDisconnect(ulong _)
    {
        if (!IsReconnectEligible()) return;
        CacheAddress();
        StartLoop();
        _telemetry.LastEvent = "NGO Disconnect";
    }

    private void OnTransportEvent(NetworkEvent evt, ulong _, ArraySegment<byte> __, float ___)
    {
        if (!IsReconnectEligible()) return;
        if (evt == NetworkEvent.Disconnect)
        {
            CacheAddress();
            StartLoop();
            _telemetry.LastEvent = "Transport Disconnect";
        }
    }

    private void CacheAddress()
    {
        if (_utp == null) return;
        _addr = _utp.ConnectionData.Address;
        _port = _utp.ConnectionData.Port;
        _telemetry.Address = _addr;
        _telemetry.Port    = _port;
    }

    private void StartLoop()
    {
        if (!IsReconnectEligible()) return;
        if (_loop != null) return;
        _wantReconnect = true;
        _telemetry.Active = true;
        _loop = StartCoroutine(ReconnectLoop());
    }

    private void StopLoop()
    {
        _wantReconnect = false;
        if (_loop != null) { StopCoroutine(_loop); _loop = null; }
        _telemetry.Active = false;
        _telemetry.Phase  = "Idle";
        _telemetry.NextAttemptInSeconds = 0f;
    }

    private IEnumerator ReconnectLoop()
    {
        if (_nm == null || _utp == null) yield break;

        // Absolute safety: never convert a server into a client
        if (_nm.IsServer && !_nm.IsClient) yield break;

        int i = 0;
        while (_wantReconnect && !_nm.IsConnectedClient)
        {
            float delay = attempts[Mathf.Min(i, attempts.Length - 1)];
            _telemetry.Phase = "Waiting";
            _telemetry.AttemptIndex = i;
            _nextAttemptEta = Time.realtimeSinceStartup + delay;
            _telemetry.NextAttemptInSeconds = delay;
            yield return new WaitForSecondsRealtime(delay);
            if (!_wantReconnect) break;

            // If we somehow became a server in the meantime, abort.
            if (_nm.IsServer && !_nm.IsClient) break;

            if (_nm.ShutdownInProgress)
                yield return new WaitWhile(() => _nm.ShutdownInProgress);

            if (_nm.IsClient || _nm.IsListening)
                _nm.Shutdown();

            yield return null; // settle one frame

            _telemetry.Phase = "Connecting";
            _telemetry.AttemptIndex = i;

            _utp.SetConnectionData(_addr, _port);
            Debug.Log($"[Reconnect] StartClient({_addr}:{_port}) (attempt {i+1})");
            _nm.StartClient();

            float t = 0f;
            while (_wantReconnect && !_nm.IsConnectedClient && t < connectWaitSeconds)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }

            if (_nm.IsConnectedClient)
            {
                Debug.Log("[Reconnect] reconnected!");
                StopLoop();
                yield break;
            }

            i++;
        }

        _loop = null;
    }

    private bool IsReconnectEligible()
    {
        if (!autoReconnect || _nm == null) return false;
        if (_intendedServer) return false;
        if (_nm.IsServer && !_nm.IsClient) return false;
        if (_nm.IsHost && !runOnHost) return false;
        return _intendedClient || (_nm.IsClient && !_nm.IsServer);
    }
}
#endif

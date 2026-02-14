using System;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine.InputSystem; 

/// Run late so NetworkManager + transport exist before we look for them.
[DefaultExecutionOrder(10000)]
public class NetworkHealthPanel : MonoBehaviour
{
    [Header("UI Hook")]
    [SerializeField] private TextMeshProUGUI statsText;

    [Header("Display Refresh")]
    [Tooltip("How often to rewrite the on-screen text, in seconds.")]
    [SerializeField] private float hudRefreshInterval = 0.25f; // 4 times/sec
    private float _hudRefreshTimer;

    [Header("RTT Sampling")]
    [SerializeField] private int rttSampleBuffer = 32;
    [SerializeField] private float rttSampleInterval = 0.25f; // how often we add a new RTT sample

    [Header("Bandwidth Sampling")]
    [SerializeField] private float bandwidthWindowSeconds = 1f; // rolling window for B/s calc
    private float _bwWindowTimer;

    private NetworkManager _nm;
    private UnityTransport _utpBase;   // the active transport (InstrumentedUnityTransport derives from this)
    private InstrumentedUnityTransport _utpInstr;  // our subclass with byte counters

    private float _startRealtime;

    // RTT rolling buffer
    private float[] _rttSamples;
    private int _rttCount;
    private int _rttIndex;
    private float _rttSampleTimer;

    // bandwidth tracking state
    private ulong _sentBytesWindowStart;
    private ulong _recvBytesWindowStart;
    private float _sendRateBytesPerSec;
    private float _recvRateBytesPerSec;
    private float _peakSendRate;
    private float _peakRecvRate;


    // NEW: input + visibility
    [SerializeField] private string keyboardBinding = "<Keyboard>/f10";
    [SerializeField] private string gamepadBinding  = "<Gamepad>/start";
    private static NetworkHealthPanel _instance;
    private InputAction _toggleHudAction;
    private CanvasGroup _cg;
    private bool _visible = false;
    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }

        _instance = this;
        DontDestroyOnLoad(gameObject);

        _rttSamples = new float[rttSampleBuffer];
        _startRealtime = Time.realtimeSinceStartup;

        _cg = GetComponent<CanvasGroup>();
        if (_cg == null) _cg = gameObject.AddComponent<CanvasGroup>();
        ApplyVisibility();

        _toggleHudAction = new InputAction("ToggleNetHUD");
        if (!string.IsNullOrEmpty(keyboardBinding)) _toggleHudAction.AddBinding(keyboardBinding);
        if (!string.IsNullOrEmpty(gamepadBinding)) _toggleHudAction.AddBinding(gamepadBinding);
        _toggleHudAction.performed += OnToggleHudPerformed;
    }

    private void OnEnable()  { _toggleHudAction?.Enable(); }
    private void OnDisable() { _toggleHudAction?.Disable(); }
    private void OnDestroy()
    {
        if (_toggleHudAction != null)
        {
            _toggleHudAction.performed -= OnToggleHudPerformed;
        }

        if (_instance == this)
        {
            _instance = null;
        }
    }

    private void OnToggleHudPerformed(InputAction.CallbackContext _)
    {
        ToggleHud();
    }

    private void ToggleHud()
    {
        _visible = !_visible;
        ApplyVisibility();
    }

    private void ApplyVisibility()
    {
        if (_cg != null)
        {
            _cg.alpha = _visible ? 1f : 0f;
            _cg.blocksRaycasts = _visible;
            _cg.interactable = _visible;
        }
    }


    private void Update()
    {
        // STEP 1: ensure we have refs (lazy init so order doesn't matter)
        if (_nm == null)
        {
            _nm = NetworkManager.Singleton;
        }

        if (_nm != null && _utpBase == null)
        {
            // IMPORTANT:
            // InstrumentedUnityTransport : UnityTransport,
            // so GetComponent<UnityTransport>() will still return it.
            _utpBase = _nm.GetComponent<UnityTransport>();
            _utpInstr = _nm.GetComponent<InstrumentedUnityTransport>();

            if (_utpInstr != null)
            {
                _sentBytesWindowStart = _utpInstr.TotalSentBytes;
                _recvBytesWindowStart = _utpInstr.TotalRecvBytes;
            }
        }

        // STEP 2: keep our metrics rolling every frame
        SampleRtt();
        SampleBandwidth();

        // STEP 3: refresh the HUD text only every hudRefreshInterval seconds
        _hudRefreshTimer += Time.unscaledDeltaTime;
        if (_hudRefreshTimer < hudRefreshInterval)
        {
            return;
        }
        _hudRefreshTimer = 0f;

        // STEP 4: build the string we want to show
        string panelText;

        if (statsText == null)
        {
            panelText = "NetworkHealthPanel: statsText is NOT ASSIGNED.";
        }
        else if (_nm == null)
        {
            panelText = "=== NETWORK HEALTH ===\n(NetworkManager not ready yet)";
        }
        else if (_utpBase == null)
        {
            panelText = "=== NETWORK HEALTH ===\n(Transport not ready yet)";
        }
        else
        {
            panelText = BuildStatsString();
        }

        // STEP 5: push it into TMP
        if (statsText != null)
        {
            statsText.text = panelText;
        }

        // If you still want spam for debugging, uncomment this:
        // Debug.Log($"[NetworkHealthPanel] HUD refresh nm={(_nm!=null)} utp={(_utpBase!=null)}");
    }

    // =========================
    // RTT sampling logic
    // =========================
    private void SampleRtt()
    {
        if (_utpBase == null) return;

        _rttSampleTimer += Time.unscaledDeltaTime;
        if (_rttSampleTimer < rttSampleInterval) return;
        _rttSampleTimer = 0f;

        // pick a meaningful target:
        // - pure client: measure to server
        // - server/host: measure to first remote client (skip our local client id)
        ulong? targetId = null;

        if (_nm != null)
        {
            if (_nm.IsClient && !_nm.IsServer)
            {
                targetId = _utpBase.ServerClientId; // server
            }
            else
            {
                // server or host: find a remote client
                foreach (var cc in _nm.ConnectedClientsList)
                {
                    if (cc.ClientId != _nm.LocalClientId)
                    {
                        targetId = cc.ClientId;
                        break;
                    }
                }
            }
        }

        if (!targetId.HasValue) return; // no remote -> no RTT

        try
        {
            ulong pingMs = _utpBase.GetCurrentRtt(targetId.Value);
            if (pingMs > 0)
            {
                float v = (float)pingMs;
                _rttSamples[_rttIndex] = v;
                if (_rttCount < _rttSamples.Length) _rttCount++;
                _rttIndex = (_rttIndex + 1) % _rttSamples.Length;
            }
        }
        catch { /* ignore until link is up */ }
    }


    private void ComputeRttStats(out float avg, out float stdDev, out float latest, out float worst)
    {
        avg = 0f;
        stdDev = 0f;
        latest = 0f;
        worst = 0f;

        if (_rttCount == 0)
            return;

        int lastIdx = (_rttIndex - 1 + _rttSamples.Length) % _rttSamples.Length;
        latest = _rttSamples[lastIdx];

        float sum = 0f;
        worst = 0f;
        for (int i = 0; i < _rttCount; i++)
        {
            float val = _rttSamples[i];
            sum += val;
            if (val > worst) worst = val;
        }
        avg = sum / _rttCount;

        float varSum = 0f;
        for (int i = 0; i < _rttCount; i++)
        {
            float diff = _rttSamples[i] - avg;
            varSum += diff * diff;
        }
        stdDev = Mathf.Sqrt(varSum / _rttCount);
    }

    // =========================
    // Bandwidth sampling logic
    // =========================
    private void SampleBandwidth()
    {
        if (_utpInstr == null)
            return;

        float dt = Time.unscaledDeltaTime;
        _bwWindowTimer += dt;
        if (_bwWindowTimer < bandwidthWindowSeconds)
            return;

        float windowDur = _bwWindowTimer;
        _bwWindowTimer = 0f;

        ulong curSent = _utpInstr.TotalSentBytes;
        ulong curRecv = _utpInstr.TotalRecvBytes;

        ulong sentDelta = curSent - _sentBytesWindowStart;
        ulong recvDelta = curRecv - _recvBytesWindowStart;

        _sendRateBytesPerSec = windowDur > 0f ? (sentDelta / windowDur) : 0f;
        _recvRateBytesPerSec = windowDur > 0f ? (recvDelta / windowDur) : 0f;

        if (_sendRateBytesPerSec > _peakSendRate) _peakSendRate = _sendRateBytesPerSec;
        if (_recvRateBytesPerSec > _peakRecvRate) _peakRecvRate = _recvRateBytesPerSec;

        _sentBytesWindowStart = curSent;
        _recvBytesWindowStart = curRecv;
    }

    // =========================
    // Helpers to build the HUD text
    // =========================
    private float GetClockOffsetMs()
    {
        if (_nm == null || _nm.NetworkTickSystem == null)
            return 0f;

        var localT = _nm.NetworkTickSystem.LocalTime.TimeAsFloat;
        var serverT = _nm.NetworkTickSystem.ServerTime.TimeAsFloat;
        return (serverT - localT) * 1000f;
    }

    private ulong GetWorstClientRttMs()
    {
        ulong worst = 0UL;
        if (_nm == null || _utpBase == null)
            return worst;

        foreach (var cc in _nm.ConnectedClientsList)
        {
            ulong r = 0UL;
            try
            {
                r = _utpBase.GetCurrentRtt(cc.ClientId);
            }
            catch
            {
                // ignore if not available yet
            }

            if (r > worst) worst = r;
        }

        return worst;
    }

    private string BuildStatsString()
    {
        bool isServer = _nm.IsServer;
        bool isClient = _nm.IsClient;
        bool isHost = _nm.IsHost;
        bool isConnected = _nm.IsConnectedClient;

        string mode = isHost
            ? "HOST"
            : (isServer && !isClient ? "SERVER"
            : (isClient ? "CLIENT" : "OFFLINE"));

        float uptimeSec = Time.realtimeSinceStartup - _startRealtime;

        ComputeRttStats(out var rttAvg, out var rttStdDev, out var rttLatest, out var rttWorstLocalView);
        ulong worstAll = GetWorstClientRttMs();

        // Fallback: if we have no samples yet, show an instantaneous RTT
        if (_rttCount == 0)
        {
            try
            {
                if (_nm.IsClient && !_nm.IsServer)
                {
                    // pure client -> measure to server
                    rttLatest = (float)_utpBase.GetCurrentRtt(_utpBase.ServerClientId);
                }
                else
                {
                    // server/host -> show worst remote (if any)
                    rttLatest = (float)worstAll;
                }

                if (rttLatest > 0f)
                {
                    // make avg/jitter reasonable for display
                    rttAvg = rttLatest;
                    rttStdDev = 0f;
                }
            }
            catch { /* leave zeros if not available */ }
        }

        // basic addressing from UnityTransport
        string addr = _utpBase.ConnectionData.Address;
        ushort port = _utpBase.ConnectionData.Port;
        string listen = _utpBase.ConnectionData.ServerListenAddress;

        float clockOffsetMs = GetClockOffsetMs();

        // traffic and bandwidth
        ulong sentBytes = _utpInstr != null ? _utpInstr.TotalSentBytes : 0UL;
        ulong recvBytes = _utpInstr != null ? _utpInstr.TotalRecvBytes : 0UL;
        uint sentPackets = _utpInstr != null ? _utpInstr.TotalSentPackets : 0U;
        uint recvPackets = _utpInstr != null ? _utpInstr.TotalRecvPackets : 0U;
        float lastRecvAgeSec = (_utpInstr != null && _utpInstr.LastRecvRealtime > 0f)
            ? (Time.realtimeSinceStartup - _utpInstr.LastRecvRealtime)
            : -1f;

        float sendRate = _utpInstr != null ? _sendRateBytesPerSec : 0f;
        float recvRate = _utpInstr != null ? _recvRateBytesPerSec : 0f;
        float peakSend = _utpInstr != null ? _peakSendRate : 0f;
        float peakRecv = _utpInstr != null ? _peakRecvRate : 0f;

        uint tickRate = (_nm.NetworkConfig != null) ? _nm.NetworkConfig.TickRate : 0u;

        // MTU / frag sizes can throw or be unset early -> guard
        int mtuBytes = 0;
        int maxFragMsgBytes = 0;
        try { mtuBytes = _nm.MaximumTransmissionUnitSize; } catch { }
        try { maxFragMsgBytes = _nm.MaximumFragmentedMessageSize; } catch { }
        

        int maxPacketQueueSize = _utpBase.MaxPacketQueueSize;

        // Debug simulator deprecated; leave zeros unless a new simulator source is wired in.
        int simDelayMs = 0;
        int simJitterMs = 0;
        int simDropPct = 0;

        string disconnectReason = _nm.DisconnectReason;

        // build HUD text
        var sb = new StringBuilder(512);

        sb.AppendLine("=== NETWORK HEALTH ===");
        sb.AppendLine($"Mode                  : {mode}");
        sb.AppendLine($"IsConnectedClient     : {isConnected}");
        sb.AppendLine($"LocalClientId         : {_nm.LocalClientId}");
        sb.AppendLine($"ConnectedClients      : {_nm.ConnectedClientsList.Count}");
        sb.AppendLine($"Uptime                : {uptimeSec:0.0}s");

        #if !UNITY_SERVER
        {
            var ri = NetAutoReconnect.GetTelemetry();
            if (ri.Active)
            {
                sb.AppendLine();
                sb.AppendLine("=== RECONNECT ===");
                sb.AppendLine($"Phase                 : {ri.Phase}");
                sb.AppendLine($"Attempt               : {ri.AttemptIndex + 1}");
                sb.AppendLine($"Next try in           : {ri.NextAttemptInSeconds:0.0}s");
                sb.AppendLine($"Target                : {ri.Address}:{ri.Port}");
                if (!string.IsNullOrEmpty(ri.LastEvent))
                    sb.AppendLine($"Last Event            : {ri.LastEvent}");
            }
        }
        #endif

        sb.AppendLine();
        sb.AppendLine($"Server Addr           : {addr}:{port}");
        sb.AppendLine($"Listen Addr           : {listen}");
        sb.AppendLine($"TickRate              : {tickRate} ticks/sec");

        sb.AppendLine();
        sb.AppendLine($"RTT latest            : {rttLatest:0.0} ms");
        sb.AppendLine($"RTT avg / jitter      : {rttAvg:0.0} ms / {rttStdDev:0.0} ms");
        sb.AppendLine($"RTT worst(any client) : {Mathf.Max((float)worstAll, rttWorstLocalView):0.0} ms");
        sb.AppendLine($"Clock Offset          : {clockOffsetMs:0.0} ms");
        sb.AppendLine($"Last pkt age          : {(lastRecvAgeSec < 0f ? "n/a" : lastRecvAgeSec.ToString("0.00") + "s")}");

        sb.AppendLine();
        sb.AppendLine($"Total Sent            : {sentBytes} bytes ({sentPackets} pkts)");
        sb.AppendLine($"Total Recv            : {recvBytes} bytes ({recvPackets} pkts)");
        sb.AppendLine($"Send Rate (1s)        : {sendRate:0.0} B/s (peak {peakSend:0.0})");
        sb.AppendLine($"Recv Rate (1s)        : {recvRate:0.0} B/s (peak {peakRecv:0.0})");

        sb.AppendLine();
        sb.AppendLine($"MTU / MaxFragMsg      : {mtuBytes} / {maxFragMsgBytes} bytes");
        AppendPerClientRtts(sb);
        sb.AppendLine($"MaxPacketQueueSize    : {maxPacketQueueSize}");
        sb.AppendLine($"Sim Delay/Jitter      : {simDelayMs}ms / {simJitterMs}ms");
        sb.AppendLine($"Sim Drop Rate         : {simDropPct}%");

        sb.AppendLine();
        sb.AppendLine($"DisconnectReason      : {disconnectReason}");

        return sb.ToString();
    }

    private void AppendPerClientRtts(StringBuilder sb)
    {
        if (!_nm.IsServer) return;

        foreach (var cc in _nm.ConnectedClientsList)
        {
            if (cc.ClientId == _nm.LocalClientId) continue; // skip host’s local client
            ulong r = 0;
            try { r = _utpBase.GetCurrentRtt(cc.ClientId); } catch { }
            sb.AppendLine($"Client {cc.ClientId,3} RTT      : {((float)r):0.0} ms");
        }
    }
}

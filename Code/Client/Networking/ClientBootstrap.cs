// Assets/_Project/Code/Client/Networking/ClientBootstrap.cs
using UnityEngine;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;

namespace Riviana.Client.Networking
{
    public sealed class ClientBootstrap : MonoBehaviour
    {
        [SerializeField] string defaultIp = "127.0.0.1";
        [SerializeField] ushort defaultPort = 7918;
        [SerializeField] uint tickRate = 30;

        NetworkManager _nm;
        UnityTransport _utp;

        void Awake()
        {
            Application.targetFrameRate = (int)tickRate;
            QualitySettings.vSyncCount = 0;

            // Reuse existing NetworkManager if one is already in the scene
            _nm = NetworkManager.Singleton;
            if (_nm == null)
            {
                var go = new GameObject("NetworkManager (Client)");
                DontDestroyOnLoad(go);

                _nm = go.AddComponent<NetworkManager>();
                _utp = go.AddComponent<UnityTransport>();

                _nm.NetworkConfig = new NetworkConfig
                {
                    ConnectionApproval = false,
                    TickRate = tickRate,
                    NetworkTransport = _utp  // <-- IMPORTANT
                };
            }
            else
            {
                _utp = _nm.GetComponent<UnityTransport>() ?? _nm.gameObject.AddComponent<UnityTransport>();
                if (_nm.NetworkConfig == null) _nm.NetworkConfig = new NetworkConfig();
                _nm.NetworkConfig.NetworkTransport = _utp;     // <-- IMPORTANT
                _nm.NetworkConfig.TickRate = tickRate;
            }

            // Parse command line args: --ip=... --port=...
            string ip = defaultIp;
            ushort port = defaultPort;
            var args = System.Environment.GetCommandLineArgs();
            foreach (var a in args)
            {
                if (a.StartsWith("--ip="))
                    ip = a.Substring(5);
                else if (a.StartsWith("--port=") && ushort.TryParse(a.Substring(7), out var p))
                    port = p;
            }

            _utp.SetConnectionData(ip, port);

            _nm.OnClientConnectedCallback += OnConnected;
            _nm.OnClientDisconnectCallback += OnDisconnected;

            Debug.Log($"[Client] Connecting to {ip}:{port} …");
            if (!_nm.StartClient())
                Debug.LogError("[Client] StartClient() returned false. Check transport/config logs.");
        }

        void OnDestroy()
        {
            if (_nm)
            {
                _nm.OnClientConnectedCallback -= OnConnected;
                _nm.OnClientDisconnectCallback -= OnDisconnected;
            }
        }

        void OnConnected(ulong id)
        {
            Debug.Log($"[Client] Connected. LocalClientId={_nm.LocalClientId}");
        }
        void OnDisconnected(ulong id)
        {
            Debug.Log("[Client] Disconnected.");
        }
    }
}

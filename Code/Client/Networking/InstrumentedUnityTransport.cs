using System;
using UnityEngine;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;

/// <summary>
/// Drop-in replacement for UnityTransport that tracks bytes/packets sent+received
/// and exposes simple counters for UI/debug.
/// Attach this instead of UnityTransport on the same GameObject as NetworkManager.
/// </summary>
public class InstrumentedUnityTransport : UnityTransport
{
    // Totals since this transport booted
    public ulong TotalSentBytes { get; private set; }
    public uint TotalSentPackets { get; private set; }

    public ulong TotalRecvBytes { get; private set; }
    public uint TotalRecvPackets { get; private set; }

    // Last time (realtimeSinceStartup) we *received* any data packet
    public float LastRecvRealtime { get; private set; }

    // We'll raise an event so the UI can notice traffic bursts if it wants
    public event Action OnTrafficUpdated;

    private void Awake()
    {
        // Count inbound traffic via transport events
        OnTransportEvent += HandleTransportEvent;
    }

    private void OnDestroy()
    {
        OnTransportEvent -= HandleTransportEvent;
    }

    // Count outbound traffic by overriding Send(...)
    public override void Send(ulong clientId, ArraySegment<byte> payload, NetworkDelivery delivery)
    {
        // bytes going OUT
        TotalSentBytes += (ulong)payload.Count;
        TotalSentPackets += 1;

        base.Send(clientId, payload, delivery);

        OnTrafficUpdated?.Invoke();
    }

    private void HandleTransportEvent(
        NetworkEvent evtType,
        ulong clientId,
        ArraySegment<byte> payload,
        float receiveTime)
    {
        if (evtType == NetworkEvent.Data)
        {
            // bytes coming IN
            TotalRecvBytes += (ulong)payload.Count;
            TotalRecvPackets += 1;
            LastRecvRealtime = Time.realtimeSinceStartup;
        }

        OnTrafficUpdated?.Invoke();
    }

    public override void Initialize(NetworkManager networkManager)
    {
        base.Initialize(networkManager);
        Debug.Log($"[InstrumentedUnityTransport] Explicit bind to {ConnectionData.Address}:{ConnectionData.Port}");
    }
}

using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(NavMeshAgent))]
public sealed class ServerOnlyNavMeshAgent : NetworkBehaviour
{
    private NavMeshAgent _agent;

    private void Awake() => _agent = GetComponent<NavMeshAgent>();

    public override void OnNetworkSpawn()
    {
        if (IsServer)
            _agent.enabled = true;
        else
            _agent.enabled = false;
    }
}

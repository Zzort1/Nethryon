// On PlayerContainer (root)
using Unity.Netcode;
using UnityEngine;
using Cinemachine;
public sealed class LocalCameraRigSpawner : NetworkBehaviour
{
    [SerializeField] private GameObject cameraRigPrefab; // contains Camera+Brain+Vcam (no NetworkObject)
    [SerializeField] private Transform followTarget;
    [SerializeField] private Transform lookAtTarget;

    public override void OnNetworkSpawn()
    {
        if (!IsOwner || !IsClient) return;

        var rig = Instantiate(cameraRigPrefab); // local only
        var vcam = rig.GetComponentInChildren<CinemachineVirtualCamera>();
        if (vcam)
        {
            vcam.Follow = followTarget;
            vcam.LookAt = lookAtTarget;
        }
    }
}

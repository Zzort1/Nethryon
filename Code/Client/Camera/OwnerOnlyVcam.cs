using Unity.Netcode;
using UnityEngine;
using Cinemachine;

public sealed class OwnerOnlyVcam : NetworkBehaviour
{
    [SerializeField] private CinemachineVirtualCamera vcam;
    [SerializeField] private Transform followTarget; // e.g. PlayerContainer/CameraTarget
    [SerializeField] private Transform lookAtTarget; // optional, can be null

    [Header("Optional: instead of disabling, you can priority-drop")]
    [SerializeField] private bool hardDisableForNonOwner = true;
    [SerializeField] private int ownerPriority = 100;
    [SerializeField] private int nonOwnerPriority = 0;

    private void Awake()
    {
        // if (!enabled)
        // {
        //     enabled = true;
        // }

        // if you forgot to drag the vcam reference in Inspector,
        // try to grab the one on the same GameObject.
        if (vcam == null)
        {
            vcam = GetComponent<CinemachineVirtualCamera>();
        }
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        ApplyOwnershipCameraRule();
    }

    // also run when re-enabled (covers cases like scene-start testing
    // or if something toggles the object on/off)
    private void OnEnable()
    {
        if (IsSpawned) // IsSpawned = this NetworkObject is known to Netcode
        {
            ApplyOwnershipCameraRule();
        }
    }

    private void ApplyOwnershipCameraRule()
    {
        if (vcam == null)
            return;

        if (IsOwner && IsClient)
        {
            // This vcam belongs to ME on THIS machine.
            // Hook the follow/look targets so the camera tracks me.
            if (followTarget != null) vcam.Follow = followTarget;
            if (lookAtTarget != null) vcam.LookAt = lookAtTarget;

            vcam.enabled = true;
            vcam.Priority = ownerPriority;

            // (AudioListener lives on Main Camera, so that's fine.)
        }
        else
        {
            // This vcam is for some OTHER player (or we're the server without being that owner).
            if (hardDisableForNonOwner)
            {
                // Turn it off completely so the CinemachineBrain ignores it.
                vcam.enabled = false;
            }
            else
            {
                // Leave it enabled but make sure it's always lower priority than ours.
                vcam.Priority = nonOwnerPriority;
            }
        }
    }
}

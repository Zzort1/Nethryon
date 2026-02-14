using Unity.Netcode;
using UnityEngine;

public sealed class PlayerRotationSync : NetworkBehaviour
{
    // This is the transform that represents "what direction am I facing?"
    // For most setups this is your PlayerContainer (the thing you rotate with right click),
    // or possibly the visual child ("Player") if that's what you're spinning locally.
    [SerializeField] private Transform visualToRotate;

    // Replicated yaw in degrees (Y axis). Owner writes it, everyone can read it.
    private NetworkVariable<float> _yawDegrees = new NetworkVariable<float>(
        0f,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner
    );

    public float ReplicatedYaw => _yawDegrees.Value;   // <--

    public void ForceSetYawLocal(float yaw)            // optional helper
    {
        if (visualToRotate != null)
            visualToRotate.rotation = Quaternion.Euler(0f, yaw, 0f);
        _yawDegrees.Value = yaw; // owner-only; OK when called on owner
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        if (visualToRotate == null)
        {
            visualToRotate = this.transform; // fallback so it doesn't nullref
        }
    }

    private void Update()
    {
        if (visualToRotate == null)
            return;

        if (IsOwner)
        {
            // OWNER SIDE:
            // We are already rotating visualToRotate locally via the right-click / camera script.
            // Push that yaw into the network variable so others can mirror it.

            float currentYaw = visualToRotate.eulerAngles.y;

            // To avoid spamming every frame with tiny float jitter,
            // only update if meaningfully different.
            if (Mathf.Abs(Mathf.DeltaAngle(_yawDegrees.Value, currentYaw)) > 0.5f)
            {
                _yawDegrees.Value = currentYaw;
            }

            // IMPORTANT: we DO NOT snap our own rotation from the NetworkVariable.
            // We keep local instant response, zero latency.
        }
        else
        {
            // NON-OWNER SIDE:
            // We’re looking at someone else’s character.
            // Rotate their visual to match the yaw they published.
            visualToRotate.rotation = Quaternion.Euler(
                0f,
                _yawDegrees.Value,
                0f
            );
        }
    }
}

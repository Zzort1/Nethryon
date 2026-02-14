using UnityEngine;

public sealed class PlayerArmourAttacher : MonoBehaviour
{
    public enum ArmorSlot { ShoulderL, ShoulderR }

    [Header("Rig Bones")]
    [SerializeField] private Transform leftShoulderBone;
    [SerializeField] private Transform rightShoulderBone;

    [Header("Defaults (optional)")]
    [SerializeField] private GameObject defaultShoulderLPrefab;
    [SerializeField] private GameObject defaultShoulderRPrefab;

    [Header("Socket Names")]
    [SerializeField] private string socketNameL = "__RuntimeArmorSocket_Shoulder_L";
    [SerializeField] private string socketNameR = "__RuntimeArmorSocket_Shoulder_R";

    [Header("Socket Offsets (tune in Play mode)")]
    [SerializeField] private Vector3 shoulderLSocketLocalPositionOffset = Vector3.zero;
    [SerializeField] private Vector3 shoulderLSocketLocalEulerOffset = Vector3.zero;

    [SerializeField] private Vector3 shoulderRSocketLocalPositionOffset = Vector3.zero;
    [SerializeField] private Vector3 shoulderRSocketLocalEulerOffset = Vector3.zero;

    private Transform socketL;
    private Transform socketR;

    private GameObject currentShoulderL;
    private GameObject currentShoulderR;

    private void Start()
    {
        if (defaultShoulderLPrefab) Equip(ArmorSlot.ShoulderL, defaultShoulderLPrefab);
        if (defaultShoulderRPrefab) Equip(ArmorSlot.ShoulderR, defaultShoulderRPrefab);
    }

    public void Equip(ArmorSlot slot, GameObject armorPrefab)
    {
        Transform bone = GetBone(slot);
        if (!bone)
        {
            Debug.LogError($"[PlayerArmorAttacher] Bone not set for slot {slot}.");
            return;
        }

        Transform socket = EnsureSocket(slot, bone);

        ref GameObject current = ref GetCurrentRef(slot);
        if (current) Destroy(current);

        current = Instantiate(armorPrefab);

        var anchorComp = current.GetComponentInChildren<ArmorAnchor>(true);
        if (!anchorComp || !anchorComp.anchor)
        {
            Debug.LogError($"Armor '{armorPrefab.name}' missing ArmorAnchor or anchor transform.");
            Destroy(current);
            current = null;
            return;
        }

        AlignAnchorToTarget(current.transform, anchorComp.anchor, socket);
        current.transform.SetParent(socket, worldPositionStays: true);
    }

    private Transform GetBone(ArmorSlot slot)
        => slot == ArmorSlot.ShoulderL ? leftShoulderBone : rightShoulderBone;

    private ref GameObject GetCurrentRef(ArmorSlot slot)
        => ref (slot == ArmorSlot.ShoulderL ? ref currentShoulderL : ref currentShoulderR);

    private Transform EnsureSocket(ArmorSlot slot, Transform bone)
    {
        if (slot == ArmorSlot.ShoulderL)
        {
            if (!socketL)
            {
                var existing = bone.Find(socketNameL);
                socketL = existing ? existing : new GameObject(socketNameL).transform;
                socketL.SetParent(bone, worldPositionStays: false);
                socketL.localScale = Vector3.one;
            }

            socketL.localPosition = shoulderLSocketLocalPositionOffset;
            socketL.localRotation = Quaternion.Euler(shoulderLSocketLocalEulerOffset);
            socketL.localScale = Vector3.one;
            return socketL;
        }
        else
        {
            if (!socketR)
            {
                var existing = bone.Find(socketNameR);
                socketR = existing ? existing : new GameObject(socketNameR).transform;
                socketR.SetParent(bone, worldPositionStays: false);
                socketR.localScale = Vector3.one;
            }

            socketR.localPosition = shoulderRSocketLocalPositionOffset;
            socketR.localRotation = Quaternion.Euler(shoulderRSocketLocalEulerOffset);
            socketR.localScale = Vector3.one;
            return socketR;
        }
    }

    private void LateUpdate()
    {
        if (socketL)
        {
            socketL.localPosition = shoulderLSocketLocalPositionOffset;
            socketL.localRotation = Quaternion.Euler(shoulderLSocketLocalEulerOffset);
            socketL.localScale = Vector3.one;
        }

        if (socketR)
        {
            socketR.localPosition = shoulderRSocketLocalPositionOffset;
            socketR.localRotation = Quaternion.Euler(shoulderRSocketLocalEulerOffset);
            socketR.localScale = Vector3.one;
        }
    }

    // ---- Alignment (same as your weapon version, just renamed) ----

    private static void AlignAnchorToTarget(Transform armorRoot, Transform armorAnchor, Transform target)
    {
        Matrix4x4 anchorWorld = armorAnchor.localToWorldMatrix;
        Matrix4x4 anchorToRoot = armorRoot.worldToLocalMatrix * anchorWorld;

        Matrix4x4 targetWorld = target.localToWorldMatrix;
        Matrix4x4 rootWorld = targetWorld * anchorToRoot.inverse;

        ApplyMatrixToTransform(armorRoot, rootWorld);
    }

    private static void ApplyMatrixToTransform(Transform t, Matrix4x4 m)
    {
        Vector3 pos = new Vector3(m.m03, m.m13, m.m23);

        Vector3 right = new Vector3(m.m00, m.m10, m.m20);
        Vector3 up    = new Vector3(m.m01, m.m11, m.m21);
        Vector3 fwd   = new Vector3(m.m02, m.m12, m.m22);

        Vector3 scale = new Vector3(right.magnitude, up.magnitude, fwd.magnitude);

        if (scale.x != 0) right /= scale.x;
        if (scale.y != 0) up    /= scale.y;
        if (scale.z != 0) fwd   /= scale.z;

        Quaternion rot = Quaternion.LookRotation(fwd, up);

        t.SetPositionAndRotation(pos, rot);
        t.localScale = scale;
    }
}

using UnityEngine;

public sealed class PlayerWeaponAttacher : MonoBehaviour
{
    [Header("Rig")]
    [SerializeField] private Transform rightHandBone;

    [Header("Weapon")]
    [SerializeField] private GameObject defaultWeaponPrefab;
    [SerializeField] private string socketName = "__RuntimeWeaponSocket_R";

    [Header("Socket Offsets (tune in Play mode)")]
    [SerializeField] private Vector3 socketLocalPositionOffset = Vector3.zero;
    [SerializeField] private Vector3 socketLocalEulerOffset = Vector3.zero;

    private Transform socketR;
    private GameObject currentWeapon;
    private bool _weaponVisible = true;

    private void Start()
    {
        if (defaultWeaponPrefab)
            Equip(defaultWeaponPrefab);
    }

    public void Equip(GameObject weaponPrefab)
    {
        if (!rightHandBone)
        {
            Debug.LogError("RightHandBone not set on PlayerWeaponAttacher.");
            return;
        }

        EnsureSocket(rightHandBone);

        if (currentWeapon) Destroy(currentWeapon);

        currentWeapon = Instantiate(weaponPrefab);

        var gripComp = currentWeapon.GetComponentInChildren<WeaponGrip>(true);
        if (!gripComp || !gripComp.grip)
        {
            Debug.LogError($"Weapon '{weaponPrefab.name}' missing WeaponGrip or grip transform.");
            Destroy(currentWeapon);
            currentWeapon = null;
            return;
        }

        // Align weapon root so that GRIP matches socket exactly
        AlignGripToTarget(currentWeapon.transform, gripComp.grip, socketR);

        // Parent to socket, preserving world alignment
        currentWeapon.transform.SetParent(socketR, worldPositionStays: true);
        currentWeapon.SetActive(_weaponVisible);
    }

    public void SetWeaponVisible(bool visible)
    {
        _weaponVisible = visible;
        if (currentWeapon)
            currentWeapon.SetActive(visible);
    }

    private void EnsureSocket(Transform hand)
    {
        if (!socketR)
        {
            var existing = hand.Find(socketName);
            socketR = existing ? existing : new GameObject(socketName).transform;
            socketR.SetParent(hand, worldPositionStays: false);
            socketR.localScale = Vector3.one;

            Debug.Log($"[PlayerWeaponAttacher] Created socket: {socketR.name} under {hand.name}", socketR);
        }

        // Apply offsets EVERY time so you can tweak live during Play mode
        socketR.localPosition = socketLocalPositionOffset;
        socketR.localRotation = Quaternion.Euler(socketLocalEulerOffset);
    }

    private static void AlignGripToTarget(Transform weaponRoot, Transform weaponGrip, Transform target)
{
    // gripLocal -> world (current)
    Matrix4x4 gripWorld = weaponGrip.localToWorldMatrix;

    // gripLocal -> rootLocal
    // (rootWorldToLocal * gripWorld)
    Matrix4x4 gripToRoot = weaponRoot.worldToLocalMatrix * gripWorld;

    // We want: rootWorld * gripToRoot == targetWorld
    Matrix4x4 targetWorld = target.localToWorldMatrix;
    Matrix4x4 rootWorld = targetWorld * gripToRoot.inverse;

    ApplyMatrixToTransform(weaponRoot, rootWorld);
}

private static void ApplyMatrixToTransform(Transform t, Matrix4x4 m)
{
    // Position
    Vector3 pos = new Vector3(m.m03, m.m13, m.m23);

    // Extract scale from basis vectors
    Vector3 right = new Vector3(m.m00, m.m10, m.m20);
    Vector3 up    = new Vector3(m.m01, m.m11, m.m21);
    Vector3 fwd   = new Vector3(m.m02, m.m12, m.m22);

    Vector3 scale = new Vector3(right.magnitude, up.magnitude, fwd.magnitude);

    // Remove scale to get pure rotation
    if (scale.x != 0) right /= scale.x;
    if (scale.y != 0) up    /= scale.y;
    if (scale.z != 0) fwd   /= scale.z;

    Quaternion rot = Quaternion.LookRotation(fwd, up);

    t.SetPositionAndRotation(pos, rot);
    t.localScale = scale;
}

    // private static void AlignGripToTarget(Transform weaponRoot, Transform weaponGrip, Transform target)
    // {
    //     // Compute matrix from weaponRoot space to weaponGrip space (supports nesting + scale)
    //     Matrix4x4 rootToGrip = GetLocalMatrixFromAncestorToDescendant(weaponRoot, weaponGrip);

    //     // weaponRootWorld * rootToGrip = targetWorld  => weaponRootWorld = targetWorld * inverse(rootToGrip)
    //     Matrix4x4 targetWorld = Matrix4x4.TRS(target.position, target.rotation, Vector3.one);
    //     Matrix4x4 rootWorld = targetWorld * rootToGrip.inverse;

    //     weaponRoot.SetPositionAndRotation(rootWorld.GetColumn(3), rootWorld.rotation);
    // }

    private static Matrix4x4 GetLocalMatrixFromAncestorToDescendant(Transform ancestor, Transform descendant)
    {
        Matrix4x4 m = Matrix4x4.identity;

        Transform t = descendant;
        while (t != null && t != ancestor)
        {
            m = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * m;
            t = t.parent;
        }

        if (t != ancestor)
            Debug.LogWarning($"Grip '{descendant.name}' is not a child of root '{ancestor.name}'. Alignment may be wrong.");

        return m;
    }

    private void LateUpdate()
    {
        if (!socketR) return;

        socketR.localPosition = socketLocalPositionOffset;
        socketR.localRotation = Quaternion.Euler(socketLocalEulerOffset);
    }

}

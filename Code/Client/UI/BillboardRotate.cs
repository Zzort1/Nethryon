using UnityEngine;

public sealed class BillboardToCamera : MonoBehaviour
{
    void LateUpdate()
    {
        var cam = Camera.main;
        if (!cam) return;
        transform.forward = cam.transform.forward;
    }
}

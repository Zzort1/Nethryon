using UnityEngine;
using UnityEngine.Rendering;

public sealed class GhostVolumeRef : MonoBehaviour
{
    public Volume volume;
    void Reset() => volume = GetComponent<Volume>();
}

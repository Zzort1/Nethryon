using UnityEngine;

public sealed class ArmorAnchor : MonoBehaviour
{
    [Tooltip("The anchor transform that should match the character socket (position + rotation).")]
    public Transform anchor;
}

using UnityEngine;

public sealed class RotateBackgroundUI : MonoBehaviour
{
    [Tooltip("Full rotations per second. 1 rotation every 5 seconds = 0.2")]
    [SerializeField] private float rotationsPerSecond = 0.2f;

    private RectTransform rt;

    private void Awake()
    {
        rt = (RectTransform)transform;
    }

    private void Update()
    {
        float degreesPerSecond = rotationsPerSecond * 360f;
        rt.Rotate(0f, 0f, -degreesPerSecond * Time.unscaledDeltaTime);
    }
}

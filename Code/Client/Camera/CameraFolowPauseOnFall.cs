using UnityEngine;

public sealed class CameraFollowPauseOnFall : MonoBehaviour
{
    [SerializeField] private Behaviour followComponent; // drag your camera follow script here

    void OnEnable()  => Riviana.Client.PlayerLifeCycle.OnOwnerOutOfWorldFollowToggle += OnToggle;
    void OnDisable() => Riviana.Client.PlayerLifeCycle.OnOwnerOutOfWorldFollowToggle -= OnToggle;

    private void OnToggle(bool enableFollow)
    {
        if (followComponent) followComponent.enabled = enableFollow;
    }
}

using UnityEngine;
using UnityEngine.Audio;

public class OneShotAudioEmitter : MonoBehaviour
{
    public AudioClip clip;
    public AudioMixerGroup mixerGroup;
    [Range(0,1)] public float volume = 1f;
    public float minDistance = 2f, maxDistance = 25f;

    [Header("FX")]
    public bool addReverb = true, addEcho = true, addLowpass = true;

    public void PlayAt(Vector3 worldPos, float pitch = 1f)
    {
        var go = new GameObject($"OneShot_{clip?.name ?? "Audio"}");
        go.transform.position = worldPos;

        var src = go.AddComponent<AudioSource>();
        src.clip = clip; src.volume = volume; src.pitch = pitch;
        src.spatialBlend = 1f; src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = minDistance; src.maxDistance = maxDistance;
        src.dopplerLevel = 0f; if (mixerGroup) src.outputAudioMixerGroup = mixerGroup;

        if (addReverb)  go.AddComponent<AudioReverbFilter>();
        if (addEcho)    go.AddComponent<AudioEchoFilter>();
        if (addLowpass) go.AddComponent<AudioLowPassFilter>();

        src.Play();
        Destroy(go, clip.length / Mathf.Max(0.01f, pitch) + 0.25f);
    }
}

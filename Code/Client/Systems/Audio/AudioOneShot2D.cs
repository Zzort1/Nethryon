using UnityEngine;
using UnityEngine.Audio;

public static class AudioOneShot2D
{
    public static GameObject Play(
        AudioClip clip,
        AudioMixerGroup mixerGroup = null,
        float volume = 1f,
        float pitch = 1f
    )
    {
        if (!clip) return null;

        var go = new GameObject($"OneShot2D_{clip.name}");

        var src = go.AddComponent<AudioSource>();
        src.clip = clip;
        src.volume = volume;
        src.pitch = pitch;

        src.spatialBlend = 0f;                 // ✅ 2D
        src.rolloffMode = AudioRolloffMode.Logarithmic;
        src.dopplerLevel = 0f;

        if (mixerGroup) src.outputAudioMixerGroup = mixerGroup;

        src.Play();

        float life = (clip.length / Mathf.Max(0.01f, pitch)) + 0.25f;
        Object.Destroy(go, life);
        return go;
    }
}

using UnityEngine;
using UnityEngine.Audio;

public static class AudioOneShot3D
{
    public static GameObject PlayBoomy(
        AudioClip clip,
        Vector3 position,
        AudioMixerGroup mixerGroup = null,
        float volume = 1f,
        float pitch = 1f,
        float minDist = 2f,
        float maxDist = 20f,
        bool addReverb = true,
        bool addEcho = true,
        bool addLowpass = true
    )
    {
        if (!clip) return null;

        var go = new GameObject($"OneShotAudio_{clip.name}");
        go.transform.position = position;

        var src = go.AddComponent<AudioSource>();
        src.clip = clip;
        src.volume = volume;
        src.pitch = pitch;
        src.spatialBlend = 1f; // 3D
        src.rolloffMode = AudioRolloffMode.Logarithmic;
        src.dopplerLevel = 0f;
        src.minDistance = minDist;
        src.maxDistance = maxDist;
        if (mixerGroup) src.outputAudioMixerGroup = mixerGroup;

        // Optional effects for "boomy lightning"
        if (addReverb)
        {
            var rev = go.AddComponent<AudioReverbFilter>();
            // Use "User" so we can set exact params
            rev.reverbPreset = AudioReverbPreset.User;
            rev.decayTime = 1.9f;          // 1.6�2.4s feels thunder-y without being muddy
            rev.reflectionsLevel = -2000f; // early reflections attenuation (dB)
            rev.reverbLevel = -1000f;      // late reverb level (dB)
            rev.room = -500f;              // overall room level (dB)
            rev.roomHF = -200f;            // attenuate highs (less fizz)
        }

        if (addEcho)
        {
            var echo = go.AddComponent<AudioEchoFilter>();
            echo.delay = 90f;      // ms between echoes
            echo.decayRatio = 0.45f;
            echo.dryMix = 1f;
            echo.wetMix = 0.35f;
        }

        if (addLowpass)
        {
            var lp = go.AddComponent<AudioLowPassFilter>();
            lp.cutoffFrequency = 4200f; // tame the harsh top end
            lp.lowpassResonanceQ = 1f;
        }

        src.Play();

        float life = (clip.length / Mathf.Max(0.01f, pitch)) + 0.25f; // small tail
        Object.Destroy(go, life);
        return go;
    }
}

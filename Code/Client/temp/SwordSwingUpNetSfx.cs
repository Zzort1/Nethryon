using UnityEngine;
using Unity.Netcode;
using UnityEngine.Audio;

public sealed class SwordSwingUpNetSfx : NetworkBehaviour
{
    [Header("Mixer")]
    [SerializeField] private AudioMixerGroup mixerGroup;

    [Header("Swish")]
    [SerializeField] private AudioClip swishClip;
    [SerializeField, Range(0f, 1f)] private float swishVolume = 1f;
    [SerializeField] private float swishPitch = 1f;

    [Header("Impact Variations (3 clips)")]
    [SerializeField] private AudioClip impactClipA;
    [SerializeField] private AudioClip impactClipB;
    [SerializeField] private AudioClip impactClipC;
    [SerializeField, Range(0f, 1f)] private float impactVolume = 0.6f;
    [SerializeField] private float impactPitch = 1f;
    [SerializeField] private float impactPitchJitter = 0.06f; // try 0.03–0.10

    [Header("3D / Mix Help")]
    [SerializeField] private int swishPriority = 32;
    [SerializeField] private float swishMinDistance = 6f;
    [SerializeField] private float swishMaxDistance = 40f;

    [SerializeField] private int impactPriority = 96;
    [SerializeField] private float impactMinDistance = 2f;
    [SerializeField] private float impactMaxDistance = 25f;

    // Client-side dedupe for swish
    private uint _lastSwishSeq = 0;

    // --- SERVER helpers ---

    public void Server_BroadcastSwishOnce(Vector3 position, uint swingSeq)
    {
        if (!IsServer) return;
        PlaySwishOnceClientRpc(position, swingSeq);
    }

    public void Server_BroadcastRandomImpact(Vector3 position)
    {
        if (!IsServer) return;

        byte idx = (byte)Random.Range(0, 3); // 0,1,2
        float pitchScalar = 1f + Random.Range(-impactPitchJitter, impactPitchJitter);

        PlayImpactVarClientRpc(position, idx, pitchScalar);
    }

    // --- RPCs ---

    /// <summary>
    /// Legacy: plays swish with no dedupe token.
    /// Keep if you use it elsewhere, but handler now uses PlaySwishOnceClientRpc.
    /// </summary>
    [ClientRpc]
    public void PlaySwishClientRpc(Vector3 position)
    {
        PlayOneShot3D(swishClip, position, swishVolume, swishPitch, swishPriority, swishMinDistance, swishMaxDistance);
    }

    /// <summary>
    /// Plays swish ONCE per swing (deduped by swingSeq).
    /// </summary>
    [ClientRpc]
    public void PlaySwishOnceClientRpc(Vector3 position, uint swingSeq)
    {
        // Deduplicate if we ever get called multiple times for the same swing
        if (swingSeq == _lastSwishSeq) return;
        _lastSwishSeq = swingSeq;

        PlayOneShot3D(swishClip, position, swishVolume, swishPitch, swishPriority, swishMinDistance, swishMaxDistance);
    }

    /// <summary>
    /// Server chooses which impact (0..2) and the pitch scalar (already jittered) and broadcasts it.
    /// </summary>
    [ClientRpc]
    public void PlayImpactVarClientRpc(Vector3 position, byte clipIndex, float pitchScalar)
    {
        AudioClip clip = clipIndex switch
        {
            0 => impactClipA,
            1 => impactClipB,
            _ => impactClipC,
        };

        float finalPitch = impactPitch * pitchScalar;

        PlayOneShot3D(clip, position, impactVolume, finalPitch, impactPriority, impactMinDistance, impactMaxDistance);
    }

    // --- Helpers ---

    private void PlayOneShot3D(AudioClip clip, Vector3 pos, float vol, float pitch, int priority, float minDist, float maxDist)
    {
        if (!clip) return;

        var go = new GameObject($"OneShot_{clip.name}");
        go.transform.position = pos;

        var src = go.AddComponent<AudioSource>();
        src.clip = clip;
        src.volume = vol;
        src.pitch = pitch;

        src.spatialBlend = 1f;
        src.minDistance = minDist;
        src.maxDistance = maxDist;
        src.priority = priority;

        src.dopplerLevel = 0f;
        src.spread = 0f;

        if (mixerGroup) src.outputAudioMixerGroup = mixerGroup;

        src.Play();
        Destroy(go, clip.length / Mathf.Max(0.01f, Mathf.Abs(pitch)));
    }
}

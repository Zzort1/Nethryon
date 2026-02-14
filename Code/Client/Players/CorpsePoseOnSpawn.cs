using System;
using UnityEngine;

public sealed class CorpsePoseOnSpawn : MonoBehaviour
{
    /// <summary>
    /// Poses the clone into a death pose and freezes it.
    ///
    /// Strategy:
    /// A) Find a "death" clip in the Animator controller and SampleAnimation at poseNormalized.
    ///    - Samples on BOTH Animator GameObject and visualRoot (covers different authoring roots).
    ///    - Never samples at exactly clip.length (uses a small epsilon).
    /// B) Fallback: SetTrigger(deathTriggerName), step animator, then jump within the current state.
    /// </summary>
    public static bool PoseToDeathAndFreeze(
        GameObject visualRoot,
        string deathClipNameContains,
        string deathTriggerName,
        float poseNormalized,
        bool freeze,
        bool debugLogs = false)
    {
        if (!visualRoot) return false;

        var anim = FindPrimaryAnimator(visualRoot);
        if (!anim) return false;

        // Ensure animator is alive for init/rebind
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        anim.enabled = true;
        anim.speed = 1f;

        // Clean baseline
        anim.Rebind();
        anim.Update(0f);

        // A) Clip sampling (best)
        if (TrySampleDeathClip(anim, visualRoot, deathClipNameContains, poseNormalized, debugLogs))
        {
            if (freeze)
            {
                anim.speed = 0f;
                anim.enabled = false;
            }
            return true;
        }

        // B) Trigger fallback
        if (!string.IsNullOrWhiteSpace(deathTriggerName))
        {
            try
            {
                anim.ResetTrigger(deathTriggerName);
                anim.SetTrigger(deathTriggerName);

                // Tiny dt so trigger transitions actually process
                anim.Update(0.02f);

                var st = anim.GetCurrentAnimatorStateInfo(0);
                int stateHash = st.fullPathHash != 0 ? st.fullPathHash : st.shortNameHash;

                anim.Play(stateHash, 0, Mathf.Clamp01(poseNormalized));
                anim.Update(0f);

                if (freeze)
                {
                    anim.speed = 0f;
                    anim.enabled = false;
                }

                if (debugLogs)
                    Debug.Log($"[CorpsePose] Fallback trigger posed stateHash={stateHash} norm={poseNormalized:0.00}");

                return true;
            }
            catch (Exception ex)
            {
                if (debugLogs)
                    Debug.LogWarning("[CorpsePose] Fallback trigger failed: " + ex.Message);
            }
        }

        if (debugLogs)
            Debug.LogWarning("[CorpsePose] Could not pose corpse (no clip match and trigger path failed).");

        return false;
    }

    private static Animator FindPrimaryAnimator(GameObject root)
    {
        // Prefer an Animator that actually has a controller.
        var anims = root.GetComponentsInChildren<Animator>(true);
        for (int i = 0; i < anims.Length; i++)
            if (anims[i] && anims[i].runtimeAnimatorController != null)
                return anims[i];

        // Fallback: any Animator
        for (int i = 0; i < anims.Length; i++)
            if (anims[i])
                return anims[i];

        return null;
    }

    private static bool TrySampleDeathClip(
    Animator anim,
    GameObject visualRoot,
    string nameContains,
    float poseNormalized,
    bool debugLogs)
    {
        var ctrl = anim.runtimeAnimatorController;
        if (!ctrl) return false;

        var clips = ctrl.animationClips;
        if (clips == null || clips.Length == 0) return false;

        string needle = string.IsNullOrWhiteSpace(nameContains) ? "Death" : nameContains.Trim();

        // Pick the BEST candidate: longest matching clip (avoids tiny transition clips)
        AnimationClip best = null;
        float bestLen = -1f;

        for (int i = 0; i < clips.Length; i++)
        {
            var c = clips[i];
            if (!c) continue;

            if (c.name.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (c.length > bestLen)
                {
                    best = c;
                    bestLen = c.length;
                }
            }
        }

        if (!best) return false;

        // IMPORTANT: never sample at exactly clip.length (often results in bind pose)
        const float epsilon = 0.02f;
        float maxT = Mathf.Max(0.0001f, best.length - epsilon);

        float n = Mathf.Clamp01(poseNormalized);
        float t = n >= 0.999f ? maxT : (n * maxT);

        // Prevent Animator from fighting the sample this frame
        bool prevEnabled = anim.enabled;
        float prevSpeed = anim.speed;

        anim.enabled = false;
        anim.speed = 0f;

        // ✅ Sample on the Animator GameObject (required for non-legacy clips in builds)
        best.SampleAnimation(anim.gameObject, t);

        // ✅ Optional: only sample on visualRoot if *it* has an Animator
        // (prevents "cannot be sampled outside the Editor without an Animator" warning)
        if (visualRoot != null)
        {
            var rootAnim = visualRoot.GetComponent<Animator>();
            if (rootAnim != null)
            {
                best.SampleAnimation(visualRoot, t);
            }
            else if (debugLogs)
            {
                Debug.Log($"[CorpsePose] Skipped SampleAnimation(visualRoot) because visualRoot has no Animator (sampling anim.gameObject only).");
            }
        }

        // Restore (caller may disable later)
        anim.speed = prevSpeed;
        anim.enabled = prevEnabled;

        if (debugLogs)
            Debug.Log($"[CorpsePose] Sampled clip='{best.name}' len={best.length:0.00}s t={t:0.00}s norm={n:0.00}");

        return true;
    }

}

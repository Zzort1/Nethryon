using UnityEngine;

namespace Riviana.Client
{
    /// <summary>
    /// Attach to the player's visual rig (or anywhere under the player NetworkObject).
    /// Provides stable VFX attachment points (hands, head, etc.).
    /// </summary>
    public sealed class VfxSockets : MonoBehaviour
    {
        [Header("Optional overrides (recommended)")]
        [SerializeField] private Transform lightningOrigin; // drag LeftIndex/LeftHand bone here if you want

        [Header("Humanoid fallback (if no override)")]
        [SerializeField] private Animator animator;

        public Transform GetLightningOrigin()
        {
            if (lightningOrigin) return lightningOrigin;

            if (!animator) animator = GetComponentInChildren<Animator>(true);
            if (!animator) return null;

            // Try index bone first, then hand as fallback.
            var t =
                animator.GetBoneTransform(HumanBodyBones.LeftIndexDistal) ??
                animator.GetBoneTransform(HumanBodyBones.LeftIndexIntermediate) ??
                animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal) ??
                animator.GetBoneTransform(HumanBodyBones.LeftHand);

            return t;
        }
    }
}

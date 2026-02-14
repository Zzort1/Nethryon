using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using Riviana.Domain;

namespace Riviana.Client
{
    public sealed class BlinkAbilityHandler : MonoBehaviour, IAbilityHandler, ITargetOptionalAbility
    {
        [Header("Ability")]
        [SerializeField] private string abilityId = "blink";
        [SerializeField] private float defaultCooldown = 2f;
        [SerializeField] private float blinkDistance = 20f;

        [Header("Terrain Constraints")]
        [SerializeField, Range(1f, 89f)] private float maxGroundAngle = 45f;
        [SerializeField] private LayerMask groundMask = ~0;
        [SerializeField] private LayerMask obstacleMask = ~0;
        [SerializeField] private float groundProbeHeight = 8f;
        [SerializeField] private float obstacleClearance = 0.2f;

        public string AbilityId => abilityId;
        public float DefaultCooldown => defaultCooldown;

        private AbilityConfig _cfg;

        public void Configure(AbilityContext ctx, AbilityConfig cfg)
        {
            _cfg = cfg ?? ctx.GetConfigOrNull(abilityId);
        }

        public float Cast(AbilityContext ctx, Transform _)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer)
                return DefaultCooldown;

            if (!ctx.caster)
                return DefaultCooldown;

            Vector3 forward = ctx.hasAimForwardOverride ? ctx.aimForwardOverride : ctx.caster.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
                forward = ctx.caster.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
                forward = Vector3.forward;
            forward.Normalize();

            Vector3 startPos = ctx.caster.position;
            float travelDistance = Mathf.Max(0f, blinkDistance);

            if (TryFindObstacleHit(ctx.caster, forward, travelDistance, out var hit))
            {
                float slopeAngle = Vector3.Angle(hit.normal, Vector3.up);
                if (slopeAngle > maxGroundAngle)
                    travelDistance = Mathf.Max(0f, hit.distance - obstacleClearance);
            }

            Vector3 desiredPos = startPos + forward * travelDistance;

            if (!TrySampleGround(desiredPos, out var destHit))
                return DefaultCooldown;

            float groundAngle = Vector3.Angle(destHit.normal, Vector3.up);
            if (groundAngle > maxGroundAngle)
                return DefaultCooldown;

            float heightOffset = 0f;
            if (TrySampleGround(startPos, out var startHit))
                heightOffset = startPos.y - startHit.point.y;

            Vector3 finalPos = destHit.point + Vector3.up * heightOffset;
            TeleportCaster(ctx.caster, finalPos);

            var abilityNet = ctx.playerInit ? ctx.playerInit.GetComponentInParent<PlayerAbilityNet>() : null;
            if (abilityNet != null && abilityNet.IsServer)
            {
                abilityNet.PlayBlinkCastSfxClientRpc(startPos);
                var rpcParams = new ClientRpcParams
                {
                    Send = new ClientRpcSendParams
                    {
                        TargetClientIds = new[] { abilityNet.OwnerClientId }
                    }
                };
                abilityNet.BlinkHideOwnerClientRpc(abilityNet.BlinkHideFrames, rpcParams);
            }

            return (_cfg != null && _cfg.cooldown > 0f) ? _cfg.cooldown : DefaultCooldown;
        }

        private bool TrySampleGround(Vector3 worldPos, out RaycastHit hit)
        {
            Vector3 rayStart = worldPos + Vector3.up * groundProbeHeight;
            return Physics.Raycast(
                rayStart,
                Vector3.down,
                out hit,
                groundProbeHeight * 2f,
                groundMask,
                QueryTriggerInteraction.Ignore
            );
        }

        private bool TryFindObstacleHit(Transform caster, Vector3 forward, float distance, out RaycastHit hit)
        {
            hit = default;
            if (distance <= 0f)
                return false;

            Vector3 p1;
            Vector3 p2;
            float radius;

            if (!TryGetCapsule(caster, out p1, out p2, out radius))
                return false;

            RaycastHit[] hits = Physics.CapsuleCastAll(
                p1,
                p2,
                radius,
                forward,
                distance,
                obstacleMask,
                QueryTriggerInteraction.Ignore
            );

            float bestDistance = float.PositiveInfinity;
            bool found = false;
            foreach (var candidate in hits)
            {
                if (candidate.collider == null)
                    continue;

                if (candidate.collider.transform.IsChildOf(caster))
                    continue;

                float slopeAngle = Vector3.Angle(candidate.normal, Vector3.up);
                if (slopeAngle <= maxGroundAngle)
                    continue;

                if (candidate.distance < bestDistance)
                {
                    bestDistance = candidate.distance;
                    hit = candidate;
                    found = true;
                }
            }

            return found;
        }

        private bool TryGetCapsule(Transform caster, out Vector3 p1, out Vector3 p2, out float radius)
        {
            p1 = default;
            p2 = default;
            radius = 0.4f;

            var capsule = caster.GetComponentInChildren<CapsuleCollider>();
            if (!capsule)
                return false;

            var tr = capsule.transform;
            Vector3 center = tr.TransformPoint(capsule.center);
            float height = Mathf.Max(capsule.height, capsule.radius * 2f);
            Vector3 up = tr.up;

            float half = Mathf.Max(0f, height * 0.5f - capsule.radius);
            p1 = center + up * half;
            p2 = center - up * half;

            float scale = Mathf.Max(tr.lossyScale.x, tr.lossyScale.z);
            radius = capsule.radius * scale;
            return true;
        }

        private static void TeleportCaster(Transform caster, Vector3 pos)
        {
            var rb = caster.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;

                bool wasKinematic = rb.isKinematic;
                rb.isKinematic = true;
                caster.SetPositionAndRotation(pos, caster.rotation);
                rb.isKinematic = wasKinematic;

                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            else
            {
                caster.SetPositionAndRotation(pos, caster.rotation);
            }

            var netTransform = caster.GetComponent<NetworkTransform>();
            if (netTransform != null)
                netTransform.Teleport(pos, caster.rotation, caster.localScale);
        }
    }
}

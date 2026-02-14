using Unity.Netcode;
using UnityEngine;
using Riviana.Domain;

namespace Riviana.Client
{
    public sealed class MicroBoltAbilityHandler : MonoBehaviour, IAbilityHandler, ITargetOptionalAbility
    {
        [SerializeField] private string abilityId = "micro_bolt";
        [SerializeField] private float defaultCooldown = 1.5f;

        public string AbilityId => abilityId;
        public float DefaultCooldown => defaultCooldown;

        private AbilityConfig _cfg;
        private GameObject _prefab;

        public void Configure(AbilityContext ctx, AbilityConfig cfg)
        {
            _cfg = cfg ?? ctx.GetConfigOrNull(abilityId);
            if (ctx.prefabs != null && ctx.prefabs.TryGet(abilityId, out var entry))
                _prefab = entry.prefab;
        }

        public float Cast(AbilityContext ctx, Transform target)
        {
            if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer)
                return DefaultCooldown;

            if (_prefab == null)
                return DefaultCooldown;

            Vector3 spawnPos = ctx.muzzle ? ctx.muzzle.position : ctx.caster.position + Vector3.up * 1.1f;
            Vector3 dir = ctx.hasAimForwardOverride ? ctx.aimForwardOverride : ctx.caster.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) dir = ctx.caster.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) dir = Vector3.forward;
            dir.Normalize();

            Quaternion spawnRot = Quaternion.LookRotation(dir, Vector3.up);
            GameObject go = Instantiate(_prefab, spawnPos, spawnRot);
            var netObj = go.GetComponent<NetworkObject>();
            if (!netObj)
            {
                Debug.LogError("[MicroBolt] Prefab missing NetworkObject.");
                Destroy(go);
                return DefaultCooldown;
            }

            ulong attackerId = ulong.MaxValue;
            var casterNO = ctx.caster.GetComponentInParent<NetworkObject>();
            if (casterNO) attackerId = casterNO.OwnerClientId;

            var projectile = go.GetComponent<MicroBoltProjectile>();
            if (!projectile)
            {
                Debug.LogError("[MicroBolt] Prefab missing MicroBoltProjectile.");
                Destroy(go);
                return DefaultCooldown;
            }

            projectile.enemyLayer = ctx.enemyLayer;
            projectile.Initialize(dir, ctx.caster, attackerId, _cfg, ctx.playerInit.Snapshot);

            netObj.Spawn();

            var abilityNet = ctx.playerInit ? ctx.playerInit.GetComponentInParent<PlayerAbilityNet>() : null;
            if (abilityNet != null && abilityNet.IsServer)
            {
                abilityNet.ServerConsumeAbilitySwap(abilityId);
                abilityNet.PlayMicroBoltCastSfxClientRpc(spawnPos);
            }

            return (_cfg != null && _cfg.cooldown > 0f) ? _cfg.cooldown : DefaultCooldown;
        }
    }
}

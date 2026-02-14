using UnityEngine;
using Unity.Netcode;
using Riviana.Domain;

namespace Riviana.Client
{
    public sealed class ProjectileAbilityHandler : MonoBehaviour, IAbilityHandler
    {
        [SerializeField] private string abilityId = "fireball_basic";
        [SerializeField] private float  defaultCooldown = 0.5f;

        public string AbilityId       => abilityId;
        public float  DefaultCooldown => defaultCooldown;

        private AbilityConfig _cfg;
        private GameObject    _prefab;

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

            if (_prefab == null || target == null)
                return DefaultCooldown;

            // spawn pos/rot
            Vector3 spawnPos =
                ctx.muzzle ? ctx.muzzle.position :
                (ctx.cam ? ctx.cam.transform.position + ctx.cam.transform.forward * 0.5f
                         : ctx.caster.position + Vector3.up * 1.2f);

            Vector3 toTarget = target.position - spawnPos;
            if (toTarget.sqrMagnitude < 0.0001f) toTarget = ctx.caster.forward;
            Quaternion spawnRot = Quaternion.LookRotation(toTarget.normalized, Vector3.up);

            // instantiate ON SERVER
            GameObject go = Object.Instantiate(_prefab, spawnPos, spawnRot);
            var netObj = go.GetComponent<NetworkObject>();
            if (!netObj)
            {
                Debug.LogError("[ProjectileAbilityHandler] Prefab missing NetworkObject.");
                
                Object.Destroy(go);
                return DefaultCooldown;
            }

            // determine owning client (the player who cast)
            ulong attackerId = ulong.MaxValue;
            {
                var casterNO = ctx.caster.GetComponentInParent<NetworkObject>();
                if (casterNO) attackerId = casterNO.OwnerClientId;
                 XpDebug.Log(this, $"ProjectileAbilityHandler.Cast attackerId={attackerId} caster={(ctx.caster?ctx.caster.name:"null")}");
            }

            // init projectile gameplay data BEFORE/AFTER spawn (either is fine)
            var proj = go.GetComponent<Projectile>();
            if (!proj)
            {
                Debug.LogError("[ProjectileAbilityHandler] Projectile component missing.");
                Object.Destroy(go);
                return DefaultCooldown;
            }

            proj.target           = target;
            proj.ability          = _cfg;
            proj.attackerSnapshot = ctx.playerInit.Snapshot;

            // Optional reference helps AI pick a transform for aggro lines
            var pxp = ctx.caster.GetComponent<PlayerExperience>();
            proj.InitAttacker(attackerId, pxp ? (Component)pxp : ctx.caster);

            if (_cfg != null && _cfg.projectileSpeed > 0f) proj.speed = _cfg.projectileSpeed;

            // server authoritative projectile
            netObj.Spawn();

            return (_cfg != null && _cfg.cooldown > 0f) ? _cfg.cooldown : DefaultCooldown;
        }
    }
}

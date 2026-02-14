using UnityEngine;
using Riviana.Domain;

namespace Riviana.Client
{
    public interface IAbilityHandler
    {
        string AbilityId { get; }               // e.g. "lightning_bolt"
        float DefaultCooldown { get; }          // fallback if config.cooldown == 0

        // Called once at start so the handler can cache refs/config.
        void Configure(AbilityContext ctx, AbilityConfig cfg);

        // Called when casting this ability. Returns the cooldown to consume.
        float Cast(AbilityContext ctx, Transform target);
    }
}

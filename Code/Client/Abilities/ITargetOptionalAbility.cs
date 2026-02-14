using UnityEngine;

namespace Riviana.Client
{
    /// <summary>
    /// Marker interface.
    /// If an ability implements this, AbilityLoadout will allow casting even if there's no AcquireTarget().
    /// </summary>
    public interface ITargetOptionalAbility { }
}

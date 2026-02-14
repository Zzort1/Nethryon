using System;
using System.Collections.Generic;
using UnityEngine;

namespace Riviana.Client
{
    public enum AbilityBehaviour
    {
        Projectile,
        LightningBolt,

        GroundShockwave,
        AreaSphere,     // (future)
        SelfInstant,     // (future)
        MeleeArc
    }

    [CreateAssetMenu(menuName = "Riviana/Ability Prefab Registry", fileName = "AbilityPrefabRegistry")]
    public class AbilityPrefabRegistry : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            public string abilityId;
            public AbilityBehaviour behaviour;
            public GameObject prefab; // Projectile prefab, LightningBolt prefab, etc.
        }

        public List<Entry> entries = new();

        public bool TryGet(string id, out Entry entry)
        {
            entry = entries.Find(e => string.Equals(e.abilityId, id, StringComparison.OrdinalIgnoreCase));
            return entry != null && entry.prefab != null;
        }
    }
}

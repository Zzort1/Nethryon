using UnityEngine;
using UnityEngine.Audio;
using Riviana.Systems;
using Riviana.Domain;

namespace Riviana.Client
{
    public struct AbilityContext
    {
        public Transform caster;               // player root
        public Transform muzzle;               // optional spawn (can be null)
        public Camera cam;                     // main camera
        public PlayerInit playerInit;          // attacker snapshot
        public AbilityPrefabRegistry prefabs;  // id -> prefab/behaviour mapping
        public AudioMixerGroup mixerGroup;     // optional mixer routing

        public float castRange;
        public LayerMask enemyLayer;

        // NEW >>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>
        // "what direction was I aiming when I pressed the key"
        public Vector3 aimForwardOverride;   // already flattened and normalized
        public bool    hasAimForwardOverride;
        // <<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<

        // AbilityContext.cs
        public AbilityConfig GetConfigOrNull(string id)
        {
            var db = JsonGameDatabase.Instance;
            return db != null ? db.AbilityOrNull(id) : null;
        }
    }

    
}

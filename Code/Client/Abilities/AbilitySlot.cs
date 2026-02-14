using System;
using UnityEngine;

namespace Riviana.Client
{
    // Which logical button triggers an ability slot.
    // We'll map these to Input System actions on the client.
    public enum AbilityTrigger
    {
        Primary,
        Secondary,
        Ultimate,
        GeneralSkill1,
        GeneralSkill2,
        GeneralSkill3,
        GeneralSkill4,
        GeneralSkill5,
        GeneralSkill6,
        GeneralSkill7,
        GeneralSkill8,
        GeneralSkill9,
        GeneralSkill10,
  
        Utility1,
        Utility2,
        Utility3,
        Utility4,
        Utility5,
        Utility6,
        Utility7,
        Utility8,
        Utility9,
        Utility10,

        Defensive1,
        Defensive2,
        Defensive3,
        Defensive4,
        Defensive5,
        Defensive6,
        Defensive7,
        Defensive8,
        Defensive9,
        Defensive10,


        None

    }

    [Serializable]
    public class AbilitySlot
    {
        [Tooltip("Ability ID like 'fireball_basic', 'lightning_bolt'. Must match handler.AbilityId.")]
        public string abilityId;

        [Tooltip("Which logical trigger fires this ability (Primary->Q, Secondary->E, etc.).")]
        public AbilityTrigger trigger;

        [Tooltip("The component that implements IAbilityHandler for this ability. " +
                 "If left empty, we'll try to auto-discover it under abilityScopeRoot.")]
        public MonoBehaviour handler;   // must implement IAbilityHandler
    }
}

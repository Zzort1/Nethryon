using Unity.Netcode;
using UnityEngine;

namespace Riviana.Client
{
    public sealed class PlayerControlGate : NetworkBehaviour
    {
        public enum Mode : byte { Alive, Dead, Ghost }

        public readonly NetworkVariable<Mode> NetMode = new(
            Mode.Alive,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        // Local convenience
        public bool CanMove   => NetMode.Value == Mode.Alive || NetMode.Value == Mode.Ghost;
        public bool CanCombat => NetMode.Value == Mode.Alive;
        public bool CanLook   => NetMode.Value == Mode.Alive || NetMode.Value == Mode.Ghost;
    }
}

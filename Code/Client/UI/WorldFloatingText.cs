using UnityEngine;

namespace Riviana.Client.UI
{
    /// <summary>
    /// Exists once in the scene on the CLIENT.
    /// Holds world-space damage number instances so they don't get
    /// destroyed when an enemy dies.
    ///
    /// Just drop this component on an empty GameObject in the scene.
    /// Do NOT network this object.
    /// </summary>
    public sealed class WorldFloatingTextRoot : MonoBehaviour
    {
        public static WorldFloatingTextRoot Instance { get; private set; }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[WorldFloatingTextRoot] Multiple instances, keeping the first.", this);
                return;
            }
            Instance = this;
        }
    }
}

using UnityEngine;
using UnityEngine.SceneManagement;

namespace Riviana.Client.UI
{
    public static class PlayerHoverContextMenuBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Install()
        {
            var go = new GameObject("PlayerHoverContextMenuBootstrapRunner");
            Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<Runner>();
        }

        private sealed class Runner : MonoBehaviour
        {
            private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
            private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

            private void Start() => EnsureContextMenu();

            private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
            {
                EnsureContextMenu();
            }

            private void EnsureContextMenu()
            {
                if (Object.FindFirstObjectByType<PlayerHoverContextMenu>(FindObjectsInactive.Include) != null)
                    return;

                var root = new GameObject("PlayerHoverContextMenu");
                Object.DontDestroyOnLoad(root);
                root.hideFlags = HideFlags.DontSave;
                root.AddComponent<PlayerHoverContextMenu>();
            }
        }
    }
}

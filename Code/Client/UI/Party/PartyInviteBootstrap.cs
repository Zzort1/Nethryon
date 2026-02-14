using UnityEngine;
using UnityEngine.SceneManagement;

namespace Riviana.Client.UI
{
    public static class PartyInviteBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Install()
        {
            var go = new GameObject("PartyInviteBootstrapRunner");
            Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<Runner>();
        }

        private sealed class Runner : MonoBehaviour
        {
            private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
            private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

            private void Start() => EnsureInviteUi();

            private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
            {
                EnsureInviteUi();
            }

            private void EnsureInviteUi()
            {
                if (Object.FindFirstObjectByType<PartyInviteUI>(FindObjectsInactive.Include) != null)
                    return;

                var root = new GameObject("PartyInviteUI");
                Object.DontDestroyOnLoad(root);
                root.hideFlags = HideFlags.DontSave;
                root.AddComponent<PartyInviteUI>();
            }
        }
    }
}

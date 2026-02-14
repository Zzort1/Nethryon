using UnityEngine;
using UnityEngine.SceneManagement;

namespace Riviana.Client.UI
{
    public static class PartyHudBootstrap
    {
        private const string RunnerName = "PartyHudBootstrapRunner";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            // If a runner already exists (including DontDestroyOnLoad), do nothing.
            if (FindExistingRunner() != null)
                return;

            var go = new GameObject(RunnerName);
            Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<Runner>();
        }

        private static Runner FindExistingRunner()
        {
            // Resources.FindObjectsOfTypeAll finds objects across loaded scenes + DontDestroyOnLoad.
            var runners = Resources.FindObjectsOfTypeAll<Runner>();
            return (runners != null && runners.Length > 0) ? runners[0] : null;
        }

        private sealed class Runner : MonoBehaviour
        {
            private void OnEnable()
            {
                SceneManager.sceneLoaded += OnSceneLoaded;
                EnsureSinglePartyHudController();
            }

            private void OnDisable()
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
            }

            private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
            {
                EnsureSinglePartyHudController();
            }

            private static void EnsureSinglePartyHudController()
            {
                // Find all controllers everywhere (including inactive and DontDestroyOnLoad).
                var all = Resources.FindObjectsOfTypeAll<PartyHudController>();

                if (all != null && all.Length > 0)
                {
                    // Keep the first, kill the rest.
                    var keep = all[0];
                    for (int i = 1; i < all.Length; i++)
                    {
                        if (all[i] != null)
                            Object.Destroy(all[i].gameObject);
                    }

                    // Ensure the kept one survives scene loads.
                    Object.DontDestroyOnLoad(keep.gameObject);
                    keep.gameObject.hideFlags = HideFlags.DontSave;
                    return;
                }

                // None exist -> create one.
                var root = new GameObject("PartyHUDController");
                Object.DontDestroyOnLoad(root);
                root.hideFlags = HideFlags.DontSave;
                root.AddComponent<PartyHudController>();
            }
        }
    }
}

using UnityEngine;
using UnityEngine.SceneManagement;

namespace Riviana.Client.UI
{
    public static class SystemMenuBootstrap
    {
        private const string RunnerName = "SystemMenuBootstrapRunner";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            var existing = Object.FindFirstObjectByType<SystemMenuController>(FindObjectsInactive.Include);
            if (existing != null)
                return;

            var runner = new GameObject(RunnerName);
            Object.DontDestroyOnLoad(runner);
            runner.hideFlags = HideFlags.DontSave;
            runner.AddComponent<Runner>();
        }

        private sealed class Runner : MonoBehaviour
        {
            private void Awake()
            {
                EnsureController();
            }

            private void OnEnable()
            {
                SceneManager.sceneLoaded += OnSceneLoaded;
            }

            private void OnDisable()
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
            }

            private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
            {
                EnsureController();
            }

            private void EnsureController()
            {
                var existing = Object.FindFirstObjectByType<SystemMenuController>(FindObjectsInactive.Include);
                if (existing != null)
                    return;

                var go = new GameObject("SystemMenuController");
                Object.DontDestroyOnLoad(go);
                go.hideFlags = HideFlags.DontSave;
                go.AddComponent<SystemMenuController>();
            }
        }
    }
}

using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Riviana.Client.Targeting
{
    public static class TargetingBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Install()
        {
            var go = new GameObject("TargetingBootstrapRunner");
            Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<Runner>();
        }

        private sealed class Runner : MonoBehaviour
        {
            private Coroutine _ensureRoutine;
            private bool _installed;

            private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
            private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

            private void Start() => KickEnsure();

            private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
            {
                KickEnsure();
            }

            private void KickEnsure()
            {
                if (_installed) return;

                // Only allow one ensure routine at a time.
                if (_ensureRoutine != null)
                    StopCoroutine(_ensureRoutine);

                _ensureRoutine = StartCoroutine(EnsureWhenReady());
            }

            private IEnumerator EnsureWhenReady()
            {
                // If already exists, mark installed and exit.
                if (Object.FindFirstObjectByType<TargetingManager>(FindObjectsInactive.Include) != null)
                {
                    _installed = true;
                    _ensureRoutine = null;
                    yield break;
                }

                // Wait for Camera.main
                for (int i = 0; i < 180; i++)
                {
                    if (Object.FindFirstObjectByType<TargetingManager>(FindObjectsInactive.Include) != null)
                    {
                        _installed = true;
                        _ensureRoutine = null;
                        yield break;
                    }

                    if (Camera.main != null)
                        break;

                    yield return null;
                }

                // Final guard before creating (race protection)
                if (Object.FindFirstObjectByType<TargetingManager>(FindObjectsInactive.Include) != null)
                {
                    _installed = true;
                    _ensureRoutine = null;
                    yield break;
                }

                if (Camera.main == null)
                {
                    Debug.LogWarning("[TargetingBootstrap] Camera.main still null; not creating TargetingSystem.");
                    _ensureRoutine = null;
                    yield break;
                }

                // Create exactly once
                var root = new GameObject("TargetingSystem");
                Object.DontDestroyOnLoad(root);
                root.hideFlags = HideFlags.DontSave;
                root.AddComponent<TargetingManager>();

                _installed = true;
                _ensureRoutine = null;
            }
        }
    }
}

using UnityEngine;
using UnityEngine.SceneManagement;

namespace Riviana.Client.Chat
{
    public static class ChatUIBootstrap
    {
        // Change this if your gameplay scene name differs
        private const string GameplaySceneName = "World1";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Init()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;

            // In case the game starts directly in World1
            TryCreateFor(SceneManager.GetActiveScene().name);
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            TryCreateFor(scene.name);
        }

        private static void TryCreateFor(string sceneName)
        {
            if (sceneName != GameplaySceneName) return;
            if (Object.FindFirstObjectByType<ChatUIController>() != null) return;

            var go = new GameObject("ChatUI");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<ChatUIController>();
        }
    }
}

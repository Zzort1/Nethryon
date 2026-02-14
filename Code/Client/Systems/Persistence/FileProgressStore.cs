using System;
using System.IO;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Riviana.Systems
{
    [System.Serializable]
    public class PlayerProgress { public int level = 1; public int xp = 0; }

    public interface IProgressStore
    {
        PlayerProgress Load();
        void Save(PlayerProgress data);
    }

    /// File-based store under Application.persistentDataPath.
    public sealed class FileProgressStore : MonoBehaviour, IProgressStore
    {
        [Header("File")]
        public string fileName = "player_progress.json";
        [Tooltip("If no file exists on startup, create one with defaults.")]
        public bool createIfMissing = true;

        [Header("Logging")]
        public bool verboseLogging = true;

        string PathFull => Path.Combine(Application.persistentDataPath, fileName);

        void Awake()
        {
            if (verboseLogging)
                Debug.Log($"[Progress] persistentDataPath = {Application.persistentDataPath}\n[Progress] file = {PathFull}", this);

            // Auto-initialize an empty file on first run (optional)
            if (createIfMissing && !File.Exists(PathFull))
            {
                TryEnsureDir();
                var defaults = new PlayerProgress { level = 1, xp = 0 };
                TryWrite(defaults);
                if (verboseLogging) Debug.Log($"[Progress] Created new progress file with defaults.\n{PathFull}", this);
            }
        }

        public PlayerProgress Load()
        {
            try
            {
                if (File.Exists(PathFull))
                {
                    var json = File.ReadAllText(PathFull);
                    var data = JsonUtility.FromJson<PlayerProgress>(json) ?? new PlayerProgress();
                    if (verboseLogging)
                        Debug.Log($"[Progress] Loaded L{data.level}, xp={data.xp}\n{PathFull}", this);
                    return data;
                }
                else
                {
                    if (verboseLogging)
                        Debug.LogWarning($"[Progress] File not found. Returning defaults.\n{PathFull}", this);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Progress] Load failed: {ex.Message}\nPath: {PathFull}", this);
            }

            return new PlayerProgress { level = 1, xp = 0 };
        }

        public void Save(PlayerProgress data) => TryWrite(data);

        // --- helpers ---
        void TryEnsureDir()
        {
            var dir = Path.GetDirectoryName(PathFull);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
        }

        void TryWrite(PlayerProgress data)
        {
            try
            {
                TryEnsureDir();
                var json = JsonUtility.ToJson(data, prettyPrint: true);
                File.WriteAllText(PathFull, json);
                if (verboseLogging)
                    Debug.Log($"[Progress] Saved L{data.level}, xp={data.xp} -> {PathFull}", this);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Progress] Save failed: {ex.Message}\nPath: {PathFull}", this);
            }
        }

#if UNITY_EDITOR
        [ContextMenu("Progress/Open Persistent Folder")]
        void OpenPersistentFolder() => EditorUtility.RevealInFinder(Application.persistentDataPath);

        [ContextMenu("Progress/Reveal Progress File")]
        void RevealProgressFile()
        {
            if (!File.Exists(PathFull)) TryWrite(new PlayerProgress());
            EditorUtility.RevealInFinder(PathFull);
        }

        [ContextMenu("Progress/Delete Progress File")]
        void DeleteProgressFile()
        {
            try
            {
                if (File.Exists(PathFull)) { File.Delete(PathFull); Debug.Log($"[Progress] Deleted {PathFull}", this); }
                else Debug.LogWarning($"[Progress] Nothing to delete at {PathFull}", this);
            }
            catch (Exception ex) { Debug.LogError($"[Progress] Delete failed: {ex.Message}\nPath: {PathFull}", this); }
        }
#endif
    }
}

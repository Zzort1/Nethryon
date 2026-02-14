using UnityEngine;
using UnityEngine.InputSystem;

namespace Riviana.Systems
{
    public sealed class KeybindsManager : MonoBehaviour
    {
        [Tooltip("Reference your Player.inputactions asset here.")]
        public InputActionAsset actions;

        const string PlayerPrefsKey = "input.rebinds.json";

        void Awake() => Load();
        void OnDestroy() => Save();

        public void Save()
        {
            if (!actions) return;
            var json = actions.SaveBindingOverridesAsJson();
            PlayerPrefs.SetString(PlayerPrefsKey, json);
            PlayerPrefs.Save();
        }

        public void Load()
        {
            if (!actions) return;
            var json = PlayerPrefs.GetString(PlayerPrefsKey, string.Empty);
            if (!string.IsNullOrEmpty(json))
                actions.LoadBindingOverridesFromJson(json);
        }

        public void ResetToDefaults()
        {
            if (!actions) return;
            foreach (var map in actions.actionMaps)
                map.RemoveAllBindingOverrides();
            PlayerPrefs.DeleteKey(PlayerPrefsKey);
        }
    }
}

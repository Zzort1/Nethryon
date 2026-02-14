using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Riviana.Client.UI
{
    public sealed class ActionBarLayoutWindow : MonoBehaviour
    {
        [SerializeField] private ActionBarManager actionBarManager;
        [SerializeField] private GameObject windowRoot;

        [Header("Controls")]
        [SerializeField] private Toggle lockToggle;
        [SerializeField] private Toggle rebindToggle;

        [Header("Dynamic Bar Controls")]
        [SerializeField] private Transform barToggleRoot;
        [SerializeField] private Toggle barTogglePrefab;
        [SerializeField] private TMP_Dropdown orientationDropdownPrefab;

        private readonly List<Toggle> _barToggles = new();
        private readonly List<TMP_Dropdown> _orientationDropdowns = new();
        private bool _configured;
        private bool _wiredStatic;

        public void Configure(
            ActionBarManager manager,
            GameObject windowRoot,
            Toggle lockToggle,
            Toggle rebindToggle,
            Transform barToggleRoot,
            Toggle barTogglePrefab,
            TMP_Dropdown orientationDropdownPrefab)
        {
            actionBarManager = manager;
            this.windowRoot = windowRoot;
            this.lockToggle = lockToggle;
            this.rebindToggle = rebindToggle;
            this.barToggleRoot = barToggleRoot;
            this.barTogglePrefab = barTogglePrefab;
            this.orientationDropdownPrefab = orientationDropdownPrefab;

            Init();
            _configured = true;
        }

        private void Awake()
        {
            if (_configured)
                return;

            if (windowRoot == null)
                windowRoot = gameObject;

            if (actionBarManager == null)
            {
#if UNITY_2023_1_OR_NEWER
                actionBarManager = FindFirstObjectByType<ActionBarManager>();
#else
                actionBarManager = FindObjectOfType<ActionBarManager>();
#endif
            }

            Init();
        }

        private void OnEnable()
        {
            SyncControls();
        }

        private void OnDestroy()
        {
            if (actionBarManager != null)
            {
                actionBarManager.BarsChanged -= RebuildBarControls;
            }
        }

        private void Init()
        {
            if (actionBarManager != null)
            {
                actionBarManager.EnsureBarsInitialized();
                actionBarManager.BarsChanged -= RebuildBarControls;
                actionBarManager.BarsChanged += RebuildBarControls;
            }

            RebuildBarControls();
            WireStaticControlsOnce();
            WireDynamicControls();
            SyncControls();
        }

        public void ToggleWindow()
        {
            if (windowRoot == null)
                return;

            bool next = !windowRoot.activeSelf;
            windowRoot.SetActive(next);

            if (actionBarManager != null)
                actionBarManager.SetLayoutWindowOpen(next);

            if (next)
                SyncControls();
        }

        public void OpenWindow()
        {
            if (windowRoot == null)
                return;

            windowRoot.SetActive(true);

            if (actionBarManager != null)
                actionBarManager.SetLayoutWindowOpen(true);

            SyncControls();
        }

        public void CloseWindow()
        {
            if (windowRoot == null)
                return;

            windowRoot.SetActive(false);

            if (actionBarManager != null)
                actionBarManager.SetLayoutWindowOpen(false);
        }

        private void RebuildBarControls()
        {
            if (actionBarManager == null || barToggleRoot == null || barTogglePrefab == null)
                return;

            // Destroy previously created runtime controls (leaving templates if you keep them disabled in-scene).
            for (int i = barToggleRoot.childCount - 1; i >= 0; i--)
            {
                var child = barToggleRoot.GetChild(i);
                if (child == null) continue;

                if (child.name.StartsWith("BarToggle_") || child.name.StartsWith("BarOrientation_"))
                    Destroy(child.gameObject);
            }

            _barToggles.Clear();
            _orientationDropdowns.Clear();

            var bars = actionBarManager.Bars;
            for (int i = 0; i < bars.Count; i++)
            {
                var toggle = Instantiate(barTogglePrefab, barToggleRoot);
                toggle.name = $"BarToggle_{i + 1}";
                toggle.gameObject.SetActive(true);
                toggle.isOn = bars[i] != null && bars[i].gameObject.activeSelf;
                _barToggles.Add(toggle);

                if (orientationDropdownPrefab != null)
                {
                    var dropdown = Instantiate(orientationDropdownPrefab, barToggleRoot);
                    dropdown.name = $"BarOrientation_{i + 1}";
                    dropdown.gameObject.SetActive(true);

                    dropdown.options = new List<TMP_Dropdown.OptionData>
                    {
                        new("Horizontal"),
                        new("Vertical")
                    };

                    dropdown.value = 0;
                    _orientationDropdowns.Add(dropdown);
                }
            }

            WireDynamicControls();
        }

        private void WireStaticControlsOnce()
        {
            if (_wiredStatic)
                return;

            _wiredStatic = true;

            if (lockToggle != null)
            {
                lockToggle.onValueChanged.RemoveAllListeners();
                lockToggle.onValueChanged.AddListener(locked => actionBarManager?.SetLocked(locked));
            }

            if (rebindToggle != null)
            {
                rebindToggle.onValueChanged.RemoveAllListeners();
                rebindToggle.onValueChanged.AddListener(enabled => actionBarManager?.SetRebindMode(enabled));
            }
        }

        private void WireDynamicControls()
        {
            for (int i = 0; i < _barToggles.Count; i++)
            {
                int index = i;
                _barToggles[i].onValueChanged.RemoveAllListeners();
                _barToggles[i].onValueChanged.AddListener(enabled => actionBarManager?.SetBarEnabled(index, enabled));
            }

            for (int i = 0; i < _orientationDropdowns.Count; i++)
            {
                int index = i;
                _orientationDropdowns[i].onValueChanged.RemoveAllListeners();
                _orientationDropdowns[i].onValueChanged.AddListener(value =>
                {
                    var orientation = value == 0 ? ActionBarOrientation.Horizontal : ActionBarOrientation.Vertical;
                    actionBarManager?.SetBarOrientation(index, orientation);
                });
            }
        }

        private void SyncControls()
        {
            if (actionBarManager == null)
                return;

            if (lockToggle != null)
                lockToggle.SetIsOnWithoutNotify(actionBarManager.IsLocked);

            if (rebindToggle != null)
                rebindToggle.SetIsOnWithoutNotify(actionBarManager.RebindModeEnabled);

            var bars = actionBarManager.Bars;
            for (int i = 0; i < _barToggles.Count && i < bars.Count; i++)
            {
                bool on = bars[i] != null && bars[i].gameObject.activeSelf;
                _barToggles[i].SetIsOnWithoutNotify(on);
            }
        }
    }
}

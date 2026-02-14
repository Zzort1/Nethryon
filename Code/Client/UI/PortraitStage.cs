using UnityEngine;

namespace Riviana.Client.UI
{
    /// <summary>
    /// Persistent off-screen stage used to render stable portraits.
    /// Contains two "studios": Player + Target, each with its own lights + rigs root.
    /// </summary>
    public static class PortraitStage
    {
        public enum Studio
        {
            Player = 0,
            Target = 1
        }

        private static GameObject _root;
        private static int _portraitLayer;

        private static Transform _playerStudio;
        private static Transform _targetStudio;

        private static Transform _playerLights;
        private static Transform _targetLights;

        private static Transform _playerRigs;
        private static Transform _targetRigs;

        // Far enough to not intersect world; not so far you hit precision warnings.
        private static readonly Vector3 StagePosition = new Vector3(1000f, 1000f, 1000f);

        // Separate the two studios so lights/cameras/clones never overlap.
        private static readonly Vector3 PlayerStudioOffset = Vector3.zero;
        private static readonly Vector3 TargetStudioOffset = new Vector3(80f, 0f, 0f);

        public static bool IsReady => _root != null;

        public static int PortraitLayer
        {
            get { Ensure(); return _portraitLayer; }
        }

        public static Transform GetRigsRoot(Studio studio)
        {
            Ensure();
            return studio == Studio.Player ? _playerRigs : _targetRigs;
        }

        public static Transform GetStudioRoot(Studio studio)
        {
            Ensure();
            return studio == Studio.Player ? _playerStudio : _targetStudio;
        }

        public static void Ensure()
        {
            if (_root != null) return;

            _portraitLayer = LayerMask.NameToLayer("Portrait");
            if (_portraitLayer < 0)
            {
                Debug.LogWarning("[PortraitStage] Layer 'Portrait' not found. Please add it in Project Settings > Tags and Layers.");
                _portraitLayer = 0;
            }

            _root = new GameObject("PortraitStage");
            _root.hideFlags = HideFlags.DontSave;
            _root.layer = _portraitLayer;
            Object.DontDestroyOnLoad(_root);

            _root.transform.position = StagePosition;
            _root.transform.rotation = Quaternion.identity;
            _root.transform.localScale = Vector3.one;

            // Studios
            _playerStudio = new GameObject("PlayerStudio").transform;
            _playerStudio.SetParent(_root.transform, false);
            _playerStudio.localPosition = PlayerStudioOffset;

            _targetStudio = new GameObject("TargetStudio").transform;
            _targetStudio.SetParent(_root.transform, false);
            _targetStudio.localPosition = TargetStudioOffset;

            // Sub-roots
            _playerLights = new GameObject("Lights").transform;
            _playerLights.SetParent(_playerStudio, false);

            _targetLights = new GameObject("Lights").transform;
            _targetLights.SetParent(_targetStudio, false);

            _playerRigs = new GameObject("Rigs").transform;
            _playerRigs.SetParent(_playerStudio, false);

            _targetRigs = new GameObject("Rigs").transform;
            _targetRigs.SetParent(_targetStudio, false);

            CreateLights(_playerLights);
            CreateLights(_targetLights);
        }

        private static void CreateLights(Transform parent)
        {
            // IMPORTANT: Use cullingMask so these lights only affect Portrait layer.
            // This prevents any global lighting changes even if stage is accidentally near world.
            int mask = 1 << _portraitLayer;

            // Key light
            var keyObj = new GameObject("KeyLight");
            keyObj.transform.SetParent(parent, false);
            keyObj.transform.localPosition = new Vector3(0.8f, 1.4f, -1.2f);
            keyObj.transform.localRotation = Quaternion.Euler(35f, -20f, 0f);

            var key = keyObj.AddComponent<Light>();
            key.type = LightType.Point;
            key.intensity = 1.1f;
            key.range = 6.0f;
            key.spotAngle = 55f;
            key.innerSpotAngle = 25f;
            key.shadows = LightShadows.None;
            key.cullingMask = mask;

            // Rim light
            var rimObj = new GameObject("RimLight");
            rimObj.transform.SetParent(parent, false);
            rimObj.transform.localPosition = new Vector3(-0.9f, 1.2f, 1.4f);
            rimObj.transform.localRotation = Quaternion.Euler(20f, 160f, 0f);

            var rim = rimObj.AddComponent<Light>();
            rim.type = LightType.Point;
            rim.intensity = 1.45f;
            rim.range = 6.0f;
            rim.spotAngle = 60f;
            rim.innerSpotAngle = 25f;
            rim.shadows = LightShadows.None;
            rim.cullingMask = mask;

            // Fill light
            var fillObj = new GameObject("FillLight");
            fillObj.transform.SetParent(parent, false);
            fillObj.transform.localPosition = new Vector3(-1.1f, 0.9f, -1.0f);
            fillObj.transform.localRotation = Quaternion.Euler(50f, 35f, 0f);

            var fill = fillObj.AddComponent<Light>();
            fill.type = LightType.Point;
            fill.intensity = 1.20f;
            fill.range = 5.0f;
            fill.spotAngle = 75f;
            fill.innerSpotAngle = 35f;
            fill.shadows = LightShadows.None;
            fill.cullingMask = mask;
        }
    }
}

using System.Collections;
using UnityEngine;
using Unity.Netcode;
using Cinemachine;

#if UNITY_RENDER_PIPELINE_UNIVERSAL
using UnityEngine.Rendering.Universal;
#endif

namespace Riviana.Client
{
    public sealed class OwnerCameraGate : MonoBehaviour
    {
        [Header("Refs (optional; auto-find if null)")]
        [SerializeField] private Camera mainCam;
        [SerializeField] private CinemachineBrain brain;

        [Tooltip("If your vcam lives under the player prefab, leave null and it will be found on the owner player.")]
        [SerializeField] private CinemachineVirtualCamera ownerVcam;

        [Header("Minimap")]
        [Tooltip("Disable this whole minimap root while loading. (Recommended when minimap camera is created at runtime.)")]
        [SerializeField] private GameObject minimapRoot;

        [SerializeField] private bool disableMinimapWhileLoading = true;

        [Header("Loading Screen")]
        [Tooltip("Optional: a dedicated loading canvas you want to SHOW while everything else is hidden.")]
        [SerializeField] private Canvas keepVisibleCanvas;

        [Tooltip("Hide all other UI canvases while loading (including ScreenSpaceOverlay).")]
        [SerializeField] private bool hideAllUiWhileLoading = true;

        [Tooltip("If true, camera will not render skybox while gated (black screen).")]
        [SerializeField] private bool hideSkyboxWhileLoading = true;

        [SerializeField] private Color loadingClearColor = Color.black;

        [Header("Ready Conditions")]
        [Tooltip("If true, waits for PlayerPersistence.HasLoadedPose. If missing, it won't hang.")]
        [SerializeField] private bool requireHasLoadedPose = true;

        [Tooltip("If true, waits for PlayerLifeCycle.Ready.Value. If missing, it won't hang.")]
        [SerializeField] private bool requireLifeCycleReady = true;

        [Tooltip("Fail-safe: ungate after this many seconds even if readiness never flips.")]
        [SerializeField] private float maxGateSeconds = 15f;

        [Header("Behaviour")]
        [SerializeField] private bool forceCutOnEnable = true;

        [Header("Debug")]
        [SerializeField] private bool logProgress = false;

        private int _prevCullingMask;
        private CameraClearFlags _prevClearFlags;
        private Color _prevBgColor;

#if UNITY_RENDER_PIPELINE_UNIVERSAL
        private UniversalAdditionalCameraData _urpCamData;
        private CameraBackgroundType _prevBgType;
#endif

        private Canvas[] _allCanvases;
        private bool[] _prevCanvasEnabled;

        private bool _prevKeepVisibleEnabled;
        private bool _hasKeepVisibleCached;

        private bool _prevMinimapRootActive;
        private bool _minimapStateCached;

        private bool _cameraStateCached;
        private bool _uiStateCached;
        private bool _isGated;

        private void Awake()
        {
            AutoFindMinimapRoot();
            CacheUiState();             // safe even before camera exists
            CacheMinimapState();        // safe even before camera exists

            // IMPORTANT: do NOT gate the camera here yet.
            // We first ensure we have a valid main camera and have cached its state.
            StartCoroutine(BootstrapAndGateCoroutine());
        }

        private void OnDestroy()
        {
            // If destroyed while gated, try to restore (best effort).
            if (_isGated)
                ApplyGatedState(false);
        }

        private void AutoFindMinimapRoot()
        {
            if (!disableMinimapWhileLoading) return;

            if (!minimapRoot)
            {
                var go = GameObject.Find("Minimap");
                if (go) minimapRoot = go;
            }
        }

        private void CacheUiState()
        {
            _allCanvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            _prevCanvasEnabled = new bool[_allCanvases.Length];

            for (int i = 0; i < _allCanvases.Length; i++)
                _prevCanvasEnabled[i] = _allCanvases[i] != null && _allCanvases[i].enabled;

            if (keepVisibleCanvas != null)
            {
                _prevKeepVisibleEnabled = keepVisibleCanvas.enabled;
                _hasKeepVisibleCached = true;
            }

            _uiStateCached = true;
        }

        private void CacheMinimapState()
        {
            if (!disableMinimapWhileLoading)
                return;

            if (minimapRoot)
                _prevMinimapRootActive = minimapRoot.activeSelf;

            _minimapStateCached = true;
        }

        private void TryCacheCameraState()
        {
            if (_cameraStateCached) return;

            if (!mainCam) mainCam = Camera.main;

            // Fallback if Camera.main isn't available yet (tag not resolved / scene timing)
            if (!mainCam)
            {
                var cams = FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                for (int i = 0; i < cams.Length; i++)
                {
                    // try to avoid grabbing minimap/aux cams accidentally
                    if (cams[i] != null && cams[i].CompareTag("MainCamera"))
                    {
                        mainCam = cams[i];
                        break;
                    }
                }

                if (!mainCam && cams.Length > 0)
                    mainCam = cams[0];
            }

            if (!mainCam) return;

            if (!brain) brain = mainCam.GetComponent<CinemachineBrain>();

            _prevCullingMask = mainCam.cullingMask;
            _prevClearFlags  = mainCam.clearFlags;
            _prevBgColor     = mainCam.backgroundColor;

#if UNITY_RENDER_PIPELINE_UNIVERSAL
            _urpCamData = mainCam.GetComponent<UniversalAdditionalCameraData>();
            if (_urpCamData != null)
                _prevBgType = _urpCamData.backgroundType;
#endif

            _cameraStateCached = true;

            if (logProgress)
                Debug.Log($"[OwnerCameraGate] Cached camera state. prevMask={_prevCullingMask}", this);
        }

        private IEnumerator BootstrapAndGateCoroutine()
        {
            // Ensure loading mask shows immediately if provided (even before gating the camera).
            if (keepVisibleCanvas != null)
                keepVisibleCanvas.enabled = true;

            // Wait until we have a valid main camera AND have cached its state.
            float t0 = Time.realtimeSinceStartup;
            while (!_cameraStateCached)
            {
                TryCacheCameraState();
                if (_cameraStateCached) break;

                // If camera never appears, don't hard hang.
                if (Time.realtimeSinceStartup - t0 > 5f)
                {
                    if (logProgress)
                        Debug.LogWarning("[OwnerCameraGate] Could not find main camera to gate. Continuing anyway.", this);
                    break;
                }

                yield return null;
            }

            // Now actually gate visuals (camera + UI + minimap)
            ApplyGatedState(true);

            // Now wait for network + local player ready (with fail-safe timeout)
            yield return GateCoroutine();
        }

        private IEnumerator GateCoroutine()
        {
            // Wait for NM
            while (NetworkManager.Singleton == null)
                yield return null;

            // Dedicated server: nothing to gate visually
            if (!NetworkManager.Singleton.IsClient)
            {
                if (logProgress)
                    Debug.Log("[OwnerCameraGate] Not a client. Ungating immediately.", this);

                ApplyGatedState(false);
                yield break;
            }

            // Wait for local player object
            NetworkObject playerNO = null;
            float start = Time.realtimeSinceStartup;

            while (playerNO == null)
            {
                playerNO = NetworkManager.Singleton.SpawnManager?.GetLocalPlayerObject();

                if (Time.realtimeSinceStartup - start > maxGateSeconds)
                {
                    if (logProgress)
                        Debug.LogWarning("[OwnerCameraGate] Timeout waiting for local player object. Ungating anyway.", this);
                    ApplyGatedState(false);
                    yield break;
                }

                yield return null;
            }

            // Give a frame for components to initialize
            yield return null;

            var plc = playerNO.GetComponent<PlayerLifeCycle>();
            var pp  = playerNO.GetComponent<PlayerPersistence>();

            if (!ownerVcam)
                ownerVcam = playerNO.GetComponentInChildren<CinemachineVirtualCamera>(true);

            if (ownerVcam)
                ownerVcam.gameObject.SetActive(true);

            // Wait for readiness, but NEVER hard-hang.
            while (true)
            {
                bool hasPoseOk = !requireHasLoadedPose || (pp != null && pp.HasLoadedPose);
                bool readyOk   = !requireLifeCycleReady || (plc != null && plc.Ready.Value);

                // If required component is missing, don't hang forever.
                if (requireHasLoadedPose && pp == null) hasPoseOk = true;
                if (requireLifeCycleReady && plc == null) readyOk = true;

                if (hasPoseOk && readyOk)
                    break;

                if (Time.realtimeSinceStartup - start > maxGateSeconds)
                {
                    if (logProgress)
                        Debug.LogWarning("[OwnerCameraGate] Timeout waiting for ready flags. Ungating anyway.", this);
                    break;
                }

                yield return null;
            }

            // Force cut when turning camera back on (optional)
            CinemachineBlendDefinition prevBlend = default;
            if (forceCutOnEnable && brain != null)
            {
                prevBlend = brain.m_DefaultBlend;
                brain.m_DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.Cut, 0f);
            }

            ApplyGatedState(false);

            if (forceCutOnEnable && brain != null)
            {
                yield return null;
                brain.m_DefaultBlend = prevBlend;
            }
        }

        private void ApplyGatedState(bool gated)
        {
            _isGated = gated;

            // Minimap gating first (root-only)
            if (disableMinimapWhileLoading && _minimapStateCached && minimapRoot)
            {
                if (gated) minimapRoot.SetActive(false);
                else minimapRoot.SetActive(_prevMinimapRootActive);
            }

            // UI gating
            if (_uiStateCached)
            {
                // Loading mask ON while gated, restore afterwards
                if (keepVisibleCanvas != null && _hasKeepVisibleCached)
                    keepVisibleCanvas.enabled = gated ? true : _prevKeepVisibleEnabled;

                if (hideAllUiWhileLoading && _allCanvases != null)
                {
                    for (int i = 0; i < _allCanvases.Length; i++)
                    {
                        var c = _allCanvases[i];
                        if (!c) continue;

                        if (keepVisibleCanvas != null && c == keepVisibleCanvas)
                            continue;

                        c.enabled = gated ? false : _prevCanvasEnabled[i];
                    }
                }
            }

            // Main camera gating (only if we actually cached state)
            if (mainCam && _cameraStateCached)
            {
                if (gated)
                {
                    mainCam.cullingMask = 0;

                    if (hideSkyboxWhileLoading)
                    {
#if UNITY_RENDER_PIPELINE_UNIVERSAL
                        if (_urpCamData != null)
                        {
                            _urpCamData.backgroundType = CameraBackgroundType.SolidColor;
                            mainCam.backgroundColor = loadingClearColor;
                        }
                        else
#endif
                        {
                            mainCam.clearFlags = CameraClearFlags.SolidColor;
                            mainCam.backgroundColor = loadingClearColor;
                        }
                    }
                }
                else
                {
                    mainCam.cullingMask = _prevCullingMask;

#if UNITY_RENDER_PIPELINE_UNIVERSAL
                    if (_urpCamData != null)
                    {
                        _urpCamData.backgroundType = _prevBgType;
                        mainCam.backgroundColor = _prevBgColor;
                    }
                    else
#endif
                    {
                        mainCam.clearFlags = _prevClearFlags;
                        mainCam.backgroundColor = _prevBgColor;
                    }
                }
            }

            // Cinemachine brain
            if (brain) brain.enabled = !gated;

            if (logProgress)
                Debug.Log($"[OwnerCameraGate] gated={gated} cam={(mainCam ? mainCam.name : "null")} cachedCam={_cameraStateCached}", this);
        }
    }
}

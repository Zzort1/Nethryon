using Riviana.Input;
using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Riviana.Client
{
    public sealed class MinimapBootstrap : MonoBehaviour
    {
        /// <summary>
        /// True when the pointer is hovering the minimap's RawImage rect (screen-space).
        /// Other systems (eg. gameplay camera zoom) can use this to ignore scroll wheel input.
        /// </summary>
        public static bool IsPointerOverMinimap { get; private set; }

        /// <summary>
        /// True while interacting with minimap UI (resize handle drag, map pan drag, etc).
        /// Use to gate gameplay input (orbit camera, clicks, etc).
        /// </summary>
        public static bool IsPointerInteractingWithMinimapUI { get; internal set; }

        [Header("Target")]
        public Transform target;
        [Tooltip("Optional. If empty, uses target.")]
        public Transform rotationTarget;
        [Tooltip("Child name to auto-bind for rotation (e.g. Player).")]
        public string rotationChildName = "Player";
        public bool autoBindLocalPlayer = true;

        [Header("URP Renderer Override")]
        [Tooltip("URP Renderer index (from the URP Pipeline Asset's Renderer List). 0 = Default. Minimap renderer is often 1.")]
        public int minimapUrpRendererIndex = 1;

        [Header("Camera")]
        public Camera minimapCamera;
        public LayerMask minimapLayers = ~0;
        public float cameraHeight = 1000f;
        public float rotationYawOffset = 0f;
        public float cameraNearClip = 0.1f;
        public float cameraFarClip = 10000f;
        public bool useSkyboxBackground = true;

        [Tooltip("Keep ON (you said turning off causes the white/grey cloud artifact).")]
        public bool enablePostProcessing = true;

        [Tooltip("If true, minimap camera ignores volume system (your camera already shows Volume Mask = Nothing).")]
        public bool ignorePostProcessingVolumes = true;

        [Tooltip("Default starting zoom (orthographic size).")]
        public float zoom = 100f;

        public float minZoom = 3f;
        public float maxZoom = 500f;
        public float zoomSpeed = 15f;
        public bool allowScrollWheelZoom = true;

        [Header("Zoom Feel")]
        [Tooltip("At/under this zoom (orthographic size), zooming becomes slow/precise.")]
        public float slowZoomBelow = 50f;

        [Tooltip("How wide the ramp is above slowZoomBelow before reaching full zoomSpeed.")]
        public float zoomSpeedRamp = 150f; // e.g. 50..200 ramps up

        [Tooltip("Minimum effective zoom speed when zoomed in close.")]
        public float minZoomSpeed = 1f;

        [Tooltip("Use a smoother curve instead of linear (recommended).")]
        public bool smoothZoomSpeedCurve = true;

        [Tooltip("If true, minimap zoom only happens while the pointer is hovering over the minimap UI.")]
        public bool requirePointerHoverForScrollZoom = true;

        [Tooltip("Disables built-in fog (RenderSettings.fog) only while minimap renders. Fixes height-based darkening.")]
        public bool disableFogForMinimap = true;

        [Header("Minimap Pan (Drag to Browse)")]
        public bool allowDragPan = true;
        [Tooltip("Max pan distance in world units from the player (XZ plane).")]
        public float maxPanWorld = 250f;
        [Tooltip("If true, dragging feels like 'grab map and pull' (map follows cursor).")]
        public bool grabAndPullPan = true;

        [Header("Minimap Rendering Performance")]
        [Tooltip("Render the minimap manually at a fixed rate (recommended). Greatly reduces cost vs rendering every frame.")]
        public bool manualRender = true;

        [Tooltip("If zoom < this value, minimap updates faster.")]
        public float fastZoomThreshold = 30f;

        [Tooltip("Update rate when zoom is less than threshold (zoomed in).")]
        public float fastUpdateHz = 30f;

        [Tooltip("Update rate when zoom is >= threshold (zoomed out).")]
        public float slowUpdateHz = 15f;

        [Tooltip("RenderTexture size (256 is usually enough for a 240px UI).")]
        public int renderTextureSize = 256;

        [Header("UI")]
        public Canvas minimapCanvas;
        public RawImage minimapImage;
        public RectTransform playerArrow;

        [Tooltip("Required. Frame sprite (drawn above minimap).")]
        public Sprite frameSpriteOverride;

        [Tooltip("Required. Player arrow sprite (drawn above minimap).")]
        public Sprite playerArrowSprite;

        public Vector2 uiSize = new Vector2(240f, 240f);
        public Vector2 uiMargin = new Vector2(16f, 16f);

        public float arrowSize = 36f;
        public Color arrowColor = Color.white;

        [Header("Layout")]
        [Tooltip("Minimap RawImage anchoredPosition (top-right anchored).")]
        public Vector2 minimapAnchoredPos = new Vector2(-50f, -50f);

        [Tooltip("Frame size (pixels).")]
        public Vector2 frameSize = new Vector2(375f, 375f);

        [Tooltip("Frame anchoredPosition (top-right anchored).")]
        public Vector2 frameAnchoredPos = new Vector2(16f, 16f);

        [Header("Resize UI")]
        public bool enableResizeHandle = true;
        public Sprite resizeHandleSprite;
        public float resizeHandleSize = 60f;
        public float resizeMin = 0.5f;
        public float resizeMax = 2.5f;
        public float resizeScalePerPixel = 0.004f;

        [Header("Arrow Behaviour")]
        [Tooltip("If true, child UI (arrow) is clipped to the minimap rect, so it disappears when dragged off-map.")]
        public bool clipMinimapChildrenToRect = true;

        [Tooltip("If true, hide the arrow while panning (instead of letting it drift off-map).")]
        public bool hideArrowWhilePanning = false;

        [Tooltip("Pan threshold to consider 'panning' active.")]
        public float panHideEpsilon = 0.01f;

        [Header("Resize Handle Placement")]
        public Vector2 resizeHandleOffset = new Vector2(6f, 6f);
        public Vector2 resizeHandleAnchor = new Vector2(0f, 0f);

        // -------------------------
        // Corpse marker UI
        // -------------------------
        [Header("Corpse Marker (Minimap)")]
        [Tooltip("Sprite drawn at the corpse position on the minimap (only when corpse is within minimap view).")]
        public Sprite corpseSprite;

        [Tooltip("Sprite drawn at the minimap center, rotating to point toward the corpse.")]
        public Sprite corpseDirectionArrowSprite;

        [Tooltip("Size in pixels for corpse icon.")]
        public float corpseIconSize = 22f;

        [Tooltip("Size in pixels for corpse direction arrow.")]
        public float corpseArrowSize = 40f;

        public Color corpseIconColor = Color.white;
        public Color corpseArrowColor = Color.white;

        [Tooltip("If true, show the direction arrow only when the corpse is off the minimap.")]
        public bool corpseArrowOnlyWhenOffMap = true;

        [Tooltip("If true, show corpse icon clamped to edge when off-map. If false, hide icon when off-map.")]
        public bool clampCorpseIconToEdgeWhenOffMap = false;

        [Tooltip("Padding from minimap edge when clamping corpse icon.")]
        public float corpseEdgePadding = 10f;

        [Tooltip("0 = arrow stays centered. 1 = arrow sits near the minimap edge (clamped).")]
        [Range(0f, 1f)]
        public float corpseArrowOffset01 = 0.0f;

        [Tooltip("Padding from minimap edge for the corpse direction arrow when offset is near 1.")]
        public float corpseArrowEdgePadding = 14f;

        [Tooltip("If corpse is extremely close to center, you can hide the direction arrow to avoid jitter.")]
        public float corpseArrowDeadzonePixels = 2f;

        [Header("Corpse Distance Label")]
        public bool showCorpseDistanceLabel = true;

        [Tooltip("If true, use flat XZ distance (recommended for minimaps).")]
        public bool corpseDistanceFlatXZ = true;

        [Tooltip("UI text color for the distance label.")]
        public Color corpseDistanceColor = Color.white;

        [Tooltip("Font size for the distance label.")]
        public int corpseDistanceFontSize = 14;

        [Tooltip("Offset from the arrow position in minimap UI pixels.")]
        public Vector2 corpseDistanceLabelOffset = new Vector2(18f, -18f);

        [Tooltip("Rounding: 1 = nearest meter, 5 = nearest 5m, 10 = nearest 10m etc.")]
        public int corpseDistanceRoundTo = 1;

        [Tooltip("Optional: assign a font. If null, uses built-in LegacyRuntime.")]
        public Font corpseDistanceFont;

        [Tooltip("0 = label at minimap center. 0.5 = midpoint between center and arrow (recommended). 1 = on the arrow.")]
        [Range(0f, 1f)]
        public float corpseDistanceAlongArrow01 = 0.5f;


        [Header("Corpse Distance Label Outline")]
        public bool corpseDistanceOutline = true;
        public Color corpseDistanceOutlineColor = new Color(0f, 0f, 0f, 1f);
        [Tooltip("Outline thickness in pixels.")]
        [Range(0f, 4f)]
        public float corpseDistanceOutlinePixels = 1f;

        
        // Cache + throttle
        private float _nextCorpseScanTime;
        private Transform _cachedCorpse;

        // Runtime UI refs
        RectTransform _corpseIcon;
        RectTransform _corpseArrow;
        Text _corpseDistanceText;
        RectTransform _corpseDistanceRect;

        // Resolved from local player target
        private PlayerLifeCycle _lifeCycle;

        RenderTexture _renderTexture;
        Image _frameBase;
        RectTransform _frameRect;
        RectTransform _minimapRoot;

        PlayerInputActions _inputs;
        InputAction _scrollWheelAction;

        bool _cachedFogEnabled;
        bool _fogStateCached;

        float _nextRenderTime;

        // Pan state (world offset in XZ)
        Vector2 _panXZ;

        void Awake()
        {
            EnsureSetup();
        }

        void OnEnable()
        {
            EnsureInput();
            TryResolveTarget();
            ConfigureAdditionalCameraData();

            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;

            IsPointerOverMinimap = false;
            IsPointerInteractingWithMinimapUI = false;

            // If we’re doing manual rendering, disable automatic camera rendering.
            if (minimapCamera && manualRender)
                minimapCamera.enabled = false;

            RequestRenderNow();
        }

        void OnDisable()
        {
            if (_inputs != null)
                _inputs.UI.Disable();

            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;

            // Safety: if fog was cached and we got disabled mid-frame, restore it.
            if (_fogStateCached)
            {
                RenderSettings.fog = _cachedFogEnabled;
                _fogStateCached = false;
            }

            IsPointerOverMinimap = false;
            IsPointerInteractingWithMinimapUI = false;
        }

        void UpdateCameraPoseOnly()
        {
            if (!minimapCamera || !target) return;

            Vector3 basePos = target.position;
            basePos.x += _panXZ.x;
            basePos.z += _panXZ.y;

            minimapCamera.transform.position = new Vector3(
                basePos.x,
                basePos.y + cameraHeight,
                basePos.z
            );

            minimapCamera.transform.rotation = Quaternion.Euler(90f, rotationYawOffset, 0f);
            minimapCamera.orthographicSize = Mathf.Clamp(zoom, minZoom, maxZoom);
        }

        void LateUpdate()
        {
            // Hover flag updates every frame so other systems can gate scroll + clicks.
            IsPointerOverMinimap = ComputePointerOverMinimap();

            // Requirement: when mouse leaves minimap, snap back to player-centric
            // BUT: do not snap back while actively interacting (dragging/resize).
            if (!IsPointerOverMinimap && !IsPointerInteractingWithMinimapUI)
                ResetPan();

            if (!minimapCamera || !target)
            {
                if (autoBindLocalPlayer)
                    TryResolveTarget();
                return;
            }

            // Keep camera pose synced every frame (cheap)
            UpdateCameraPoseOnly();

            // Player arrow every frame
            UpdateArrow();

            // Corpse marker UI
            UpdateCorpseMarkerUI();

            // Zoom input every frame (cheap). If it changed, request immediate render.
            bool zoomChanged = UpdateZoom();

            if (!manualRender)
            {
                if (!minimapCamera.enabled) minimapCamera.enabled = true;
                ConfigureAdditionalCameraData();
                return;
            }

            // Manual render rate based on zoom level
            bool interacting = IsPointerInteractingWithMinimapUI;
            float hz =
                interacting
                    ? Mathf.Max(fastUpdateHz, 60f)
                    : ((zoom < fastZoomThreshold) ? fastUpdateHz : slowUpdateHz);

            hz = Mathf.Max(1f, hz);
            float now = Time.unscaledTime;

            if (zoomChanged)
                RequestRenderNow();

            if (now < _nextRenderTime)
                return;

            _nextRenderTime = now + (1f / hz);

            ConfigureAdditionalCameraData();
            minimapCamera.Render();
        }

        void RequestRenderNow()
        {
            _nextRenderTime = 0f;
        }

        void EnsureSetup()
        {
            EnsureCamera();
            EnsureUI();
            EnsureRenderTexture();
        }

        void EnsureInput()
        {
            if (_inputs == null)
                _inputs = Riviana.Client.Input.InputService.I.Actions;

                
            _scrollWheelAction = _inputs.UI.ScrollWheel;
        }

        void TryResolveTarget()
        {
            if (!autoBindLocalPlayer || target != null) return;
            if (NetworkManager.Singleton == null) return;
            if (NetworkManager.Singleton.SpawnManager == null) return;

            var localPlayerObject = NetworkManager.Singleton.SpawnManager.GetLocalPlayerObject();
            if (localPlayerObject == null) return;

            target = localPlayerObject.transform;

            // Rotation target
            if (rotationTarget == null)
            {
                Transform rotationCandidate = FindChildByName(localPlayerObject.transform, rotationChildName);
                rotationTarget = rotationCandidate != null ? rotationCandidate : target;
            }

            // Corpse source (PlayerLifeCycle lives on PlayerContainer)
            _lifeCycle = localPlayerObject.GetComponent<PlayerLifeCycle>();
        }

        void EnsureCamera()
        {
            if (minimapCamera) return;

            GameObject cameraObject = new GameObject("MinimapCamera");
            cameraObject.transform.SetParent(transform, false);

            minimapCamera = cameraObject.AddComponent<Camera>();
            minimapCamera.orthographic = true;

            minimapCamera.nearClipPlane = cameraNearClip;
            minimapCamera.farClipPlane = cameraFarClip;

            minimapCamera.clearFlags = useSkyboxBackground ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
            minimapCamera.backgroundColor = Color.black;

            minimapCamera.cullingMask = minimapLayers;

            ConfigureAdditionalCameraData();
        }

        void EnsureUI()
        {
            if (!minimapCanvas)
            {
                GameObject canvasObject = new GameObject("MinimapCanvas");
                minimapCanvas = canvasObject.AddComponent<Canvas>();
                minimapCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvasObject.AddComponent<CanvasScaler>();
                canvasObject.AddComponent<GraphicRaycaster>();
            }

            // Root (so resizing scales everything uniformly)
            if (_minimapRoot == null)
            {
                var rootObj = new GameObject("MinimapRoot", typeof(RectTransform));
                rootObj.transform.SetParent(minimapCanvas.transform, false);
                _minimapRoot = rootObj.GetComponent<RectTransform>();
                _minimapRoot.anchorMin = new Vector2(1f, 1f);
                _minimapRoot.anchorMax = new Vector2(1f, 1f);
                _minimapRoot.pivot = new Vector2(1f, 1f);
                _minimapRoot.anchoredPosition = Vector2.zero;
                _minimapRoot.sizeDelta = frameSize;
                _minimapRoot.localScale = Vector3.one;
            }

            // Minimap RawImage
            if (!minimapImage)
            {
                GameObject imageObject = new GameObject("MinimapImage");
                imageObject.transform.SetParent(_minimapRoot, false);

                minimapImage = imageObject.AddComponent<RawImage>();
                minimapImage.raycastTarget = true;

                RectTransform rect = minimapImage.rectTransform;
                rect.anchorMin = new Vector2(1f, 1f);
                rect.anchorMax = new Vector2(1f, 1f);
                rect.pivot = new Vector2(1f, 1f);
                rect.sizeDelta = uiSize;
                rect.anchoredPosition = minimapAnchoredPos;
            }
            else
            {
                var rect = minimapImage.rectTransform;
                rect.sizeDelta = uiSize;
                rect.anchoredPosition = minimapAnchoredPos;
                minimapImage.raycastTarget = true;
            }

            // Clip children (arrow etc) to the minimap rect if requested
            if (minimapImage != null)
            {
                var mask = minimapImage.GetComponent<RectMask2D>();
                if (clipMinimapChildrenToRect)
                {
                    if (mask == null) minimapImage.gameObject.AddComponent<RectMask2D>();
                }
                else
                {
                    if (mask != null) Destroy(mask);
                }
            }

            // Attach pan script
            if (allowDragPan && minimapImage != null)
            {
                var pan = minimapImage.GetComponent<MinimapPanDrag>();
                if (pan == null) pan = minimapImage.gameObject.AddComponent<MinimapPanDrag>();
                pan.Init(this, minimapImage, maxPanWorld, grabAndPullPan);
            }

            // Frame overlay (always on top)
            if (_frameRect == null)
            {
                GameObject frameObject = new GameObject("MinimapFrame");
                frameObject.transform.SetParent(_minimapRoot, false);

                _frameBase = frameObject.AddComponent<Image>();
                _frameBase.raycastTarget = false;
                _frameBase.maskable = false;
                _frameBase.sprite = frameSpriteOverride;
                _frameBase.type = Image.Type.Simple;
                _frameBase.color = Color.white;

                _frameRect = _frameBase.rectTransform;
                _frameRect.anchorMin = new Vector2(1f, 1f);
                _frameRect.anchorMax = new Vector2(1f, 1f);
                _frameRect.pivot = new Vector2(1f, 1f);
                _frameRect.sizeDelta = frameSize;
                _frameRect.anchoredPosition = frameAnchoredPos;
            }
            else
            {
                _frameRect.sizeDelta = frameSize;
                _frameRect.anchoredPosition = frameAnchoredPos;
            }

            // Ensure render order
            if (minimapImage != null) minimapImage.transform.SetAsFirstSibling();
            if (_frameBase != null) _frameBase.transform.SetAsLastSibling();

            // Player Arrow (child of minimap so it scales/moves with map)
            if (!playerArrow)
            {
                GameObject arrowObject = new GameObject("PlayerArrow");
                arrowObject.transform.SetParent(minimapImage.transform, false);

                Image arrowImage = arrowObject.AddComponent<Image>();
                arrowImage.raycastTarget = false;
                arrowImage.sprite = playerArrowSprite;
                arrowImage.color = arrowColor;
                arrowImage.preserveAspect = true;

                playerArrow = arrowImage.rectTransform;
                playerArrow.anchorMin = new Vector2(0.5f, 0.5f);
                playerArrow.anchorMax = new Vector2(0.5f, 0.5f);
                playerArrow.pivot = new Vector2(0.5f, 0.5f);
                playerArrow.sizeDelta = new Vector2(arrowSize, arrowSize);
                playerArrow.anchoredPosition = Vector2.zero;
            }

            // Corpse icon (child of minimap)
            if (_corpseIcon == null)
            {
                GameObject corpseObj = new GameObject("CorpseIcon");
                corpseObj.transform.SetParent(minimapImage.transform, false);

                Image img = corpseObj.AddComponent<Image>();
                img.raycastTarget = false;
                img.sprite = corpseSprite;
                img.color = corpseIconColor;
                img.preserveAspect = true;

                _corpseIcon = img.rectTransform;
                _corpseIcon.anchorMin = new Vector2(0.5f, 0.5f);
                _corpseIcon.anchorMax = new Vector2(0.5f, 0.5f);
                _corpseIcon.pivot = new Vector2(0.5f, 0.5f);
                _corpseIcon.sizeDelta = new Vector2(corpseIconSize, corpseIconSize);
                _corpseIcon.anchoredPosition = Vector2.zero;
                _corpseIcon.gameObject.SetActive(false);
            }

            // Corpse direction arrow (child of minimap, centered)
            if (_corpseArrow == null)
            {
                GameObject arrowObj = new GameObject("CorpseDirectionArrow");
                arrowObj.transform.SetParent(minimapImage.transform, false);

                Image img = arrowObj.AddComponent<Image>();
                img.raycastTarget = false;
                img.sprite = corpseDirectionArrowSprite;
                img.color = corpseArrowColor;
                img.preserveAspect = true;

                _corpseArrow = img.rectTransform;
                _corpseArrow.anchorMin = new Vector2(0.5f, 0.5f);
                _corpseArrow.anchorMax = new Vector2(0.5f, 0.5f);
                _corpseArrow.pivot = new Vector2(0.5f, 0.5f);
                _corpseArrow.sizeDelta = new Vector2(corpseArrowSize, corpseArrowSize);
                _corpseArrow.anchoredPosition = Vector2.zero;
                _corpseArrow.gameObject.SetActive(false);
            }

            // Corpse distance text (child of minimap, follows arrow)
            if (_corpseDistanceRect == null)
            {
                GameObject txtObj = new GameObject("CorpseDistanceText");
                txtObj.transform.SetParent(minimapImage.transform, false);

                _corpseDistanceText = txtObj.AddComponent<Text>();
                _corpseDistanceText.raycastTarget = false;
                _corpseDistanceText.maskable = true;
                _corpseDistanceText.alignment = TextAnchor.MiddleCenter;

                // Font (fallback to built-in LegacyRuntime)
                if (corpseDistanceFont == null)
                    corpseDistanceFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

                _corpseDistanceText.font = corpseDistanceFont;
                _corpseDistanceText.fontSize = corpseDistanceFontSize;
                _corpseDistanceText.color = corpseDistanceColor;
                _corpseDistanceText.text = "";

                // 1px outline for readability (snow/bright maps)
                var outline = txtObj.GetComponent<Outline>();
                if (corpseDistanceOutline)
                {
                    if (outline == null) outline = txtObj.AddComponent<Outline>();
                    outline.effectColor = corpseDistanceOutlineColor;
                    float px = Mathf.Max(0f, corpseDistanceOutlinePixels);
                    outline.effectDistance = new Vector2(px, -px);
                    outline.useGraphicAlpha = true;
                }
                else
                {
                    if (outline != null) Destroy(outline);
                }

                _corpseDistanceRect = _corpseDistanceText.rectTransform;
                _corpseDistanceRect.anchorMin = new Vector2(0.5f, 0.5f);
                _corpseDistanceRect.anchorMax = new Vector2(0.5f, 0.5f);
                _corpseDistanceRect.pivot = new Vector2(0.5f, 0.5f);
                _corpseDistanceRect.sizeDelta = new Vector2(70f, 22f);
                _corpseDistanceRect.anchoredPosition = Vector2.zero;

                txtObj.SetActive(false);
            }
            else
            {
                // keep inspector tweaks live
                if (_corpseDistanceText != null)
                {
                    if (corpseDistanceFont == null)
                        corpseDistanceFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

                    _corpseDistanceText.font = corpseDistanceFont;
                    _corpseDistanceText.fontSize = corpseDistanceFontSize;
                    _corpseDistanceText.color = corpseDistanceColor;

                    var outline = _corpseDistanceText.GetComponent<Outline>();
                    if (corpseDistanceOutline)
                    {
                        if (outline == null) outline = _corpseDistanceText.gameObject.AddComponent<Outline>();
                        outline.effectColor = corpseDistanceOutlineColor;
                        float px = Mathf.Max(0f, corpseDistanceOutlinePixels);
                        outline.effectDistance = new Vector2(px, -px);
                        outline.useGraphicAlpha = true;
                    }
                    else
                    {
                        if (outline != null) Destroy(outline);
                    }
                }
            }

            // Keep UI below frame (arrow/icon/text) and frame on top
            if (_corpseIcon != null) _corpseIcon.transform.SetAsLastSibling();
            if (_corpseArrow != null) _corpseArrow.transform.SetAsLastSibling();
            if (_corpseDistanceRect != null) _corpseDistanceRect.transform.SetAsLastSibling();
            if (playerArrow != null) playerArrow.transform.SetAsLastSibling();
            if (_frameBase != null) _frameBase.transform.SetAsLastSibling();

            // Resize handle (topmost)
            if (enableResizeHandle && _minimapRoot != null)
            {
                Transform existing = _minimapRoot.Find("ResizeHandle");
                if (existing == null)
                {
                    GameObject handleObj = new GameObject("ResizeHandle");
                    handleObj.transform.SetParent(_minimapRoot, false);

                    var img = handleObj.AddComponent<Image>();
                    img.raycastTarget = true;
                    img.sprite = resizeHandleSprite;
                    img.color = Color.white;

                    RectTransform rt = img.rectTransform;

                    Vector2 a = new Vector2(
                        Mathf.Clamp01(resizeHandleAnchor.x),
                        Mathf.Clamp01(resizeHandleAnchor.y)
                    );

                    rt.anchorMin = a;
                    rt.anchorMax = a;
                    rt.pivot = a;
                    rt.sizeDelta = new Vector2(resizeHandleSize, resizeHandleSize);
                    rt.anchoredPosition = resizeHandleOffset;

                    bool isBottomLeft = (a.x <= 0.001f && a.y <= 0.001f);

                    var handle = handleObj.AddComponent<MinimapResizeHandle>();
                    handle.Init(_minimapRoot, resizeMin, resizeMax, resizeScalePerPixel, isBottomLeft);

                    handleObj.transform.SetAsLastSibling();
                }
                else
                {
                    existing.SetAsLastSibling();
                }
            }
        }


        void EnsureRenderTexture()
        {
            int size = Mathf.Clamp(renderTextureSize, 64, 2048);

            bool needsNew =
                _renderTexture == null ||
                !_renderTexture.IsCreated() ||
                _renderTexture.width != size ||
                _renderTexture.height != size;

            if (needsNew)
            {
                if (_renderTexture != null)
                {
                    _renderTexture.Release();
                    Destroy(_renderTexture);
                }

                _renderTexture = new RenderTexture(size, size, 16, RenderTextureFormat.ARGB32)
                {
                    name = "MinimapRenderTexture",
                    useMipMap = false,
                    autoGenerateMips = false
                };
                _renderTexture.Create();
            }

            if (minimapCamera)
                minimapCamera.targetTexture = _renderTexture;

            if (minimapImage)
                minimapImage.texture = _renderTexture;
        }

        bool UpdateZoom()
        {
            if (!allowScrollWheelZoom) return false;
            if (_scrollWheelAction == null) return false;

            if (requirePointerHoverForScrollZoom && !IsPointerOverMinimap)
                return false;

            float scrollDelta = _scrollWheelAction.ReadValue<Vector2>().y;
            if (Mathf.Abs(scrollDelta) < 0.001f) return false;

            float t = 0f;
            float denom = Mathf.Max(0.0001f, zoomSpeedRamp);
            t = Mathf.Clamp01((zoom - slowZoomBelow) / denom);

            if (smoothZoomSpeedCurve)
            {
                t = t * t * (3f - 2f * t);
            }

            float effectiveSpeed = Mathf.Lerp(minZoomSpeed, zoomSpeed, t);

            float old = zoom;
            zoom = Mathf.Clamp(zoom - scrollDelta * effectiveSpeed, minZoom, maxZoom);

            return !Mathf.Approximately(old, zoom);
        }

        void UpdateArrow()
        {
            if (!playerArrow || !target || !minimapCamera || minimapImage == null) return;

            bool isPanning = _panXZ.sqrMagnitude > (panHideEpsilon * panHideEpsilon);
            if (hideArrowWhilePanning)
            {
                if (playerArrow.gameObject.activeSelf == isPanning)
                    playerArrow.gameObject.SetActive(!isPanning);

                if (isPanning) return;
            }
            else
            {
                if (!playerArrow.gameObject.activeSelf)
                    playerArrow.gameObject.SetActive(true);
            }

            Vector3 camPos = minimapCamera.transform.position;
            Vector3 playerPos = target.position;

            Vector3 deltaWorld = new Vector3(playerPos.x - camPos.x, 0f, playerPos.z - camPos.z);

            Vector3 right = MinimapCameraRight;
            Vector3 up = MinimapCameraUp;

            float dxWorld = Vector3.Dot(deltaWorld, right);
            float dyWorld = Vector3.Dot(deltaWorld, up);

            float ortho = minimapCamera.orthographicSize;
            float rectH = minimapImage.rectTransform.rect.height;

            if (ortho > 0.0001f && rectH > 0.0001f)
            {
                float uiUnitsPerWorld = rectH / (2f * ortho);
                playerArrow.anchoredPosition = new Vector2(dxWorld, dyWorld) * uiUnitsPerWorld;
            }
            else
            {
                playerArrow.anchoredPosition = Vector2.zero;
            }

            Transform rotationSource = rotationTarget != null ? rotationTarget : target;
            float yaw = rotationSource.eulerAngles.y;
            playerArrow.localRotation = Quaternion.Euler(0f, 0f, -yaw + rotationYawOffset);
        }

        // -------------------------
        // Corpse UI update
        // -------------------------
        private void UpdateCorpseMarkerUI()
        {
            if (minimapImage == null || minimapCamera == null) return;

            // Keep sprite assignments live if you change in inspector
            if (_corpseIcon != null)
            {
                var img = _corpseIcon.GetComponent<Image>();
                if (img != null)
                {
                    img.sprite = corpseSprite;
                    img.color = corpseIconColor;
                }
                _corpseIcon.sizeDelta = new Vector2(corpseIconSize, corpseIconSize);
            }

            if (_corpseArrow != null)
            {
                var img = _corpseArrow.GetComponent<Image>();
                if (img != null)
                {
                    img.sprite = corpseDirectionArrowSprite;
                    img.color = corpseArrowColor;
                }
                _corpseArrow.sizeDelta = new Vector2(corpseArrowSize, corpseArrowSize);
            }

            if (_corpseDistanceText != null)
            {
                if (corpseDistanceFont == null)
                    corpseDistanceFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

                _corpseDistanceText.font = corpseDistanceFont;
                _corpseDistanceText.fontSize = corpseDistanceFontSize;
                _corpseDistanceText.color = corpseDistanceColor;
            }

            // Resolve lifecycle if we didn't yet (late spawn order, etc.)
            if (_lifeCycle == null && target != null)
                _lifeCycle = target.GetComponent<PlayerLifeCycle>();

            // No lifecycle or no sprites -> hide
            if (_lifeCycle == null || corpseDirectionArrowSprite == null)
            {
                if (_corpseDistanceText != null) _corpseDistanceText.text = "";
                SetCorpseUIVisible(false, false);
                return;
            }

            Vector3 corpsePos;

            // Prefer server-backed info when running as host (works today)
            if (_lifeCycle.HasCorpse)
            {
                corpsePos = _lifeCycle.CorpsePosition;
            }
            else
            {
                // Dedicated client: find OUR corpse in the scene and use its world position
                if (!TryGetLocalPlayersCorpsePosition(out corpsePos))
                {
                    if (_corpseDistanceText != null) _corpseDistanceText.text = "";
                    SetCorpseUIVisible(false, false);
                    return;
                }
            }

            // Compute corpse position in minimap UI space (same method as player arrow)
            Vector3 camPos = minimapCamera.transform.position;
            Vector3 deltaWorld = new Vector3(corpsePos.x - camPos.x, 0f, corpsePos.z - camPos.z);

            Vector3 right = MinimapCameraRight;
            Vector3 up = MinimapCameraUp;

            float dxWorld = Vector3.Dot(deltaWorld, right);
            float dyWorld = Vector3.Dot(deltaWorld, up);

            float ortho = minimapCamera.orthographicSize;
            Rect rect = minimapImage.rectTransform.rect;

            if (ortho <= 0.0001f || rect.height <= 0.0001f)
            {
                if (_corpseDistanceText != null) _corpseDistanceText.text = "";
                SetCorpseUIVisible(false, false);
                return;
            }

            float uiUnitsPerWorld = rect.height / (2f * ortho);
            Vector2 corpseUI = new Vector2(dxWorld, dyWorld) * uiUnitsPerWorld;

            float halfW = rect.width * 0.5f;
            float halfH = rect.height * 0.5f;

            bool isPanning = _panXZ.sqrMagnitude > (panHideEpsilon * panHideEpsilon);
            if (hideArrowWhilePanning && isPanning)
            {
                if (_corpseDistanceText != null) _corpseDistanceText.text = "";
                SetCorpseUIVisible(false, false);
                return;
            }

            bool onMap = Mathf.Abs(corpseUI.x) <= halfW && Mathf.Abs(corpseUI.y) <= halfH;

            // Corpse icon rules
            bool showIcon = corpseSprite != null && (onMap || clampCorpseIconToEdgeWhenOffMap);
            bool showArrow = true;

            if (corpseArrowOnlyWhenOffMap)
                showArrow = !onMap; // optional behavior

            // Icon position
            if (_corpseIcon != null)
            {
                if (showIcon)
                {
                    Vector2 iconPos = corpseUI;

                    if (!onMap && clampCorpseIconToEdgeWhenOffMap)
                    {
                        float padW = Mathf.Max(0f, halfW - corpseEdgePadding);
                        float padH = Mathf.Max(0f, halfH - corpseEdgePadding);
                        iconPos = ClampToRectEdge(corpseUI, padW, padH);
                    }

                    _corpseIcon.anchoredPosition = iconPos;
                }
            }

            // Arrow rotation + optional offset from center toward corpse
            if (_corpseArrow != null)
            {
                if (showArrow)
                {
                    Vector2 dir = corpseUI;

                    // Deadzone so the arrow doesn't flicker when you're basically on the corpse
                    if (dir.magnitude <= corpseArrowDeadzonePixels)
                    {
                        showArrow = false;
                        if (_corpseDistanceText != null) _corpseDistanceText.text = "";
                    }
                    else
                    {
                        dir.Normalize();

                        // Rotate (assumes arrow sprite points UP)
                        float ang = Vector2.SignedAngle(Vector2.up, dir);
                        _corpseArrow.localRotation = Quaternion.Euler(0f, 0f, ang);

                        // Offset: 0 = center, 1 = near edge
                        float maxR = Mathf.Max(
                            0f,
                            Mathf.Min(halfW, halfH) - corpseArrowEdgePadding
                        );

                        float r = corpseArrowOffset01 * maxR;
                        _corpseArrow.anchoredPosition = dir * r;

                        // --- Distance label (compute + position between center and arrow, in one place) ---
                        if (_corpseDistanceText != null && _corpseDistanceRect != null)
                        {
                            if (showCorpseDistanceLabel)
                            {
                                Vector3 a = (target != null) ? target.position : Vector3.zero;
                                Vector3 b = corpsePos;

                                float dist =
                                    corpseDistanceFlatXZ
                                        ? Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z))
                                        : Vector3.Distance(a, b);

                                int roundTo = Mathf.Max(1, corpseDistanceRoundTo);
                                int meters = Mathf.RoundToInt(dist / roundTo) * roundTo;

                                _corpseDistanceText.text = $"{meters}m";

                                // 0=center, 1=on arrow
                                Vector2 arrowPos = _corpseArrow.anchoredPosition;
                                Vector2 labelPos = Vector2.Lerp(Vector2.zero, arrowPos, corpseDistanceAlongArrow01);

                                _corpseDistanceRect.anchoredPosition = labelPos + corpseDistanceLabelOffset;
                            }
                            else
                            {
                                _corpseDistanceText.text = "";
                            }
                        }
                    }
                }
                else
                {
                    if (_corpseDistanceText != null) _corpseDistanceText.text = "";
                }
            }

            SetCorpseUIVisible(showIcon, showArrow);
        }

        private bool TryGetLocalPlayersCorpsePosition(out Vector3 pos)
        {
            pos = default;

            if (target == null) return false;

            // If we have a cached corpse transform and it’s still valid, use it.
            if (_cachedCorpse != null)
            {
                pos = _cachedCorpse.position;
                return true;
            }

            // Scan at most twice per second
            if (Time.unscaledTime < _nextCorpseScanTime)
                return false;

            _nextCorpseScanTime = Time.unscaledTime + 0.5f;

            // You’ll need whatever “owner id” your CorpseMarker stores.
            // Common options:
            // - SourcePlayerNetId (NetworkObjectId of the player who died)
            // - OwnerClientId
            //
            // Example assumes CorpseMarker has SourcePlayerNetId (ulong).
            var playerNo = target.GetComponent<Unity.Netcode.NetworkObject>();
            if (playerNo == null) return false;

            ulong myPlayerNetObjId = playerNo.NetworkObjectId;

            var corpses = UnityEngine.Object.FindObjectsByType<CorpseMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < corpses.Length; i++)
            {
                var c = corpses[i];
                if (c == null) continue;

                // Match “this corpse belongs to me”
                if (c.SourcePlayerNetId.Value == myPlayerNetObjId)
                {
                    _cachedCorpse = c.transform;
                    pos = _cachedCorpse.position;
                    return true;
                }
            }

            return false;
        }


        private void SetCorpseUIVisible(bool icon, bool arrow)
        {
            if (_corpseIcon != null && _corpseIcon.gameObject.activeSelf != icon)
                _corpseIcon.gameObject.SetActive(icon);

            if (_corpseArrow != null && _corpseArrow.gameObject.activeSelf != arrow)
                _corpseArrow.gameObject.SetActive(arrow);

            bool showLabel = showCorpseDistanceLabel && arrow;
            if (_corpseDistanceRect != null && _corpseDistanceRect.gameObject.activeSelf != showLabel)
                _corpseDistanceRect.gameObject.SetActive(showLabel);
        }

        private static Vector2 ClampToRectEdge(Vector2 p, float halfW, float halfH)
        {
            // Clamp a direction ray from origin to the rectangle bounds, preserving angle.
            float ax = Mathf.Abs(p.x);
            float ay = Mathf.Abs(p.y);

            if (ax < 0.0001f && ay < 0.0001f)
                return Vector2.zero;

            float sx = (ax > 0.0001f) ? (halfW / ax) : float.PositiveInfinity;
            float sy = (ay > 0.0001f) ? (halfH / ay) : float.PositiveInfinity;

            float s = Mathf.Min(sx, sy);
            return p * s;
        }

        bool ComputePointerOverMinimap()
        {
            if (minimapImage == null) return false;

            Vector2 pointerPos;
            if (Pointer.current != null)
                pointerPos = Pointer.current.position.ReadValue();
            else if (Mouse.current != null)
                pointerPos = Mouse.current.position.ReadValue();
            else
                return false;

            Camera uiCamera = null;
            if (minimapCanvas != null && minimapCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
                uiCamera = minimapCanvas.worldCamera;

            return RectTransformUtility.RectangleContainsScreenPoint(minimapImage.rectTransform, pointerPos, uiCamera);
        }

        void ConfigureAdditionalCameraData()
        {
            if (!minimapCamera) return;

            var data = minimapCamera.GetComponent<UniversalAdditionalCameraData>();
            if (data == null)
                data = minimapCamera.gameObject.AddComponent<UniversalAdditionalCameraData>();

            if (minimapUrpRendererIndex >= 0)
                data.SetRenderer(minimapUrpRendererIndex);

            data.renderPostProcessing = enablePostProcessing;

            if (ignorePostProcessingVolumes)
            {
                data.volumeLayerMask = 0;
                data.volumeTrigger = null;
            }

            data.renderShadows = false;
        }

        // URP/SRP camera hooks for fog control.
        void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera != minimapCamera) return;
            if (!disableFogForMinimap) return;

            _cachedFogEnabled = RenderSettings.fog;
            _fogStateCached = true;
            RenderSettings.fog = false;
        }

        void OnEndCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera != minimapCamera) return;
            if (!_fogStateCached) return;

            RenderSettings.fog = _cachedFogEnabled;
            _fogStateCached = false;
        }

        // --- Pan API used by MinimapPanDrag ---
        public float MinimapOrthoSize => minimapCamera ? minimapCamera.orthographicSize : 0f;

        public Vector3 MinimapCameraRight
        {
            get
            {
                if (!minimapCamera) return Vector3.right;
                var r = minimapCamera.transform.right;
                r.y = 0f;
                return r.sqrMagnitude > 1e-6f ? r.normalized : Vector3.right;
            }
        }

        public Vector3 MinimapCameraUp
        {
            get
            {
                if (!minimapCamera) return Vector3.forward;
                var u = minimapCamera.transform.up;
                u.y = 0f;
                return u.sqrMagnitude > 1e-6f ? u.normalized : Vector3.forward;
            }
        }

        public void AddPanWorld(Vector2 deltaXZ, float clampMax)
        {
            _panXZ += deltaXZ;

            float max = Mathf.Max(0f, clampMax);
            if (_panXZ.magnitude > max)
                _panXZ = _panXZ.normalized * max;

            RequestRenderNow();
        }

        public void ResetPan()
        {
            if (_panXZ == Vector2.zero) return;
            _panXZ = Vector2.zero;
            RequestRenderNow();
        }

        static Transform FindChildByName(Transform root, string childName)
        {
            if (root == null || string.IsNullOrWhiteSpace(childName)) return null;

            foreach (Transform child in root)
            {
                if (child.name == childName)
                    return child;

                Transform match = FindChildByName(child, childName);
                if (match != null)
                    return match;
            }

            return null;
        }
    }
}

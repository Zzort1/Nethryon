using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Riviana.Client.Targeting
{
    [DisallowMultipleComponent]
    public sealed class TargetableVisuals : MonoBehaviour
    {
        [Header("Outline (Screen-space URP feature)")]
        [SerializeField] private bool useOutlineGlow = true;

        [Tooltip("Rendering layer bit used by TargetOutlineFeature to filter outlined renderers.")]
        [SerializeField] private int outlineRenderingLayerBit = 23; // must match feature mask bit

        [Header("Hover/Select")]
        [SerializeField] private float hoverBrightMultiplier = 1.6f;
        [SerializeField] private float hoverDimMultiplier = 0.6f;
        [SerializeField] private float hoverFadeSeconds = 0.4f;
        [SerializeField] private float selectedMultiplier = 0.75f;

        [Header("Adaptive Outline Thickness (per-object)")]
        [SerializeField] private bool adaptiveThickness = true;

        [Tooltip("Outline thickness as a fraction of the target's projected screen height (e.g. 0.012 = 1.2%).")]
        [Range(0.001f, 0.05f)]
        [SerializeField] private float thicknessScreenFraction = 0.012f;

        [Tooltip("Clamp in pixels (world-space independent).")]
        [SerializeField] private int minThicknessPx = 1;

        [Tooltip("Clamp in pixels (world-space independent).")]
        [SerializeField] private int maxThicknessPx = 12;

        [Tooltip("Used to normalize desiredPx into 0..1 (desired01 = desiredPx / baseThicknessPx).")]
        [SerializeField] private int baseThicknessPx = 8;

        [Tooltip("Higher = smoother/faster response to zoom changes.")]
        [Range(0f, 30f)]
        [SerializeField] private float thicknessLerpSpeed = 12f;

        [Tooltip("Selection outline thickness multiplier (1.5 = 50% thicker).")]
        [SerializeField, Range(1f, 3f)] private float selectedThicknessMultiplier = 1.5f;

        [Tooltip("Camera used for projection; if null uses Camera.main.")]
        [SerializeField] private Camera outlineCamera;

        [Header("Ground Indicator")]
        [SerializeField] private float ringRadius = 1.2f;
        [SerializeField] private float ringWidth = 0.08f;
        [SerializeField] private float arrowLength = 0.3f;
        [SerializeField] private float arrowWidth = 0.35f;
        [SerializeField] private float groundOffset = 0.03f;
        [SerializeField] private float colliderRadiusMultiplier = 1.2f;

        // Shader property IDs
        private static readonly int OutlineColorId = Shader.PropertyToID("_OutlineColor");
        private static readonly int OutlineThicknessId = Shader.PropertyToID("_OutlineThickness01");

        private Renderer[] _renderers;
        private MaterialPropertyBlock _mpb;

        private TargetIndicator _indicator;
        private Coroutine _hoverRoutine;

        private Color _relationColor = TargetingColorPalette.Default;
        private bool _isHovered;
        private bool _isSelected;

        // Outline state tracking
        private readonly List<(Renderer r, uint originalMask)> _savedMasks = new(32);
        private bool _outlined;

        // Smoothed per-object thickness scalar (0..1)
        private float _thickness01Smoothed;

        private uint OutlineLayerMask => 1u << Mathf.Clamp(outlineRenderingLayerBit, 0, 31);

        private void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
            _mpb = new MaterialPropertyBlock();
        }

        public void Configure(Color relationColor, LayerMask groundMask)
        {
            _relationColor = relationColor;

            EnsureIndicator();
            _indicator.Bind(transform);
            _indicator.Configure(
                ResolveIndicatorRadius(),
                ringWidth,
                arrowLength,
                arrowWidth,
                groundOffset,
                relationColor,
                groundMask);

            if (!outlineCamera)
                outlineCamera = Camera.main;

            // Safety for pooled/spawned objects
            SetOutlineGlow(Color.clear);
        }

        private void EnsureIndicator()
        {
            if (_indicator != null) return;

            var indicatorObj = new GameObject("TargetIndicator");
            indicatorObj.transform.SetParent(transform, false);
            indicatorObj.SetActive(false);
            _indicator = indicatorObj.AddComponent<TargetIndicator>();
        }

        public void SetHovered(bool hovered)
        {
            if (_isHovered == hovered) return;
            _isHovered = hovered;

            if (_hoverRoutine != null)
            {
                StopCoroutine(_hoverRoutine);
                _hoverRoutine = null;
            }

            if (_isSelected)
            {
                // Selection color remains; hover just affects selection if you choose.
                SetOutlineGlow(GetSelectedColor());
                return;
            }

            if (hovered)
            {
                // Turn on immediately with bright color, then fade to dim.
                SetOutlineGlow(GetHoverBrightColor());
                _hoverRoutine = StartCoroutine(HoverGlowRoutine());

                // Reset smoothing so thickness doesn't "remember" a previous value.
                _thickness01Smoothed = 0f;
                UpdateAndApplyThickness01(immediate: true);
            }
            else
            {
                SetOutlineGlow(Color.clear);
            }
        }

        public void SetSelected(bool selected)
        {
            if (_isSelected == selected) return;
            _isSelected = selected;

            if (_hoverRoutine != null)
            {
                StopCoroutine(_hoverRoutine);
                _hoverRoutine = null;
            }

            if (_indicator != null)
                _indicator.gameObject.SetActive(selected);

            if (selected)
            {
                SetOutlineGlow(GetSelectedColor());

                _thickness01Smoothed = 0f;
                UpdateAndApplyThickness01(immediate: true);
            }
            else
            {
                SetOutlineGlow(_isHovered ? GetHoverDimColor() : Color.clear);
            }
        }

        private IEnumerator HoverGlowRoutine()
        {
            Color bright = GetHoverBrightColor();
            Color dim = GetHoverDimColor();

            float elapsed = 0f;

            // Start bright immediately
            SetOutlineGlow(bright);

            while (elapsed < hoverFadeSeconds)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / hoverFadeSeconds);
                SetOutlineGlow(Color.Lerp(bright, dim, t));
                yield return null;
            }

            if (_isHovered && !_isSelected)
                SetOutlineGlow(dim);
        }

        private void Update()
        {
            if (!useOutlineGlow || !_outlined || !adaptiveThickness)
                return;

            UpdateAndApplyThickness01(immediate: false);
        }

        private Color GetHoverBrightColor() => _relationColor * hoverBrightMultiplier;
        private Color GetHoverDimColor() => _relationColor * hoverDimMultiplier;
        private Color GetSelectedColor() => _relationColor * selectedMultiplier;

        private void SetOutlineGlow(Color color)
        {
            if (!useOutlineGlow)
                return;

            bool enabled = color.a > 0.001f;

            SetOutlined(enabled);
            ApplyOutlineColor(color);

            if (enabled && adaptiveThickness)
            {
                // Ensure thickness is correct immediately when outline is enabled.
                UpdateAndApplyThickness01(immediate: true);
            }
            else if (!enabled)
            {
                // Clear thickness so re-enabling doesn't reuse stale values.
                _thickness01Smoothed = 0f;
                ApplyOutlineThickness01(0f);
            }
        }

        private void SetOutlined(bool enabled)
        {
            if (_renderers == null || _renderers.Length == 0)
                _renderers = GetComponentsInChildren<Renderer>(true);

            if (enabled && _outlined) return;
            if (!enabled && !_outlined) return;

            if (enabled)
            {
                _savedMasks.Clear();
                for (int i = 0; i < _renderers.Length; i++)
                {
                    var r = _renderers[i];
                    if (!r) continue;

                    _savedMasks.Add((r, r.renderingLayerMask));
                    r.renderingLayerMask |= OutlineLayerMask;
                }

                _outlined = true;
            }
            else
            {
                for (int i = 0; i < _savedMasks.Count; i++)
                {
                    var (r, original) = _savedMasks[i];
                    if (r) r.renderingLayerMask = original;
                }

                _savedMasks.Clear();
                _outlined = false;
            }
        }

        private void ApplyOutlineColor(Color outlineColor)
        {
            if (_renderers == null) return;

            for (int i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (!r) continue;

                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(OutlineColorId, outlineColor);
                r.SetPropertyBlock(_mpb);
            }
        }

        private void UpdateAndApplyThickness01(bool immediate)
        {
            if (!outlineCamera) outlineCamera = Camera.main;
            if (!outlineCamera) return;

            Bounds b = GetWorldBounds();
            if (b.size.sqrMagnitude < 0.0001f)
                return;

            float pixelHeight = Mathf.Max(1f, GetProjectedPixelHeight(b, outlineCamera));

            float desiredPx = Mathf.Clamp(pixelHeight * thicknessScreenFraction, minThicknessPx, maxThicknessPx);

            // Convert into 0..1 scalar relative to baseThicknessPx (this should match your GLOBAL max thickness)
            float desired01 = desiredPx / Mathf.Max(1f, baseThicknessPx);

            // Make SELECTED thicker by scaling the 0..1 fraction (not pixels)
            if (_isSelected)
                desired01 *= selectedThicknessMultiplier;

            desired01 = Mathf.Clamp01(desired01);

            if (immediate || _thickness01Smoothed <= 0.0001f)
                _thickness01Smoothed = desired01;
            else
                _thickness01Smoothed = Mathf.Lerp(_thickness01Smoothed, desired01, Time.deltaTime * thicknessLerpSpeed);

            ApplyOutlineThickness01(_thickness01Smoothed);
        }


        private void ApplyOutlineThickness01(float thickness01)
        {
            if (_renderers == null) return;

            for (int i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (!r) continue;

                r.GetPropertyBlock(_mpb);
                _mpb.SetFloat(OutlineThicknessId, thickness01);
                r.SetPropertyBlock(_mpb);
            }
        }

        private Bounds GetWorldBounds()
        {
            if (_renderers == null || _renderers.Length == 0)
                _renderers = GetComponentsInChildren<Renderer>(true);

            bool has = false;
            Bounds b = default;

            for (int i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (!r || !r.enabled) continue;

                if (!has) { b = r.bounds; has = true; }
                else b.Encapsulate(r.bounds);
            }

            return has ? b : new Bounds(transform.position, Vector3.one);
        }

        private static float GetProjectedPixelHeight(Bounds b, Camera cam)
        {
            Vector3 c = b.center;
            Vector3 e = b.extents;

            float minY = float.PositiveInfinity;
            float maxY = float.NegativeInfinity;

            AccumY(cam, c + new Vector3(-e.x, -e.y, -e.z), ref minY, ref maxY);
            AccumY(cam, c + new Vector3(-e.x, -e.y, e.z), ref minY, ref maxY);
            AccumY(cam, c + new Vector3(-e.x, e.y, -e.z), ref minY, ref maxY);
            AccumY(cam, c + new Vector3(-e.x, e.y, e.z), ref minY, ref maxY);
            AccumY(cam, c + new Vector3(e.x, -e.y, -e.z), ref minY, ref maxY);
            AccumY(cam, c + new Vector3(e.x, -e.y, e.z), ref minY, ref maxY);
            AccumY(cam, c + new Vector3(e.x, e.y, -e.z), ref minY, ref maxY);
            AccumY(cam, c + new Vector3(e.x, e.y, e.z), ref minY, ref maxY);

            if (!float.IsFinite(minY) || !float.IsFinite(maxY))
                return 1f;

            return Mathf.Max(1f, maxY - minY);
        }

        private static void AccumY(Camera cam, Vector3 world, ref float minY, ref float maxY)
        {
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z <= 0.01f) return; // behind camera
            minY = Mathf.Min(minY, sp.y);
            maxY = Mathf.Max(maxY, sp.y);
        }

        private float ResolveIndicatorRadius()
        {
            var capsule = GetComponentInChildren<CapsuleCollider>();
            if (capsule != null)
            {
                float scale = Mathf.Max(Mathf.Abs(capsule.transform.lossyScale.x), Mathf.Abs(capsule.transform.lossyScale.z));
                return capsule.radius * scale * colliderRadiusMultiplier;
            }

            var characterController = GetComponentInChildren<CharacterController>();
            if (characterController != null)
            {
                float scale = Mathf.Max(Mathf.Abs(characterController.transform.lossyScale.x), Mathf.Abs(characterController.transform.lossyScale.z));
                return characterController.radius * scale * colliderRadiusMultiplier;
            }

            return ringRadius;
        }

        private void OnDisable()
        {
            if (_hoverRoutine != null)
            {
                StopCoroutine(_hoverRoutine);
                _hoverRoutine = null;
            }

            if (_outlined)
                SetOutlined(false);

            ApplyOutlineColor(Color.clear);
            ApplyOutlineThickness01(0f);
            _thickness01Smoothed = 0f;
        }

        private void OnDestroy()
        {
            var manager = FindFirstObjectByType<TargetingManager>(FindObjectsInactive.Include);
            manager?.NotifyTargetDestroyed(this);
        }
    }
}

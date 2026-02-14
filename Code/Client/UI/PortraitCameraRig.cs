using System;
using UnityEngine;

namespace Riviana.Client.UI
{
    public sealed class PortraitCameraRig : MonoBehaviour
    {
        [Header("Studio")]
        [SerializeField] private PortraitStage.Studio studio = PortraitStage.Studio.Player;

        [Header("Render")]
        [SerializeField] private Vector2Int textureSize = new Vector2Int(256, 320);
        [SerializeField] private float fieldOfView = 7f;

        [Header("Framing")]
        [SerializeField] private float minDistance = 1f;
        [SerializeField] private float distanceScale = 2f;
        [SerializeField] private float heightScale = 1f;
        [SerializeField] private float lookHeightScale = 0f;
        [SerializeField] private float yawDegrees = 0f;

        [Header("Model Root Names")]
        [SerializeField] private string preferredModelRootName = "BaseModel";
        [SerializeField] private string fallbackModelRootName = "EnemyModel";

        [Header("Face/Head Anchor Names")]
        [SerializeField] private string preferredFaceName = "mixamorig:Head";
        [SerializeField] private string fallbackHeadName = "Head";

        [Header("Clone Stripping")]
        [SerializeField] private bool disableParticleSystems = true;
        [SerializeField] private bool keepAnimatorForIdle = true;

        [Header("Ghost Portrait")]
        [SerializeField, Range(0.05f, 1f)] private float ghostPortraitAlpha = 0.2f;
        [SerializeField] private bool ghostDepthWrite = true;
        [SerializeField] private bool ghostDisableShadows = true;

        [Header("Smoothing")]
        [SerializeField, Range(0f, 1f)] private float lookSmoothing = 0.12f;

        private Camera _camera;
        private RenderTexture _renderTexture;

        private Transform _stageRigRoot;
        private GameObject _cloneRoot;
        private Transform _faceAnchor;

        private Renderer[] _renderers;
        private Bounds _bounds;
        private bool _boundsValid;
        private Material[][] _originalMaterials;
        private Material[][] _opaqueMaterials;
        private Material[][] _ghostMaterials;
        private bool _forceOpaqueOriginals;

        // smoothing state
        private Vector3 _smoothedLookAt;
        private Vector3 _smoothedCamPos;
        private Vector3 _lookVel;
        private Vector3 _camVel;

        public RenderTexture RenderTexture => _renderTexture;

        public void SetStudio(PortraitStage.Studio s)
        {
            studio = s;
            // If already built, move rig root under correct studio.
            if (_stageRigRoot != null)
            {
                _stageRigRoot.SetParent(PortraitStage.GetRigsRoot(studio), worldPositionStays: false);
            }
        }

        /// <summary>Bind to a live unit root. Clones only the visual model into the chosen studio.</summary>
        public void Bind(Transform liveUnitRoot)
        {
            if (liveUnitRoot == null) return;

            PortraitStage.Ensure();
            EnsureStageRig();
            EnsureCamera();
            EnsureRenderTexture();

            RebuildClone(liveUnitRoot);
            CacheRenderers();
            CacheMaterials();
            RecomputeBounds(force: true);
            // CenterCloneOnStage();

            // Initialize smoothing to current to avoid first-frame snap
            if (_boundsValid)
            {
                _smoothedLookAt = _faceAnchor != null ? _faceAnchor.position : _bounds.center;
                _smoothedCamPos = _camera.transform.position;
                _lookVel = Vector3.zero;
                _camVel = Vector3.zero;
            }
        }

        /// <summary>
        /// Clears the portrait model but keeps camera + RT alive (no RT release warnings).
        /// Use this for deselect/unbind.
        /// </summary>
        public void Clear()
        {
            ClearGhostMaterials();
            ClearOpaqueMaterials();
            if (_cloneRoot != null)
            {
                Destroy(_cloneRoot);
                _cloneRoot = null;
            }

            _faceAnchor = null;
            _renderers = null;
            _originalMaterials = null;
            _opaqueMaterials = null;
            _ghostMaterials = null;
            _boundsValid = false;
            _forceOpaqueOriginals = false;
        }

        private void EnsureStageRig()
        {
            if (_stageRigRoot != null) return;

            var rigsRoot = PortraitStage.GetRigsRoot(studio);

            var rigObj = new GameObject($"{name}_StageRig");
            rigObj.hideFlags = HideFlags.DontSave;
            rigObj.layer = PortraitStage.PortraitLayer;

            rigObj.transform.SetParent(rigsRoot, false);
            rigObj.transform.localPosition = Vector3.zero;
            rigObj.transform.localRotation = Quaternion.identity;
            rigObj.transform.localScale = Vector3.one;

            _stageRigRoot = rigObj.transform;
        }

        private void EnsureCamera()
        {
            if (_camera != null) return;

            // Put camera on THIS GameObject (which should live in the stage hierarchy, not UI).
            _camera = gameObject.GetComponent<Camera>();
            if (_camera == null)
                _camera = gameObject.AddComponent<Camera>();

            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            _camera.fieldOfView = fieldOfView;
            _camera.nearClipPlane = 0.05f;
            _camera.farClipPlane = 10f;

            // Only render Portrait layer
            int layer = PortraitStage.PortraitLayer;
            _camera.cullingMask = (layer >= 0) ? (1 << layer) : ~0;

            _camera.tag = "Untagged";
            _camera.depth = -100;
            _camera.useOcclusionCulling = false;

            // Ensure no AudioListener nonsense
            var al = GetComponent<AudioListener>();
            if (al) Destroy(al);
        }

        private void EnsureRenderTexture()
        {
            if (_renderTexture != null) return;

            _renderTexture = new RenderTexture(textureSize.x, textureSize.y, 16, RenderTextureFormat.ARGB32)
            {
                name = $"{name}_PortraitRT"
            };
            _camera.targetTexture = _renderTexture;
        }

        private void RebuildClone(Transform liveUnitRoot)
        {
            // Destroy previous clone
            if (_cloneRoot != null)
            {
                Destroy(_cloneRoot);
                _cloneRoot = null;
                _faceAnchor = null;
                _renderers = null;
                _boundsValid = false;
            }

            Transform modelRoot =
                FindByName(liveUnitRoot, preferredModelRootName)
                ?? FindByName(liveUnitRoot, fallbackModelRootName)
                ?? FindSkinnedRoot(liveUnitRoot);

            if (modelRoot == null)
            {
                Debug.LogWarning($"[PortraitCameraRig] Could not locate model root under '{liveUnitRoot.name}'.");
                return;
            }

            _cloneRoot = Instantiate(modelRoot.gameObject, _stageRigRoot, false);
            _cloneRoot.name = $"{modelRoot.name}_PortraitClone";
            _cloneRoot.hideFlags = HideFlags.DontSave;

            _cloneRoot.transform.localPosition = Vector3.zero;
            _cloneRoot.transform.localRotation = Quaternion.Euler(0f, yawDegrees, 0f);
            _cloneRoot.transform.localScale = Vector3.one;

            if (!_cloneRoot.activeSelf) _cloneRoot.SetActive(true);

            // Force clone to Portrait layer
            int portraitLayer = PortraitStage.PortraitLayer;
            SetLayerRecursive(_cloneRoot.transform, portraitLayer);

            StripClone(_cloneRoot);
            ForcePortraitIdle(_cloneRoot);

            // Find face anchor in the clone (critical for head framing)
            _faceAnchor = ResolveHeadAnchor(_cloneRoot);
        }

        private Transform ResolveHeadAnchor(GameObject cloneRoot)
        {
            if (cloneRoot == null) return null;

            var animator = cloneRoot.GetComponentInChildren<Animator>(true);
            if (animator != null && animator.isHuman && animator.avatar != null)
            {
                var head = animator.GetBoneTransform(HumanBodyBones.Head);
                if (head != null) return head;
            }

            return FindByName(cloneRoot.transform, preferredFaceName)
                ?? FindByName(cloneRoot.transform, fallbackHeadName)
                ?? cloneRoot.transform;
        }

        private void StripClone(GameObject cloneRoot)
        {
            if (cloneRoot == null) return;

            var components = cloneRoot.GetComponentsInChildren<Component>(true);
            foreach (var c in components)
            {
                if (c == null) continue;
                if (c is Transform) continue;

                // Keep core rendering
                if (c is Renderer) continue;
                if (c is MeshFilter) continue;
                if (c is LODGroup) continue;

                // Animator: keep optionally
                if (c is Animator animator)
                {
                    if (!keepAnimatorForIdle)
                    {
                        Destroy(animator);
                        continue;
                    }

                    animator.applyRootMotion = false;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    continue;
                }

                // Particle systems: DO NOT deactivate their GameObject (may be the root).
                if (c is ParticleSystem ps)
                {
                    if (disableParticleSystems)
                    {
                        var emission = ps.emission;
                        emission.enabled = false;
                        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    }
                    continue;
                }

                // Also kill trails/lines which can look noisy in portrait
                if (c is TrailRenderer tr) { Destroy(tr); continue; }
                if (c is LineRenderer lr) { Destroy(lr); continue; }

                // Remove physics + audio
                if (c is Collider) { Destroy(c); continue; }
                if (c is Rigidbody) { Destroy(c); continue; }
                if (c is AudioSource) { Destroy(c); continue; }
                if (c is AudioListener) { Destroy(c); continue; }

                // Remove scripts (gameplay/network/etc.)
                if (c is MonoBehaviour) { Destroy(c); continue; }

                Destroy(c);
            }
        }

        private void ForcePortraitIdle(GameObject cloneRoot)
        {
            if (cloneRoot == null) return;

            var animators = cloneRoot.GetComponentsInChildren<Animator>(true);
            foreach (var a in animators)
            {
                if (a == null) continue;

                a.applyRootMotion = false;
                a.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                // Force common locomotion params to idle
                SetFloatIfExists(a, "Speed", 0f);
                SetFloatIfExists(a, "MoveSpeed", 0f);
                SetFloatIfExists(a, "Velocity", 0f);
                SetBoolIfExists(a, "IsMoving", false);

                // If your controller uses a blend tree with default 0.5, explicitly set it too:
                SetFloatIfExists(a, "Blend", 0f);

                a.Update(0f);
            }
        }

        private static void SetFloatIfExists(Animator a, string paramName, float value)
        {
            if (HasParam(a, paramName, AnimatorControllerParameterType.Float))
                a.SetFloat(paramName, value);
        }

        private static void SetBoolIfExists(Animator a, string paramName, bool value)
        {
            if (HasParam(a, paramName, AnimatorControllerParameterType.Bool))
                a.SetBool(paramName, value);
        }

        private static bool HasParam(Animator a, string paramName, AnimatorControllerParameterType type)
        {
            if (a == null) return false;
            var ps = a.parameters;
            for (int i = 0; i < ps.Length; i++)
                if (ps[i].type == type && ps[i].name == paramName)
                    return true;
            return false;
        }

        private void CacheRenderers()
        {
            if (_cloneRoot == null) return;
            _renderers = _cloneRoot.GetComponentsInChildren<Renderer>(true);
        }

        private void CacheMaterials()
        {
            if (_renderers == null) return;

            _originalMaterials = new Material[_renderers.Length][];
            _forceOpaqueOriginals = false;
            for (int i = 0; i < _renderers.Length; i++)
            {
                var renderer = _renderers[i];
                if (renderer == null)
                {
                    _originalMaterials[i] = null;
                    continue;
                }

                var originals = renderer.sharedMaterials;
                _originalMaterials[i] = originals;
                if (HasTransparentMaterial(originals))
                    _forceOpaqueOriginals = true;
            }

            ClearGhostMaterials();
            _ghostMaterials = null;
            ClearOpaqueMaterials();
            _opaqueMaterials = null;

            if (_forceOpaqueOriginals)
                BuildOpaqueMaterials();
        }

        public void SetGhostVisuals(bool isGhost, float? alphaOverride = null)
        {
            if (_renderers == null || _originalMaterials == null) return;

            if (!isGhost)
            {
                for (int i = 0; i < _renderers.Length; i++)
                {
                    var renderer = _renderers[i];
                    if (renderer == null) continue;
                    renderer.sharedMaterials = _forceOpaqueOriginals && _opaqueMaterials != null
                        ? _opaqueMaterials[i]
                        : _originalMaterials[i];
                    if (ghostDisableShadows)
                    {
                        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                        renderer.receiveShadows = true;
                    }
                }
                return;
            }

            float alpha = alphaOverride ?? ghostPortraitAlpha;

            if (_ghostMaterials == null)
            {
                _ghostMaterials = new Material[_renderers.Length][];
                for (int i = 0; i < _renderers.Length; i++)
                {
                    var renderer = _renderers[i];
                    if (renderer == null)
                    {
                        _ghostMaterials[i] = null;
                        continue;
                    }

                    var originals = _forceOpaqueOriginals && _opaqueMaterials != null
                        ? _opaqueMaterials[i]
                        : _originalMaterials[i];
                    if (originals == null)
                    {
                        _ghostMaterials[i] = null;
                        continue;
                    }

                    var ghostMats = new Material[originals.Length];
                    for (int j = 0; j < originals.Length; j++)
                    {
                        var original = originals[j];
                        if (original == null)
                        {
                            ghostMats[j] = null;
                            continue;
                        }

                        var ghostMat = new Material(original);
                        ApplyGhostMaterialOverrides(ghostMat, alpha);
                        ghostMats[j] = ghostMat;
                    }

                    _ghostMaterials[i] = ghostMats;
                }
            }

            for (int i = 0; i < _renderers.Length; i++)
            {
                var renderer = _renderers[i];
                if (renderer == null) continue;
                renderer.sharedMaterials = _ghostMaterials[i];
                if (ghostDisableShadows)
                {
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }
            }
        }

        private void ApplyGhostMaterialOverrides(Material ghostMaterial, float alpha)
        {
            if (ghostMaterial.HasProperty("_Surface"))
                ghostMaterial.SetFloat("_Surface", 1f);
            if (ghostMaterial.HasProperty("_Blend"))
                ghostMaterial.SetFloat("_Blend", 0f);
            if (ghostMaterial.HasProperty("_ZWrite"))
                ghostMaterial.SetFloat("_ZWrite", ghostDepthWrite ? 1f : 0f);
            if (ghostMaterial.HasProperty("_SrcBlend"))
                ghostMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (ghostMaterial.HasProperty("_DstBlend"))
                ghostMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (ghostMaterial.HasProperty("_AlphaClip"))
                ghostMaterial.SetFloat("_AlphaClip", 0f);

            ghostMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            ghostMaterial.SetOverrideTag("RenderType", "Transparent");
            ghostMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            ghostMaterial.DisableKeyword("_ALPHATEST_ON");

            if (ghostMaterial.HasProperty("_BaseColor"))
            {
                var color = ghostMaterial.GetColor("_BaseColor");
                color.a *= alpha;
                ghostMaterial.SetColor("_BaseColor", color);
            }

            if (ghostMaterial.HasProperty("_Color"))
            {
                var color = ghostMaterial.GetColor("_Color");
                color.a *= alpha;
                ghostMaterial.SetColor("_Color", color);
            }
        }

        private void BuildOpaqueMaterials()
        {
            if (_renderers == null || _originalMaterials == null) return;

            _opaqueMaterials = new Material[_renderers.Length][];
            for (int i = 0; i < _renderers.Length; i++)
            {
                var originals = _originalMaterials[i];
                if (originals == null)
                {
                    _opaqueMaterials[i] = null;
                    continue;
                }

                var opaqueSet = new Material[originals.Length];
                for (int j = 0; j < originals.Length; j++)
                {
                    var original = originals[j];
                    if (original == null)
                    {
                        opaqueSet[j] = null;
                        continue;
                    }

                    var opaqueMat = new Material(original);
                    ApplyOpaqueMaterialOverrides(opaqueMat);
                    opaqueSet[j] = opaqueMat;
                }

                _opaqueMaterials[i] = opaqueSet;
            }
        }

        private static bool HasTransparentMaterial(Material[] materials)
        {
            if (materials == null) return false;
            for (int i = 0; i < materials.Length; i++)
            {
                var material = materials[i];
                if (material == null) continue;

                if (material.renderQueue >= (int)UnityEngine.Rendering.RenderQueue.Transparent)
                    return true;
                if (material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"))
                    return true;
                if (material.HasProperty("_Surface") && material.GetFloat("_Surface") >= 0.5f)
                    return true;
                if (material.HasProperty("_Blend") && material.GetFloat("_Blend") > 0f)
                    return true;
            }
            return false;
        }

        private void ApplyOpaqueMaterialOverrides(Material opaqueMaterial)
        {
            if (opaqueMaterial.HasProperty("_Surface"))
                opaqueMaterial.SetFloat("_Surface", 0f);
            if (opaqueMaterial.HasProperty("_Blend"))
                opaqueMaterial.SetFloat("_Blend", 0f);
            if (opaqueMaterial.HasProperty("_ZWrite"))
                opaqueMaterial.SetFloat("_ZWrite", 1f);
            if (opaqueMaterial.HasProperty("_SrcBlend"))
                opaqueMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (opaqueMaterial.HasProperty("_DstBlend"))
                opaqueMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
            if (opaqueMaterial.HasProperty("_AlphaClip"))
                opaqueMaterial.SetFloat("_AlphaClip", 0f);

            opaqueMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
            opaqueMaterial.SetOverrideTag("RenderType", "Opaque");
            opaqueMaterial.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            opaqueMaterial.DisableKeyword("_ALPHATEST_ON");

            if (opaqueMaterial.HasProperty("_BaseColor"))
            {
                var color = opaqueMaterial.GetColor("_BaseColor");
                color.a = 1f;
                opaqueMaterial.SetColor("_BaseColor", color);
            }

            if (opaqueMaterial.HasProperty("_Color"))
            {
                var color = opaqueMaterial.GetColor("_Color");
                color.a = 1f;
                opaqueMaterial.SetColor("_Color", color);
            }
        }

        private void ClearGhostMaterials()
        {
            if (_ghostMaterials == null) return;

            for (int i = 0; i < _ghostMaterials.Length; i++)
            {
                var set = _ghostMaterials[i];
                if (set == null) continue;
                for (int j = 0; j < set.Length; j++)
                {
                    if (set[j] != null)
                        Destroy(set[j]);
                }
            }

            _ghostMaterials = null;
        }

        private void ClearOpaqueMaterials()
        {
            if (_opaqueMaterials == null) return;

            for (int i = 0; i < _opaqueMaterials.Length; i++)
            {
                var set = _opaqueMaterials[i];
                if (set == null) continue;
                for (int j = 0; j < set.Length; j++)
                {
                    if (set[j] != null)
                        Destroy(set[j]);
                }
            }

            _opaqueMaterials = null;
        }

        private void RecomputeBounds(bool force)
        {
            if (!force && _boundsValid) return;

            _boundsValid = false;

            if (_renderers == null || _renderers.Length == 0)
                return;

            if (_cloneRoot == null) return;

            Matrix4x4 rootWorldToLocal = _cloneRoot.transform.worldToLocalMatrix;
            bool hasBounds = false;
            Bounds localBounds = default;

            for (int i = 0; i < _renderers.Length; i++)
            {
                var renderer = _renderers[i];
                if (renderer == null) continue;

                if (!TryGetLocalBounds(renderer, out Bounds rendererLocalBounds))
                    continue;

                Matrix4x4 toRoot = rootWorldToLocal * renderer.transform.localToWorldMatrix;
                Bounds rootSpaceBounds = TransformBounds(toRoot, rendererLocalBounds);

                if (!hasBounds)
                {
                    localBounds = rootSpaceBounds;
                    hasBounds = true;
                }
                else
                {
                    localBounds.Encapsulate(rootSpaceBounds);
                }
            }

            if (!hasBounds) return;

            _bounds = TransformBounds(_cloneRoot.transform.localToWorldMatrix, localBounds);
            _boundsValid = true;
        }

        private static bool TryGetLocalBounds(Renderer renderer, out Bounds localBounds)
        {
            if (renderer is SkinnedMeshRenderer skinned)
            {
                localBounds = skinned.localBounds;
                return true;
            }

            if (renderer is MeshRenderer meshRenderer)
            {
                var filter = meshRenderer.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null)
                {
                    localBounds = filter.sharedMesh.bounds;
                    return true;
                }
            }

            localBounds = default;
            return false;
        }

        private static Bounds TransformBounds(Matrix4x4 matrix, Bounds bounds)
        {
            Vector3 center = matrix.MultiplyPoint3x4(bounds.center);
            Vector3 extents = bounds.extents;

            Vector3 axisX = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
            Vector3 axisY = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
            Vector3 axisZ = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));

            extents = new Vector3(
                Mathf.Abs(axisX.x) + Mathf.Abs(axisY.x) + Mathf.Abs(axisZ.x),
                Mathf.Abs(axisX.y) + Mathf.Abs(axisY.y) + Mathf.Abs(axisZ.y),
                Mathf.Abs(axisX.z) + Mathf.Abs(axisY.z) + Mathf.Abs(axisZ.z));

            return new Bounds(center, extents * 2f);
        }

        // REPLACED per your requested smoothing version
        private void LateUpdate()
        {
            if (_camera == null || _cloneRoot == null) return;

            if (_renderers == null || _renderers.Length == 0)
                CacheRenderers();

            // Only recompute if invalid (stable framing)
            if (!_boundsValid)
                RecomputeBounds(force: true);

            if (!_boundsValid)
                return;

            Vector3 center = _bounds.center;
            float height = Mathf.Max(0.01f, _bounds.extents.y);

            bool hasFaceAnchor = _faceAnchor != null;
            Vector3 rawLookAt = hasFaceAnchor ? _faceAnchor.position : center;
            if (!hasFaceAnchor)
                rawLookAt = Vector3.Lerp(center, rawLookAt, 0.85f);
            rawLookAt += Vector3.up * (height * (lookHeightScale * 0.10f));

            float distance = Mathf.Max(_bounds.extents.magnitude * distanceScale, minDistance);
            Vector3 rawCamPos = center + Vector3.forward * distance + Vector3.up * (height * heightScale);

            if (lookSmoothing <= 0f)
            {
                _camera.transform.position = rawCamPos;
                _camera.transform.LookAt(rawLookAt, Vector3.up);
                return;
            }

            float smoothTime = lookSmoothing;
            _smoothedLookAt = Vector3.SmoothDamp(_smoothedLookAt, rawLookAt, ref _lookVel, smoothTime, Mathf.Infinity, Time.unscaledDeltaTime);
            _smoothedCamPos = Vector3.SmoothDamp(_smoothedCamPos, rawCamPos, ref _camVel, smoothTime, Mathf.Infinity, Time.unscaledDeltaTime);

            _camera.transform.position = _smoothedCamPos;
            _camera.transform.LookAt(_smoothedLookAt, Vector3.up);
        }

        private void OnDisable() => Cleanup();
        private void OnDestroy() => Cleanup();

        private void Cleanup()
        {
            // Detach camera RT before releasing RT (prevents warning)
            if (_camera != null)
                _camera.targetTexture = null;

            ClearGhostMaterials();
            ClearOpaqueMaterials();

            if (_cloneRoot != null)
            {
                Destroy(_cloneRoot);
                _cloneRoot = null;
            }

            if (_stageRigRoot != null)
            {
                Destroy(_stageRigRoot.gameObject);
                _stageRigRoot = null;
            }

            if (_renderTexture != null)
            {
                _renderTexture.Release();
                Destroy(_renderTexture);
                _renderTexture = null;
            }
        }

        private static Transform FindByName(Transform root, string name)
        {
            if (root == null || string.IsNullOrWhiteSpace(name)) return null;

            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && string.Equals(t.name, name, StringComparison.Ordinal))
                    return t;
            }
            return null;
        }

        private static Transform FindSkinnedRoot(Transform root)
        {
            if (root == null) return null;
            var smr = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
            return smr != null ? smr.transform.root : null;
        }

        private static void SetLayerRecursive(Transform root, int layer)
        {
            if (root == null || layer < 0) return;

            root.gameObject.layer = layer;
            for (int i = 0; i < root.childCount; i++)
                SetLayerRecursive(root.GetChild(i), layer);
        }
    }
}

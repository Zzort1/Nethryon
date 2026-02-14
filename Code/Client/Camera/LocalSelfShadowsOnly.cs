using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;

[DisallowMultipleComponent]
public sealed class LocalSelfFade_WithShadowProxy : MonoBehaviour
{
    [Header("Proximity")]
    public Transform headOrCenter;

    [Header("Fade Band (meters)")]
    public float fadeStart = 1.0f;   // fully visible here
    public float fadeEnd = 0.10f;  // fully invisible here

    [Header("Smoothing")]
    public float alphaSmoothTime = 0.08f;

    [Header("Fade Property (Shader Graph)")]
    public bool preferSelfFadeProperty = true;
    public string selfFadePropertyName = "_SelfFade"; // SG property reference

    [Header("Optional fallback props")]
    public string optionalDitherProperty = "";  // e.g. _Cutoff/_Dither
    public bool trySmoothAlphaFade = false; // Transparent only

    [Header("Shadow Proxy")]
    [Tooltip("Auto-create ShadowsOnly duplicates that cast a solid shadow while fading.")]
    public bool autoCreateShadowProxies = true;

    [Tooltip("Material for shadow proxies (opaque URP/Lit, NO alpha clip). If empty, a safe URP/Lit Opaque will be created.")]
    public Material shadowProxyMaterial;

    [Tooltip("If you created your own proxy renderers, drag them here and turn off autoCreateShadowProxies.")]
    public Renderer[] manualProxyRenderers;

    [Tooltip("Ensure an opaque URP/Lit material exists for proxies if none assigned.")]
    public bool ensureOpaqueLitProxyMaterial = true;

    // --- internals ---
    Camera _cam;
    MaterialPropertyBlock _mpb;
    float _alphaCurrent = 1f, _alphaVel;

    Renderer[] _visible;
    ShadowCastingMode[] _origShadowCast;
    bool[] _origReceiveShadows;

    Renderer[] _proxies;
    bool _proxiesActive;

    // shader IDs
    int _idSelfFade = -1;
    static readonly int ID_Base = Shader.PropertyToID("_BaseColor");
    static readonly int ID_Col = Shader.PropertyToID("_Color");
    int _idOptDither = -1;

    void Awake()
    {
        _visible = GetComponentsInChildren<Renderer>(includeInactive: true);
        _origShadowCast = new ShadowCastingMode[_visible.Length];
        _origReceiveShadows = new bool[_visible.Length];

        for (int i = 0; i < _visible.Length; i++)
        {
            var r = _visible[i];
            _origShadowCast[i] = r ? r.shadowCastingMode : ShadowCastingMode.On;
            _origReceiveShadows[i] = r ? r.receiveShadows : true;
        }

        _mpb = new MaterialPropertyBlock();

        if (!string.IsNullOrEmpty(selfFadePropertyName))
            _idSelfFade = Shader.PropertyToID(selfFadePropertyName);
        if (!string.IsNullOrEmpty(optionalDitherProperty))
            _idOptDither = Shader.PropertyToID(optionalDitherProperty);

        // Ensure proxy material if none provided
        if (shadowProxyMaterial == null && ensureOpaqueLitProxyMaterial)
        {
            var sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh != null)
            {
                shadowProxyMaterial = new Material(sh) { name = "Auto_URP_Lit_Proxy_Opaque" };
                // Leave default: Opaque, no alpha clip → solid shadow caster pass
            }
        }

        _proxies = autoCreateShadowProxies ? CreateShadowProxies(_visible, shadowProxyMaterial)
                                           : manualProxyRenderers;

        SetProxiesEnabled(false);
    }

    void OnDisable()
    {
        for (int i = 0; i < _visible.Length; i++)
        {
            var r = _visible[i]; if (!r) continue;
            r.shadowCastingMode = _origShadowCast[i];
            r.receiveShadows = _origReceiveShadows[i];
            r.SetPropertyBlock(null);
            r.enabled = true;
        }

        SetProxiesEnabled(false);
        _proxiesActive = false;
        _alphaCurrent = 1f; _alphaVel = 0f;
    }

    void LateUpdate()
    {
        if (_cam == null) _cam = Camera.main;
        if (!_cam || headOrCenter == null) return;

        // 1) fade target 1..0 based on distance
        float d = Vector3.Distance(_cam.transform.position, headOrCenter.position);
        float target = Mathf.Clamp01(Mathf.InverseLerp(fadeEnd, fadeStart, d));
        _alphaCurrent = Mathf.SmoothDamp(_alphaCurrent, target, ref _alphaVel,
                                         alphaSmoothTime, Mathf.Infinity, Time.unscaledDeltaTime);

        // 2) write fade
        ApplyFadeToVisible(_alphaCurrent);

        // 3) shadow policy
        bool inFadeBand = _alphaCurrent < 0.999f;
        if (inFadeBand && !_proxiesActive)
        {
            SetVisibleShadowCasting(ShadowCastingMode.Off); // avoid dither in shadow pass
            SetVisibleReceiveShadows(false);                // avoid proxy shadow on the mesh
            SetProxiesEnabled(true);                        // solid env shadow from proxies
            _proxiesActive = true;
        }
        else if (!inFadeBand && _proxiesActive)
        {
            SetProxiesEnabled(false);
            RestoreVisibleShadowCasting();
            RestoreVisibleReceiveShadows();
            _proxiesActive = false;
        }
    }

    // --- fade writers ---
    void ApplyFadeToVisible(float a01)
    {
        for (int i = 0; i < _visible.Length; i++)
        {
            var r = _visible[i]; if (!r) continue;

            _mpb.Clear();
            bool set = false;

            if (_idSelfFade != -1 && RendererHasProp(r, _idSelfFade))
            {
                _mpb.SetFloat(_idSelfFade, a01);
                set = true;
            }
            else if (_idOptDither != -1 && RendererHasProp(r, _idOptDither))
            {
                _mpb.SetFloat(_idOptDither, 1f - a01);
                set = true;
            }
            else if (trySmoothAlphaFade)
            {
                if (RendererHasProp(r, ID_Base))
                { var c = GetSharedColor(r, ID_Base); c.a = a01; _mpb.SetColor(ID_Base, c); set = true; }
                else if (RendererHasProp(r, ID_Col))
                { var c = GetSharedColor(r, ID_Col); c.a = a01; _mpb.SetColor(ID_Col, c); set = true; }
            }

            if (set) r.SetPropertyBlock(_mpb);
        }
    }

    // --- shadow helpers ---
    void SetVisibleShadowCasting(ShadowCastingMode mode)
    {
        for (int i = 0; i < _visible.Length; i++)
        { var r = _visible[i]; if (r) r.shadowCastingMode = mode; }
    }
    void RestoreVisibleShadowCasting()
    {
        for (int i = 0; i < _visible.Length; i++)
        { var r = _visible[i]; if (r) r.shadowCastingMode = _origShadowCast[i]; }
    }
    void SetVisibleReceiveShadows(bool on)
    {
        for (int i = 0; i < _visible.Length; i++)
        { var r = _visible[i]; if (r) r.receiveShadows = on; }
    }
    void RestoreVisibleReceiveShadows()
    {
        for (int i = 0; i < _visible.Length; i++)
        { var r = _visible[i]; if (r) r.receiveShadows = _origReceiveShadows[i]; }
    }
    void SetProxiesEnabled(bool on)
    {
        if (_proxies == null) return;
        for (int i = 0; i < _proxies.Length; i++)
        { var r = _proxies[i]; if (r) r.enabled = on; }
    }

    // --- proxy creation ---
    static Renderer[] CreateShadowProxies(Renderer[] source, Material overrideMat)
    {
        if (source == null || source.Length == 0)
            return System.Array.Empty<Renderer>();

        var list = new List<Renderer>(source.Length);

        for (int i = 0; i < source.Length; i++)
        {
            var r = source[i]; if (!r) continue;
            int layer = r.gameObject.layer;

            if (r is SkinnedMeshRenderer smr)
            {
                var go = new GameObject(r.name + "_ShadowProxy");
                go.layer = layer;

                // Sibling of SMR (skinning drives pose)
                go.transform.SetParent(smr.transform.parent, worldPositionStays: false);
                go.transform.localPosition = smr.transform.localPosition;
                go.transform.localRotation = smr.transform.localRotation;
                go.transform.localScale = smr.transform.localScale;

                var ps = go.AddComponent<SkinnedMeshRenderer>();
                ps.sharedMesh = smr.sharedMesh;
                ps.bones = smr.bones;
                ps.rootBone = smr.rootBone;
                ps.updateWhenOffscreen = true;
                ps.localBounds = smr.localBounds;

                ps.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                ps.receiveShadows = false;
                ps.sharedMaterials = (overrideMat != null) ? new[] { overrideMat } : smr.sharedMaterials;

                list.Add(ps);
            }
            else if (r is MeshRenderer mr)
            {
                var mf = mr.GetComponent<MeshFilter>();
                if (!mf || !mf.sharedMesh) continue;

                var go = new GameObject(r.name + "_ShadowProxy");
                go.layer = layer;

                // CHILD of the visible MR → inherits motion 1:1
                go.transform.SetParent(mr.transform, worldPositionStays: false);
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one;

                var mf2 = go.AddComponent<MeshFilter>();
                mf2.sharedMesh = mf.sharedMesh;

                var mr2 = go.AddComponent<MeshRenderer>();
                mr2.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                mr2.receiveShadows = false;
                mr2.sharedMaterials = (overrideMat != null) ? new[] { overrideMat } : mr.sharedMaterials;

                list.Add(mr2);
            }
        }

        return list.ToArray();
    }

    // --- material helpers ---
    static bool RendererHasProp(Renderer r, int id)
    {
        var mats = r.sharedMaterials;
        for (int i = 0; i < mats.Length; i++) { var m = mats[i]; if (m && m.HasProperty(id)) return true; }
        return false;
    }
    static Color GetSharedColor(Renderer r, int id)
    {
        var mats = r.sharedMaterials;
        for (int i = 0; i < mats.Length; i++) { var m = mats[i]; if (m && m.HasProperty(id)) return m.GetColor(id); }
        return Color.white;
    }
}

using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Riviana.Client.UI
{
    public sealed class DamageTextFX : MonoBehaviour
    {
        [Header("Motion")]
        public float duration = 0.9f;
        public float riseDistance = 1.2f;
        public float arcAmplitude = 0.5f;   // sideways wobble amount
        public float arcFrequency = 2.5f;   // wobble speed
        public bool  faceCamera = true;

        [Header("Visuals")]
        public Color normalColor = Color.white;
        public Color critColor   = new Color(1f, 0.8f, 0.15f);
        public float startScale  = 1.0f;
        public float critScale   = 1.5f;

        TMP_Text _tmp;
        Vector3  _startPos;
        float    _t;
        bool     _isCrit;
        Camera   _cam;
        float    _duration;
        float    _riseDistance;
        float    _arcAmplitude;
        float    _arcFrequency;
        float    _scale;
        bool     _enableArc;
        bool     _faceCamera;
        bool     _enablePulse;
        float    _pulseScale;
        float    _pulseFrequency;

        void Awake()
        {
            _tmp = GetComponent<TMP_Text>();
            _duration = duration;
            _riseDistance = riseDistance;
            _arcAmplitude = arcAmplitude;
            _arcFrequency = arcFrequency;
            _scale = startScale;
            _enableArc = true;
            _faceCamera = faceCamera;
            _enablePulse = false;
            _pulseScale = 0f;
            _pulseFrequency = 1f;

            // Grab the main camera in this world (Host has one, headless server won't care)
            _cam = Camera.main;

            // clone font material per instance so depth tweaks don't stomp shared asset
            if (_tmp && _tmp.fontSharedMaterial)
            {
                var mat = new Material(_tmp.fontSharedMaterial);

                // Unity/TMP sometimes uses _ZTestMode, sometimes _ZTest
                int zTestProp = Shader.PropertyToID("_ZTestMode");
                if (!mat.HasProperty(zTestProp))
                    zTestProp = Shader.PropertyToID("_ZTest");

                if (mat.HasProperty(zTestProp))
                {
                    // Always render (don't get hidden behind enemies)
                    mat.SetInt(zTestProp, (int)CompareFunction.Always);
                }

                int zWriteProp = Shader.PropertyToID("_ZWrite");
                if (mat.HasProperty(zWriteProp))
                {
                    // don't write to depth
                    mat.SetInt(zWriteProp, 0);
                }

                // push this material late in render queue so it's nice and "UI over 3D"
                mat.renderQueue = 5000;

                _tmp.fontMaterial = mat;
            }
        }

        public void Initialize(float amount, bool isCrit, Vector3 worldPos)
        {
            if (!_tmp) _tmp = GetComponent<TextMeshPro>();
            if (!_cam) _cam = Camera.main;

            _startPos = worldPos;
            _isCrit = isCrit;
            _t = 0f;
            _duration = duration;
            _riseDistance = riseDistance;
            _arcAmplitude = arcAmplitude;
            _arcFrequency = arcFrequency;
            _enableArc = true;
            _faceCamera = faceCamera;
            _scale = isCrit ? critScale : startScale;

            if (_tmp)
            {
                _tmp.text = Mathf.RoundToInt(amount).ToString();
                _tmp.color = isCrit ? critColor : normalColor;
                _tmp.faceColor = _tmp.color;

                transform.localScale = Vector3.one * _scale;
            }

            // Make sure we actually spawn at the requested world position
            transform.position = worldPos;
        }

        public void InitializeText(
            string text,
            Color color,
            Vector3 worldPos,
            float durationOverride,
            float riseDistanceOverride,
            bool enableArc,
            bool faceCameraOverride,
            float scaleOverride = 1f,
            float arcAmplitudeOverride = 0f,
            float arcFrequencyOverride = 0f,
            bool enablePulse = false,
            float pulseScale = 0.03f,
            float pulseFrequency = 0.7f,
            Color? outlineColorOverride = null,
            float outlineWidthOverride = -1f)
        {
            if (!_tmp) _tmp = GetComponent<TextMeshPro>();
            if (!_cam) _cam = Camera.main;

            _startPos = worldPos;
            _isCrit = false;
            _t = 0f;
            _duration = durationOverride > 0f ? durationOverride : duration;
            _riseDistance = riseDistanceOverride > 0f ? riseDistanceOverride : riseDistance;
            _arcAmplitude = enableArc
                ? (arcAmplitudeOverride > 0f ? arcAmplitudeOverride : arcAmplitude)
                : 0f;
            _arcFrequency = arcFrequencyOverride > 0f ? arcFrequencyOverride : arcFrequency;
            _enableArc = enableArc;
            _faceCamera = faceCameraOverride;
            _scale = scaleOverride > 0f ? scaleOverride : startScale;
            _enablePulse = enablePulse;
            _pulseScale = Mathf.Max(0f, pulseScale);
            _pulseFrequency = Mathf.Max(0.01f, pulseFrequency);

            if (_tmp)
            {
                _tmp.text = text;
                _tmp.color = color;
                _tmp.faceColor = _tmp.color;
                if (outlineColorOverride.HasValue)
                {
                    _tmp.outlineColor = outlineColorOverride.Value;
                    if (_tmp.fontMaterial)
                    {
                        _tmp.fontMaterial.SetColor(ShaderUtilities.ID_OutlineColor, outlineColorOverride.Value);
                        _tmp.fontMaterial.EnableKeyword(ShaderUtilities.Keyword_Outline);
                    }
                }
                if (outlineWidthOverride >= 0f)
                {
                    _tmp.outlineWidth = outlineWidthOverride;
                    if (_tmp.fontMaterial)
                    {
                        _tmp.fontMaterial.SetFloat(ShaderUtilities.ID_OutlineWidth, outlineWidthOverride);
                        _tmp.fontMaterial.EnableKeyword(ShaderUtilities.Keyword_Outline);
                    }
                }
                transform.localScale = Vector3.one * _scale;
            }

            transform.position = worldPos;
        }

        void Update()
        {
            _t += Time.deltaTime;
            float u = _duration > 0f ? Mathf.Clamp01(_t / _duration) : 1f;

            // smooth upward rise
            float y = Mathf.Lerp(0f, _riseDistance, 1f - Mathf.Pow(1f - u, 2f));

            // fun sideways wobble
            Vector3 right = _cam ? _cam.transform.right : Vector3.right;
            float arc = 0f;
            if (_enableArc && _arcAmplitude > 0f)
            {
                arc = Mathf.Sin(u * Mathf.PI * 2f * _arcFrequency) * _arcAmplitude * (_isCrit ? 1.2f : 1f);
            }

            Vector3 pos = _startPos + Vector3.up * y + right * arc;
            transform.position = pos;

            if (_faceCamera && _cam)
            {
                // billboard toward camera
                transform.forward = _cam.transform.forward;
            }

            if (_enablePulse)
            {
                float pulse = 1f + Mathf.Sin(_t * Mathf.PI * 2f * _pulseFrequency) * _pulseScale;
                transform.localScale = Vector3.one * (_scale * pulse);
            }

            // fade out
            if (_tmp)
            {
                Color c = _tmp.color;
                c.a = 1f - u;
                _tmp.color = c;
            }

            // self-destruct
            if (_t >= _duration)
            {
                Destroy(gameObject);
            }
        }
    }
}

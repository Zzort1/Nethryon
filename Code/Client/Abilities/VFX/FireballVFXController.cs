using UnityEngine;

namespace Riviana.Client.VFX
{
    [DisallowMultipleComponent]
    public sealed class FireballVFXController : MonoBehaviour
    {
        [Header("Refs")]
        public Renderer coreRenderer;      // sphere with SG_Fireball_Core
        public TrailRenderer trail;        // ribbon trail with SG_Fire_Trail
        public Light glowLight;            // optional child light

        [Header("Core anim")]
        public float rotateSpeed = 240f;
        public float wobbleAmplitude = 0.03f;  // scale wobble
        public float wobbleHz = 7f;

        [Header("Emission")]
        public Color emissionColor = new Color(1.4f, 0.6f, 0.15f, 1f);
        public float emissionBase = 2.0f;
        public float emissionPulse = 1.75f;
        public float emissionPulseHz = 6f;

        [Header("Light")]
        public float lightBase = 2.5f;
        public float lightPulse = 2.0f;
        public float lightRange = 4.0f;

        MaterialPropertyBlock _mpb;
        int _idEmission = Shader.PropertyToID("_EmissionColor");
        int _idAge = Shader.PropertyToID("_Age");
        float _age;

        void Awake()
        {
            if (!coreRenderer) coreRenderer = GetComponentInChildren<Renderer>(true);
            if (!trail) trail = GetComponentInChildren<TrailRenderer>(true);
            if (!glowLight) glowLight = GetComponentInChildren<Light>(true);
            _mpb = new MaterialPropertyBlock();

            if (glowLight)
            {
                glowLight.color = new Color(1.0f, 0.55f, 0.1f, 1f);
                glowLight.range = lightRange;
            }
        }

        void OnEnable() => _age = 0f;

        void Update()
        {
            _age += Time.deltaTime;

            // Spin + squash-wobble
            transform.Rotate(0f, rotateSpeed * Time.deltaTime, 0f, Space.Self);
            float wobble = Mathf.Sin(_age * Mathf.PI * 2f * wobbleHz) * wobbleAmplitude;
            transform.localScale = Vector3.one * (1f + wobble);

            // Emission pulse into HDR (Bloom picks it up)
            if (coreRenderer)
            {
                float pulse = Mathf.Sin(_age * Mathf.PI * 2f * emissionPulseHz) * 0.5f + 0.5f;
                float intensity = emissionBase + emissionPulse * pulse;
                _mpb.Clear();
                _mpb.SetColor(_idEmission, emissionColor * intensity);
                _mpb.SetFloat(_idAge, _age); // if your SG uses it
                coreRenderer.SetPropertyBlock(_mpb);
            }

            if (glowLight)
            {
                float flicker = Mathf.PerlinNoise(_age * 7.1f, 0.3f); // 0..1
                glowLight.intensity = lightBase + lightPulse * flicker;
            }
        }
    }
}

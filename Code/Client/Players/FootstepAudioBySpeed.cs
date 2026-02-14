using UnityEngine;
using UnityEngine.Audio;
using Unity.Netcode;

namespace Riviana.Client.Audio
{
    [DisallowMultipleComponent]
    public sealed class FootstepAudioBySpeed : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private AudioMixerGroup mixerGroup;

        [Header("Clips (randomized)")]
        [SerializeField] private AudioClip[] footstepClips;

        [Header("Rigidbody (optional)")]
        [SerializeField] private Rigidbody rb;

        [Header("Grounded (hybrid)")]
        [Tooltip("We stay grounded for this long after a valid contact.")]
        [SerializeField] private float groundedGrace = 0.20f;

        [Tooltip("Minimum Y component of contact normal to count as ground.")]
        [SerializeField, Range(0f, 1f)] private float minGroundNormalY = 0.55f;

        [Tooltip("Fallback ground check for clients / non-physics motion.")]
        [SerializeField] private bool useRaycastFallback = true;

        [Tooltip("Ray origin lift above feet.")]
        [SerializeField] private float groundRayStartUp = 0.15f;

        [Tooltip("Ray length downward.")]
        [SerializeField] private float groundRayLength = 0.45f;

        [Tooltip("Sphere radius (more forgiving than a ray).")]
        [SerializeField] private float groundSphereRadius = 0.18f;

        [Header("Cadence (linear with speed)")]
        [Tooltip("Meters per step. Steps/sec = speed / strideMeters.")]
        [SerializeField] private float strideMeters = 1.65f;

        [Tooltip("Ignore tiny speeds (prevents micro jitter).")]
        [SerializeField] private float minSpeedToStep = 0.15f;

        [Header("Client speed smoothing (IMPORTANT)")]
        [Tooltip("Clamp transform-delta speed to this to avoid NetTransform spikes.")]
        [SerializeField] private float maxPlausibleSpeed = 12f;

        [Tooltip("Higher = snappier, lower = smoother (clients).")]
        [SerializeField] private float speedSmoothing = 12f;

        [Header("Optional spam clamps")]
        [Tooltip("Minimum time between steps (prevents machine-gun if speed spikes).")]
        [SerializeField] private float minStepInterval = 0.18f;

        [Tooltip("Max steps per frame (prevents catch-up bursts).")]
        [SerializeField] private int maxStepsPerFrame = 1;

        [Header("Volume & Pitch")]
        [SerializeField, Range(0f, 1f)] private float volume = 0.35f;
        [SerializeField] private float pitchJitter = 0.06f;

        [Header("3D Audio")]
        [SerializeField] private AudioRolloffMode rolloffMode = AudioRolloffMode.Logarithmic;
        [SerializeField] private float minDistance = 6f;
        [SerializeField] private float maxDistance = 80f;
        [SerializeField] private int priority = 140;

        [Tooltip("If false, the local owner will NOT hear their own footsteps.")]
        [SerializeField] private bool playForOwner = true;

        [Header("Debug")]
        [SerializeField] private bool debugEnabled = false;
        [SerializeField] private float debugEverySeconds = 0.5f;

        private NetworkObject _netObj;

        // grounded contact tracking
        private float _groundedUntil;
        private float _lastGroundContactTime;

        // speed tracking
        private Vector3 _lastPos;
        private bool _hasLastPos;
        private float _smoothedSpeed;

        // stepping
        private float _distanceSinceStep;
        private float _timeSinceStep;

        // debug throttle
        private float _nextDebug;

        private void Awake()
        {
            _netObj = GetComponentInParent<NetworkObject>();
            if (!rb) rb = GetComponentInParent<Rigidbody>();

            _lastPos = transform.position;
            _hasLastPos = true;

            if (debugEnabled)
                Debug.Log($"[Footsteps] Awake '{name}' rb={(rb ? rb.name : "NULL")} isOwner={(_netObj ? _netObj.IsOwner : false)}");
        }

        private void Update()
        {
            // Dedicated server: never play audio
            if (NetworkManager.Singleton != null &&
                NetworkManager.Singleton.IsServer &&
                !NetworkManager.Singleton.IsClient)
                return;

            if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsListening)
                return;

            if (!playForOwner && _netObj != null && _netObj.IsOwner)
                return;

            if (footstepClips == null || footstepClips.Length == 0)
                return;

            bool grounded = IsGroundedHybrid(out float sinceContact);
            float speed = GetHorizontalSpeedHybrid();

            if (!grounded || speed < minSpeedToStep)
            {
                _distanceSinceStep = 0f;
                _timeSinceStep = 0f;
                DebugThrottle($"[Footsteps] skip grounded={grounded} speed={speed:0.00} sinceContact={sinceContact:0.00}");
                return;
            }

            float stride = Mathf.Max(0.05f, strideMeters);

            _distanceSinceStep += speed * Time.deltaTime;
            _timeSinceStep += Time.deltaTime;

            int steps = 0;
            while (_distanceSinceStep >= stride)
            {
                if (_timeSinceStep < minStepInterval)
                    break;

                _distanceSinceStep -= stride;
                _timeSinceStep = 0f;

                PlayFootstep();
                steps++;

                if (steps >= Mathf.Max(1, maxStepsPerFrame))
                    break;
            }

            DebugThrottle($"[Footsteps] run grounded={grounded} speed={speed:0.00} stride={stride:0.00} dist={_distanceSinceStep:0.00}");
        }

        // ---------------- Grounded ----------------

        private bool IsGroundedHybrid(out float timeSinceContact)
        {
            timeSinceContact = Time.time - _lastGroundContactTime;

            // contact-based grounded
            if (Time.time <= _groundedUntil)
                return true;

            if (!useRaycastFallback)
                return false;

            // fallback cast (works even if client isn't generating collision callbacks reliably)
            Vector3 origin = transform.position + Vector3.up * groundRayStartUp;

            // SphereCast is more stable over uneven terrain than Raycast
            bool hit = Physics.SphereCast(
                origin,
                groundSphereRadius,
                Vector3.down,
                out _,
                groundRayLength,
                ~0,
                QueryTriggerInteraction.Ignore
            );

            return hit;
        }

        private void OnCollisionEnter(Collision c) => ProcessCollision(c);
        private void OnCollisionStay(Collision c) => ProcessCollision(c);

        private void ProcessCollision(Collision c)
        {
            for (int i = 0; i < c.contactCount; i++)
            {
                var contact = c.GetContact(i);
                if (contact.normal.y >= minGroundNormalY)
                {
                    _groundedUntil = Time.time + groundedGrace;
                    _lastGroundContactTime = Time.time;
                    return;
                }
            }
        }

        // ---------------- Speed ----------------

        private float GetHorizontalSpeedHybrid()
        {
            float raw;

            // If this instance is actually simulating physics (common on server/host), RB velocity is best.
            bool canTrustRb =
                rb != null &&
                !rb.isKinematic &&
                (NetworkManager.Singleton == null || NetworkManager.Singleton.IsServer);

            if (canTrustRb)
            {
                Vector3 v = rb.linearVelocity; // if needed: rb.velocity
                v.y = 0f;
                raw = v.magnitude;
                _smoothedSpeed = raw; // no need to smooth on server sim
                return _smoothedSpeed;
            }

            // Clients: use transform delta speed, with clamp + smoothing
            if (!_hasLastPos)
            {
                _lastPos = transform.position;
                _hasLastPos = true;
                return _smoothedSpeed;
            }

            Vector3 pos = transform.position;
            Vector3 delta = pos - _lastPos;
            delta.y = 0f;

            float dt = Mathf.Max(0.0001f, Time.deltaTime);
            raw = delta.magnitude / dt;

            _lastPos = pos;
            _hasLastPos = true;

            raw = Mathf.Min(raw, maxPlausibleSpeed);

            // exponential smoothing
            float a = 1f - Mathf.Exp(-speedSmoothing * Time.deltaTime);
            _smoothedSpeed = Mathf.Lerp(_smoothedSpeed, raw, a);

            return _smoothedSpeed;
        }

        // ---------------- Audio ----------------

        private void PlayFootstep()
        {
            var clip = footstepClips[Random.Range(0, footstepClips.Length)];
            if (!clip) return;

            float pitch = 1f + Random.Range(-pitchJitter, pitchJitter);
            PlayOneShot3D(clip, volume, pitch);

            DebugThrottle($"[Footsteps] PLAY clip={clip.name}");
        }

        private void PlayOneShot3D(AudioClip clip, float vol, float pitch)
        {
            var go = new GameObject($"OneShot_{clip.name}");
            go.transform.position = transform.position;

            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = vol;
            src.pitch = pitch;

            src.spatialBlend = 1f;
            src.rolloffMode = rolloffMode;
            src.minDistance = minDistance;
            src.maxDistance = maxDistance;
            src.priority = priority;

            src.dopplerLevel = 0f;
            src.spread = 0f;

            if (mixerGroup) src.outputAudioMixerGroup = mixerGroup;

            src.Play();
            Destroy(go, clip.length / Mathf.Max(0.01f, Mathf.Abs(pitch)));
        }

        private void DebugThrottle(string msg)
        {
            if (!debugEnabled) return;
            if (Time.time < _nextDebug) return;
            _nextDebug = Time.time + Mathf.Max(0.01f, debugEverySeconds);
           // Debug.Log(msg);
        }
    }
}

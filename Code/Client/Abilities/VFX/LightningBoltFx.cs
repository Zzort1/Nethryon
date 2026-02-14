using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Riviana.Client
{
    [RequireComponent(typeof(LineRenderer))]
    public class LightningBoltFx : MonoBehaviour
    {
        [Header("Endpoints")]
        public Transform startPoint;
        public Transform endPoint;

        [Header("Shape")]
        [Range(2, 128)] public int segments = 18;
        public float jaggedness = 0.6f;
        public float chaos = 0.5f;

        [Header("Forks")]
        [Range(0f, 1f)] public float forkChance = 0.25f;
        public int maxForks = 2;
        [Range(0.1f, 0.9f)] public float forkLengthMin = 0.3f;
        [Range(0.1f, 0.9f)] public float forkLengthMax = 0.6f;
        public float forkAngle = 25f;

        [Header("Timing")]
        [Tooltip("How many 'flashes' (on/off flickers) this bolt will render before despawning.")]
        public int flashes = 2;
        [Tooltip("Duration (seconds) of each visible flash burst.")]
        public float flashDuration = 0.06f;
        [Tooltip("Gap (seconds) between flashes (bolt hidden).")]
        public float flashGap = 0.03f;
        [Tooltip("Extra delay before despawn after last flash finishes.")]
        public float lifetimeAfterLastFlash = 0.05f;

        public enum DespawnMode { Disable, Destroy }

        [Header("Despawn")]
        [Tooltip("What to do when the bolt finishes. (We force-destroy anyway for safety in network action scenes.)")]
        public DespawnMode despawn = DespawnMode.Destroy;

        [Tooltip("Absolute hard kill in case something hangs.")]
        public float maxFailsafeLife = 2f;

        [Header("Width")]
        public float startWidth = 0.12f;
        public float endWidth = 0.02f;

        [Header("Follow / Attachment")]
        [Tooltip("If true, bolt start end will keep following the Transform each frame.")]
        public bool followStart = true;
        [Tooltip("If true, bolt end will keep following the Transform each frame.")]
        public bool followEnd = true;

        [Tooltip("Local offset from each endpoint (e.g. hand/chest). Applied in that endpoint's local space.")]
        public Vector3 startOffsetLocal = new Vector3(0f, 1.2f, 0f);
        public Vector3 endOffsetLocal = new Vector3(0f, 1.0f, 0f);

        [Tooltip("If true, we update line positions in WaitForEndOfFrame() to reduce visible lag.")]
        public bool followInLateFrame = true;

        [Header("Optional impact FX")]
        [Tooltip("Optional child/extra particle or burst you might spawn on impact. Not handled here, but left for editor workflows.")]
        public GameObject impactVfx;

        // --- internal state ---
        LineRenderer _lr;
        readonly List<LineRenderer> _forks = new();

        Material _instancedMat;
        int _colorPropId;

        float _strikeStartTime;
        bool _playing;

        // "Armed" means: endpoints have been assigned (either SetEndpoints or SetEndpointsWorld),
        // but we haven't actually started the flash coroutine yet. We wait until OnEnable
        // so that we don't accidentally fire during Instantiate() before fields are set.
        bool _armed;

        struct EndpointState
        {
            public Vector3 lastPos;
            public bool hasPrev;
        }

        EndpointState _startState, _endState;

        // ---------------------------------------------------------------------
        // Unity lifecycle
        // ---------------------------------------------------------------------
        void Awake()
        {
            _lr = GetComponent<LineRenderer>();
            _lr.useWorldSpace = true;
            _lr.textureMode = LineTextureMode.Tile;
            _lr.startWidth = startWidth;
            _lr.endWidth = endWidth;

            // Instance material so per-bolt alpha flicker doesn't stomp shared mat
            if (_lr.sharedMaterial != null)
            {
                _instancedMat = new Material(_lr.sharedMaterial);
                _lr.material = _instancedMat;
            }

            _colorPropId = Shader.PropertyToID("_BaseColor");
            if (!_lr.material.HasProperty(_colorPropId))
            {
                _colorPropId = Shader.PropertyToID("_Color");
            }
        }

        void OnEnable()
        {
            // If someone already called SetEndpoints*/armed us, and we have
            // valid cached start/end, we kick off the strike now.
            if (_armed && ReadyToStart())
            {
                PlayImmediate();
                _armed = false;
            }
        }

        void Update()
        {
            // failsafe kill if somehow never despawned
            if (_playing && (Time.time - _strikeStartTime) > maxFailsafeLife)
            {
                DespawnNow();
            }
        }

        // ---------------------------------------------------------------------
        // Public API: assign endpoints
        // ---------------------------------------------------------------------

        /// <summary>
        /// Called by gameplay (via ClientRpc) for sticky beams.
        /// startT/endT are usually the caster and target Transforms
        /// (their local clones on this client).
        /// We will keep following them while alive if followStart/followEnd are true.
        /// </summary>
        public void SetEndpoints(Transform a, Transform b)
        {
            startPoint = a;
            endPoint = b;

            _startState.hasPrev = false;
            _endState.hasPrev = false;

            if (a != null)
            {
                _startState.lastPos = a.TransformPoint(startOffsetLocal);
                _startState.hasPrev = true;
            }
            if (b != null)
            {
                _endState.lastPos = b.TransformPoint(endOffsetLocal);
                _endState.hasPrev = true;
            }

            // Snap visually right away so we don't get a single-frame flash at (0,0,0)
            SnapLineImmediate(_startState.lastPos, _endState.lastPos);

            ArmAndMaybeStart();
        }

        /// <summary>
        /// Snapshot / network mode:
        /// We don't follow live Transforms. We just draw between two fixed world
        /// positions that the server told us. We'll later call PlayImmediate()
        /// to actually flash + despawn.
        /// </summary>
        public void SetEndpointsWorld(Vector3 startWorld, Vector3 endWorld)
        {
            // We are NOT tracking Transforms in this mode.
            startPoint = null;
            endPoint = null;

            // Cache these world positions so the bolt can jitter around them
            // and so PlayImmediate() can snap instantly.
            _startState.lastPos = startWorld;
            _startState.hasPrev = true;

            _endState.lastPos = endWorld;
            _endState.hasPrev = true;

            // Make sure we do not try to "follow" anything this frame.
            followStart = false;
            followEnd = false;

            // Snap the line renderer RIGHT NOW so there is no 1-frame flash
            // at the prefab's original position.
            SnapLineImmediate(startWorld, endWorld);
        }

        public void SetStartTransformAndEndWorld(Transform startT, Vector3 endWorld)
        {
            startPoint = startT;
            endPoint = null;

            _startState.hasPrev = false;
            _endState.hasPrev = true;
            _endState.lastPos = endWorld;

            followStart = true;   // follow player
            followEnd = false;  // freeze enemy at last known pos

            // Snap immediately to avoid a frame at (0,0,0)
            Vector3 startPos = startT != null
                ? startT.TransformPoint(startOffsetLocal)
                : transform.position;

            _startState.lastPos = startPos;
            _startState.hasPrev = true;

            SnapLineImmediate(startPos, endWorld);

            ArmAndMaybeStart();
        }


        /// <summary>
        /// Returns the last-known world position of the bolt start.
        /// Used for audio positioning.
        /// </summary>
        public Vector3 CurrentStartPos()
        {
            if (_startState.hasPrev)
                return _startState.lastPos;
            if (startPoint)
                return startPoint.TransformPoint(startOffsetLocal);
            return transform.position;
        }

        /// <summary>
        /// Returns the last-known world position of the bolt end.
        /// Used for audio positioning.
        /// </summary>
        public Vector3 CurrentEndPos()
        {
            if (_endState.hasPrev)
                return _endState.lastPos;
            if (endPoint)
                return endPoint.TransformPoint(endOffsetLocal);
            return transform.position;
        }

        // ---------------------------------------------------------------------
        // Internal helpers for init/start
        // ---------------------------------------------------------------------

        void ArmAndMaybeStart()
        {
            _armed = true;
            if (isActiveAndEnabled && ReadyToStart())
            {
                PlayImmediate();
                _armed = false;
            }
        }

        bool ReadyToStart()
        {
            // We consider ourselves "ready" if we have at least one valid
            // cached position for each endpoint (either from actual transforms
            // or from SetEndpointsWorld()).
            return (_startState.hasPrev || startPoint != null)
                && (_endState.hasPrev || endPoint != null);
        }

        void SnapLineImmediate(Vector3 a, Vector3 b)
        {
            if (_lr == null) _lr = GetComponent<LineRenderer>();
            if (_lr != null)
            {
                _lr.positionCount = 2;
                _lr.SetPosition(0, a);
                _lr.SetPosition(1, b);
                _lr.startWidth = startWidth;
                _lr.endWidth = endWidth;
            }
        }

        /// <summary>
        /// Fire the bolt *right now* on this client:
        /// - snaps the line to the cached endpoints
        /// - starts the flicker coroutine
        /// - schedules self-despawn
        /// This does NOT rely on _armed / OnEnable. It's for the snapshot
        /// mode when spawned from a ClientRpc.
        /// </summary>
        public void PlayImmediate()
        {
            StopAllCoroutines();

            _playing = true;
            _strikeStartTime = Time.time;

            // Figure out the endpoints we should start with.
            Vector3 a = _startState.hasPrev
                ? _startState.lastPos
                : (startPoint ? startPoint.TransformPoint(startOffsetLocal) : transform.position);

            Vector3 b = _endState.hasPrev
                ? _endState.lastPos
                : (endPoint ? endPoint.TransformPoint(endOffsetLocal) : transform.position);

            // Hard snap the line so there's no 1-frame pop from prefab origin.
            SnapLineImmediate(a, b);

            // Build fork renderers for this strike
            CreateForks();

            // Run the flash/jitter routine
            StartCoroutine(StrikeRoutine());

            // Hard kill safety even if StrikeRoutine dies early
            StartCoroutine(HardKillTimer(EstimatedLifeSeconds()));
        }

        IEnumerator StrikeRoutine()
        {
            int flashCount = Mathf.Max(1, flashes);

            for (int f = 0; f < flashCount; f++)
            {
                float t0 = Time.time;

                // Visible flash
                while (Time.time - t0 < flashDuration)
                {
                    // Update endpoints based on follow flags
                    GetCurrentEndpoints(out var a, out var b);

                    // Render main bolt + forks
                    RenderMainBolt(a, b);
                    RenderForks(a, b);

                    // Make sure it's visible (alpha 1)
                    SetAlpha(1f);

                    // Update either every normal frame or end-of-frame for slightly tighter follow
                    if (followInLateFrame)
                        yield return new WaitForEndOfFrame();
                    else
                        yield return null;
                }

                // Hide between flashes
                SetAlpha(0f);
                yield return new WaitForSeconds(flashGap);
            }

            // small tail before we fully despawn
            yield return new WaitForSeconds(lifetimeAfterLastFlash);

            DespawnNow();
        }

        float EstimatedLifeSeconds()
        {
            // Rough "total on + gaps + tail"
            int f = Mathf.Max(1, flashes);
            float flashesVisible = f * flashDuration;
            float gaps = (f - 1) * flashGap;
            float tail = lifetimeAfterLastFlash;
            float total = flashesVisible + gaps + tail;

            // safety clamp
            return Mathf.Max(0.05f, total);
        }

        IEnumerator HardKillTimer(float ttl)
        {
            // slight buffer in case of frame hiccups
            yield return new WaitForSeconds(ttl + 0.25f);

            if (this && gameObject)
                DespawnNow();
        }

        // ---------------------------------------------------------------------
        // Endpoint tracking, rendering, forks
        // ---------------------------------------------------------------------

        void GetCurrentEndpoints(out Vector3 a, out Vector3 b)
        {
            a = UpdateEndpoint(ref _startState, startPoint, startOffsetLocal, followStart);
            b = UpdateEndpoint(ref _endState, endPoint, endOffsetLocal, followEnd);
        }

        Vector3 UpdateEndpoint(ref EndpointState st, Transform tr, Vector3 localOffset, bool shouldFollow)
        {
            if (shouldFollow && tr != null)
            {
                Vector3 pos = tr.TransformPoint(localOffset);
                st.lastPos = pos;
                st.hasPrev = true;
                return pos;
            }

            if (!st.hasPrev)
            {
                st.lastPos = transform.position;
                st.hasPrev = true;
            }

            // If follow is off or tr vanished, we freeze at last known
            return st.lastPos;
        }

        void RenderMainBolt(Vector3 a, Vector3 b)
        {
            Vector3 dir = (b - a).normalized;
            float length = Vector3.Distance(a, b);

            // Pick a pair of perpendicular vectors for distortion
            // Avoid near-parallel with world up
            Vector3 upRef = (Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.9f) ? Vector3.right : Vector3.up;
            Vector3 side = Vector3.Cross(dir, upRef).normalized;
            Vector3 up = Vector3.Cross(side, dir).normalized;

            int n = Mathf.Max(2, segments);
            _lr.positionCount = n;

            float amp = jaggedness * length;

            for (int i = 0; i < n; i++)
            {
                float t = (n == 1) ? 0f : i / (n - 1f);
                Vector3 p = Vector3.Lerp(a, b, t);

                // Perlin-based wiggle to make arc snake-y
                float n1 = Mathf.PerlinNoise(t * 5f + Time.time * 5f, 0.37f);
                float n2 = Mathf.PerlinNoise(t * 5f + Time.time * 5f, 7.91f);

                float off1 = (n1 - 0.5f) * 2f * amp;
                float off2 = (n2 - 0.5f) * 2f * amp * 0.5f;

                p += side * off1 + up * off2;

                // small random-ish jitter for extra chaos
                p += Random.insideUnitSphere * chaos * (length * 0.02f);

                _lr.SetPosition(i, p);
            }

            _lr.startWidth = startWidth;
            _lr.endWidth = endWidth;
        }

        void CreateForks()
        {
            DestroyForks();

            if (maxForks <= 0 || forkChance <= 0f)
                return;

            for (int i = 0; i < maxForks; i++)
            {
                if (Random.value > forkChance)
                    continue;

                var forkGO = new GameObject("Fork");
                forkGO.transform.SetParent(transform, false);

                var forkLR = forkGO.AddComponent<LineRenderer>();
                CopyLR(_lr, forkLR);

                // forks are usually thinner
                forkLR.widthMultiplier *= 0.6f;

                _forks.Add(forkLR);
            }
        }

        void RenderForks(Vector3 a, Vector3 b)
        {
            if (_forks.Count == 0)
                return;

            Vector3 dir = (b - a).normalized;
            float len = Vector3.Distance(a, b);

            foreach (var f in _forks)
            {
                if (!f) continue;

                int segs = Mathf.Max(6, segments / 2);
                f.positionCount = segs;

                // pick a root somewhere along the main bolt (not always the same)
                float startT = Random.Range(0.2f, 0.8f);
                Vector3 root = Vector3.Lerp(a, b, startT);

                float branchLen = len * Random.Range(forkLengthMin, forkLengthMax);
                Vector3 axis = Random.onUnitSphere;
                Vector3 branchDir = Quaternion.AngleAxis(
                    Random.Range(-forkAngle, forkAngle),
                    axis
                ) * dir;

                for (int i = 0; i < segs; i++)
                {
                    float t = i / (segs - 1f);
                    Vector3 p = root + branchDir * (branchLen * t);

                    float wob = (Mathf.PerlinNoise(t * 3f + Time.time, 0.91f) - 0.5f)
                                * chaos * len * 0.1f;

                    Vector3 sideVec = Vector3.Cross(branchDir, Vector3.up).normalized;
                    p += sideVec * wob;

                    f.SetPosition(i, p);
                }
            }
        }

        void DestroyForks()
        {
            for (int i = 0; i < _forks.Count; i++)
            {
                var f = _forks[i];
                if (f)
                {
                    // forks are spawned at runtime, so safe to Destroy
                    Destroy(f.gameObject);
                }
            }
            _forks.Clear();
        }

        // ---------------------------------------------------------------------
        // Visual alpha + despawn
        // ---------------------------------------------------------------------

        void SetAlpha(float a)
        {
            // main bolt
            if (_lr && _lr.material && _lr.material.HasProperty(_colorPropId))
            {
                var c = _lr.material.GetColor(_colorPropId);
                c.a = a;
                _lr.material.SetColor(_colorPropId, c);
            }

            // forks
            for (int i = 0; i < _forks.Count; i++)
            {
                var f = _forks[i];
                if (!f) continue;

                if (f.material && f.material.HasProperty(_colorPropId))
                {
                    var c = f.material.GetColor(_colorPropId);
                    c.a = a * 0.85f;
                    f.material.SetColor(_colorPropId, c);
                }
            }
        }

        void DespawnNow()
        {
            StopAllCoroutines();
            DestroyForks();
            SetAlpha(0f);
            _playing = false;

            // To keep network scenes clean and avoid orphaned client-only VFX,
            // we hard-destroy the gameObject.
            // (If you really want pooling, you can rewrite this later.)
            if (despawn != DespawnMode.Destroy)
                despawn = DespawnMode.Destroy;

            Destroy(gameObject);
        }

        // ---------------------------------------------------------------------
        // Utility
        // ---------------------------------------------------------------------
        void CopyLR(LineRenderer src, LineRenderer dst)
        {
            dst.useWorldSpace = true;
            dst.textureMode = src.textureMode;
            dst.alignment = src.alignment;
            dst.numCornerVertices = src.numCornerVertices;
            dst.numCapVertices = src.numCapVertices;
            dst.widthMultiplier = src.widthMultiplier;
            dst.widthCurve = src.widthCurve;
            dst.startColor = src.startColor;
            dst.endColor = src.endColor;

            // Give forks their own instanced material too
            if (src.material != null)
            {
                dst.material = new Material(src.material);
            }
        }
    }
}

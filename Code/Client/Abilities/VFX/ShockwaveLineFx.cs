using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace Riviana.Client
{
    public sealed class ShockwaveLineFx : MonoBehaviour
    {
        [Header("Line / Visuals")]
        [SerializeField] private LineRenderer telegraphLine;

        // we keep a copy of the original path so we can sink it over time
        private Vector3[] _pathPointsOriginal;

        [Header("Burst Particles Along Path")]
        [SerializeField] private ParticleSystem ruptureBurstPrefab;
        [SerializeField] private float burstStepMeters = 2f;

        [Header("Timing")]
        [Tooltip("Delay between telegraph flash and rupture burst.")]
        [SerializeField] private float ruptureDelaySeconds = 0.08f;

        [Tooltip("How long it takes for the crack to 'sink' and vanish.")]
        [SerializeField] private float sinkDurationSeconds = 5f;

        [Header("Sink Behaviour")]
        [Tooltip("How far down (in world meters) we push the line into the ground over sinkDurationSeconds.")]
        [SerializeField] private float sinkDepthMeters = 0.6f;

        [Tooltip("Final width multiplier when fully sunk. Usually 0.")]
        [SerializeField] private float finalWidthMultiplier = 0f;

        [Tooltip("Should we destroy this GameObject after sinking? (Yes.)")]
        [SerializeField] private bool destroyOnFinish = true;

        [Header("Audio (optional)")]
        [SerializeField] private AudioClip preRuptureHum;
        [SerializeField] [Range(0f,1f)] private float preRuptureHumVol = 0.5f;

        [SerializeField] private AudioClip ruptureBoom;
        [SerializeField] [Range(0f,1f)] private float ruptureBoomVol = 0.9f;

        [SerializeField] private float boomMinDist = 2f;
        [SerializeField] private float boomMaxDist = 40f;

        // runtime
        private float _initialWidthMultiplier;

        public void Play(Vector3[] pathPoints, float ruptureDelay, AudioMixerGroup mixerGroup)
        {
            ruptureDelaySeconds = ruptureDelay;

            if (pathPoints == null || pathPoints.Length < 2 || telegraphLine == null)
            {
                Debug.LogWarning("[ShockwaveLineFx] invalid setup.");
                Destroy(gameObject);
                return;
            }

            // cache original spline
            _pathPointsOriginal = pathPoints;

            // draw it at full height initially
            telegraphLine.positionCount = pathPoints.Length;
            telegraphLine.SetPositions(pathPoints);

            _initialWidthMultiplier = telegraphLine.widthMultiplier;

            // low hum at start of line (optional)
            if (preRuptureHum && pathPoints.Length > 0)
            {
                AudioOneShot3D.PlayBoomy(
                    clip: preRuptureHum,
                    position: pathPoints[0],
                    mixerGroup: mixerGroup,
                    volume: preRuptureHumVol,
                    pitch: 1.0f,
                    minDist: boomMinDist,
                    maxDist: boomMaxDist,
                    addReverb: false,
                    addEcho:   false,
                    addLowpass:false
                );
            }

            // run rupture -> sink
            StartCoroutine(RuptureThenSink(mixerGroup));
        }

        private IEnumerator RuptureThenSink(AudioMixerGroup mixerGroup)
        {
            // telegraph time
            if (ruptureDelaySeconds > 0f)
                yield return new WaitForSeconds(ruptureDelaySeconds);

            // spawn bursts all along (ground eruption)
            if (ruptureBurstPrefab && _pathPointsOriginal != null && _pathPointsOriginal.Length > 1)
            {
                SpawnRuptureBurstsAlongPath(_pathPointsOriginal, burstStepMeters);
            }

            // boom SFX (midpoint for presence)
            if (ruptureBoom && _pathPointsOriginal != null && _pathPointsOriginal.Length > 1)
            {
                int mid = _pathPointsOriginal.Length / 2;
                Vector3 midPos = _pathPointsOriginal[mid];

                AudioOneShot3D.PlayBoomy(
                    clip: ruptureBoom,
                    position: midPos,
                    mixerGroup: mixerGroup,
                    volume: ruptureBoomVol,
                    pitch: 1.0f,
                    minDist: boomMinDist,
                    maxDist: boomMaxDist,
                    addReverb: true,
                    addEcho:   true,
                    addLowpass:true
                );
            }

            // now instead of alpha fade -> do sinking
            yield return StartCoroutine(SinkAndMaybeDestroy());
        }

        /// <summary>
        /// Moves the whole sampled path straight downward over time,
        /// while shrinking the width multiplier down to finalWidthMultiplier.
        /// After it's "buried", kill this FX object.
        /// </summary>
        private IEnumerator SinkAndMaybeDestroy()
        {
            if (telegraphLine == null || _pathPointsOriginal == null || _pathPointsOriginal.Length < 2)
                yield break;

            float t = 0f;

            while (t < sinkDurationSeconds)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / sinkDurationSeconds); // 0 -> 1

                // how far down should we be at this moment?
                float downDist = sinkDepthMeters * k;
                Vector3 downOffset = Vector3.down * downDist;

                // rebuild the current sunken path
                // (same XY/XZ curve but lower Y every frame)
                // this will essentially "bury" it through the terrain, since
                // original points were a little above ground already
                for (int i = 0; i < _pathPointsOriginal.Length; i++)
                {
                    // IMPORTANT: we don't mutate _pathPointsOriginal itself.
                    // we just compute a temp array each frame.
                }

                // we need a temp array of current positions
                // (realloc each frame is fine, this FX is short-lived)
                Vector3[] sunken = new Vector3[_pathPointsOriginal.Length];
                for (int i = 0; i < _pathPointsOriginal.Length; i++)
                {
                    sunken[i] = _pathPointsOriginal[i] + downOffset;
                }

                telegraphLine.positionCount = sunken.Length;
                telegraphLine.SetPositions(sunken);

                // shrink the visual thickness so it looks like we're just seeing
                // the "top edge" of a cylinder disappearing
                float w = Mathf.Lerp(_initialWidthMultiplier, finalWidthMultiplier, k);
                telegraphLine.widthMultiplier = w;

                yield return null;
            }

            // after it's fully under the ground, just clean up
            if (destroyOnFinish)
            {
                Destroy(gameObject);
            }
            else
            {
                // hide line so it doesn't hang around selectable
                telegraphLine.enabled = false;
            }
        }

        private void SpawnRuptureBurstsAlongPath(Vector3[] pts, float stepMeters)
        {
            if (pts.Length < 2 || ruptureBurstPrefab == null)
                return;

            float step = (stepMeters <= 0f) ? 1f : stepMeters;

            for (int i = 0; i < pts.Length - 1; i++)
            {
                Vector3 a = pts[i];
                Vector3 b = pts[i + 1];

                float segLen = Vector3.Distance(a, b);
                if (segLen <= 0.001f)
                    continue;

                float tStep = step / segLen;
                if (tStep <= 0f) tStep = 1f;

                for (float tVal = 0f; tVal <= 1.0001f; tVal += tStep)
                {
                    Vector3 spawnPos = Vector3.Lerp(a, b, tVal);
                    // these burst prefabs should self-destroy (Stop Action: Destroy
                    // or your AutoDestroyParticles script)
                    Instantiate(ruptureBurstPrefab, spawnPos, Quaternion.identity);
                }
            }
        }
    }
}

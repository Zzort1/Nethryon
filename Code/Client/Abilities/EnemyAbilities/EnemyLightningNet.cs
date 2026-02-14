using System.Collections;
using UnityEngine;
using UnityEngine.Audio;
using Unity.Netcode;

namespace Riviana.Client.AI
{
    /// <summary>
    /// Enemy-side lightning VFX + audio broadcaster (server triggers, all clients render).
    /// Put this on the enemy prefab (same NetworkObject as EnemyAgent).
    /// </summary>
    public sealed class EnemyLightningNet : NetworkBehaviour
    {
        [Header("Lightning Prefab")]
        [SerializeField] private GameObject lightningBoltPrefab;

        [Header("Lightning Audio (optional)")]
        [SerializeField] private AudioClip lightningCastSfx;
        [SerializeField, Range(0f, 1f)] private float lightningCastVolume = 0.90f;
        [SerializeField] private float lightningCastPitch = 1.0f;

        [SerializeField] private AudioClip lightningImpactSfx;
        [SerializeField, Range(0f, 1f)] private float lightningImpactVolume = 0.40f;
        [SerializeField] private float lightningImpactPitch = 1.0f;

        [SerializeField] private float lightningImpactDelaySeconds = 0.02f;

        [Header("3D Falloff Distances")]
        [SerializeField] private float lightningCastMinDist = 2f;
        [SerializeField] private float lightningCastMaxDist = 25f;
        [SerializeField] private float lightningImpactMinDist = 2f;
        [SerializeField] private float lightningImpactMaxDist = 30f;

        [Header("Mixer Routing (optional)")]
        [SerializeField] private AudioMixerGroup lightningMixerGroup;

        [Header("Endpoint Offsets")]
        [SerializeField] private Vector3 fallbackStartOffset = new Vector3(0f, 1.2f, 0f);
        [SerializeField] private Vector3 fallbackEndOffset   = new Vector3(0f, 1.0f, 0f);

        public void ServerPlayLightning(Transform target)
        {
            if (!IsServer) return;
            if (!target) return;
            if (!NetworkObject || !NetworkObject.IsSpawned) return;

            var targetNO = target.GetComponentInParent<NetworkObject>();
            ulong casterNetId = NetworkObjectId;
            ulong targetNetId = (targetNO != null) ? targetNO.NetworkObjectId : 0;

            // fallback world positions if a client can't resolve IDs
            Vector3 startPos = transform.position + fallbackStartOffset;
            Vector3 endPos   = target.position + fallbackEndOffset;

            PlayLightningClientRpc(casterNetId, targetNetId, startPos, endPos);
        }

        [ClientRpc]
        private void PlayLightningClientRpc(
            ulong casterNetId,
            ulong targetNetId,
            Vector3 fallbackStartPos,
            Vector3 fallbackEndPos)
        {
            if (!lightningBoltPrefab)
            {
                Debug.LogWarning("[EnemyLightningNet] Missing lightningBoltPrefab.");
                return;
            }

            var boltGO = Instantiate(lightningBoltPrefab);
            if (!boltGO) return;

            var bolt =
                boltGO.GetComponent<Riviana.Client.LightningBoltFx>() ??
                boltGO.GetComponentInChildren<Riviana.Client.LightningBoltFx>(true);

            if (!bolt)
            {
                Debug.LogWarning($"[EnemyLightningNet] Prefab '{lightningBoltPrefab.name}' has no LightningBoltFx.");
                Destroy(boltGO);
                return;
            }

            Transform casterT = null;
            Transform targetT = null;

            if (NetworkManager.Singleton != null &&
                NetworkManager.Singleton.SpawnManager != null)
            {
                // caster
                if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(casterNetId, out var casterNO) &&
                    casterNO != null)
                {
                    var sockets = casterNO.GetComponentInChildren<VfxSockets>(true);
                    casterT = sockets != null ? sockets.GetLightningOrigin() : null;
                    if (!casterT) casterT = casterNO.transform;
                }

                // target
                if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(targetNetId, out var targetNO) &&
                    targetNO != null)
                {
                    targetT = targetNO.transform;
                }
            }

            Vector3 audioStartPos;
            Vector3 audioEndPos;

            if (casterT != null && targetT != null)
            {
                bolt.followStart = true;
                bolt.followEnd = true;
                bolt.SetEndpoints(casterT, targetT);

                audioStartPos = casterT.position;
                audioEndPos = targetT.position;
            }
            else if (casterT != null)
            {
                bolt.SetStartTransformAndEndWorld(casterT, fallbackEndPos);

                audioStartPos = casterT.position;
                audioEndPos = fallbackEndPos;
            }
            else
            {
                bolt.followStart = false;
                bolt.followEnd = false;
                bolt.SetEndpointsWorld(fallbackStartPos, fallbackEndPos);
                bolt.PlayImmediate();

                audioStartPos = fallbackStartPos;
                audioEndPos = fallbackEndPos;
            }

            // audio (optional)
            if (lightningCastSfx != null)
            {
                AudioOneShot3D.PlayBoomy(
                    clip: lightningCastSfx,
                    position: audioStartPos,
                    mixerGroup: lightningMixerGroup,
                    volume: lightningCastVolume,
                    pitch: lightningCastPitch,
                    minDist: lightningCastMinDist,
                    maxDist: lightningCastMaxDist,
                    addReverb: true,
                    addEcho: false,
                    addLowpass: true
                );
            }

            if (lightningImpactSfx != null)
            {
                StartCoroutine(PlayImpactLater(audioEndPos));
            }
        }

        private IEnumerator PlayImpactLater(Vector3 worldPos)
        {
            yield return new WaitForSeconds(lightningImpactDelaySeconds);

            if (lightningImpactSfx == null) yield break;

            AudioOneShot3D.PlayBoomy(
                clip: lightningImpactSfx,
                position: worldPos,
                mixerGroup: lightningMixerGroup,
                volume: lightningImpactVolume,
                pitch: lightningImpactPitch,
                minDist: lightningImpactMinDist,
                maxDist: lightningImpactMaxDist,
                addReverb: true,
                addEcho: true,
                addLowpass: true
            );
        }
    }
}

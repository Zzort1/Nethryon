using Unity.Netcode;
using UnityEngine;
using Cinemachine;
using System.Collections;

namespace Riviana.Client
{
    [RequireComponent(typeof(PlayerPersistence))]
    public sealed class CameraPersistence : NetworkBehaviour
    {
        [Header("Refs")]
        [SerializeField] private CinemachineVirtualCamera vcam;
        [SerializeField] private Camera unityCam;

        [Header("Save rate (client)")]
        [SerializeField] private float saveEverySeconds = 5f;

        [Header("Boot gating")]
        [SerializeField] private bool gateUntilLoaded = true;
        [SerializeField] private CanvasGroup fadeOverlay;   // optional, a full-screen black Image with CanvasGroup
        [SerializeField] private float fadeDuration = 0.15f;

        private PlayerPersistence _pp;
        private Coroutine _loop;
        private CinemachineBrain _brain;
        private CinemachineBlendDefinition _oldBlend;
        private bool _blendSaved;

        void Awake()
        {
            _pp = GetComponent<PlayerPersistence>();
            if (!vcam) vcam = GetComponentInChildren<CinemachineVirtualCamera>(true);
            if (!unityCam) unityCam = Camera.main;
            _brain = unityCam ? unityCam.GetComponent<CinemachineBrain>() : null;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (!IsOwner || !IsClient) { enabled = false; return; }

            if (gateUntilLoaded)
                GateOn();

            _pp.OnCharacterReady += HandleCharacterReady;
            if (_pp.HasLoadedPose && !string.IsNullOrEmpty(_pp.CharacterId))
                HandleCharacterReady(_pp.CharacterId);
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            _pp.OnCharacterReady -= HandleCharacterReady;
            if (_loop != null) { StopCoroutine(_loop); _loop = null; }
        }

        private void GateOn()
        {
            if (_brain) _brain.enabled = false;      // stop Cinemachine from driving any camera this frame
            if (vcam) vcam.gameObject.SetActive(false);
            if (fadeOverlay) { fadeOverlay.alpha = 1f; fadeOverlay.blocksRaycasts = true; }
        }

        private IEnumerator GateOff()
        {
            // Re-enable brain & vcam in the *same frame* after pose is applied, so first CM frame is correct.
            if (_brain) _brain.enabled = true;
            if (vcam) vcam.gameObject.SetActive(true);

            if (fadeOverlay && fadeDuration > 0f)
            {
                float t = 0f;
                while (t < fadeDuration)
                {
                    t += Time.unscaledDeltaTime;
                    fadeOverlay.alpha = 1f - Mathf.Clamp01(t / fadeDuration);
                    yield return null;
                }
                fadeOverlay.alpha = 0f;
                fadeOverlay.blocksRaycasts = false;
            }
        }

        private void HandleCharacterReady(string characterId)
        {
            RequestCameraLoadServerRpc(characterId);
        }

        [ServerRpc]
        private void RequestCameraLoadServerRpc(string characterId)
        {
            if (!IsServer) return;
            StartCoroutine(LoadCameraServer(characterId));
        }

        private IEnumerator LoadCameraServer(string characterId)
        {
            ServerApi.CameraStateDto dto = null; string err = null; bool done = false;
            yield return ServerApi.I.GetCamera(characterId, d => { dto = d; done = true; }, e => { err = e; done = true; });

            if (!done)
                yield break;

            if (dto == null)
            {
                // no saved pose yet—just unlock and start saving
                ApplyCameraOwnerClientRpc(0, 0, 0, 0, 0, 0, 1, vcam ? vcam.m_Lens.FieldOfView : 60f, false);
                yield break;
            }

            ApplyCameraOwnerClientRpc(dto.posX, dto.posY, dto.posZ, dto.rotX, dto.rotY, dto.rotZ, dto.rotW, dto.fov, true);
        }

        [ClientRpc]
        private void ApplyCameraOwnerClientRpc(
            float posX, float posY, float posZ,
            float rotX, float rotY, float rotZ, float rotW,
            float fov, bool hasPose)
        {
            if (!IsOwner) return;

            if (!_blendSaved && _brain)
            {
                _oldBlend = _brain.m_DefaultBlend;
                _blendSaved = true;
            }

            if (_brain) _brain.m_DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.Cut, 0f);

            if (hasPose && vcam != null)
            {
                var pos = new Vector3(posX, posY, posZ);
                var rot = new Quaternion(rotX, rotY, rotZ, rotW);
                vcam.ForceCameraPosition(pos, rot);
                vcam.m_Lens.FieldOfView = fov;
            }

            if (_brain && _blendSaved) _brain.m_DefaultBlend = _oldBlend;

            // release the gate AFTER pose is applied, in the same response
            if (gateUntilLoaded)
                StartCoroutine(GateOff());

            if (_loop != null) StopCoroutine(_loop);
            _loop = StartCoroutine(SaveLoop());
        }

        private IEnumerator SaveLoop()
        {
            var wait = new WaitForSecondsRealtime(saveEverySeconds);
            while (IsOwner && IsClient)
            {
                yield return wait;

                if (ServerApi.I == null || string.IsNullOrEmpty(_pp.CharacterId)) continue;

                var camTx = unityCam ? unityCam.transform : (Camera.main ? Camera.main.transform : null);
                if (camTx == null) continue;

                float fov = vcam ? vcam.m_Lens.FieldOfView : (unityCam ? unityCam.fieldOfView : 60f);

                SubmitCameraServerRpc(
                    _pp.CharacterId,
                    camTx.position.x, camTx.position.y, camTx.position.z,
                    camTx.rotation.x, camTx.rotation.y, camTx.rotation.z, camTx.rotation.w,
                    fov
                );
            }
        }

        [ServerRpc]
        private void SubmitCameraServerRpc(
            string characterId,
            float posX, float posY, float posZ,
            float rotX, float rotY, float rotZ, float rotW,
            float fov)
        {
            if (!IsServer) return;

            var dto = new ServerApi.CameraStateDto
            {
                posX = posX,
                posY = posY,
                posZ = posZ,
                rotX = rotX,
                rotY = rotY,
                rotZ = rotZ,
                rotW = rotW,
                fov = fov
            };
            StartCoroutine(ServerApi.I.Server.PostCamera(characterId, dto, ok: () => { }, fail: e => Debug.LogWarning(e)));
        }

        void OnDisable()
        {
            if (_loop != null) { StopCoroutine(_loop); _loop = null; }
        }
    }
}

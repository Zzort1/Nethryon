using UnityEngine;

namespace Riviana.Client.Targeting
{
    public sealed class TargetIndicator : MonoBehaviour
    {
        [Header("Shape")]
        [SerializeField] private int circleSegments = 80;
        [SerializeField] private float radius = 1.2f;
        [SerializeField] private float ringWidth = 0.08f;
        [SerializeField] private float arrowLength = 0.3f;
        [SerializeField] private float arrowWidth = 0.35f;
        [SerializeField] private float groundOffset = 0.1f;

        [Header("Grounding")]
        [SerializeField] private LayerMask groundMask = ~0;
        [SerializeField] private float rayUp = 50f;
        [SerializeField] private float rayDown = 50f;

        private Transform _target;
        private MeshFilter _ringFilter;
        private MeshRenderer _ringRenderer;
        private Mesh _ringMesh;
        private Vector3[] _ringVertices;
        private Vector2[] _ringUvs;
        private Color[] _ringColors;
        private int[] _ringTriangles;
        private Transform _facingSource;
        private LineRenderer _circle;
        private MeshRenderer _arrowRenderer;
        private MeshFilter _arrowFilter;
        private Mesh _arrowMesh;
        private Material _material;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private const float IndicatorAlpha = 0.9f;
        private readonly RaycastHit[] _groundHits = new RaycastHit[8];

        public void Bind(Transform target)
        {
            _target = target;
            _facingSource = ResolveFacingSource(target);
        }

        public void Configure(
            float newRadius,
            float newRingWidth,
            float newArrowLength,
            float newArrowWidth,
            float newGroundOffset,
            Color color,
            LayerMask newGroundMask)
        {
            radius = newRadius;
            ringWidth = newRingWidth;
            arrowLength = newArrowLength;
            arrowWidth = newArrowWidth;
            groundOffset = newGroundOffset;
            groundMask = newGroundMask;

            EnsureMaterial();
            BuildRing();
            BuildArrow();
            SetColor(color);
        }

        private void EnsureMaterial()
        {
            if (_material != null) return;
            var shader = Shader.Find("Riviana/TargetIndicator")
                ?? Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Sprites/Default");
            _material = new Material(shader) { color = Color.white };
            _material.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            _material.SetFloat("_Surface", 1f);
            _material.SetFloat("_Blend", 2f);
            _material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
            _material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            _material.SetInt("_ZWrite", 0);
            _material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            _material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _material.DisableKeyword("_SURFACE_TYPE_OPAQUE");
        }

        private void BuildRing()
        {
            if (_ringFilter == null)
            {
                var ringObj = new GameObject("TargetRing");
                ringObj.transform.SetParent(transform, false);
                ringObj.transform.localPosition = Vector3.zero;
                ringObj.transform.localRotation = Quaternion.identity;
                ringObj.transform.localScale = Vector3.one;
                _ringFilter = ringObj.AddComponent<MeshFilter>();
                _ringRenderer = ringObj.AddComponent<MeshRenderer>();
                _ringRenderer.material = _material;
                _ringRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _ringRenderer.receiveShadows = false;
            }

            int segments = Mathf.Max(3, circleSegments);
            int ringVerts = segments + 2;
            _ringVertices = new Vector3[ringVerts];
            _ringUvs = new Vector2[ringVerts];
            _ringColors = new Color[ringVerts];
            _ringTriangles = new int[segments * 3];

            for (int i = 0; i < segments; i++)
            {
                int idx = i * 3;
                _ringTriangles[idx] = 0;
                _ringTriangles[idx + 1] = i + 1;
                _ringTriangles[idx + 2] = i + 2;
            }

            if (_ringMesh == null)
            {
                _ringMesh = new Mesh { name = "TargetRingMesh" };
                _ringFilter.sharedMesh = _ringMesh;
            }

            _ringMesh.Clear();
            _ringMesh.vertices = _ringVertices;
            _ringMesh.uv = _ringUvs;
            _ringMesh.colors = _ringColors;
            _ringMesh.triangles = _ringTriangles;
            _ringMesh.RecalculateBounds();
        }

        private void BuildArrow()
        {
            if (_arrowRenderer == null)
            {
                var arrowObj = new GameObject("TargetArrow");
                arrowObj.transform.SetParent(transform, false);
                arrowObj.transform.localPosition = Vector3.zero;
                arrowObj.transform.localRotation = Quaternion.identity;
                arrowObj.transform.localScale = Vector3.one;
                _arrowFilter = arrowObj.AddComponent<MeshFilter>();
                _arrowRenderer = arrowObj.AddComponent<MeshRenderer>();
                _arrowRenderer.material = _material;
                _arrowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _arrowRenderer.receiveShadows = false;
            }

            if (_arrowMesh == null)
                _arrowMesh = new Mesh { name = "TargetArrowMesh" };

            _arrowMesh.Clear();
            _arrowMesh.vertices = new Vector3[3];
            _arrowMesh.triangles = new[] { 0, 1, 2 };
            _arrowMesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0.5f, 1f)
            };
            _arrowMesh.RecalculateNormals();
            _arrowFilter.sharedMesh = _arrowMesh;
        }

        public void SetColor(Color color)
        {
            var tinted = color;
            tinted.a = IndicatorAlpha;
            if (_material != null)
            {
                _material.color = tinted;
                _material.SetColor(BaseColorId, tinted);
            }

            if (_ringRenderer != null)
                _ringRenderer.material.color = tinted;
            if (_arrowRenderer != null)
                _arrowRenderer.material.color = tinted;
        }

        private void LateUpdate()
        {
            if (_target == null) return;

            Vector3 origin = _target.position;
            Vector3 rayOrigin = origin + Vector3.up * rayUp;
            if (Physics.Raycast(rayOrigin, Vector3.down, out var hit, rayUp + rayDown, groundMask))
                origin.y = hit.point.y;

            transform.position = origin + Vector3.up * groundOffset;

            if (_facingSource == null && _target != null)
                _facingSource = ResolveFacingSource(_target);

            Vector3 forward = (_facingSource != null ? _facingSource.forward : _target.forward);
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.001f)
                forward = Vector3.forward;
            Quaternion rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
            transform.SetPositionAndRotation(_target.position, rotation);

            UpdateRingProjection(rotation);
            UpdateArrowProjection(rotation);
        }

        private void UpdateRingProjection(Quaternion rotation)
        {
            if (_ringMesh == null || _ringVertices == null) return;

            int segments = Mathf.Max(3, circleSegments);
            float outerRadius = radius;
            Color innerColor = new Color(1f, 1f, 1f, 0f);
            Color outerColor = Color.white;

            _ringVertices[0] = ProjectPointToGround(rotation, Vector3.zero);
            _ringUvs[0] = new Vector2(0.5f, 0.5f);
            _ringColors[0] = innerColor;

            for (int i = 0; i <= segments; i++)
            {
                float t = (float)i / segments * Mathf.PI * 2f;
                float cos = Mathf.Cos(t);
                float sin = Mathf.Sin(t);
                Vector3 dirLocal = new Vector3(cos, 0f, sin);
                Vector3 outerLocal = dirLocal * outerRadius;
                int vert = i + 1;
                _ringVertices[vert] = ProjectPointToGround(rotation, outerLocal);
                _ringUvs[vert] = new Vector2((cos + 1f) * 0.5f, (sin + 1f) * 0.5f);
                _ringColors[vert] = outerColor;
            }

            _ringMesh.vertices = _ringVertices;
            _ringMesh.uv = _ringUvs;
            _ringMesh.colors = _ringColors;
            _ringMesh.RecalculateNormals();
            _ringMesh.RecalculateBounds();
        }

        private void UpdateArrowProjection(Quaternion rotation)
        {
            if (_arrowMesh == null) return;

            float baseZ = 0f;
            Vector3[] arrowVerts = _arrowMesh.vertices;
            Vector3 left = new Vector3(-arrowWidth * 0.5f, 0f, baseZ + radius);
            Vector3 right = new Vector3(arrowWidth * 0.5f, 0f, baseZ + radius);
            Vector3 tip = new Vector3(0f, 0f, arrowLength + radius - 0.1f);

            arrowVerts[0] = ProjectPointToGround(rotation, left);
            arrowVerts[1] = ProjectPointToGround(rotation, right);
            arrowVerts[2] = ProjectPointToGround(rotation, tip);

            _arrowMesh.vertices = arrowVerts;
            _arrowMesh.RecalculateNormals();
            _arrowMesh.RecalculateBounds();
        }

        private Vector3 ProjectPointToGround(Quaternion rotation, Vector3 localPoint)
        {
            Vector3 worldPoint = transform.position + rotation * localPoint;
            Vector3 rayOrigin = worldPoint + Vector3.up * rayUp;
            float maxDistance = rayUp + rayDown;
            int hitCount = Physics.RaycastNonAlloc(
                rayOrigin,
                Vector3.down,
                _groundHits,
                maxDistance,
                groundMask,
                QueryTriggerInteraction.Ignore);

            bool found = false;
            float closest = float.PositiveInfinity;
            Vector3 hitPoint = worldPoint;
            for (int i = 0; i < hitCount; i++)
            {
                var hit = _groundHits[i];
                if (hit.collider == null) continue;
                if (_target != null && hit.collider.transform.IsChildOf(_target))
                    continue;

                if (hit.distance < closest)
                {
                    closest = hit.distance;
                    hitPoint = hit.point;
                    found = true;
                }
            }

            worldPoint.y = found ? (hitPoint.y + groundOffset) : (transform.position.y + groundOffset);

            return transform.InverseTransformPoint(worldPoint);
        }

        private static Transform ResolveFacingSource(Transform target)
        {
            if (target == null) return null;
            if (target.GetComponentInParent<PlayerPersistence>())
            {
                var player = target.Find("Player");
                if (player != null) return player;
            }
            var baseModel = target.Find("BaseModel");
            if (baseModel != null) return baseModel;
            var enemyModel = target.Find("EnemyModel");
            if (enemyModel != null) return enemyModel;
            return target;
        }
    }
}

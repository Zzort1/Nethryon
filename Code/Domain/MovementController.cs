using Unity.Mathematics;

namespace Riviana.Domain
{
    public sealed class MovementController
    {
        private readonly float _speed;
        public MovementController(float speed) => _speed = speed;

        // input: x = strafe, y = forward
        public float3 NextPosition(float3 current, float2 input, float dt, float3 forward, float3 right)
        {
            // clamp diagonal
            float len = math.length(input);
            if (len > 1f) input /= len;

            // planar basis
            forward.y = 0; right.y = 0;
            forward = math.normalizesafe(forward);
            right = math.normalizesafe(right);

            float3 move = right * input.x + forward * input.y;
            return current + move * (_speed * dt);
        }
    }
}

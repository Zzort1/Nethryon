using UnityEngine;

namespace Riviana.Client.AI
{
    public enum WanderPattern { Random, Circle, Line, Star }

    [CreateAssetMenu(fileName = "EnemyWanderProfile", menuName = "Riviana/AI/Enemy Wander Profile")]
    public sealed class EnemyWanderProfile : ScriptableObject
    {
        [Header("Pattern")]
        public WanderPattern pattern = WanderPattern.Random;

        [Tooltip("Center of the macro pattern relative to the enemy's home position.")]
        public Vector3 centerOffset = Vector3.zero;

        [Tooltip("Main radius for Circle/Star patterns (meters).")]
        public float radius = 8f;

        [Tooltip("For Star: inner radius (meters). If <= 0, uses radius * 0.5.")]
        public float innerRadius = 0f;

        [Tooltip("Number of points for Star.")]
        [Range(3, 12)] public int starPoints = 5;

        [Tooltip("Skip step around the star points (2 = classic 5-point star).")]
        [Range(1, 5)] public int starSkip = 2;

        [Tooltip("Clockwise motion around pattern.")]
        public bool clockwise = true;

        [Header("Line Pattern")]
        [Tooltip("Line start (relative to home).")]
        public Vector3 lineA = new Vector3(-6f, 0f, 0f);
        [Tooltip("Line end (relative to home).")]
        public Vector3 lineB = new Vector3(6f, 0f, 0f);

        [Header("Adherence vs Freedom")]
        [Tooltip("0 = wander freely; 1 = stick closely to the pattern path.")]
        [Range(0f, 1f)] public float pathAdherence = 0.6f;

        [Tooltip("Extra random displacement around the chosen goal (meters).")]
        public float microJitterRadius = 0.75f;

        [Header("Idle Pauses")]
        [Tooltip("Seconds to pause on arrival (min).")]
        public float idleMin = 5f;
        [Tooltip("Seconds to pause on arrival (max).")]
        public float idleMax = 10f;

        [Header("Step Size Along Path")]
        [Tooltip("Circle/Star: degrees to advance per leg.")]
        public float arcStepDeg = 45f;

        [Tooltip("Line: distance (meters) to move per leg along the line.")]
        public float lineStepMeters = 4f;

        // Helpers
        public float EffectiveInnerRadius => (innerRadius > 0f) ? innerRadius : radius * 0.5f;
    }
}

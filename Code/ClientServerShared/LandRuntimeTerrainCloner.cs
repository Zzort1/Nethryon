using UnityEngine;

/// <summary>
/// Attach this to your top-level "Land" GameObject.
/// At runtime it finds ALL Terrain components in children and
/// clones their TerrainData so runtime deformation does NOT
/// touch the original assets. It also assigns the clone to the
/// TerrainCollider so physics matches the visuals.
/// </summary>
public class LandRuntimeTerrainCloner : MonoBehaviour
{
    [Tooltip("Also clone terrains that are currently inactive children.")]
    [SerializeField] private bool includeInactiveChildren = true;

    private bool _hasCloned = false;

    void Awake()
    {
        // Only do this in play mode, so we don't mess with assets in edit mode.
        if (!Application.isPlaying)
            return;

        CloneAllChildTerrains();
    }

    private void CloneAllChildTerrains()
    {
        if (_hasCloned) return;
        _hasCloned = true;

        var terrains = GetComponentsInChildren<Terrain>(includeInactiveChildren);
        if (terrains == null || terrains.Length == 0)
        {
            //Debug.LogWarning($"[LandRuntimeTerrainCloner] No Terrain found under {name}.");
            return;
        }

        foreach (var terrain in terrains)
        {
            if (terrain == null || terrain.terrainData == null)
                continue;

            var original = terrain.terrainData;

            // Create a runtime-only clone of the TerrainData asset
            var clone = Instantiate(original);
            clone.name = original.name + "_RuntimeClone";

            // Assign clone to BOTH Terrain and TerrainCollider
            terrain.terrainData = clone;

            var collider = terrain.GetComponent<TerrainCollider>();
            if (collider != null)
            {
                collider.terrainData = clone;
            }

           // Debug.Log($"[LandRuntimeTerrainCloner] Cloned TerrainData '{original.name}' -> '{clone.name}' on {terrain.name}");
        }
    }
}

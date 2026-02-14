using UnityEngine;

/// <summary>
/// Handles runtime terrain deformation for craters, including across multiple
/// Terrain tiles (e.g. a 3x3 grid).
/// Uses WORLD-SPACE distance so seams between tiles remain closed.
/// </summary>
public sealed class TerrainDeformer : MonoBehaviour
{
    [Header("Crater Settings")]
    [Tooltip("Crater radius in world units (meters).")]
    public float craterRadius = 5f;

    [Tooltip("Maximum depth at crater center in world units (meters).")]
    public float craterDepth = 2f;

    /// <summary>
    /// Entry point called by gameplay when an explosion happens.
    /// Applies the crater to any Terrain tile whose bounds intersect the radius.
    /// </summary>
    public void CreateCrater(Vector3 explosionPosition)
    {
        var terrains = Terrain.activeTerrains;
        if (terrains == null || terrains.Length == 0)
        {
            Debug.LogWarning("[TerrainDeformer] No active terrains found.");
            return;
        }

        foreach (var terrain in terrains)
        {
            if (!terrain || terrain.terrainData == null)
                continue;

            if (!TerrainIntersectsCrater(terrain, explosionPosition, craterRadius))
                continue;

            ApplyCraterToTerrainWorldSpace(terrain, explosionPosition);
        }
    }

    /// <summary>
    /// Simple AABB test (expanded by radius) to see if this tile is relevant.
    /// </summary>
    private bool TerrainIntersectsCrater(Terrain terrain, Vector3 center, float radius)
    {
        var pos  = terrain.transform.position;
        var size = terrain.terrainData.size;

        float minX = pos.x;
        float maxX = pos.x + size.x;
        float minZ = pos.z;
        float maxZ = pos.z + size.z;

        // Check if circle overlaps this rectangle (loose check, good enough)
        if (center.x + radius < minX || center.x - radius > maxX) return false;
        if (center.z + radius < minZ || center.z - radius > maxZ) return false;

        return true;
    }

    /// <summary>
    /// Apply crater to ONE terrain using WORLD-SPACE distance.
    /// This keeps seams perfectly aligned across multiple tiles.
    /// </summary>
    private void ApplyCraterToTerrainWorldSpace(Terrain terrain, Vector3 craterCenterWorld)
    {
        TerrainData tData = terrain.terrainData;
        if (tData == null) return;

        int res = tData.heightmapResolution;
        Vector3 size = tData.size;
        Vector3 tPos = terrain.transform.position;

        // World-space bounds of this tile
        float tileMinX = tPos.x;
        float tileMaxX = tPos.x + size.x;
        float tileMinZ = tPos.z;
        float tileMaxZ = tPos.z + size.z;

        // World-space bounds of the crater
        float craterMinX = craterCenterWorld.x - craterRadius;
        float craterMaxX = craterCenterWorld.x + craterRadius;
        float craterMinZ = craterCenterWorld.z - craterRadius;
        float craterMaxZ = craterCenterWorld.z + craterRadius;

        // Clamp crater bounds to this tile's bounds
        float affectMinX = Mathf.Max(tileMinX, craterMinX);
        float affectMaxX = Mathf.Min(tileMaxX, craterMaxX);
        float affectMinZ = Mathf.Max(tileMinZ, craterMinZ);
        float affectMaxZ = Mathf.Min(tileMaxZ, craterMaxZ);

        if (affectMinX >= affectMaxX || affectMinZ >= affectMaxZ)
            return; // nothing overlaps

        // Convert world-space affect bounds into heightmap indices
        // Height samples run from 0..res-1 across the tile.
        int xStart = Mathf.Clamp(
            Mathf.FloorToInt((affectMinX - tileMinX) / size.x * (res - 1)),
            0, res - 1);
        int xEnd = Mathf.Clamp(
            Mathf.CeilToInt((affectMaxX - tileMinX) / size.x * (res - 1)),
            0, res - 1);
        int zStart = Mathf.Clamp(
            Mathf.FloorToInt((affectMinZ - tileMinZ) / size.z * (res - 1)),
            0, res - 1);
        int zEnd = Mathf.Clamp(
            Mathf.CeilToInt((affectMaxZ - tileMinZ) / size.z * (res - 1)),
            0, res - 1);

        int width  = xEnd - xStart + 1;
        int height = zEnd - zStart + 1;
        if (width <= 0 || height <= 0)
            return;

        float[,] heights = tData.GetHeights(xStart, zStart, width, height);

        // Precompute some values
        float invResMinus1 = 1f / (res - 1);
        float craterRadiusSq = craterRadius * craterRadius;
        float normDepth = craterDepth / size.y; // world depth -> 0..1 height

        for (int z = 0; z < height; z++)
        {
            int hmZ = zStart + z;
            float normZ = hmZ * invResMinus1;              // 0..1 along tile Z
            float worldZ = Mathf.Lerp(tileMinZ, tileMaxZ, normZ);

            for (int x = 0; x < width; x++)
            {
                int hmX = xStart + x;
                float normX = hmX * invResMinus1;          // 0..1 along tile X
                float worldX = Mathf.Lerp(tileMinX, tileMaxX, normX);

                float dx = worldX - craterCenterWorld.x;
                float dz = worldZ - craterCenterWorld.z;
                float distSq = dx * dx + dz * dz;

                if (distSq > craterRadiusSq)
                    continue; // outside the crater circle

                float dist = Mathf.Sqrt(distSq);
                float t = 1f - (dist / craterRadius); // 1 at centre, 0 at edge

                // Optional: tweak falloff for sharper or softer craters
                // t = t * t; // quadratic
                float delta = normDepth * t;

                float current = heights[z, x];
                heights[z, x] = Mathf.Max(0f, current - delta);
            }
        }

        tData.SetHeightsDelayLOD(xStart, zStart, heights);
        tData.SyncHeightmap(); // ensures collider updates
    }
}

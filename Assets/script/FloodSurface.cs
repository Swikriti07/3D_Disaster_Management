using System.Collections.Generic;
using UnityEngine;

// The visible river: one continuous surface instead of many flat sheets.
// In the river it is level. Where the water is higher than the bank it runs over
// and slopes down until it meets the ground, so its edge never hangs in the air.
// The mesh is made by Tools > Rebuild River Surface (again after changing the terrain).
[RequireComponent(typeof(MeshFilter))]
public class FloodSurface : MonoBehaviour
{
    public FloodController flood;
    public float normalLevel = 0.8f;     // height of the river without flood

    const float Lag = 0.25f;             // starts this far under the ground ...
    const float Fill = 2.5f;             // ... and fills faster than the river rises

    Mesh mesh;
    Vector3[] points;
    readonly List<Vector4> data = new List<Vector4>();
    float shownRise = -1;

    // Water height at a point. d.x: how much lower than the river it is out here,
    // d.y: river level at which the water gets here, d.z: height of the ground
    public static float Height(Vector4 d, float level)
    {
        if (d.x <= 0) return level;
        return Mathf.Min(level - d.x, d.z - Lag + Fill * (level - d.y));
    }

    const float Cell = 1.5f;             // distance between the points
    int[,] at;                           // point number + 1 in each cell
    float minX, minZ;
    public bool Ready { get { return points != null; } }

    // Height of the water and of the ground near a place. False: the river never gets there.
    public bool Sample(Vector3 p, float level, out float water, out float ground)
    {
        water = ground = -100;
        if (at == null) MakeCells();
        int x = Mathf.RoundToInt((p.x - minX) / Cell), z = Mathf.RoundToInt((p.z - minZ) / Cell);
        if (x < 0 || z < 0 || x >= at.GetLength(0) || z >= at.GetLength(1) || at[x, z] == 0) return false;
        Vector4 d = data[at[x, z] - 1];
        water = Height(d, level);
        ground = d.z;
        return true;
    }

    void MakeCells()
    {
        float maxX = minX = points[0].x, maxZ = minZ = points[0].z;
        foreach (Vector3 p in points)
        {
            minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
            minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
        }
        at = new int[Mathf.RoundToInt((maxX - minX) / Cell) + 1, Mathf.RoundToInt((maxZ - minZ) / Cell) + 1];
        for (int i = 0; i < points.Length; i++)
            at[Mathf.RoundToInt((points[i].x - minX) / Cell), Mathf.RoundToInt((points[i].z - minZ) / Cell)] = i + 1;
    }

    void Start()
    {
        MeshFilter filter = GetComponent<MeshFilter>();
        if (!flood || !filter.sharedMesh) { enabled = false; return; }
        mesh = filter.mesh;              // a copy, the asset stays as it is
        mesh.MarkDynamic();
        points = mesh.vertices;
        mesh.GetUVs(1, data);
    }

    void LateUpdate()
    {
        float rise = flood.CurrentRise;
        if (Mathf.Abs(rise - shownRise) < 0.002f && (rise > 0) == (shownRise > 0)) return;
        shownRise = rise;
        for (int i = 0; i < points.Length; i++) points[i].y = Height(data[i], normalLevel + rise);
        mesh.vertices = points;
    }

    void OnDestroy() { if (mesh) Destroy(mesh); }
}

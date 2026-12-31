using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

// Marks the ground of the village for walking: roads, the river, and low ground that a flood covers.
// The bake of the walking map calls it; SmartNPC gives each kind its cost.
public static class WalkAreaBuilder
{
    const float Cell = 3f, Top = 1.9f;
    static readonly string[] Names = { "Road", "Low ground", "" };       // areas 3, 4 and 5
    const int River = 1, Road = 3, Low = 4;                             // 1: nobody can walk there, people use the bridge

    public static string Build()
    {
        FloodSurface surface = Object.FindObjectOfType<FloodSurface>(true);
        Terrain terrain = Terrain.activeTerrain;
        if (!surface || !terrain) return "no river or terrain here";
        NameAreas();

        Mesh river = surface.GetComponent<MeshFilter>().sharedMesh;
        Vector3[] v = river.vertices;
        List<Vector4> d = new List<Vector4>();
        river.GetUVs(1, d);
        Vector3 o = terrain.transform.position, size = terrain.terrainData.size;
        int w = Mathf.CeilToInt(size.x / Cell), h = Mathf.CeilToInt(size.z / Cell);
        int[,] kind = new int[w, h];

        // the sandy paint of the terrain is the road
        TerrainData data = terrain.terrainData;
        float[,,] paint = data.GetAlphamaps(0, 0, data.alphamapWidth, data.alphamapHeight);
        for (int x = 0; x < w; x++)
            for (int z = 0; z < h; z++)
            {
                int a = Mathf.Min(data.alphamapWidth - 1, (int)((x + 0.5f) * Cell / size.x * data.alphamapWidth)),
                    b = Mathf.Min(data.alphamapHeight - 1, (int)((z + 0.5f) * Cell / size.z * data.alphamapHeight));
                if (paint[b, a, 3] > 0.5f) kind[x, z] = Road;
            }
        for (int i = 0; i < v.Length; i++)
        {
            int x = (int)((v[i].x - o.x) / Cell), z = (int)((v[i].z - o.z) / Cell);
            if (v[i].x < o.x || v[i].z < o.z || x >= w || z >= h) continue;
            if (FloodSurface.Height(d[i], surface.normalLevel) > d[i].z + 0.05f) kind[x, z] = River;
            else if (kind[x, z] != River && FloodSurface.Height(d[i], Top) > d[i].z + 0.1f) kind[x, z] = Low;
        }

        // only the marks made by this tool are replaced
        Transform village = surface.transform.parent, old = village.Find("Walking areas");
        if (old) Object.DestroyImmediate(old.gameObject);
        GameObject g = new GameObject("Walking areas");
        g.transform.SetParent(village, false);
        g.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        int count = 0;
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                int k = kind[x, z];
                if (k == 0) continue;
                int x1 = x, z1 = z;
                while (x1 + 1 < w && x1 - x < 7 && kind[x1 + 1, z] == k) x1++;
                for (bool more = true; more && z1 + 1 < h && z1 - z < 7;)
                {
                    for (int q = x; q <= x1; q++) if (kind[q, z1 + 1] != k) more = false;
                    if (more) z1++;
                }
                float low = 1000, high = -1000;
                for (int a = x; a <= x1 + 1; a++)
                    for (int b = z; b <= z1 + 1; b++)
                    {
                        float y = terrain.SampleHeight(new Vector3(o.x + a * Cell, 0, o.z + b * Cell)) + o.y;
                        low = Mathf.Min(low, y);
                        high = Mathf.Max(high, y);
                    }
                for (int a = x; a <= x1; a++) for (int b = z; b <= z1; b++) kind[a, b] = 0;
                float bottom = low - 0.8f, top = high + 0.5f;
                if (k != Road) top = Mathf.Min(top, k == River ? 1.3f : 1.75f);      // the bridge deck is at 1.8 to 2.0
                NavMeshModifierVolume box = g.AddComponent<NavMeshModifierVolume>();
                box.area = k;
                // only the ground: the bridge above it stays an ordinary way
                box.size = new Vector3((x1 - x + 1) * Cell, top - bottom, (z1 - z + 1) * Cell);
                box.center = new Vector3(o.x + (x + x1 + 1) * Cell / 2, (bottom + top) / 2, o.z + (z + z1 + 1) * Cell / 2);
                count++;
            }
        return count + " marks";
    }

    static void NameAreas()
    {
        SerializedObject s = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/NavMeshAreas.asset")[0]);
        SerializedProperty areas = s.FindProperty("areas");
        for (int i = 0; i < Names.Length; i++) areas.GetArrayElementAtIndex(i + 3).FindPropertyRelative("name").stringValue = Names[i];
        s.ApplyModifiedProperties();
        AssetDatabase.SaveAssets();
    }
}

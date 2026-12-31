using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Makes the mesh of FloodSurface from the river blocks and the terrain
public static class FloodSurfaceBuilder
{
    const string MeshPath = "Assets/Scenes/VillageScene/RiverSurface.asset";
    const float Cell = 1.5f, Reach = 34f;

    [MenuItem("Tools/Rebuild River Surface")]
    public static void Rebuild() { Debug.Log(Build()); }

    // How much lower the water is, this far outside the river
    // Steep at the bank, then far over the low ground
    static float Loss(float d)
    {
        if (d <= 3) return d <= 0 ? 0 : 0.06f * d + 0.0075f * d * d;
        return 0.2475f + 0.02f * (d - 3) + 0.0016f * (d - 3) * (d - 3);
    }

    public static string Build()
    {
        FloodSurface surface = Object.FindObjectOfType<FloodSurface>(true);
        if (!surface || !surface.flood) return "No FloodSurface in this scene";
        List<Transform> blocks = new List<Transform>();
        foreach (Transform root in surface.flood.AllRoots)
            foreach (Transform b in root) if (b.GetComponent<MeshFilter>()) blocks.Add(b);

        Terrain terrain = Terrain.activeTerrain;
        Vector3 o = terrain.transform.position, size = terrain.terrainData.size;
        Bounds all = new Bounds(blocks[0].position, Vector3.zero);
        foreach (Transform b in blocks) all.Encapsulate(b.GetComponent<Renderer>().bounds);
        all.Expand(2 * Reach);
        int w = Mathf.CeilToInt(all.size.x / Cell) + 1, h = Mathf.CeilToInt(all.size.z / Cell) + 1;
        float[] loss = new float[w * h], ground = new float[w * h], spill = new float[w * h];
        bool[] use = new bool[w * h];
        for (int i = 0; i < w * h; i++)
        {
            Vector3 p = At(i, w, all.min);
            float d = Outside(blocks, p);
            loss[i] = Loss(d);
            bool land = p.x >= o.x && p.z >= o.z && p.x <= o.x + size.x && p.z <= o.z + size.z;
            ground[i] = land ? terrain.SampleHeight(p) + o.y : -5;
            use[i] = d <= 0 || (land && d <= Reach);
            spill[i] = d <= 0 ? -10 : 1000;
        }
        // the lowest river level that reaches each point: over the lowest way there
        for (bool changed = true; changed;)
        {
            changed = false;
            for (int pass = 0; pass < 2; pass++)
                for (int n = 0; n < w * h; n++)
                {
                    int i = pass == 0 ? n : w * h - 1 - n, x = i % w, z = i / w;
                    if (!use[i] || loss[i] <= 0) continue;
                    float best = 1000;
                    for (int k = 0; k < 9; k++)
                    {
                        int a = x + k % 3 - 1, b = z + k / 3 - 1;
                        if (a >= 0 && b >= 0 && a < w && b < h && use[b * w + a]) best = Mathf.Min(best, spill[b * w + a]);
                    }
                    best = Mathf.Max(best, ground[i] + loss[i]);
                    if (best < spill[i] - 0.0005f) { spill[i] = best; changed = true; }
                }
        }
        // behind the bank it stays dry until the river rises
        float dry = Loss(3);
        for (int i = 0; i < w * h; i++)
            if (loss[i] > dry) spill[i] = Mathf.Max(spill[i], surface.normalLevel + 0.08f);
        float top = surface.normalLevel + surface.flood.maxRise;
        int[] number = new int[w * h];
        List<Vector3> v = new List<Vector3>(), normals = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<Vector4> data = new List<Vector4>();
        List<int> tris = new List<int>();
        System.Func<int, bool> wet = i => use[i] && (loss[i] <= 0 || spill[i] < top + 0.1f);
        System.Func<int, int> vertex = i =>
        {
            if (number[i] > 0) return number[i] - 1;
            Vector3 p = At(i, w, all.min);
            Vector4 d = new Vector4(loss[i], spill[i], ground[i], 0);
            p.y = FloodSurface.Height(d, surface.normalLevel);
            v.Add(p); normals.Add(Vector3.up); uv.Add(new Vector2(p.x, p.z) / 50f); data.Add(d);
            return (number[i] = v.Count) - 1;
        };
        for (int z = 0; z < h - 1; z++)
            for (int x = 0; x < w - 1; x++)
            {
                int a = z * w + x, b = a + 1, c = a + w, e = c + 1;
                if (!use[a] || !use[b] || !use[c] || !use[e] || !(wet(a) || wet(b) || wet(c) || wet(e))) continue;
                int va = vertex(a), vb = vertex(b), vc = vertex(c), ve = vertex(e);
                tris.AddRange(new[] { va, vc, vb, vb, vc, ve });
            }

        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        bool isNew = !mesh;
        if (isNew) mesh = new Mesh();
        mesh.Clear();
        mesh.name = "RiverSurface";
        mesh.indexFormat = v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.SetVertices(v);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uv);
        mesh.SetUVs(1, data);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateTangents();
        Bounds box = mesh.bounds;
        box.Encapsulate(new Vector3(box.center.x, top + 0.5f, box.center.z));   // also right when it has risen
        mesh.bounds = box;
        if (isNew) AssetDatabase.CreateAsset(mesh, MeshPath);
        EditorUtility.SetDirty(mesh);
        AssetDatabase.SaveAssets();
        surface.GetComponent<MeshFilter>().sharedMesh = mesh;
        EditorSceneManager.MarkSceneDirty(surface.gameObject.scene);
        return "river surface: " + v.Count + " points, " + tris.Count / 3 + " triangles";
    }

    static Vector3 At(int i, int w, Vector3 min) { return new Vector3(min.x + i % w * Cell, 0, min.z + i / w * Cell); }

    // Metres outside the river, 0 in it
    static float Outside(List<Transform> blocks, Vector3 p)
    {
        float best = 1000;
        foreach (Transform b in blocks)
        {
            Bounds m = b.GetComponent<MeshFilter>().sharedMesh.bounds;
            Vector3 l = b.InverseTransformPoint(new Vector3(p.x, b.position.y, p.z)) - m.center, s = b.lossyScale;
            float x = Mathf.Max(0, Mathf.Abs(l.x) - m.extents.x) * s.x, z = Mathf.Max(0, Mathf.Abs(l.z) - m.extents.z) * s.z;
            best = Mathf.Min(best, Mathf.Sqrt(x * x + z * z));
        }
        return best;
    }
}

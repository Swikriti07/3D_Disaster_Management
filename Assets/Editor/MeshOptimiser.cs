using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Lighter copies of a few extremely detailed models, for VillageScene and CityScene only.
// 1. Export writes each heavy mesh to Temp/meshes.  2. Blender reduces it.
// 3. Import saves the result in Assets/OptimisedMeshes.  4. Swap puts it into the open scene.
// The original model files and SampleScene are never changed.
public static class MeshOptimiser
{
    const string Work = "Temp/meshes", Target = "Assets/OptimisedMeshes";

    // part of the model's path, share of triangles to keep, smallest mesh worth reducing
    static readonly object[][] Rules =
    {
        new object[] { "realistic-domestic-goat", 0.015f, 6000 },
        new object[] { "chicken-and-pig-kennel", 0.15f, 6000 },   // fence panels "(gard)": 0.4
        new object[] { "domestic-pig-male", 0.25f, 6000 },
        new object[] { "HouseInteriorPack/", 0f, 3000 },             // 0 = by size, see Share
        new object[] { "Material/Untitled.fbx", 0.3f, 6000 },
        new object[] { "Houses/Bridge.FBX", 0.35f, 20000 },
        new object[] { "Potato_plants_Collection", 0.4f, 6000 },
        new object[] { "garden-flower-vegetation", 0.3f, 6000 },
        new object[] { "Environment/white-flower", 0.25f, 6000 },
        new object[] { "Environment/flower/", 0.3f, 6000 },
        new object[] { "b8_free_textures/building.fbx", 0.35f, 15000 },
    };

    static long Triangles(Mesh m)
    {
        long t = 0;
        for (int s = 0; s < m.subMeshCount; s++) t += m.GetIndexCount(s) / 3;
        return t;
    }

    static string Key(Mesh m)
    {
        string guid;
        long id;
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m, out guid, out id);
        return guid.Substring(0, 8) + "_" + id;
    }

    // Furniture: about 3500 triangles per metre
    static float Share(Mesh m, float share, float metres)
    {
        return share > 0 ? share : Mathf.Clamp(Mathf.Max(1200, metres * 3500) / Triangles(m), 0.02f, 1);
    }

    public static string Export()
    {
        Directory.CreateDirectory(Work);
        int n = 0;
        var done = new HashSet<Mesh>();
        foreach (MeshFilter f in Object.FindObjectsOfType<MeshFilter>())
        {
            Mesh m = f.sharedMesh;
            if (!m || !done.Add(m)) continue;
            string path = AssetDatabase.GetAssetPath(m);
            object[] rule = Rules.FirstOrDefault(r => path.Contains((string)r[0]));
            if (rule == null || Triangles(m) < (int)rule[2]) continue;
            Renderer r0 = f.GetComponent<Renderer>();
            float share = Share(m, (float)rule[1], r0 ? r0.bounds.size.magnitude : 1);
            string file = Work + "/" + Key(m) + ".in";
            if (share > 0.7f || File.Exists(file)) continue;
            Write(m, file, share);
            File.AppendAllText(Work + "/names.txt", Key(m) + "\t" + m.name + "\t" + Triangles(m) + "\t" + share + "\t" + path + "\n");
            n++;
        }
        return n + " meshes exported";
    }

    static void Write(Mesh m, string file, float share)
    {
        using (var data = MeshUtility.AcquireReadOnlyMeshData(m))
        using (var w = new BinaryWriter(File.Create(file)))
        {
            var d = data[0];
            var v = new Unity.Collections.NativeArray<Vector3>(d.vertexCount, Unity.Collections.Allocator.Temp);
            var uv = new Unity.Collections.NativeArray<Vector2>(d.vertexCount, Unity.Collections.Allocator.Temp);
            d.GetVertices(v);
            bool hasUv = d.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0);
            if (hasUv) d.GetUVs(0, uv);
            w.Write(share);
            w.Write(d.vertexCount);
            w.Write(d.subMeshCount);
            for (int i = 0; i < v.Length; i++) { w.Write(v[i].x); w.Write(v[i].y); w.Write(v[i].z); }
            for (int i = 0; i < v.Length; i++) { w.Write(uv[i].x); w.Write(uv[i].y); }
            for (int s = 0; s < d.subMeshCount; s++)
            {
                int count = d.GetSubMesh(s).topology == MeshTopology.Triangles ? d.GetSubMesh(s).indexCount : 0;
                var idx = new Unity.Collections.NativeArray<int>(count, Unity.Collections.Allocator.Temp);
                if (count > 0) d.GetIndices(idx, s);
                w.Write(count);
                for (int i = 0; i < count; i++) w.Write(idx[i]);
                idx.Dispose();
            }
            v.Dispose();
            uv.Dispose();
        }
    }

    public static string Import()
    {
        if (!AssetDatabase.IsValidFolder(Target)) AssetDatabase.CreateFolder("Assets", "OptimisedMeshes");
        int n = 0;
        foreach (string file in Directory.GetFiles(Work, "*.out"))
        {
            string asset = Target + "/" + Path.GetFileNameWithoutExtension(file) + ".asset";
            Mesh m = AssetDatabase.LoadAssetAtPath<Mesh>(asset);
            bool isNew = !m;
            if (isNew) m = new Mesh(); else m.Clear();
            using (var r = new BinaryReader(File.OpenRead(file)))
            {
                int count = r.ReadInt32(), subs = r.ReadInt32();
                Vector3[] v = new Vector3[count], nor = new Vector3[count];
                Vector2[] uv = new Vector2[count];
                for (int i = 0; i < count; i++)
                {
                    v[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    nor[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                }
                if (count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.vertices = v;
                m.normals = nor;
                m.uv = uv;
                m.subMeshCount = subs;
                for (int s = 0; s < subs; s++)
                {
                    int[] t = new int[r.ReadInt32()];
                    for (int i = 0; i < t.Length; i++) t[i] = r.ReadInt32();
                    m.SetTriangles(t, s);
                }
            }
            m.RecalculateBounds();
            m.RecalculateTangents();
            MeshUtility.Optimize(m);
            m.name = Path.GetFileNameWithoutExtension(file);
            if (isNew) AssetDatabase.CreateAsset(m, asset); else EditorUtility.SetDirty(m);
            n++;
        }
        AssetDatabase.SaveAssets();
        return n + " meshes imported";
    }

    public static string Swap()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.name != "VillageScene" && scene.name != "CityScene") return "only for VillageScene and CityScene";
        var light = new Dictionary<Mesh, Mesh>();
        Func<Mesh, Mesh> get = m =>
        {
            Mesh l;
            if (light.TryGetValue(m, out l)) return l;
            string path = AssetDatabase.GetAssetPath(m);
            l = path.StartsWith(Target) || !Rules.Any(r => path.Contains((string)r[0])) ? null
                : AssetDatabase.LoadAssetAtPath<Mesh>(Target + "/" + Key(m) + ".asset");
            return light[m] = l;
        };
        long before = 0, after = 0;
        int n = 0;
        foreach (MeshFilter f in Object.FindObjectsOfType<MeshFilter>(true))
        {
            if (!f.sharedMesh) continue;
            before += Triangles(f.sharedMesh);
            Mesh l = get(f.sharedMesh);
            if (l) { f.sharedMesh = l; PrefabUtility.RecordPrefabInstancePropertyModifications(f); n++; }
            after += Triangles(f.sharedMesh);
        }
        foreach (MeshCollider c in Object.FindObjectsOfType<MeshCollider>(true))
        {
            Mesh l = c.sharedMesh ? get(c.sharedMesh) : null;
            if (l) { c.sharedMesh = l; PrefabUtility.RecordPrefabInstancePropertyModifications(c); }
        }
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        return scene.name + ": " + n + " objects changed, triangles " + before + " -> " + after;
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Makes the compact VillageScene and CityScene out of a COPY of SampleScene.
// SampleScene itself is only read. Each step writes what it did to Temp/split.txt.
public static partial class SceneSplitter
{
    const string Source = "Assets/Scenes/SampleScene.unity";
    static readonly Rect VillageArea = new Rect(650, 545, 350, 455);
    static readonly Rect CityArea = new Rect(100, 380, 290, 405);

    static string ScenePath(bool city) { return "Assets/Scenes/" + (city ? "CityScene" : "VillageScene") + ".unity"; }
    static string Folder(bool city) { return "Assets/Scenes/" + (city ? "CityScene" : "VillageScene"); }
    public static Rect Area(bool city) { return city ? CityArea : VillageArea; }

    // The terrain is a little larger: the extra strip becomes a wooded ridge that hides the edge.
    // The village needs none in the north and east, where the mountains are.
    static Rect TerrainArea(bool city)
    {
        return city ? Rect.MinMaxRect(55, 335, 435, 830) : Rect.MinMaxRect(610, 505, 1000, 1000);
    }

    static void Log(string s) { File.AppendAllText("Temp/split.txt", s + "\n"); }

    static void Run(string name, Action step)
    {
        // not delayCall: that waits until the Unity window is in front
        EditorApplication.CallbackFunction once = null;
        once = () =>
        {
            EditorApplication.update -= once;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try { step(); Log("DONE " + name + " " + watch.ElapsedMilliseconds + "ms"); }
            catch (Exception e) { Log("FAILED " + name + ": " + e); }
        };
        EditorApplication.update += once;
        EditorApplication.QueuePlayerLoopUpdate();
    }

    public static void Crop(bool city) { Run("crop city=" + city, () => DoCrop(city)); }

    // ---------- 1. Copy the scene and keep only the area ----------
    static void DoCrop(bool city)
    {
        // an earlier copy made by this tool is replaced; the original is never written to
        if (File.Exists(ScenePath(city)))
        {
            if (SceneManager.GetActiveScene().path == ScenePath(city)) EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            File.Copy(Source, ScenePath(city), true);
            AssetDatabase.ImportAsset(ScenePath(city));
        }
        else
        if (!AssetDatabase.CopyAsset(Source, ScenePath(city))) throw new Exception("copy failed");
        Scene scene = EditorSceneManager.OpenScene(ScenePath(city), OpenSceneMode.Single);
        if (scene.path != ScenePath(city)) throw new Exception("wrong scene open");
        int before = Object.FindObjectsOfType<Transform>(true).Length;

        Rect area = Area(city), land = TerrainArea(city);
        Transform village = GameObject.Find("Village").transform;
        foreach (Transform group in Children(village))
        {
            if (group.name == "Directional Light") continue;
            if (group.name == "FloodSystem" || group.name == "WaterSensor" || group.name.StartsWith("AllWater"))
            {
                if (city) Kill(group);
                else if (group.name.StartsWith("AllWater")) CropChildren(group, land);
                continue;
            }
            CropChildren(group, area);
            if (group.childCount == 0) Kill(group);
        }
        CropChildren(GameObject.Find("city").transform, area);
        Transform roads = GameObject.Find("cityRoad").transform;
        Kill(roads.Find("Plane"));                      // the terrain gets a paved ground instead
        CropChildren(roads, area);
        CropChildren(GameObject.Find("Graden (1)").transform, area);
        foreach (string n in new[] { "city", "cityRoad", "Graden (1)" })
        {
            GameObject g = GameObject.Find(n);
            if (g && g.transform.childCount == 0) Kill(g.transform);
        }
        CropChildren(GameObject.Find("SafeLocations").transform, area);
        if (city) Kill(GameObject.Find("FloodWarning").transform);
        else CropChildren(GameObject.Find("FloodWarning").transform, land);

        MakeTerrain(city);
        int after = Object.FindObjectsOfType<Transform>(true).Length;
        EditorSceneManager.SaveScene(scene);
        Log(ScenePath(city) + " objects " + before + " -> " + after);
    }

    static List<Transform> Children(Transform t) { return t.Cast<Transform>().ToList(); }

    static void Kill(Transform t) { if (t) Object.DestroyImmediate(t.gameObject); }

    static void CropChildren(Transform parent, Rect area)
    {
        foreach (Transform t in Children(parent))
        {
            // the road crossings carry long roads as children: judge those one by one
            if (t.name.StartsWith("Road2_X") && t.childCount > 0)
            {
                if (PrefabUtility.IsPartOfPrefabInstance(t.gameObject))
                    PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(t.gameObject),
                        PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                CropChildren(t, area);
                if (t.childCount == 0) Kill(t);
                continue;
            }
            if (!area.Contains(Middle(t))) Kill(t);
        }
    }

    // Centre on the map. Some trees report nonsense sizes, then the position counts.
    static Vector2 Middle(Transform t)
    {
        Vector2 at = new Vector2(t.position.x, t.position.z);
        Renderer[] parts = t.GetComponentsInChildren<Renderer>(true);
        if (parts.Length == 0) return at;
        Bounds b = parts[0].bounds;
        foreach (Renderer r in parts) b.Encapsulate(r.bounds);
        return Mathf.Max(b.size.x, b.size.z) > 135f ? at : new Vector2(b.center.x, b.center.z);
    }

    // ---------- 2. A small terrain cut out of the big one ----------
    // The city is L-shaped: south of z = 575 it ends at x = 345, before the old riverbed
    static readonly Rect CitySouth = Rect.MinMaxRect(100, 380, 345, 785), CityNorth = Rect.MinMaxRect(100, 575, 390, 785);

    static float Outside(bool city, float x, float z)
    {
        return city ? Mathf.Min(Outside(CitySouth, x, z), Outside(CityNorth, x, z)) : Outside(VillageArea, x, z);
    }

    static float Outside(Rect r, float x, float z)
    {
        float dx = Mathf.Max(r.xMin - x, 0, x - r.xMax), dz = Mathf.Max(r.yMin - z, 0, z - r.yMax);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    static float Ridge(bool city, float x, float z)
    {
        float t = Mathf.Clamp01((Outside(city, x, z) - 9f) / 28f);
        return t * t * (3 - 2 * t) * (9f + 9f * Mathf.PerlinNoise(x * 0.035f, z * 0.035f));
    }

    static void MakeTerrain(bool city)
    {
        Terrain terrain = Object.FindObjectOfType<Terrain>();
        TerrainData old = AssetDatabase.LoadAssetAtPath<TerrainData>("Assets/New Terrain.asset");   // only read
        Vector3 size = old.size, origin = Vector3.zero;
        Rect land = TerrainArea(city);
        if (!AssetDatabase.IsValidFolder(Folder(city)))
            AssetDatabase.CreateFolder("Assets/Scenes", city ? "CityScene" : "VillageScene");

        string file = Folder(city) + "/" + (city ? "CityTerrain" : "VillageTerrain") + ".asset";
        TerrainData data = AssetDatabase.LoadAssetAtPath<TerrainData>(file);
        bool isNew = !data;
        if (isNew) data = new TerrainData();
        data.heightmapResolution = 257;
        data.alphamapResolution = 256;
        data.baseMapResolution = 512;
        data.size = new Vector3(land.width, size.y, land.height);
        if (isNew) AssetDatabase.CreateAsset(data, file);

        // heights
        int n = data.heightmapResolution;
        float[,] heights = new float[n, n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float x = land.xMin + land.width * i / (n - 1), z = land.yMin + land.height * j / (n - 1);
                float h = old.GetInterpolatedHeight((x - origin.x) / size.x, (z - origin.z) / size.z);
                // level with the old city ground plane
                if (city) h = Mathf.Lerp(0.6f, h, Mathf.Clamp01((x - 292f) / 6f));
                if (city && Outside(city, x, z) > 3f) h = Mathf.Max(h, 0.6f);
                heights[j, i] = (h + Ridge(city, x, z)) / size.y;
            }
        data.SetHeights(0, 0, heights);

        // paint; the city gets one more layer, paving
        List<TerrainLayer> layers = old.terrainLayers.ToList();
        if (city) layers.Add(Paving(city));
        data.terrainLayers = layers.ToArray();
        int a = data.alphamapResolution, oa = old.alphamapResolution, ol = old.alphamapLayers;
        float[,,] from = old.GetAlphamaps(0, 0, oa, oa);
        float[,,] to = new float[a, a, layers.Count];
        for (int j = 0; j < a; j++)
            for (int i = 0; i < a; i++)
            {
                float x = land.xMin + land.width * (i + 0.5f) / a, z = land.yMin + land.height * (j + 0.5f) / a;
                float fx = Mathf.Clamp((x - origin.x) / size.x * oa - 0.5f, 0, oa - 1.001f);
                float fz = Mathf.Clamp((z - origin.z) / size.z * oa - 0.5f, 0, oa - 1.001f);
                int ix = (int)fx, iz = (int)fz;
                float u = fx - ix, v = fz - iz;
                float paved = 0;
                if (city)
                    paved = Mathf.Clamp01((296f - x + 6f * Mathf.PerlinNoise(x * 0.1f, z * 0.1f)) / 5f)
                          * Mathf.Clamp01(1f - (Outside(city, x, z) - 3f) / 5f);
                for (int l = 0; l < ol; l++)
                    to[j, i, l] = (1 - paved) * Mathf.Lerp(
                        Mathf.Lerp(from[iz, ix, l], from[iz, ix + 1, l], u),
                        Mathf.Lerp(from[iz + 1, ix, l], from[iz + 1, ix + 1, l], u), v);
                if (city) to[j, i, ol] = paved;

                // grass on the city ridge, instead of roads that lead nowhere
                float grass = city ? Mathf.Clamp01((Outside(city, x, z) - 3f) / 5f) : 0;
                for (int l = 0; l < layers.Count && grass > 0; l++)
                    to[j, i, l] = Mathf.Lerp(to[j, i, l], l == 0 ? 1 : 0, grass);
            }
        data.SetAlphamaps(0, 0, to);

        // grass
        data.detailPrototypes = old.detailPrototypes;
        int d = 512, od = old.detailResolution;
        data.SetDetailResolution(d, 32);
        for (int l = 0; l < old.detailPrototypes.Length; l++)
        {
            int[,] was = old.GetDetailLayer(0, 0, od, od, l), now = new int[d, d];
            for (int j = 0; j < d; j++)
                for (int i = 0; i < d; i++)
                {
                    float x = land.xMin + land.width * (i + 0.5f) / d, z = land.yMin + land.height * (j + 0.5f) / d;
                    int ix = Mathf.Clamp((int)((x - origin.x) / size.x * od), 0, od - 1);
                    int iz = Mathf.Clamp((int)((z - origin.z) / size.z * od), 0, od - 1);
                    if (!(city && x < 298f)) now[j, i] = was[iz, ix];
                }
            data.SetDetailLayer(0, 0, l, now);
        }

        // trees and pebbles, plus a small wood on the ridge
        data.treePrototypes = old.treePrototypes;
        List<TreeInstance> trees = new List<TreeInstance>();
        foreach (TreeInstance t in old.treeInstances)
        {
            Vector3 p = Vector3.Scale(t.position, size) + origin;
            if (Outside(city, p.x, p.z) > 0 || (city && p.x < 298f)) continue;
            TreeInstance copy = t;
            copy.position = new Vector3((p.x - land.xMin) / land.width, 0, (p.z - land.yMin) / land.height);
            trees.Add(copy);
        }
        int kept = trees.Count;
        int wood = Array.FindIndex(old.treePrototypes, p => p.prefab.name == "tree_01");
        int bush = Array.FindIndex(old.treePrototypes, p => p.prefab.name == "P_Bush01");
        UnityEngine.Random.InitState(12);
        for (float x = land.xMin + 3; x < land.xMax - 2; x += 6.5f)
            for (float z = land.yMin + 3; z < land.yMax - 2; z += 6.5f)
            {
                float px = x + UnityEngine.Random.Range(-2.4f, 2.4f), pz = z + UnityEngine.Random.Range(-2.4f, 2.4f);
                float off = Outside(city, px, pz);
                if (off < 13f) continue;
                bool shrub = UnityEngine.Random.value < 0.25f;
                float s = UnityEngine.Random.Range(1.3f, 2.1f);
                trees.Add(new TreeInstance
                {
                    prototypeIndex = shrub ? bush : wood,
                    position = new Vector3((px - land.xMin) / land.width, 0, (pz - land.yMin) / land.height),
                    heightScale = s, widthScale = s, rotation = UnityEngine.Random.value * 6.28f,
                    color = Color.white, lightmapColor = Color.white
                });
            }
        data.SetTreeInstances(trees.ToArray(), true);
        EditorUtility.SetDirty(data);

        terrain.terrainData = data;
        terrain.transform.position = new Vector3(land.xMin, origin.y, land.yMin);
        terrain.GetComponent<TerrainCollider>().terrainData = data;
        MeshCollider useless = terrain.GetComponent<MeshCollider>();
        if (useless) Object.DestroyImmediate(useless);  // Unity can't use one on a terrain
        terrain.treeDistance = 400;
        terrain.Flush();
        AssetDatabase.SaveAssets();
        Log("terrain " + data.size + " trees " + old.treeInstanceCount + " -> " + kept + " + ridge " + (trees.Count - kept));
    }

    static TerrainLayer Paving(bool city)
    {
        string path = Folder(city) + "/CityPaving.terrainlayer";
        Material stone = AssetDatabase.LoadAssetAtPath<Material>("Assets/concrete-stairs/Materials/Concrete012_2K_Color.mat");
        TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
        if (layer) return layer;
        layer = new TerrainLayer();
        layer.diffuseTexture = (Texture2D)stone.mainTexture;
        layer.tileSize = new Vector2(7, 7);
        layer.smoothness = 0;
        AssetDatabase.CreateAsset(layer, path);
        return layer;
    }
}

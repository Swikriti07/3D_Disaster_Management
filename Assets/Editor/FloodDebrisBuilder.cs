using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Fills the lists of FloodDebris: the course of the river, the trees and the loose objects
public static class FloodDebrisBuilder
{
    const float Cell = 1.5f, Top = 1.9f;
    static readonly string[] Paths =
    {
        "Assets/Dreamplex/RetroBarnFarmAndBirches/Prefabs/barrel_close_red.prefab",
        "Assets/Dreamplex/RetroBarnFarmAndBirches/Prefabs/barrel_damaged_blue.prefab",
        "Assets/Dreamplex/RetroBarnFarmAndBirches/Prefabs/barrel_open_blue.prefab",
        "Assets/Low-Poly Medieval Market/Prefabs/wooden_box.prefab",
        "Assets/Aletheia/Prefabs/vegetable_crate.prefab",
        "Assets/Low-Poly Medieval Market/Prefabs/basket_02.prefab",
        "Assets/Low-Poly Medieval Market/Prefabs/table_02.prefab",
        "Assets/Aletheia/Prefabs/bench.prefab",
    };
    // groups of things on the bank: x, z, and which of the above
    static readonly float[][] Groups =
    {
        new float[] { 698, 690, 0, 0, 1, 3 },
        new float[] { 687, 662, 7, 4, 5 },
        new float[] { 728, 752, 6, 7, 4 },
        new float[] { 776, 738, 3, 0, 4 },
        new float[] { 822, 746, 2, 0, 6, 3 },
        new float[] { 758, 718, 4, 3, 5, 1 },
    };

    [MenuItem("Tools/Rebuild Flood Debris")]
    public static void Rebuild() { Debug.Log(Build()); }

    public static string Build()
    {
        FloodSurface surface = Object.FindObjectOfType<FloodSurface>(true);
        if (!surface) return "No FloodSurface in this scene";
        Transform village = surface.transform.parent;
        FloodDebris debris = Object.FindObjectOfType<FloodDebris>(true);
        if (!debris)
        {
            GameObject g = new GameObject("Flood debris");
            g.transform.SetParent(village, false);
            debris = g.AddComponent<FloodDebris>();
        }
        debris.flood = surface.flood;
        debris.surface = surface;
        debris.bridge = village.Find("House/Bridge");
        Mesh mesh = surface.GetComponent<MeshFilter>().sharedMesh;
        Vector3[] v = mesh.vertices;
        List<Vector4> d = new List<Vector4>();
        mesh.GetUVs(1, d);

        debris.course = Course(v, d);

        // ---- trees by the river, not the ones in the hills ----
        Vector3 bridgeAt = new Vector3(712, 0, 704), start = new Vector3(826, 0, 734);
        List<Transform> sway = new List<Transform>(), fall = new List<Transform>(), drift = new List<Transform>();
        List<KeyValuePair<float, Transform>> trees = new List<KeyValuePair<float, Transform>>();
        foreach (MeshRenderer r in Object.FindObjectsOfType<MeshRenderer>())
        {
            if (!r.name.StartsWith("tree_01") || !r.transform.parent || !r.transform.parent.name.StartsWith("Stone_2")) continue;
            Vector3 p = r.transform.position;
            float depth = Depth(v, d, p);
            if (depth > 0.15f && Mathf.Min(Flat(p - bridgeAt), Flat(p - start)) < 110)
                trees.Add(new KeyValuePair<float, Transform>(depth, r.transform));
        }
        // the ones people see first: near the bridge and near the start
        System.Func<Transform, float> seen = t => Mathf.Min(Flat(t.position - bridgeAt), Flat(t.position - start));
        trees.Sort((a, b) => seen(a.Value).CompareTo(seen(b.Value)));
        int up = 0, down = 0;
        foreach (KeyValuePair<float, Transform> k in trees)
        {
            Transform t = k.Value;
            Vector3 p = t.position;
            bool apart = true;
            foreach (Transform o in fall) if (Flat(o.position - p) < 9) apart = false;
            foreach (Transform o in drift) if (Flat(o.position - p) < 9) apart = false;
            if (k.Key < 0.6f || !apart || fall.Count + drift.Count >= 16) { sway.Add(t); continue; }
            bool below = p.z < 690 && p.x < 760;                      // downstream of the bridge
            if (below && down < 4 && (down++ >= 0)) drift.Add(t);
            else if (!below && up < 3 && Flat(p - start) < 70 && (up++ >= 0)) drift.Add(t);
            else fall.Add(t);
        }
        debris.swayingTrees = sway.ToArray();
        debris.fallingTrees = fall.ToArray();
        debris.driftingTrees = drift.ToArray();

        // ---- loose objects, only placed once ----
        List<Transform> things = new List<Transform>();
        string log = "";
        foreach (Transform t in debris.transform) things.Add(t);
        if (things.Count == 0)
        {
            Random.InitState(7);
            Physics.SyncTransforms();
            List<Vector3> taken = new List<Vector3>();
            foreach (float[] group in Groups)
            {
                Vector3 at = new Vector3(group[0], 0, group[1]);
                List<int> spots = new List<int>();
                for (int i = 0; i < v.Length; i++)
                    if (Flat(v[i] - at) < 22 && FloodSurface.Height(d[i], surface.normalLevel) < d[i].z - 0.03f
                        && FloodSurface.Height(d[i], Top) - d[i].z > 0.5f) spots.Add(i);
                spots.Sort((a, b) => Flat(v[a] - at).CompareTo(Flat(v[b] - at)));
                int next = 0;
                for (int k = 2; k < group.Length; k++)
                {
                    bool placed = false;
                    for (; next < spots.Count && !placed; next++)
                    {
                        Vector3 p = v[spots[next]] + new Vector3(Random.Range(-0.3f, 0.3f), 0, Random.Range(-0.3f, 0.3f));
                        p.y = Terrain.activeTerrain.SampleHeight(p) + Terrain.activeTerrain.transform.position.y;
                        bool free = true;
                        foreach (Vector3 o in taken) if (Flat(o - p) < 1.7f) free = false;
                        foreach (Collider c in Physics.OverlapSphere(p + Vector3.up * 0.9f, 0.85f, ~0, QueryTriggerInteraction.Ignore))
                            if (!(c is TerrainCollider)) free = false;
                        if (!free) continue;
                        things.Add(Place(Paths[(int)group[k]], p, debris.transform));
                        taken.Add(p);
                        placed = true;
                    }
                    if (!placed) log += " no room at " + at;
                }
            }
        }
        // the two old benches by the water
        foreach (Transform t in village.Find("House"))
            if (t.name.StartsWith("ChairA") && Depth(v, d, t.position) > 0.3f) things.Add(t);
        debris.objects = things.ToArray();
        debris.enabled = false;                       // the menu switches it on for the flood
        EditorUtility.SetDirty(debris);
        EditorSceneManager.MarkSceneDirty(debris.gameObject.scene);
        return "course " + debris.course.Length + " points from " + debris.course[0] + " to " + debris.course[debris.course.Length - 1]
             + ", trees: sway " + sway.Count + ", fall " + fall.Count + ", drift " + drift.Count + ", objects " + things.Count + log;
    }

    static Transform Place(string path, Vector3 p, Transform parent)
    {
        GameObject g = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path));
        foreach (Collider c in g.GetComponentsInChildren<Collider>()) c.enabled = false;
        g.transform.position = Vector3.zero;
        Bounds b = new Bounds();
        foreach (Renderer r in g.GetComponentsInChildren<Renderer>())
            if (b.size == Vector3.zero) b = r.bounds; else b.Encapsulate(r.bounds);
        // one simple box, so that it can move
        Vector3 s = g.transform.lossyScale;
        BoxCollider box = g.AddComponent<BoxCollider>();
        Quaternion back = Quaternion.Inverse(g.transform.rotation);
        Vector3 size = back * b.size;
        box.center = Vector3.Scale(back * b.center, new Vector3(1 / s.x, 1 / s.y, 1 / s.z));
        box.size = new Vector3(Mathf.Abs(size.x / s.x), Mathf.Abs(size.y / s.y), Mathf.Abs(size.z / s.z));
        g.transform.rotation = Quaternion.Euler(0, Random.Range(0, 360), 0) * g.transform.rotation;
        g.transform.position = p + Vector3.up * (0.01f - b.min.y);
        g.transform.SetParent(parent, true);
        return g.transform;
    }

    // Middle of the river, from its north end to its south-west end
    static Vector3[] Course(Vector3[] v, List<Vector4> d)
    {
        Dictionary<Vector2Int, int> cell = new Dictionary<Vector2Int, int>();
        float north = float.MinValue;
        for (int i = 0; i < v.Length; i++)
            if (d[i].x <= 0) { cell[Key(v[i])] = i; north = Mathf.Max(north, v[i].z); }
        float[] far = new float[v.Length];
        Queue<int> open = new Queue<int>();
        for (int i = 0; i < v.Length; i++) far[i] = float.MaxValue;
        foreach (int i in cell.Values) if (v[i].z > north - 4) { far[i] = 0; open.Enqueue(i); }
        while (open.Count > 0)
        {
            int i = open.Dequeue();
            Vector2Int k = Key(v[i]);
            for (int n = 0; n < 9; n++)
            {
                int j;
                if (n == 4 || !cell.TryGetValue(k + new Vector2Int(n % 3 - 1, n / 3 - 1), out j)) continue;
                float to = far[i] + (n % 2 == 0 ? 1.414f : 1f) * Cell;
                if (to < far[j] - 0.01f) { far[j] = to; open.Enqueue(j); }
            }
        }
        const float Bin = 8;
        List<Vector3> sum = new List<Vector3>();
        List<int> count = new List<int>();
        foreach (int i in cell.Values)
        {
            if (far[i] == float.MaxValue) continue;
            int b = (int)(far[i] / Bin);
            while (sum.Count <= b) { sum.Add(Vector3.zero); count.Add(0); }
            sum[b] += v[i];
            count[b]++;
        }
        List<Vector3> line = new List<Vector3>();
        for (int b = 0; b < sum.Count; b++)
            if (count[b] >= 6) { Vector3 p = sum[b] / count[b]; p.y = 0; line.Add(p); }
        for (int pass = 0; pass < 4; pass++)
        {
            Vector3[] old = line.ToArray();
            for (int i = 1; i < old.Length - 1; i++) line[i] = (old[i - 1] + 2 * old[i] + old[i + 1]) / 4;
        }
        return line.ToArray();
    }

    static Vector2Int Key(Vector3 p) { return new Vector2Int(Mathf.RoundToInt(p.x / Cell), Mathf.RoundToInt(p.z / Cell)); }
    static float Flat(Vector3 a) { a.y = 0; return a.magnitude; }

    // Water depth at the highest flood
    static float Depth(Vector3[] v, List<Vector4> d, Vector3 p)
    {
        float best = 4, depth = -1;
        for (int i = 0; i < v.Length; i++)
        {
            float x = v[i].x - p.x, z = v[i].z - p.z, gap = x * x + z * z;
            if (gap < best) { best = gap; depth = FloodSurface.Height(d[i], Top) - d[i].z; }
        }
        return depth;
    }
}

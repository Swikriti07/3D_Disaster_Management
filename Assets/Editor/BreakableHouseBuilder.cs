using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Makes the broken pieces of the houses that the flood reaches. The houses themselves stay as they are.
public static class BreakableHouseBuilder
{
    const string MeshPath = "Assets/Scenes/VillageScene/BrokenHouses.asset";
    const float Top = 1.9f;
    enum Kind { Wall, Roof, Window, Other }

    class Made
    {
        public Kind kind;
        public Transform t;
        public Bounds box;
        public int level = 3;
        public float delay;
        public bool floats, hollow;
    }
    class Part
    {
        public List<Renderer> renderers = new List<Renderer>();
        public List<Collider> colliders = new List<Collider>();
        public List<Made> made = new List<Made>();
    }

    static Vector3[] v;
    static List<Vector4> d;
    static FloodSurface surface;
    static Transform store;
    static List<Part> parts;
    static List<Mesh> meshes;

    [MenuItem("Tools/Rebuild Breakable Houses")]
    public static void Rebuild() { Debug.Log(Build()); }

    public static string Build()
    {
        surface = Object.FindObjectOfType<FloodSurface>(true);
        if (!surface) return "No FloodSurface in this scene";
        Transform village = surface.transform.parent;
        Mesh river = surface.GetComponent<MeshFilter>().sharedMesh;
        v = river.vertices;
        d = new List<Vector4>();
        river.GetUVs(1, d);
        meshes = new List<Mesh>();
        Random.InitState(11);

        // only the pieces made by this tool are replaced
        Transform all = village.Find("Broken house parts");
        if (all) Object.DestroyImmediate(all.gameObject);
        all = new GameObject("Broken house parts").transform;
        all.SetParent(village, false);

        string log = "";
        log += Yellow(all, village.Find("House/Bridge house 5"), true, 0.8f);
        log += Med(all, village.Find("House/Bridge house 1"), true, 0.8f);
        log += Yellow(all, village.Find("House/Bridge house 6"), false, 0);
        log += Yellow(all, village.Find("House/Bridge house 4"), false, 0);
        log += Yellow(all, village.Find("RiverHouses/House yellow"), false, 0);
        log += Med(all, village.Find("RiverHouses/MedHouse_1 (9)"), false, 0);
        log += Tall(all, village.Find("RiverHouses/House (1)"));
        string[] shop = { "Power", "Door", "Window (Glass)", "Menu Board", "Menu", "Door Handle" };
        log += Loose(all, village.Find("House/Coffee shop 1 (4)"), true, shop);
        log += Loose(all, village.Find("House/Coffee shop 1"), true, shop);
        // its porch: window, steps and railing
        log += Loose(all, village.Find("House/village+house (8)"), true, new[] { "Mesh13", "Mesh46", "Mesh42", "Mesh35", "Mesh40", "Mesh34", "Mesh36", "Mesh37", "Mesh38", "Mesh39", "Mesh41" });
        log += Loose(all, village.Find("House/logcottage 1 (4)"), false, null);

        AssetDatabase.DeleteAsset(MeshPath);
        if (meshes.Count > 0)
        {
            AssetDatabase.CreateAsset(meshes[0], MeshPath);
            for (int i = 1; i < meshes.Count; i++) AssetDatabase.AddObjectToAsset(meshes[i], MeshPath);
            AssetDatabase.SaveAssets();
        }
        EditorSceneManager.MarkSceneDirty(village.gameObject.scene);
        return log;
    }

    // ---------- The houses ----------
    static void Begin(Transform all, Transform house)
    {
        store = new GameObject(house.name + " parts").transform;
        store.SetParent(all, false);
        parts = new List<Part>();
    }

    // The coloured one-storey houses: walls, roof and windows are boxes
    static string Yellow(Transform all, Transform house, bool collapse, float collapseDepth)
    {
        if (!house) return "house not found\n";
        Begin(all, house);
        Vector3 river = River(house.position);
        List<Transform> walls = new List<Transform>();
        foreach (Transform t in house)
        {
            if (t.name == "Base" || !IsBox(t)) continue;
            float high = Size(t).y;
            if (high > 3) walls.Add(t);
            else if (collapse) Boxes(t, high < 0.3f ? Kind.Roof : Kind.Wall, 2, high < 0.3f ? 2 : 1);
        }
        walls.Sort((a, b) => Far(a, river).CompareTo(Far(b, river)));
        for (int i = 0; i < walls.Count; i++)
        {
            float wide = Mathf.Max(Size(walls[i]).x, Size(walls[i]).z);
            if (collapse) Boxes(walls[i], Kind.Wall, wide > 3.5f ? 3 : 1, 2);
            else if (i == 0) Boxes(walls[i], Kind.Wall, 4, 3);
        }
        Windows(walls, collapse ? walls.Count : 1);
        if (collapse)
            foreach (string n in new[] { "Wood Stairs/Group1/Mesh1", "SM_Furniture_06", "SM_Furniture_13" })
                if (house.Find(n)) {
                    Copy(house.Find(n), Kind.Other, 3, 1, n.StartsWith("SM"));
                    if (n.StartsWith("Wood")) Flatten(parts[parts.Count - 1].made[0], 0.3f, true);
                }
        return Finish(house, river, collapse, collapseDepth, true);
    }

    // The two-storey house in the river bend: only the ground floor wall on the river side
    static string Tall(Transform all, Transform house)
    {
        if (!house) return "house not found\n";
        Begin(all, house);
        Vector3 river = River(house.position);
        List<Transform> walls = new List<Transform>();
        foreach (Transform t in house.Find("1st"))
            if (t.name.StartsWith("Cube") && IsBox(t) && Size(t).y > 3) walls.Add(t);
        walls.Sort((a, b) => Deep(b).CompareTo(Deep(a)));
        Boxes(walls[0], Kind.Wall, 4, 3);
        Windows(walls, 1);
        return Finish(house, river, false, 0, true);
    }

    // The timber house: boxes between beams, and a tiled roof
    static string Med(Transform all, Transform house, bool collapse, float collapseDepth)
    {
        if (!house) return "house not found\n";
        Begin(all, house);
        Vector3 river = River(house.position);
        foreach (Transform t in house)
            if (t.name.StartsWith("Cube"))
            {
                Vector3 s = Size(t);
                Boxes(t, Kind.Wall, Mathf.Max(s.x, s.z) > 3 ? 2 : 1, s.y > 3 ? 2 : 1);
            }
        if (!collapse) return Finish(house, river, false, 0, true);     // only the walls between the beams
        Split(house, new[] { "tile_large", "Plane.001", "roof_frame_large" }, Kind.Roof, 3.1f, 20);
        Split(house, new[] { "tile_small", "roof_small", "roof_frame_small" }, Kind.Roof, 20, 20);
        Split(house, new[] { "Plane.002" }, Kind.Roof, 20, 20);
        Split(house, new[] { "chim" }, Kind.Roof, 20, 20);
        Split(house, new[] { "House_main" }, Kind.Other, 4.2f, 3.2f);
        Part beams = parts[parts.Count - 1];
        for (int i = 0; i < beams.made.Count; i += 2) beams.made[i].floats = true;      // some float away
        foreach (Made m in beams.made) Flatten(m, 0.3f, true);
        foreach (Part p in parts) if (p != beams) foreach (Made m in p.made) if (m.kind == Kind.Roof) Flatten(m, 0.5f, false);
        // the whole house also has one collider of its own
        beams.colliders.AddRange(house.GetComponents<Collider>());
        return Finish(house, river, true, collapseDepth, true);
    }

    // Things that stand loosely at or around a house
    static string Loose(Transform all, Transform house, bool counts, string[] names)
    {
        if (!house) return "house not found\n";
        Begin(all, house);
        Vector3 river = River(house.position);
        foreach (MeshRenderer r in house.GetComponentsInChildren<MeshRenderer>())
        {
            bool fence = names == null && (r.name.StartsWith("white_fence_side") || r.name.StartsWith("white_fence_gate"));
            if (fence && DepthAt(r.bounds.center) < 0.15f) continue;
            int i = names == null ? -1 : System.Array.IndexOf(names, r.name);
            if (!fence && i < 0) continue;
            Copy(r.transform, Kind.Other, fence ? Random.Range(1, 3) : i == 0 || i > 2 ? 1 : 2, Random.Range(0f, 4f), fence || i > 2);
        }
        return Finish(house, river, false, 0, counts);
    }

    // ---------- Which piece breaks when ----------
    static string Finish(Transform house, Vector3 river, bool collapse, float collapseDepth, bool counts)
    {
        List<Made> made = new List<Made>();
        foreach (Part p in parts) made.AddRange(p.made);
        foreach (Made m in made) m.box = Box(m.t);
        float floor = float.MaxValue;
        foreach (Made m in made) floor = Mathf.Min(floor, m.box.min.y);
        System.Comparison<Made> near = (a, b) => Flat(a.box.center - river).CompareTo(Flat(b.box.center - river));

        List<Made> low = made.FindAll(m => m.kind == Kind.Wall && m.box.min.y < floor + 0.7f);
        low.Sort(near);
        if (low.Count > 0)
        {
            foreach (Made m in made) if (m.kind != Kind.Other) m.level = collapse ? 3 : 9;
            int heavy = collapse ? 5 : 3;
            for (int i = 0; i < low.Count && i <= heavy; i++) low[i].level = i == 0 ? 1 : 2;
            List<Made> roof = made.FindAll(m => m.kind == Kind.Roof);
            roof.Sort(near);
            for (int i = 0; i < roof.Count && i < 2 && collapse; i++) roof[i].level = 2;
            // what the broken wall carried falls with it
            List<Made> windows = made.FindAll(m => m.kind == Kind.Window);
            windows.Sort(near);
            for (int i = 0; i < windows.Count; i++)
            {
                if (i == 0) windows[i].level = 1;
                Bounds b = windows[i].box;
                b.Expand(0.1f);
                foreach (Made w in low) if (w.level < windows[i].level && w.box.Intersects(b)) windows[i].level = w.level;
            }
            foreach (Made m in made)
            {
                float high = Mathf.Clamp01((m.box.center.y - floor) / 6);
                m.delay = m.level == 1 ? Random.Range(0f, 1.5f)
                        : m.level == 2 ? (m.kind == Kind.Roof ? Random.Range(3f, 5f) : Random.Range(0f, 4f))
                        // the river side gives way first, the roof comes down last
                        : Mathf.Min(1.2f, Flat(m.box.center - river) * 0.02f) + high * 0.9f + Random.Range(0f, 0.4f);
            }
        }

        BreakableHouse h = house.GetComponent<BreakableHouse>();
        if (!h) h = house.gameObject.AddComponent<BreakableHouse>();
        h.flood = surface.flood;
        h.surface = surface;
        h.debris = Object.FindObjectOfType<FloodDebris>(true);
        h.canCollapse = collapse;
        h.counts = counts;
        if (collapse) h.collapseDepth = collapseDepth;
        h.probes = Probes(house, made, counts);
        List<BreakableHouse.Piece> pieces = new List<BreakableHouse.Piece>();
        int breaks = 0;
        foreach (Part p in parts)
        {
            if (!p.made.Exists(m => m.level < 9))
            {
                foreach (Made m in p.made) Object.DestroyImmediate(m.t.gameObject);
                continue;
            }
            BreakableHouse.Piece piece = new BreakableHouse.Piece();
            piece.renderers = p.renderers.ToArray();
            piece.colliders = p.colliders.ToArray();
            piece.chunks = p.made.ConvertAll(m => new BreakableHouse.Chunk
            {
                body = m.t.GetComponent<Rigidbody>(), level = m.level, delay = m.delay, floats = m.floats, hollow = m.hollow
            }).ToArray();
            foreach (Made m in p.made)
            {
                if (m.level < 9) breaks++;
                m.t.gameObject.SetActive(false);
            }
            pieces.Add(piece);
        }
        h.pieces = pieces.ToArray();
        h.enabled = false;                      // the menu switches it on for the flood
        EditorUtility.SetDirty(h);
        float deep = -1;
        foreach (Vector3 p in h.probes) deep = Mathf.Max(deep, DepthAt(p));
        return house.name + ": " + pieces.Count + " parts, " + breaks + " pieces can break, " + h.probes.Length
             + " probes, deepest " + deep.ToString("F2") + (collapse ? ", can collapse" : "") + "\n";
    }

    // The deepest places right at the house
    static Vector3[] Probes(Transform house, List<Made> made, bool whole)
    {
        List<Bounds> boxes = new List<Bounds>();
        if (whole) { foreach (Renderer r in house.GetComponentsInChildren<Renderer>()) if (r.bounds.min.y < 1.6f) boxes.Add(r.bounds); }
        else foreach (Made m in made) boxes.Add(m.box);
        List<int> at = new List<int>();
        for (int i = 0; i < v.Length; i++)
        {
            if (FloodSurface.Height(d[i], Top) < d[i].z + 0.03f) continue;
            foreach (Bounds b in boxes)
            {
                float x = Mathf.Max(0, Mathf.Abs(v[i].x - b.center.x) - b.extents.x), z = Mathf.Max(0, Mathf.Abs(v[i].z - b.center.z) - b.extents.z);
                if (x * x + z * z < 0.8f * 0.8f) { at.Add(i); break; }
            }
        }
        at.Sort((a, b) => (FloodSurface.Height(d[b], Top) - d[b].z).CompareTo(FloodSurface.Height(d[a], Top) - d[a].z));
        List<Vector3> found = new List<Vector3>();
        for (int i = 0; i < at.Count && i < 4; i++) found.Add(v[at[i]]);
        return found.ToArray();
    }

    // ---------- Making pieces ----------
    // Cuts a box into columns and rows, with its inner lining
    static void Boxes(Transform wall, Kind kind, int columns, int rows)
    {
        Part part = new Part();
        List<Transform> layers = new List<Transform> { wall };
        foreach (Transform c in wall)
            if (IsBox(c) && (Size(c) - Size(wall)).magnitude < 0.5f) layers.Add(c);
        foreach (Transform l in layers)
        {
            part.renderers.Add(l.GetComponent<Renderer>());
            part.colliders.AddRange(l.GetComponents<Collider>());
        }
        // the thin direction is not cut; rows go up
        Vector3 s = Abs(wall.lossyScale);
        int thin = s.x < s.y && s.x < s.z ? 0 : s.y < s.z ? 1 : 2, up = -1;
        for (int a = 0; a < 3; a++)
            if (a != thin && (up < 0 || Mathf.Abs(wall.TransformDirection(Axis(a)).y) > Mathf.Abs(wall.TransformDirection(Axis(up)).y))) up = a;
        int side = 3 - thin - up;
        float[] cx = Cuts(columns);
        for (int i = 0; i < columns; i++)
        {
            float[] cy = Cuts(rows);
            for (int k = 0; k < rows; k++)
            {
                Transform chunk = null;
                foreach (Transform l in layers)
                {
                    GameObject g = new GameObject(wall.name + " piece " + i + k);
                    g.layer = wall.gameObject.layer;
                    g.AddComponent<MeshFilter>().sharedMesh = l.GetComponent<MeshFilter>().sharedMesh;
                    g.AddComponent<MeshRenderer>().sharedMaterials = l.GetComponent<Renderer>().sharedMaterials;
                    Vector3 p = Vector3.zero, size = Vector3.one;
                    p[side] = (cx[i] + cx[i + 1]) / 2 - 0.5f;
                    size[side] = cx[i + 1] - cx[i];
                    p[up] = (cy[k] + cy[k + 1]) / 2 - 0.5f;
                    size[up] = cy[k + 1] - cy[k];
                    g.transform.position = l.TransformPoint(p);
                    g.transform.rotation = l.rotation;
                    g.transform.localScale = Vector3.Scale(l.lossyScale, size);
                    g.transform.SetParent(chunk ? chunk : store, true);
                    if (!chunk) chunk = g.transform;
                }
                Add(part, chunk, kind);
            }
        }
        parts.Add(part);
    }

    static float[] Cuts(int n)
    {
        float[] c = new float[n + 1];
        for (int i = 0; i <= n; i++) c[i] = i == 0 ? 0 : i == n ? 1 : (i + Random.Range(-0.16f, 0.16f)) / n;
        return c;
    }

    static void Windows(List<Transform> walls, int count)
    {
        for (int i = 0; i < walls.Count && i < count; i++)
            foreach (Transform t in walls[i].GetComponentsInChildren<Transform>())
                if (t.name.ToLower().StartsWith("window") && !t.parent.name.ToLower().StartsWith("window")) Copy(t, Kind.Window, 3, 0, false);
    }

    // A small thing breaks off in one piece
    static void Copy(Transform t, Kind kind, int level, float delay, bool floats)
    {
        Part part = new Part();
        part.renderers.AddRange(t.GetComponentsInChildren<Renderer>());
        part.colliders.AddRange(t.GetComponentsInChildren<Collider>());
        GameObject g = Object.Instantiate(t.gameObject, t.parent);
        g.name = t.name + " piece";
        foreach (Component c in g.GetComponentsInChildren<Component>(true))
            if (!(c is Transform) && !(c is MeshFilter) && !(c is MeshRenderer)) Object.DestroyImmediate(c);
        foreach (Transform c in g.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(c.gameObject, 0);
        g.transform.SetParent(store, true);
        Add(part, g.transform, kind);
        Made m = part.made[0];
        m.level = level;
        m.delay = delay;
        m.floats = floats;
        parts.Add(part);
    }

    // Cuts detailed models into sections. Whole beams and tiles stay together.
    static void Split(Transform house, string[] names, Kind kind, float cell, float cellY)
    {
        Part part = new Part();
        Bounds all = new Bounds();
        List<MeshRenderer> source = new List<MeshRenderer>();
        foreach (string n in names)
        {
            MeshRenderer r = house.Find(n).GetComponent<MeshRenderer>();
            source.Add(r);
            part.renderers.Add(r);
            part.colliders.AddRange(r.GetComponents<Collider>());
            if (all.size == Vector3.zero) all = r.bounds; else all.Encapsulate(r.bounds);
        }
        int nx = Mathf.Max(1, Mathf.RoundToInt(all.size.x / cell)), nz = Mathf.Max(1, Mathf.RoundToInt(all.size.z / cell)),
            ny = Mathf.Max(1, Mathf.RoundToInt(all.size.y / cellY));
        System.Func<Vector3, int> bin = p =>
            Mathf.Clamp((int)((p.x - all.min.x) / all.size.x * nx), 0, nx - 1)
            + nx * Mathf.Clamp((int)((p.z - all.min.z) / all.size.z * nz), 0, nz - 1)
            + nx * nz * Mathf.Clamp((int)((p.y - all.min.y) / all.size.y * ny), 0, ny - 1);
        // section -> material -> triangles
        Dictionary<int, Dictionary<Material, List<int>>> bins = new Dictionary<int, Dictionary<Material, List<int>>>();
        List<Vector3> points = new List<Vector3>(), normals = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        foreach (MeshRenderer r in source)
        {
            Mesh mesh = r.GetComponent<MeshFilter>().sharedMesh;
            Vector3[] mv = mesh.vertices, mn = mesh.normals;
            Vector2[] mu = mesh.uv;
            int first = points.Count;
            Matrix4x4 turn = r.transform.localToWorldMatrix.inverse.transpose;
            for (int i = 0; i < mv.Length; i++)
            {
                points.Add(r.transform.TransformPoint(mv[i]));
                normals.Add(turn.MultiplyVector(mn[i]).normalized);
                uvs.Add(i < mu.Length ? mu[i] : Vector2.zero);
            }
            // which points belong together (the same place counts as one point)
            int[] group = new int[mv.Length];
            Dictionary<Vector3, int> same = new Dictionary<Vector3, int>();
            for (int i = 0; i < mv.Length; i++)
            {
                int j;
                if (same.TryGetValue(mv[i], out j)) group[i] = j;
                else { same[mv[i]] = i; group[i] = i; }
            }
            System.Func<int, int> root = i => { while (group[i] != i) i = group[i] = group[group[i]]; return i; };
            int[] tri = mesh.triangles;
            for (int i = 0; i < tri.Length; i += 3)
            {
                group[root(tri[i])] = root(tri[i + 1]);
                group[root(tri[i + 1])] = root(tri[i + 2]);
            }
            Dictionary<int, Bounds> size = new Dictionary<int, Bounds>();
            for (int i = 0; i < mv.Length; i++)
            {
                int g = root(i);
                Bounds b;
                if (size.TryGetValue(g, out b)) b.Encapsulate(points[first + i]); else b = new Bounds(points[first + i], Vector3.zero);
                size[g] = b;
            }
            bool flip = r.transform.localToWorldMatrix.determinant < 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                Material mat = r.sharedMaterials[Mathf.Min(s, r.sharedMaterials.Length - 1)];
                int[] t = mesh.GetTriangles(s);
                for (int i = 0; i < t.Length; i += 3)
                {
                    int a = first + t[i], b = first + t[i + 1], c = first + t[i + 2];
                    Bounds g = size[root(t[i])];
                    bool together = Mathf.Max(g.size.x, g.size.z) < cell * 1.5f;
                    int k = bin(together ? g.center : (points[a] + points[b] + points[c]) / 3);
                    Dictionary<Material, List<int>> into;
                    if (!bins.TryGetValue(k, out into)) bins[k] = into = new Dictionary<Material, List<int>>();
                    List<int> list;
                    if (!into.TryGetValue(mat, out list)) into[mat] = list = new List<int>();
                    list.Add(a);
                    list.Add(flip ? c : b);
                    list.Add(flip ? b : c);
                }
            }
        }
        foreach (KeyValuePair<int, Dictionary<Material, List<int>>> k in bins)
        {
            Dictionary<int, int> number = new Dictionary<int, int>();
            List<Vector3> nv = new List<Vector3>(), nn = new List<Vector3>();
            List<Vector2> nu = new List<Vector2>();
            List<List<int>> subs = new List<List<int>>();
            List<Material> mats = new List<Material>();
            foreach (KeyValuePair<Material, List<int>> m in k.Value)
            {
                List<int> sub = new List<int>();
                foreach (int i in m.Value)
                {
                    int j;
                    if (!number.TryGetValue(i, out j))
                    {
                        number[i] = j = nv.Count;
                        nv.Add(points[i]); nn.Add(normals[i]); nu.Add(uvs[i]);
                    }
                    sub.Add(j);
                }
                subs.Add(sub);
                mats.Add(m.Key);
            }
            Bounds b = new Bounds(nv[0], Vector3.zero);
            foreach (Vector3 p in nv) b.Encapsulate(p);
            for (int i = 0; i < nv.Count; i++) nv[i] -= b.center;
            Mesh mesh = new Mesh { name = house.name + " " + names[0] + " " + k.Key };
            if (nv.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(nv);
            mesh.SetNormals(nn);
            mesh.SetUVs(0, nu);
            mesh.subMeshCount = subs.Count;
            for (int i = 0; i < subs.Count; i++) mesh.SetTriangles(subs[i], i);
            mesh.RecalculateBounds();
            meshes.Add(mesh);
            GameObject g = new GameObject(names[0] + " piece " + k.Key);
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            g.AddComponent<MeshRenderer>().sharedMaterials = mats.ToArray();
            g.transform.position = b.center;
            g.transform.SetParent(store, true);
            Add(part, g.transform, kind);
        }
        parts.Add(part);
    }

    // Open frames and roofs get a low box, so that they come down instead of standing on air
    static void Flatten(Made m, float height, bool hollow)
    {
        m.hollow = hollow;
        BoxCollider box = m.t.GetComponent<BoxCollider>();
        int up = 0;
        for (int a = 1; a < 3; a++) if (Mathf.Abs(m.t.TransformDirection(Axis(a)).y) > Mathf.Abs(m.t.TransformDirection(Axis(up)).y)) up = a;
        Vector3 s = box.size;
        s[up] *= height;
        box.size = s;
    }

    static void Add(Part part, Transform t, Kind kind)
    {
        // a slightly smaller box, so that neighbours do not push each other away
        Bounds b = new Bounds();
        bool any = false;
        foreach (MeshFilter f in t.GetComponentsInChildren<MeshFilter>())
        {
            Bounds m = f.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 p = m.center + Vector3.Scale(m.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
                p = t.InverseTransformPoint(f.transform.TransformPoint(p));
                if (any) b.Encapsulate(p); else b = new Bounds(p, Vector3.zero);
                any = true;
            }
        }
        BoxCollider box = t.gameObject.AddComponent<BoxCollider>();
        box.center = b.center;
        box.size = b.size * 0.9f;
        Rigidbody body = t.gameObject.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        Vector3 s = Vector3.Scale(b.size, Abs(t.lossyScale));
        body.mass = Mathf.Clamp(s.x * s.y * s.z * 120, 5, 200);
        body.drag = 0.05f;
        body.angularDrag = 0.4f;
        part.made.Add(new Made { kind = kind, t = t });
    }

    // ---------- Small helpers ----------
    static bool IsBox(Transform t)
    {
        MeshFilter f = t.GetComponent<MeshFilter>();
        return f && f.sharedMesh && t.GetComponent<Renderer>() && f.sharedMesh.name.StartsWith("Cube") && f.sharedMesh.vertexCount == 24;
    }
    static Vector3 Axis(int a) { Vector3 x = Vector3.zero; x[a] = 1; return x; }
    static Vector3 Abs(Vector3 a) { return new Vector3(Mathf.Abs(a.x), Mathf.Abs(a.y), Mathf.Abs(a.z)); }
    static Vector3 Size(Transform t) { return t.GetComponent<Renderer>().bounds.size; }
    static float Flat(Vector3 a) { a.y = 0; return a.magnitude; }
    static float Far(Transform t, Vector3 river) { return Flat(t.GetComponent<Renderer>().bounds.center - river); }
    static float Deep(Transform t) { return DepthAt(t.GetComponent<Renderer>().bounds.center); }

    static Bounds Box(Transform t)
    {
        Renderer[] r = t.GetComponentsInChildren<Renderer>(true);
        Bounds b = r[0].bounds;
        foreach (Renderer o in r) b.Encapsulate(o.bounds);
        return b;
    }

    // The nearest place in the river
    static Vector3 River(Vector3 p)
    {
        float best = float.MaxValue;
        Vector3 at = p;
        for (int i = 0; i < v.Length; i++)
        {
            float gap = Flat(v[i] - p);
            if (d[i].x <= 0 && gap < best) { best = gap; at = v[i]; }
        }
        return at;
    }

    static float DepthAt(Vector3 p)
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

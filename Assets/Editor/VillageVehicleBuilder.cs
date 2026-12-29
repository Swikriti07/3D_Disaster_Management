using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Builds the low-poly village vehicles (tractor, motorcycle, auto-rickshaw, minibus).
// Menu: Tools > Village > Build Vehicle Prefabs. Only needed to make the prefabs again.
public static class VillageVehicleBuilder
{
    const string Dir = "Assets/city/vehicle/village";
    static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();

    class Part
    {
        readonly Dictionary<Material, List<CombineInstance>> pieces = new Dictionary<Material, List<CombineInstance>>();

        void Add(string colour, Mesh mesh, Vector3 pos, Vector3 rot, Vector3 scale)
        {
            Material m = Paint(colour);
            if (!pieces.ContainsKey(m)) pieces[m] = new List<CombineInstance>();
            pieces[m].Add(new CombineInstance { mesh = mesh, transform = Matrix4x4.TRS(pos, Quaternion.Euler(rot), scale) });
        }

        // a box whose top can be smaller and moved forwards or backwards
        public Part Box(string colour, float x, float y, float z, float w, float h, float l,
                        float topW = 1, float topL = 1, float shift = 0, float tilt = 0)
        {
            Add(colour, TaperedBox(w, h, l, topW, topL, shift), new Vector3(x, y, z), new Vector3(tilt, 0, 0), Vector3.one);
            return this;
        }

        // a round bar between two points
        public Part Bar(string colour, Vector3 a, Vector3 b, float thickness)
        {
            Add(colour, Cylinder(10), (a + b) / 2, Quaternion.FromToRotation(Vector3.up, b - a).eulerAngles,
                new Vector3(thickness, Vector3.Distance(a, b), thickness));
            return this;
        }

        public Part Disc(string colour, float x, float y, float z, float diameter, float width, int sides = 20)
        {
            Add(colour, Cylinder(sides), new Vector3(x, y, z), new Vector3(0, 0, 90), new Vector3(diameter, width, diameter));
            return this;
        }

        public Part Turned(string colour, float angle, float radius, float w, float h, float l, float x = 0)
        {
            Vector3 p = Quaternion.Euler(angle, 0, 0) * new Vector3(0, radius, 0);
            Add(colour, TaperedBox(w, h, l, 1, 1, 0), p + Vector3.right * x, new Vector3(angle, 0, 0), Vector3.one);
            return this;
        }

        public GameObject Make(string name, Transform parent, Vector3 at, string asset)
        {
            var layers = new List<CombineInstance>();
            var used = new List<Material>();
            foreach (var p in pieces)
            {
                Mesh one = new Mesh();
                one.CombineMeshes(p.Value.ToArray(), true, true);
                layers.Add(new CombineInstance { mesh = one, transform = Matrix4x4.identity });
                used.Add(p.Key);
            }
            Mesh mesh = new Mesh { name = name };
            mesh.CombineMeshes(layers.ToArray(), false, false);
            mesh.RecalculateBounds();
            if (AssetDatabase.LoadMainAssetAtPath(asset)) AssetDatabase.AddObjectToAsset(mesh, asset);
            else AssetDatabase.CreateAsset(mesh, asset);

            GameObject g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = at;
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            g.AddComponent<MeshRenderer>().sharedMaterials = used.ToArray();
            return g;
        }
    }

    static Mesh TaperedBox(float w, float h, float l, float topW, float topL, float shift)
    {
        w /= 2; h /= 2; l /= 2;
        Vector3[] c =
        {
            new Vector3(-w, -h, -l), new Vector3(w, -h, -l), new Vector3(w, -h, l), new Vector3(-w, -h, l),
            new Vector3(-w * topW, h, -l * topL + shift), new Vector3(w * topW, h, -l * topL + shift),
            new Vector3(w * topW, h, l * topL + shift), new Vector3(-w * topW, h, l * topL + shift)
        };
        int[] f = { 0,1,2,3, 7,6,5,4, 4,5,1,0, 5,6,2,1, 6,7,3,2, 7,4,0,3 };
        return Flat(c, f, 4);
    }

    static Mesh Cylinder(int sides)
    {
        var v = new List<Vector3>();
        var t = new List<int>();
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.PI * 2 / sides, b = (i + 1) * Mathf.PI * 2 / sides;
            Vector3 p = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) / 2, q = new Vector3(Mathf.Cos(b), 0, Mathf.Sin(b)) / 2;
            Vector3 up = Vector3.up / 2;
            foreach (Vector3 x in new[] { p - up, p + up, q + up,  p - up, q + up, q - up,
                                          up, q + up, p + up,  -up, p - up, q - up })
            { t.Add(v.Count); v.Add(x); }
        }
        Mesh m = new Mesh();
        m.SetVertices(v);
        m.SetTriangles(t, 0);
        m.RecalculateNormals();
        return m;
    }

    static Mesh Flat(Vector3[] c, int[] f, int per)
    {
        var v = new List<Vector3>();
        var t = new List<int>();
        for (int i = 0; i < f.Length; i += per)
        {
            int s = v.Count;
            for (int k = 0; k < per; k++) v.Add(c[f[i + k]]);
            t.AddRange(new[] { s, s + 1, s + 2, s, s + 2, s + 3 });
        }
        Mesh m = new Mesh();
        m.SetVertices(v);
        m.SetTriangles(t, 0);
        m.RecalculateNormals();
        return m;
    }

    static Material Paint(string name)
    {
        Material m;
        if (materials.TryGetValue(name, out m) && m) return m;
        string path = Dir + "/Village " + name + ".mat";
        m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!m)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            Color c; float smooth = 0.35f, metal = 0f;
            switch (name)
            {
                case "red": c = new Color(0.62f, 0.09f, 0.07f); break;
                case "green": c = new Color(0.10f, 0.36f, 0.16f); break;
                case "blue": c = new Color(0.10f, 0.25f, 0.50f); break;
                case "yellow": c = new Color(0.85f, 0.58f, 0.08f); break;
                case "cream": c = new Color(0.80f, 0.76f, 0.66f); break;
                case "rubber": c = new Color(0.05f, 0.05f, 0.05f); smooth = 0.1f; break;
                case "metal": c = new Color(0.45f, 0.46f, 0.48f); smooth = 0.55f; metal = 0.6f; break;
                case "glass": c = new Color(0.10f, 0.15f, 0.18f); smooth = 0.8f; break;
                case "light": c = new Color(0.95f, 0.93f, 0.80f); smooth = 0.7f; break;
                case "tail": c = new Color(0.55f, 0.03f, 0.03f); smooth = 0.6f; break;
                default: c = new Color(0.12f, 0.11f, 0.11f); smooth = 0.2f; break;   // seat
            }
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Metallic", metal);
            m.enableInstancing = true;
            AssetDatabase.CreateAsset(m, path);
        }
        materials[name] = m;
        return m;
    }

    static Part RoadWheel(float diameter, float width, string rim)
    {
        Part p = new Part().Disc("rubber", 0, 0, 0, diameter, width)
                           .Disc(rim, 0, 0, 0, diameter * 0.62f, width + 0.02f);
        for (int i = 0; i < 5; i++) p.Turned("seat", i * 72, diameter * 0.19f, width + 0.04f, diameter * 0.1f, diameter * 0.09f);
        return p.Disc("metal", 0, 0, 0, diameter * 0.16f, width + 0.06f, 10);
    }

    static Part SpokeWheel(float diameter, float width)
    {
        Part p = new Part();
        int n = 20;
        for (int i = 0; i < n; i++)
        {
            p.Turned("rubber", i * 360f / n, diameter / 2 - 0.045f, width, 0.09f, diameter * 0.165f);
            p.Turned("metal", i * 360f / n, diameter / 2 - 0.1f, width * 0.6f, 0.02f, diameter * 0.135f);
        }
        for (int i = 0; i < 8; i++) p.Turned("metal", i * 45, diameter * 0.2f, 0.015f, diameter * 0.38f, 0.015f);
        return p.Disc("metal", 0, 0, 0, 0.12f, width + 0.05f, 10);
    }

    [MenuItem("Tools/Village/Build Vehicle Prefabs")]
    public static void Build()
    {
        Tractor("red");
        Motorcycle("blue");
        Rickshaw("green");
        Minibus("blue");
        AssetDatabase.SaveAssets();
    }

    static GameObject Begin(string name, out string asset)
    {
        asset = Dir + "/" + name + " meshes.asset";
        return new GameObject("Village " + name);
    }

    static void Finish(GameObject root)
    {
        PrefabUtility.SaveAsPrefabAsset(root, Dir + "/" + root.name + ".prefab");
        Object.DestroyImmediate(root);
    }

    static void Tractor(string colour)
    {
        string a;
        GameObject root = Begin("Tractor", out a);
        new Part()
            .Box("seat", 0, 0.62f, 0.45f, 0.5f, 0.35f, 2.1f)                       // chassis
            .Box(colour, 0, 1.05f, 0.95f, 0.68f, 0.55f, 1.35f, 0.88f, 0.98f)       // bonnet
            .Box("seat", 0, 1.03f, 1.64f, 0.56f, 0.44f, 0.05f, 0.9f)               // grille
            .Box("light", -0.2f, 1.2f, 1.67f, 0.12f, 0.12f, 0.04f).Box("light", 0.2f, 1.2f, 1.67f, 0.12f, 0.12f, 0.04f)
            .Box(colour, 0, 0.8f, -0.55f, 0.85f, 0.4f, 1.0f)                       // seat base
            .Box("seat", 0, 1.06f, -0.6f, 0.48f, 0.1f, 0.45f).Box("seat", 0, 1.3f, -0.84f, 0.46f, 0.42f, 0.08f, 1, 1, 0, -8)
            .Box(colour, -0.72f, 1.52f, -0.75f, 0.42f, 0.06f, 1.0f).Box(colour, 0.72f, 1.52f, -0.75f, 0.42f, 0.06f, 1.0f)
            .Box(colour, -0.72f, 1.35f, -0.12f, 0.42f, 0.42f, 0.05f, 1, 1, 0, -35).Box(colour, 0.72f, 1.35f, -0.12f, 0.42f, 0.42f, 0.05f, 1, 1, 0, -35)
            .Box("seat", 0, 1.2f, 0.18f, 0.6f, 0.4f, 0.12f)                        // dashboard
            .Bar("metal", new Vector3(0, 1.3f, 0.15f), new Vector3(0, 1.5f, -0.05f), 0.04f)
            .Bar("seat", new Vector3(0, 1.49f, -0.05f), new Vector3(0, 1.525f, -0.07f), 0.38f)
            .Bar("metal", new Vector3(0.25f, 1.2f, 1.15f), new Vector3(0.25f, 2.0f, 1.15f), 0.07f)   // exhaust
            .Bar("seat", new Vector3(-0.62f, 0.9f, -1.1f), new Vector3(-0.6f, 2.45f, -1.05f), 0.05f)
            .Bar("seat", new Vector3(0.62f, 0.9f, -1.1f), new Vector3(0.6f, 2.45f, -1.05f), 0.05f)
            .Bar("seat", new Vector3(-0.5f, 0.9f, 0.2f), new Vector3(-0.6f, 2.45f, 0.1f), 0.05f)
            .Bar("seat", new Vector3(0.5f, 0.9f, 0.2f), new Vector3(0.6f, 2.45f, 0.1f), 0.05f)
            .Box("cream", 0, 2.5f, -0.45f, 1.45f, 0.08f, 1.5f, 0.92f, 0.92f)       // sun roof
            .Bar("metal", new Vector3(-0.75f, 0.42f, 1.25f), new Vector3(0.75f, 0.42f, 1.25f), 0.09f)
            .Box("metal", 0, 0.55f, -1.2f, 0.12f, 0.08f, 0.35f)                    // tow bar
            .Make("Body", root.transform, Vector3.zero, a);
        foreach (int s in new[] { -1, 1 })
        {
            Part big = new Part().Disc("rubber", 0, 0, 0, 1.4f, 0.38f, 24).Disc("cream", 0, 0, 0, 0.8f, 0.4f).Disc("metal", 0, 0, 0, 0.25f, 0.46f, 10);
            for (int i = 0; i < 18; i++) big.Turned("rubber", i * 20, 0.71f, 0.19f, 0.07f, 0.07f, i % 2 == 0 ? -0.1f : 0.1f);
            for (int i = 0; i < 6; i++) big.Turned("seat", i * 60, 0.26f, 0.42f, 0.09f, 0.07f);
            big.Make("Wheel_R" + (s < 0 ? "L" : "R"), root.transform, new Vector3(s * 0.74f, 0.745f, -0.75f), a);
            RoadWheel(0.8f, 0.2f, "cream").Make("Wheel_F" + (s < 0 ? "L" : "R"), root.transform, new Vector3(s * 0.72f, 0.4f, 1.25f), a);
        }
        Finish(root);
    }

    static void Motorcycle(string colour)
    {
        string a;
        GameObject root = Begin("Motorcycle", out a);
        Vector3 head = new Vector3(0, 0.88f, 0.42f), hub = new Vector3(0, 0.31f, 0.66f);
        Part p = new Part()
            .Box(colour, 0, 0.8f, 0.17f, 0.27f, 0.22f, 0.46f, 0.7f, 0.85f)         // tank
            .Box("seat", 0, 0.78f, -0.3f, 0.26f, 0.1f, 0.62f, 0.85f, 0.95f)
            .Box(colour, 0, 0.68f, -0.4f, 0.2f, 0.12f, 0.45f)
            .Box("metal", 0, 0.42f, 0.05f, 0.26f, 0.3f, 0.36f, 0.8f, 0.7f)         // engine
            .Bar("seat", head, new Vector3(0, 0.35f, 0.18f), 0.05f).Bar("seat", new Vector3(0, 0.72f, -0.15f), new Vector3(0, 0.32f, -0.12f), 0.05f)
            .Bar("seat", head, new Vector3(0, 0.72f, -0.4f), 0.05f)
            .Bar("metal", new Vector3(0.14f, 0.32f, 0.1f), new Vector3(0.15f, 0.38f, -0.72f), 0.07f)   // exhaust
            .Box("light", 0, 0.9f, 0.54f, 0.16f, 0.16f, 0.08f).Box("tail", 0, 0.72f, -0.65f, 0.12f, 0.06f, 0.04f)
            .Bar("seat", new Vector3(-0.34f, 1.04f, 0.3f), new Vector3(0.34f, 1.04f, 0.3f), 0.035f)
            .Bar("metal", head, new Vector3(0, 1.04f, 0.3f), 0.05f)
            .Bar("metal", new Vector3(-0.2f, 0.3f, -0.02f), new Vector3(0.2f, 0.3f, -0.02f), 0.04f)
            .Box(colour, 0, 0.66f, 0.66f, 0.12f, 0.03f, 0.4f).Box("seat", 0, 0.66f, -0.66f, 0.13f, 0.03f, 0.35f);
        foreach (float s in new[] { -0.08f, 0.08f })
            p.Bar("metal", new Vector3(s, 0.95f, 0.4f), hub + Vector3.right * s, 0.035f)
             .Bar("seat", new Vector3(s, 0.36f, -0.1f), new Vector3(s, 0.31f, -0.64f), 0.04f)
             .Bar("metal", new Vector3(s, 0.68f, -0.4f), new Vector3(s, 0.33f, -0.6f), 0.04f);
        p.Make("Body", root.transform, Vector3.zero, a);
        SpokeWheel(0.62f, 0.09f).Make("Wheel_F", root.transform, hub, a);
        SpokeWheel(0.62f, 0.11f).Make("Wheel_R", root.transform, new Vector3(0, 0.31f, -0.64f), a);
        Finish(root);
    }

    static void Rickshaw(string colour)
    {
        string a;
        GameObject root = Begin("Auto Rickshaw", out a);
        new Part()
            .Box("seat", 0, 0.32f, -0.1f, 1.2f, 0.1f, 2.1f)                        // floor
            .Box(colour, 0, 0.62f, 0.92f, 1.0f, 0.55f, 0.22f, 0.95f, 0.8f, -0.05f) // nose
            .Box("light", 0, 0.68f, 1.03f, 0.18f, 0.18f, 0.06f)
            .Box("glass", 0, 1.2f, 0.8f, 0.98f, 0.62f, 0.04f, 0.95f, 1, 0, -10)
            .Box(colour, 0, 0.62f, -1.12f, 1.2f, 0.55f, 0.1f).Box(colour, 0, 1.2f, -1.1f, 1.2f, 0.62f, 0.05f)
            .Box("glass", 0, 1.28f, -1.13f, 0.7f, 0.28f, 0.03f)
            .Box(colour, -0.6f, 0.6f, -0.7f, 0.05f, 0.5f, 0.85f).Box(colour, 0.6f, 0.6f, -0.7f, 0.05f, 0.5f, 0.85f)
            .Box("yellow", 0, 1.56f, -0.2f, 1.26f, 0.12f, 2.0f, 0.86f, 0.94f)      // canopy
            .Bar("seat", new Vector3(-0.5f, 0.85f, 0.85f), new Vector3(-0.55f, 1.55f, 0.7f), 0.04f)
            .Bar("seat", new Vector3(0.5f, 0.85f, 0.85f), new Vector3(0.55f, 1.55f, 0.7f), 0.04f)
            .Bar("seat", new Vector3(-0.58f, 0.8f, -0.25f), new Vector3(-0.57f, 1.55f, -0.25f), 0.04f)
            .Bar("seat", new Vector3(0.58f, 0.8f, -0.25f), new Vector3(0.57f, 1.55f, -0.25f), 0.04f)
            .Box("seat", 0, 0.6f, 0.05f, 0.7f, 0.12f, 0.35f).Box(colour, 0, 0.45f, 0.05f, 0.5f, 0.2f, 0.3f)      // driver's seat
            .Box("seat", 0, 0.62f, -0.78f, 1.1f, 0.12f, 0.45f).Box("seat", 0, 0.92f, -1.02f, 1.1f, 0.45f, 0.08f) // passengers
            .Bar("metal", new Vector3(0, 0.6f, 0.8f), new Vector3(0, 0.98f, 0.5f), 0.05f)
            .Bar("seat", new Vector3(-0.3f, 0.98f, 0.5f), new Vector3(0.3f, 0.98f, 0.5f), 0.035f)
            .Box("tail", -0.48f, 0.55f, -1.18f, 0.12f, 0.1f, 0.03f).Box("tail", 0.48f, 0.55f, -1.18f, 0.12f, 0.1f, 0.03f)
            .Make("Body", root.transform, Vector3.zero, a);
        RoadWheel(0.48f, 0.12f, "metal").Make("Wheel_F", root.transform, new Vector3(0, 0.24f, 0.92f), a);
        RoadWheel(0.48f, 0.12f, "metal").Make("Wheel_RL", root.transform, new Vector3(-0.54f, 0.24f, -0.72f), a);
        RoadWheel(0.48f, 0.12f, "metal").Make("Wheel_RR", root.transform, new Vector3(0.54f, 0.24f, -0.72f), a);
        Finish(root);
    }

    static void Minibus(string colour)
    {
        string a;
        GameObject root = Begin("Minibus", out a);
        Part p = new Part()
            .Box(colour, 0, 0.95f, 0, 2.05f, 0.95f, 6.2f)                          // lower body
            .Box("glass", 0, 1.75f, -0.05f, 1.98f, 0.68f, 6.0f, 0.95f, 0.96f, -0.06f)
            .Box("cream", 0, 2.18f, -0.1f, 1.96f, 0.2f, 5.85f, 0.88f, 0.95f)
            .Box("cream", 0, 1.1f, 0, 2.08f, 0.12f, 6.1f)                          // stripe
            .Box("seat", 0, 0.55f, 3.13f, 2.0f, 0.22f, 0.14f).Box("seat", 0, 0.55f, -3.13f, 2.0f, 0.22f, 0.14f)
            .Box("light", -0.75f, 0.92f, 3.1f, 0.3f, 0.2f, 0.06f).Box("light", 0.75f, 0.92f, 3.1f, 0.3f, 0.2f, 0.06f)
            .Box("tail", -0.8f, 0.95f, -3.1f, 0.2f, 0.28f, 0.05f).Box("tail", 0.8f, 0.95f, -3.1f, 0.2f, 0.28f, 0.05f)
            .Box("seat", 0, 0.9f, 3.1f, 0.9f, 0.24f, 0.05f);
        foreach (int s in new[] { -1, 1 })
        {
            foreach (float z in new[] { -2.95f, -1.95f, -0.95f, 0.05f, 1.05f, 2.05f })
                p.Box(colour, s * 0.97f, 1.75f, z, 0.07f, 0.7f, 0.12f, 1, 1, 0);   // window posts
            p.Bar("metal", new Vector3(s * 0.75f, 2.42f, -2.5f), new Vector3(s * 0.75f, 2.42f, 1.4f), 0.04f);
        }
        for (int i = 0; i < 5; i++)
            p.Bar("metal", new Vector3(-0.75f, 2.4f, -2.4f + i * 0.95f), new Vector3(0.75f, 2.4f, -2.4f + i * 0.95f), 0.04f);
        p.Box("yellow", -0.25f, 2.55f, -1.6f, 0.8f, 0.3f, 0.6f).Box("cream", 0.3f, 2.5f, -0.6f, 0.6f, 0.22f, 0.8f)   // luggage
         .Make("Body", root.transform, Vector3.zero, a);
        foreach (int s in new[] { -1, 1 })
        {
            RoadWheel(0.8f, 0.26f, "cream").Make("Wheel_F" + (s < 0 ? "L" : "R"), root.transform, new Vector3(s * 0.94f, 0.4f, 2.0f), a);
            RoadWheel(0.8f, 0.26f, "cream").Make("Wheel_R" + (s < 0 ? "L" : "R"), root.transform, new Vector3(s * 0.94f, 0.4f, -1.9f), a);
        }
        Finish(root);
    }

    // ---------- Riders ----------
    // Puts a seated copy of a character on a vehicle and saves it into the prefab.
    // The pose is fixed, so a rider needs no Animator while the game runs.
    public static void AddRider(string vehicle, GameObject look, float height, Vector3 hips,
                                Vector3 hand, Vector3 foot, float lean)
    {
        string path = Dir + "/Village " + vehicle + ".prefab";
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        Transform old = root.transform.Find("Rider");
        if (old) Object.DestroyImmediate(old.gameObject);       // replaces the rider made earlier by this tool

        GameObject rider = Object.Instantiate(look);
        rider.name = "Rider";
        Transform t = rider.transform;
        t.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        t.localScale = look.transform.lossyScale;

        Animator body = rider.GetComponent<Animator>();
        HumanPoseHandler handler = new HumanPoseHandler(body.avatar, t);
        HumanPose pose = new HumanPose();
        handler.GetHumanPose(ref pose);
        for (int m = 0; m < pose.muscles.Length; m++)
        {
            string n = HumanTrait.MuscleName[m];
            float v = 0;
            if (n.Contains("Upper Leg Front-Back")) v = -0.7f;
            else if (n.Contains("Lower Leg Stretch")) v = 0f;
            else if (n.Contains("Arm Down-Up") && !n.Contains("Fore")) v = -0.4f;
            else if (n.Contains("Forearm Stretch")) v = 0.5f;
            else if (n == "Spine Front-Back" || n == "Chest Front-Back") v = lean;
            else if (n.Contains("Stretched")) v = -0.5f;
            pose.muscles[m] = v;
        }
        handler.SetHumanPose(ref pose);

        float now = body.GetBoneTransform(HumanBodyBones.Head).position.y - body.GetBoneTransform(HumanBodyBones.Hips).position.y;
        t.localScale *= height / now;
        t.position += hips - body.GetBoneTransform(HumanBodyBones.Hips).position;

        foreach (int s in new[] { -1, 1 })
        {
            bool left = s < 0;
            Reach(body, left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm,
                  left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm,
                  left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand,
                  new Vector3(hand.x * s, hand.y, hand.z), new Vector3(s * 0.7f, -1f, -0.3f));
            Reach(body, left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg,
                  left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg,
                  left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot,
                  new Vector3(foot.x * s, foot.y, foot.z), new Vector3(s * 0.25f, 0.6f, 1f));
        }

        foreach (MonoBehaviour c in rider.GetComponentsInChildren<MonoBehaviour>()) Object.DestroyImmediate(c);
        foreach (AudioSource c in rider.GetComponentsInChildren<AudioSource>()) Object.DestroyImmediate(c);
        Object.DestroyImmediate(body);
        t.SetParent(root.transform, true);
        PrefabUtility.SaveAsPrefabAsset(root, path);
        PrefabUtility.UnloadPrefabContents(root);
    }

    // Bends an arm or a leg so that the hand or foot arrives at the target
    static void Reach(Animator body, HumanBodyBones first, HumanBodyBones second, HumanBodyBones end,
                      Vector3 target, Vector3 bend)
    {
        Transform a = body.GetBoneTransform(first), b = body.GetBoneTransform(second), c = body.GetBoneTransform(end);
        Quaternion keep = c.rotation;
        float la = Vector3.Distance(a.position, b.position), lb = Vector3.Distance(b.position, c.position);
        Vector3 to = target - a.position;
        float d = Mathf.Clamp(to.magnitude, Mathf.Abs(la - lb) + 0.01f, la + lb - 0.005f);
        Vector3 dir = to.normalized;
        float x = (la * la - lb * lb + d * d) / (2 * d);
        Vector3 side = Vector3.ProjectOnPlane(bend, dir).normalized * Mathf.Sqrt(Mathf.Max(0, la * la - x * x));
        a.rotation = Quaternion.FromToRotation(b.position - a.position, dir * x + side) * a.rotation;
        b.rotation = Quaternion.FromToRotation(c.position - b.position, a.position + dir * d - b.position) * b.rotation;
        if (end == HumanBodyBones.LeftFoot || end == HumanBodyBones.RightFoot) c.rotation = keep;
    }
}

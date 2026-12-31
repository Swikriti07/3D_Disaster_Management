using System;
using System.Collections.Generic;
using System.Linq;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Second half of SceneSplitter: routes, vehicles, NavMesh, people and safe zones
// of VillageScene and CityScene. It refuses to run in any other scene.
public static partial class SceneSplitter
{
    static readonly Vector3 CitySpawn = new Vector3(232, 1, 690);

    static bool Check(bool city)
    {
        if (SceneManager.GetActiveScene().path != ScenePath(city)) throw new Exception("open " + ScenePath(city) + " first");
        return true;
    }

    public static void Trim(bool city) { Run("trim city=" + city, () => { Check(city); DoTrim(city); }); }
    public static void Bake(bool city) { Run("bake city=" + city, () => { Check(city); DoBake(city); }); }
    public static void People(bool city) { Run("people city=" + city, () => { Check(city); DoPeople(city); }); }

    // Small corrections in a finished scene: nothing is rebuilt
    public static void Tidy(bool city) { Run("tidy city=" + city, () => { Check(city); DoTidy(city); }); }

    static void DoTidy(bool city)
    {
        Transform spawn = Root(city ? "CityPoint" : "VillagePoint");
        if (city) spawn.SetPositionAndRotation(CitySpawn, Quaternion.Euler(0, 150, 0));
        NavMeshHit hit;
        if (!NavMesh.SamplePosition(spawn.position, out hit, 3, NavMesh.AllAreas)) throw new Exception("spawn is off the NavMesh");
        start = hit.position;
        spawn.position = start + Vector3.up * 0.1f;
        Transform player = Root("PlayerArmature"), follow = Root("PlayerFollowCamera");
        Vector3 offset = follow.position - player.position;
        player.SetPositionAndRotation(spawn.position, spawn.rotation);
        follow.position = player.position + offset;

        // references to things that are only in the other scene
        foreach (MonoBehaviour b in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            if (!(b is RainSystem) && !(b is DisasterMenu)) continue;
            SerializedObject o = new SerializedObject(b);
            SerializedProperty p = o.GetIterator();
            while (p.NextVisible(true))
                if (p.propertyType == SerializedPropertyType.ObjectReference && !p.objectReferenceValue && p.objectReferenceInstanceIDValue != 0)
                    p.objectReferenceValue = null;
            o.ApplyModifiedPropertiesWithoutUndo();
        }
        Zones(city);
        foreach (string n in new[] { "CityPoint", "VillagePoint", "HillPoint" })
        {
            Transform t = Root(n);
            if (t) Log(n + " " + t.position + " colliders there: " + string.Join(",", Physics.OverlapCapsule(t.position + Vector3.up * 0.6f,
                t.position + Vector3.up * 1.6f, 0.4f).Where(c => !c.transform.IsChildOf(player)).Select(c => c.name).ToArray()) +
                " roof above: " + Physics.Raycast(t.position + Vector3.up * 2.2f, Vector3.up, 40, ~(1 << 2)));
        }
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
    }

    static Transform Root(string n) { GameObject g = GameObject.Find(n); return g ? g.transform : null; }
    static bool In(bool city, Vector3 p, float margin = 0) { return Outside(city, p.x, p.z) <= margin; }

    // ---------- 3. Routes, vehicles, edges, start position ----------
    static void DoTrim(bool city)
    {
        if (city)
        {
            foreach (Transform group in Children(Root("Village")))
            {
                if (group.name == "Directional Light") continue;
                foreach (Transform t in Children(group))
                    if (Outside(true, Middle(t).x, Middle(t).y) > 0) Kill(t);
                if (group.childCount == 0) Kill(group);
            }
            foreach (Transform t in Children(Root("city"))) if (Outside(true, Middle(t).x, Middle(t).y) > 0) Kill(t);
            MakeTerrain(true);
        }

        // people on a Start-End route keep the part of it that is inside
        Transform npcs = Root("NPC-Movement");
        foreach (SmartNPC npc in npcs.GetComponentsInChildren<SmartNPC>(true))
        {
            List<Transform> points = new List<Transform>();
            if (npc.startPoint && npc.endPoint && npc.startPoint.parent == npc.endPoint.parent)
            {
                int a = npc.startPoint.GetSiblingIndex(), b = npc.endPoint.GetSiblingIndex();
                for (int i = a; i != b + (b >= a ? 1 : -1); i += b >= a ? 1 : -1) points.Add(npc.startPoint.parent.GetChild(i));
            }
            else if (npc.route) points.AddRange(npc.route.Points);
            else if (npc.dailyPoints != null) points.AddRange(npc.dailyPoints);
            npc.dailyPoints = points.Where(p => p && In(city, p.position)).ToArray();
            npc.startPoint = npc.endPoint = null;
            npc.route = null;
            npc.shelter = null;                      // the safe zones do this now
        }
        foreach (string n in new[] { "NPC-Routes", "NPC-DailyRoutes" })
            foreach (Transform r in Children(npcs.Find(n)))
            {
                foreach (Transform p in Children(r)) if (!In(city, p.position)) Kill(p);
                if (r.childCount == 0) Kill(r);
            }
        foreach (Transform t in Children(npcs.Find("House-Door-Links"))) if (!In(city, t.position)) Kill(t);
        foreach (Transform t in Children(npcs.Find("Sheleter"))) if (!In(city, t.position)) Kill(t);

        // vehicles
        Transform roads = Root("Vehicles-Routes"), cars = roads.Find("Vehicles"), small = cars.Find("Village Vehicles");
        VehicleRoute one;
        Dictionary<string, VehicleRoute> drive = new Dictionary<string, VehicleRoute>();
        if (city)
        {
            one = CityRing(roads);
            foreach (string n in new[] { "bus (1)", "Van", "limousine", "green-sport (1)", "Grand" }) drive[n] = one;
            foreach (string n in new[] { "Van (1)", "suv", "Retro", "jeep", "green-sport (2)" }) drive[n] = one;
        }
        else
        {
            one = roads.Find("Village Main Road").GetComponent<VehicleRoute>();
            ShortenMainRoad(one);
            foreach (string n in new[] { "CarHatchFiveDoor 18", "Auto Rickshaw 19", "CarSaloonBase 5", "Tractor 11",
                                         "Motorcycle 15", "BikeCycleCity 14", "Minibus 3", "Motorcycle 2" }) drive[n] = one;
        }
        foreach (Transform t in Children(cars).Concat(Children(small)))
            if (t != small && !drive.ContainsKey(t.name)) Kill(t);
        if (small.childCount == 0) Kill(small);
        PlaceVehicles(city, one, cars, drive.Keys.ToList());
        foreach (VehicleRoute r in roads.GetComponentsInChildren<VehicleRoute>(true)) if (r != one) Kill(r.transform);

        // start position, menu
        Transform spawn = Root(city ? "CityPoint" : "VillagePoint");
        if (city) spawn.SetPositionAndRotation(CitySpawn, Quaternion.Euler(0, 150, 0));
        foreach (string n in city ? new[] { "VillagePoint", "HillPoint" } : new[] { "CityPoint" }) Kill(Root(n));
        DisasterMenu menu = Object.FindObjectOfType<DisasterMenu>();
        menu.villageScene = "VillageScene";
        menu.cityScene = "CityScene";
        EditorUtility.SetDirty(menu);
        Transform player = Root("PlayerArmature");
        Transform follow = Root("PlayerFollowCamera");
        Vector3 offset = follow.position - player.position;
        player.SetPositionAndRotation(spawn.position, spawn.rotation);
        follow.position = player.position + offset;

        FloodWarning warning = Object.FindObjectOfType<FloodWarning>();
        if (warning)
        {
            warning.riverPoints = warning.riverPoints.Where(p => p).ToArray();
            EditorUtility.SetDirty(warning);
        }
        Walls(city);
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        Log("vehicles " + cars.GetComponentsInChildren<BusController>(true).Count(c => drive.ContainsKey(c.name)));
    }

    static void PlaceVehicles(bool city, VehicleRoute r, Transform cars, List<string> users)
    {
        for (int i = 0; i < users.Count; i++)
        {
            BusController car = cars.GetComponentsInChildren<BusController>(true).First(c => c.name == users[i]);
            car.route = r;
            car.reverseRoute = false;      // one way: two-way traffic locks up in the sharp corners
            car.laneOffset = city ? 2.4f : 0;
            Park(car.transform, r, (i + 0.5f) / users.Count, car.reverseRoute, car.laneOffset);
            EditorUtility.SetDirty(car);
        }
    }

    // City: puts the crossroads tile back, and the ring line on the middle of the road with round corners
    public static void FixRing() { Run("fix ring", () =>
    {
        Check(true);
        Transform crossing = Root("cityRoad").Find("Road2_X (1)");
        if (!crossing.Find("Road2_X"))
        {
            GameObject tile = (GameObject)PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Atomic Realm/Modular Roads/Prefabs/Base/Road2_X.prefab"), crossing);
            tile.name = "Road2_X";
            tile.transform.localPosition = Vector3.zero;
            tile.transform.localRotation = Quaternion.identity;
        }
        Physics.SyncTransforms();
        Transform road = Root("cityRoad"), ring = Root("Vehicles-Routes").Find("City Ring Road");
        List<Vector2> p = Children(ring).Select(t => new Vector2(t.position.x, t.position.z)).ToList();
        if (p.Count != 174) throw new Exception("ring was changed already");
        for (int i = 0; i < p.Count; i++)                    // the straight street west of the bend
            if (p[i].x > 215 && p[i].x < 315 && Mathf.Abs(p[i].y - (724.72f - (p[i].x - 195.2f) * 0.0833f)) < 5)
                p[i] = new Vector2(p[i].x, 724.72f - (p[i].x - 195.2f) * 0.0833f);
        var corner = new Dictionary<int, float[]>           // from the last to the first, so the numbers stay right
        {
            { 148, new[] { 235.5f, 477, 231, 475.6f, 227.6f, 475.3f, 225.1f, 477, 223.8f, 480.5f, 223.2f, 486.4f } },
            { 109, new[] { 169.3f, 416.8f, 165.5f, 412.6f, 163.6f, 409, 164.4f, 405.6f, 167.5f, 404.2f, 171.5f, 404.4f, 175.6f, 404.6f } },
            { 51, new[] { 210.6f, 723.5f, 203, 724.3f, 199, 724.4f, 196.4f, 722.6f, 195, 719, 194.4f, 714.5f } }
        };
        var remove = new Dictionary<int, int> { { 148, 4 }, { 109, 7 }, { 51, 6 } };
        foreach (int at in new[] { 148, 109, 51 })
        {
            p.RemoveRange(at, remove[at]);
            for (int k = corner[at].Length - 2; k >= 0; k -= 2) p.Insert(at, new Vector2(corner[at][k], corner[at][k + 1]));
        }
        foreach (Transform t in Children(ring)) Kill(t);
        foreach (Vector2 q in p)
        {
            float h = RoadHeight(road, new Vector3(q.x, 0, q.y));
            NewPoint(ring, new Vector3(q.x, (float.IsNaN(h) ? 0.8f : h) + 0.1f, q.y));
            if (float.IsNaN(h)) Log("no road at " + q);
        }
        Transform cars = Root("Vehicles-Routes").Find("Vehicles");
        PlaceVehicles(true, ring.GetComponent<VehicleRoute>(), cars, Children(cars).Select(c => c.name).ToList());
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
    }); }

    // City: everybody drives the ring the same way
    public static void OneWay() { Run("one way", () =>
    {
        Check(true);
        Transform roads = Root("Vehicles-Routes"), cars = roads.Find("Vehicles");
        PlaceVehicles(true, roads.Find("City Ring Road").GetComponent<VehicleRoute>(), cars, Children(cars).Select(c => c.name).ToList());
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
    }); }

    // Tree types that Unity can't draw, or that this terrain doesn't use, only cause warnings.
    // Changes the two small terrains, never the original one.
    public static void CleanTrees() { Run("clean trees", () =>
    {
        foreach (bool city in new[] { true, false })
        {
            TerrainData d = AssetDatabase.LoadAssetAtPath<TerrainData>(Folder(city) + "/" + (city ? "CityTerrain" : "VillageTerrain") + ".asset");
            TreePrototype[] types = d.treePrototypes;
            TreeInstance[] trees = d.treeInstances;
            int[] now = new int[types.Length];
            List<TreePrototype> keep = new List<TreePrototype>();
            for (int i = 0; i < types.Length; i++)
            {
                GameObject g = types[i].prefab;
                bool draws = g && (g.GetComponent<LODGroup>() || (g.GetComponent<MeshRenderer>() && g.GetComponent<MeshFilter>()));
                now[i] = draws && trees.Any(t => t.prototypeIndex == i) ? keep.Count : -1;
                if (now[i] >= 0) keep.Add(types[i]);
                Log((city ? "city " : "village ") + (g ? g.name : "-") + " x" + trees.Count(t => t.prototypeIndex == i) + (now[i] < 0 ? " dropped" : ""));
            }
            List<TreeInstance> left = new List<TreeInstance>();
            foreach (TreeInstance t in trees)
            {
                if (now[t.prototypeIndex] < 0) continue;
                TreeInstance c = t;
                c.prototypeIndex = now[t.prototypeIndex];
                left.Add(c);
            }
            d.treeInstances = new TreeInstance[0];
            d.treePrototypes = keep.ToArray();
            d.SetTreeInstances(left.ToArray(), false);
            EditorUtility.SetDirty(d);
        }
        AssetDatabase.SaveAssets();
    }); }

    // Village: the two vehicles of the bridge loop met the main road traffic nose to nose
    public static void OneRoad() { Run("one road", () =>
    {
        Check(false);
        Transform roads = Root("Vehicles-Routes"), cars = roads.Find("Vehicles");
        PlaceVehicles(false, roads.Find("Village Main Road").GetComponent<VehicleRoute>(), cars,
            cars.GetComponentsInChildren<BusController>(true).Where(c => c.transform.parent.name.EndsWith("Vehicles")).Select(c => c.name).ToList());
        Kill(roads.Find("Village Bridge Loop"));
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
    }); }

    // The two lanes of the main road, joined by a turning place at the west end
    static void ShortenMainRoad(VehicleRoute r)
    {
        List<Transform> all = Children(r.transform);
        if (all.Count != 105) throw new Exception("main road has " + all.Count + " points");
        for (int i = 0; i < all.Count; i++) if (i < 11 || i > 88) Kill(all[i]);
        foreach (Vector2 p in new[] { new Vector2(654, 726.5f), new Vector2(648.5f, 729.5f), new Vector2(648, 734.5f),
                                      new Vector2(652, 737.5f), new Vector2(657, 734) })
            NewPoint(r.transform, new Vector3(p.x, Terrain.activeTerrain.SampleHeight(new Vector3(p.x, 0, p.y)) + 0.1f, p.y));
    }

    static void NewPoint(Transform parent, Vector3 at)
    {
        Transform t = new GameObject("WP_" + (parent.childCount + 1)).transform;
        t.SetParent(parent);
        t.position = at;
    }

    // One closed line along the middle of the city's ring road, measured from the road itself
    static VehicleRoute CityRing(Transform roads)
    {
        List<Vector3> old = Children(roads.Find("carehome-carehome")).Skip(2).Take(31).Select(t => t.position).ToList();
        Physics.SyncTransforms();
        Transform road = Root("cityRoad");
        VehicleRoute ring = new GameObject("City Ring Road").AddComponent<VehicleRoute>();
        ring.transform.SetParent(roads);
        ring.loop = true;

        List<Vector3> line = new List<Vector3>();
        for (int i = 0; i < old.Count; i++)
        {
            Vector3 a = old[i], b = old[(i + 1) % old.Count];
            int n = Mathf.Max(1, Mathf.RoundToInt(Vector3.Distance(a, b) / 6f));
            for (int k = 0; k < n; k++) line.Add(Vector3.Lerp(a, b, k / (float)n));
        }
        int measured = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            Vector3[] moved = line.ToArray();
            bool[] sure = new bool[moved.Length];
            for (int i = 0; i < moved.Length; i++)
            {
                Vector3 dir = line[(i + 1) % line.Count] - line[(i + line.Count - 1) % line.Count];
                Vector3 left = new Vector3(-dir.z, 0, dir.x).normalized;
                float width = 0, middle = 0;
                float h0 = RoadHeight(road, line[i]);
                // the old line sometimes leaves the road: look for it on both sides
                for (int k = 1; float.IsNaN(h0) && k <= 14; k++)
                    foreach (float side in new[] { 1f, -1f })
                        if (float.IsNaN(h0) && !float.IsNaN(h0 = RoadHeight(road, line[i] + left * side * k))) middle = side * k;
                if (float.IsNaN(h0)) continue;
                float l = 0, r = 0;
                Vector3 c = line[i] + left * middle;
                while (l < 14 && Mathf.Abs(RoadHeight(road, c + left * (l + 0.25f)) - h0) < 0.07f) l += 0.25f;
                while (r < 14 && Mathf.Abs(RoadHeight(road, c - left * (r + 0.25f)) - h0) < 0.07f) r += 0.25f;
                width = l + r;
                if (width < 5 || width > 15) continue;           // a junction: keep the line
                moved[i] = c + left * (l - r) / 2;
                sure[i] = true;
                if (pass == 1) measured++;
            }
            for (int i = 0; i < moved.Length; i++)               // between measured places: straight
            {
                if (sure[i]) continue;
                int a = i, b = i, m = moved.Length;
                for (int g = 0; g < m && !sure[(a % m + m) % m]; g++) a--;
                for (int g = 0; g < m && !sure[b % m]; g++) b++;
                if (b - a < 6) moved[i] = Vector3.Lerp(moved[(a % m + m) % m], moved[b % m], (i - a) / (float)(b - a));
            }
            line = moved.ToList();
        }
        foreach (Vector3 p in line)
        {
            float h = RoadHeight(road, p);
            NewPoint(ring.transform, new Vector3(p.x, (float.IsNaN(h) ? 0.8f : h) + 0.1f, p.z));
        }
        Log("ring road points " + line.Count + ", measured " + measured);
        return ring;
    }

    static float RoadHeight(Transform road, Vector3 p)
    {
        foreach (RaycastHit h in Physics.RaycastAll(new Vector3(p.x, 5, p.z), Vector3.down, 8, ~0, QueryTriggerInteraction.Ignore))
            if (h.transform.IsChildOf(road) && h.transform.name.StartsWith("Road")) return h.point.y;
        return float.NaN;
    }

    static void Park(Transform car, VehicleRoute r, float share, bool reverse, float lane)
    {
        List<Vector3> pts = r.Points.Select(p => p.position).ToList();
        if (reverse) pts.Reverse();
        float total = 0;
        for (int i = 0; i < pts.Count; i++) total += Vector3.Distance(pts[i], pts[(i + 1) % pts.Count]);
        float want = share * total;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 a = pts[i], b = pts[(i + 1) % pts.Count];
            float d = Vector3.Distance(a, b);
            if (want > d) { want -= d; continue; }
            Vector3 dir = b - a;
            dir.y = 0;
            dir.Normalize();
            Vector3 at = Vector3.Lerp(a, b, want / d) + new Vector3(-dir.z, 0, dir.x) * lane;
            car.SetPositionAndRotation(at, Quaternion.LookRotation(dir));
            return;
        }
    }

    // Invisible walls on the ridge, so nobody can climb over the edge of the terrain
    static void Walls(bool city)
    {
        Kill(Root("Boundary"));
        Transform b = new GameObject("Boundary").transform;
        const float o = 14;
        Vector2[] c = city
            ? new[] { new Vector2(100 - o, 380 - o), new Vector2(345 + o, 380 - o), new Vector2(345 + o, 575 - o),
                      new Vector2(390 + o, 575 - o), new Vector2(390 + o, 785 + o), new Vector2(100 - o, 785 + o) }
            : new[] { new Vector2(650 - o, 545 - o), new Vector2(999, 545 - o), new Vector2(999, 999), new Vector2(650 - o, 999) };
        for (int i = 0; i < c.Length; i++)
        {
            Vector2 p = c[i], q = c[(i + 1) % c.Length], d = q - p;
            GameObject w = new GameObject("Wall " + (i + 1));
            w.layer = 2;                                         // Ignore Raycast
            w.transform.SetParent(b);
            w.transform.SetPositionAndRotation(new Vector3((p.x + q.x) / 2, 25, (p.y + q.y) / 2),
                Quaternion.LookRotation(new Vector3(d.x, 0, d.y)));
            w.AddComponent<BoxCollider>().size = new Vector3(1, 70, d.magnitude + 1);
        }
    }

    // ---------- 4. An own NavMesh for each scene ----------
    static void DoBake(bool city)
    {
        NavMeshSurface s = Object.FindObjectOfType<NavMeshSurface>();
        Rect r = Area(city);
        s.collectObjects = CollectObjects.Volume;                // not the ridge
        s.center = s.transform.InverseTransformPoint(new Vector3(r.center.x, 20, r.center.y));
        s.size = new Vector3(r.width + 12, 60, r.height + 12);

        // things that move must not leave marks in it
        List<GameObject> off = new List<GameObject>();
        foreach (string n in new[] { "NPC-Movement/NPC-Player", "NPC-Movement/NPC-Residents", "Vehicles-Routes/Vehicles", "PlayerArmature" })
        {
            GameObject g = GameObject.Find(n);
            if (g) { g.SetActive(false); off.Add(g); }
        }
        if (!city) Log(WalkAreaBuilder.Build());
        s.navMeshData = null;                                    // the old data belongs to SampleScene
        s.BuildNavMesh();
        foreach (GameObject g in off) g.SetActive(true);
        string path = Folder(city) + "/" + (city ? "CityNavMesh" : "VillageNavMesh") + ".asset";
        AssetDatabase.CreateAsset(s.navMeshData, path);
        EditorUtility.SetDirty(s);
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        Log("navmesh triangles " + NavMesh.CalculateTriangulation().indices.Length / 3);
    }

    // ---------- 5. People and safe zones ----------
    static Vector3 start;                                        // everything must be reachable from here

    static bool OnFoot(Vector3 p, float range, out Vector3 at)
    {
        at = p;
        NavMeshHit hit;
        if (!NavMesh.SamplePosition(p, out hit, range, NavMesh.AllAreas)) return false;
        at = hit.position;
        NavMeshPath path = new NavMeshPath();
        return NavMesh.CalculatePath(start, at, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
    }

    static List<Bounds> Buildings(bool city)
    {
        List<Bounds> list = new List<Bounds>();
        foreach (Transform g in city ? new[] { Root("city") } : new[] { Root("Village").Find("House"), Root("Village").Find("RiverHouses") })
            foreach (Transform t in g)
            {
                Renderer[] parts = t.GetComponentsInChildren<Renderer>();
                if (parts.Length == 0) continue;
                Bounds b = parts[0].bounds;
                foreach (Renderer r in parts) b.Encapsulate(r.bounds);
                float size = Mathf.Max(b.size.x, b.size.z);
                if (size > 5 && size < 75 && b.size.y > (city ? 6 : 3) && !t.name.Contains("Chestnut")) list.Add(b);
            }
        return list;
    }

    static void DoPeople(bool city)
    {
        UnityEngine.Random.InitState(7);
        NavMeshHit first;
        Transform spawn = Root(city ? "CityPoint" : "VillagePoint");
        if (!NavMesh.SamplePosition(spawn.position, out first, 6, NavMesh.AllAreas)) throw new Exception("spawn is off the NavMesh");
        start = first.position;
        spawn.position = start + Vector3.up * 0.1f;
        Root("PlayerArmature").position = spawn.position;

        List<Bounds> houses = Buildings(city);
        Transform routes = Root("NPC-Movement").Find("NPC-DailyRoutes");
        int target = city ? 34 : 26, kept = 0, moved = 0, removed = 0;
        SmartNPC[] all = Object.FindObjectsOfType<SmartNPC>();
        List<SmartNPC> spare = new List<SmartNPC>();
        foreach (SmartNPC npc in all)
        {
            Vector3 at;
            npc.dailyPoints = npc.dailyPoints.Where(p => p && OnFoot(p.position, 3, out at)).ToArray();
            if (In(city, npc.transform.position) && npc.dailyPoints.Length > 1 && OnFoot(npc.transform.position, 3, out at)) kept++;
            else spare.Add(npc);
            EditorUtility.SetDirty(npc);
        }
        // those who lived elsewhere: some move here, the rest stay in SampleScene only
        foreach (SmartNPC npc in spare.OrderBy(n => UnityEngine.Random.value))
        {
            if (kept + moved >= target || !Settle(npc, city, houses, routes)) { Kill(npc.transform); removed++; }
            else moved++;
        }
        HashSet<Transform> used = new HashSet<Transform>(Object.FindObjectsOfType<SmartNPC>().SelectMany(n => n.dailyPoints));
        foreach (string n in new[] { "NPC-Routes", "NPC-DailyRoutes" })
            foreach (Transform r in Children(Root("NPC-Movement").Find(n)))
                if (!Children(r).Any(used.Contains)) Kill(r);
        Log("people kept " + kept + " moved " + moved + " removed " + removed);

        Zones(city);
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
    }

    // A home, a place to work or shop and a third stop, all within a short walk
    static bool Settle(SmartNPC npc, bool city, List<Bounds> houses, Transform routes)
    {
        string[] kinds = { "Home", city ? "Work" : "Park", "Shop" };
        for (int attempt = 0; attempt < 30; attempt++)
        {
            Bounds home = houses[UnityEngine.Random.Range(0, houses.Count)];
            List<Bounds> near = houses.Where(h => h != home && Vector3.Distance(h.center, home.center) < 110)
                                      .OrderBy(h => UnityEngine.Random.value).Take(2).ToList();
            near.Insert(0, home);
            if (near.Count < 3) continue;
            List<Vector3> at = new List<Vector3>();
            foreach (Bounds b in near)
                for (int k = 0; k < 8; k++)
                {
                    float angle = UnityEngine.Random.value * Mathf.PI * 2;
                    Vector3 way = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                    float edge = Mathf.Min(b.extents.x / Mathf.Max(0.01f, Mathf.Abs(way.x)), b.extents.z / Mathf.Max(0.01f, Mathf.Abs(way.z)));
                    Vector3 p = b.center + way * (edge + 1.8f), spot;
                    p.y = Terrain.activeTerrain.SampleHeight(p) + 0.3f;
                    if (!In(city, p) || !OnFoot(p, 1.5f, out spot) || at.Any(q => Vector3.Distance(q, spot) < 12)) continue;
                    at.Add(spot);
                    break;
                }
            if (at.Count < 3) continue;

            Transform r = new GameObject(npc.name + " new route").transform;
            r.SetParent(routes);
            npc.dailyPoints = new Transform[3];
            for (int i = 0; i < 3; i++)
            {
                Transform t = new GameObject(kinds[i] + " " + (i + 1)).transform;
                t.SetParent(r);
                Vector3 face = near[i].center - at[i];
                face.y = 0;
                t.SetPositionAndRotation(at[i], Quaternion.LookRotation(face));
                npc.dailyPoints[i] = t;
            }
            NavMeshAgent agent = npc.GetComponent<NavMeshAgent>();
            npc.transform.position = at[0] + Vector3.up * agent.baseOffset * npc.transform.lossyScale.y;
            return true;
        }
        return false;
    }

    static void Zones(bool city)
    {
        Transform root = Root("SafeZones");
        List<Bounds> tall = city ? Buildings(true) : new List<Bounds>();
        List<Bounds> water = new List<Bounds>(), hills = new List<Bounds>(), houses = Buildings(city);
        if (!city)
        {
            foreach (Renderer r in Root("AllWater").GetComponentsInChildren<Renderer>()) water.Add(r.bounds);
            foreach (string n in new[] { "mountain_Snow_000", "Free_Mountain", "mountain_terrain_01" })
                foreach (Transform m in Root("Village").Find(n))
                    if (m.name.Contains("ountain")) foreach (Renderer r in m.GetComponentsInChildren<Renderer>()) hills.Add(r.bounds);
        }
        List<Vector3> lanes = new List<Vector3>();
        foreach (VehicleRoute v in Object.FindObjectsOfType<VehicleRoute>())
            if (v.transform.parent.name == "Vehicles-Routes")
                for (int i = 0; i < v.Points.Length; i++)
                {
                    Vector3 a = v.Points[i].position, b = v.Points[(i + 1) % v.Points.Length].position;
                    lanes.Add(a);
                    lanes.Add((a + b) / 2);
                }
        Terrain ground = Terrain.activeTerrain;
        foreach (Transform group in Children(root))
        {
            SafeZone[] old = group.GetComponentsInChildren<SafeZone>();
            if (old.Length == 0) continue;
            Disaster kind = old[0].safeFor;
            if ((kind == Disaster.Earthquake) != city) { Kill(group); continue; }

            List<KeyValuePair<float, Vector3>> found = new List<KeyValuePair<float, Vector3>>();
            Rect area = Area(city);
            for (float x = area.xMin + 8; x < area.xMax - 6; x += 6)
                for (float z = area.yMin + 8; z < area.yMax - 6; z += 6)
                {
                    if (!In(city, new Vector3(x, 0, z))) continue;
                    if (lanes.Any(l => Outside(new Rect(l.x, l.z, 0, 0), x, z) < (city ? 16 : 12))) continue;   // not on the road
                    Vector3 p = new Vector3(x, 0, z);
                    p.y = ground.SampleHeight(p);
                    float score = kind == Disaster.Earthquake ? FallGap(tall, p)
                                : kind == Disaster.Flood ? (p.y > 2.4f ? 40 : Gap(water, p) - 35)   // the flood reaches 1.9 m
                               
                                : Mathf.Min(Gap(hills, p), Steep(ground, p) * 2);
                    // flat, dry, and not in somebody's house
                    if (score < (kind == Disaster.Earthquake ? 9 : kind == Disaster.Landslide ? 40 : 25)) continue;
                    if (kind != Disaster.Earthquake && Gap(houses, p) < 6) continue;
                    if (kind == Disaster.Landslide && Gap(water, p) < 4) continue;
                    Vector3 local = p - ground.transform.position, size = ground.terrainData.size;
                    if (ground.terrainData.GetSteepness(local.x / size.x, local.z / size.z) > 14) continue;
                    NavMeshHit hit;
                    if (!NavMesh.SamplePosition(p + Vector3.up * 0.3f, out hit, 1.2f, NavMesh.AllAreas)) continue;
                    int room = 0;                                // enough standing room around it
                    for (int k = 0; k < 12; k++)
                    {
                        NavMeshHit none;
                        Vector3 e = hit.position + Quaternion.Euler(0, k * 30, 0) * Vector3.forward * 7;
                        if (!NavMesh.Raycast(hit.position, e, out none, NavMesh.AllAreas)) room++;
                    }
                    if (room < 10) continue;
                    found.Add(new KeyValuePair<float, Vector3>(Mathf.Min(score, 40) + room * 0.1f, hit.position));
                }
            List<Vector3> chosen = new List<Vector3>();
            // one after another, the place that shortens the way from the houses the most
            while (chosen.Count < Mathf.Min(8, old.Length) && found.Count > 0)
            {
                float bestSum = float.MaxValue;
                int best = 0;
                for (int i = 0; i < found.Count; i++)
                {
                    float sum = 0;
                    foreach (Bounds h in houses)
                    {
                        float d = Vector3.Distance(h.center, found[i].Value);
                        foreach (Vector3 c in chosen) d = Mathf.Min(d, Vector3.Distance(h.center, c));
                        sum += d;
                    }
                    if (sum < bestSum) { bestSum = sum; best = i; }
                }
                KeyValuePair<float, Vector3> f = found[best];
                Vector3 at;
                if (!OnFoot(f.Value, 1, out at)) { found.RemoveAt(best); continue; }
                chosen.Add(at);
                found.RemoveAll(q => Vector3.Distance(q.Value, at) < 55);
                Log(kind + " zone " + chosen.Count + " " + at.ToString("F1") + " score " + f.Key.ToString("F0") +
                    " average way " + (bestSum / houses.Count).ToString("F0"));
            }
            for (int i = 0; i < old.Length; i++)
                if (i < chosen.Count) old[i].transform.position = chosen[i];
                else Kill(old[i].transform);
        }
    }

    // Metres to the nearest building, less for tall ones, whose walls fall further
    static float FallGap(List<Bounds> boxes, Vector3 p)
    {
        float best = 1000;
        foreach (Bounds b in boxes)
            best = Mathf.Min(best, Outside(Rect.MinMaxRect(b.min.x, b.min.z, b.max.x, b.max.z), p.x, p.z)
                                   - Mathf.Max(0, b.size.y - 12) * 0.4f);
        return best;
    }

    // Metres to the nearest box, on the map
    static float Gap(List<Bounds> boxes, Vector3 p)
    {
        float best = 1000;
        foreach (Bounds b in boxes)
            best = Mathf.Min(best, Outside(Rect.MinMaxRect(b.min.x, b.min.z, b.max.x, b.max.z), p.x, p.z));
        return best;
    }

    // Metres to the nearest steep slope (up to 30)
    static float Steep(Terrain g, Vector3 p)
    {
        Vector3 size = g.terrainData.size;
        for (int r = 6; r <= 30; r += 6)
            for (int k = 0; k < 12; k++)
            {
                Vector3 q = p + Quaternion.Euler(0, k * 30, 0) * Vector3.forward * r - g.transform.position;
                if (g.terrainData.GetSteepness(q.x / size.x, q.z / size.z) > 28) return r;
            }
        return 30;
    }
}

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

[System.Flags]
public enum Disaster { None = 0, Flood = 1, Earthquake = 2, Landslide = 4 }

// A place people run to. Tick the disasters it is safe for.
public class SafeZone : MonoBehaviour
{
    public Disaster safeFor = Disaster.Earthquake;
    public float radius = 9f;           // people spread out inside this circle

    // The disaster chosen in the menu
    public static Disaster Current = Disaster.None;

    static readonly List<SafeZone> all = new List<SafeZone>();
    static Bounds[] water;              // where the flood water can be
    static int waterScene;              // the scene that water belongs to
    static FloodSurface river;          // knows where its flood spreads
    static Terrain ground;

    readonly List<Vector3> spots = new List<Vector3>();
    int nextSpot;

    void OnEnable() { all.Add(this); }
    void OnDisable() { all.Remove(this); }

    void Start()
    {
        if (!NavMesh.SamplePosition(transform.position, out NavMeshHit centre, 3f, NavMesh.AllAreas)) return;

        // standing places in a spiral, so people don't push each other for one point
        for (int i = 0; i < 80; i++)
        {
            float distance = 1.5f * Mathf.Sqrt(i);
            if (distance > radius) break;
            float angle = i * 2.4f;
            Vector3 p = centre.position + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * distance;
            if (NavMesh.SamplePosition(p, out NavMeshHit hit, 1f, NavMesh.AllAreas) &&
                !NavMesh.Raycast(centre.position, hit.position, out _, NavMesh.AllAreas))
                spots.Add(hit.position);
        }
    }

    // Every standing place is free again and no disaster is chosen
    public static void ResetToStart()
    {
        Current = Disaster.None;
        foreach (SafeZone z in all) z.nextSpot = 0;
    }

    public Vector3 TakeSpot()
    {
        if (spots.Count == 0) return transform.position;
        return spots[nextSpot++ % spots.Count];
    }

    // The nearest zone, by walking distance, that suits the current disaster.
    // With "wet" a way through water counts as very long, so a dry one is taken if there is any.
    public static SafeZone FindNearest(NavMeshAgent agent, SafeZone except, out NavMeshPath bestPath, System.Predicate<Vector3> wet = null)
    {
        Vector3 from = agent.transform.position;
        List<SafeZone> suitable = all.FindAll(z => z != except && (z.safeFor & Current) != 0);
        suitable.Sort((a, b) => (a.transform.position - from).sqrMagnitude
                     .CompareTo((b.transform.position - from).sqrMagnitude));

        SafeZone best = null;
        bestPath = null;
        float bestCost = float.MaxValue;
        NavMeshPath path = new NavMeshPath();

        foreach (SafeZone z in suitable)
        {
            // a walk is never shorter than the straight line, so the rest can't win
            if (Vector3.Distance(from, z.transform.position) >= bestCost) break;
            if (!agent.CalculatePath(z.transform.position, path) ||
                path.status != NavMeshPathStatus.PathComplete) continue;

            float cost = Cost(path.corners, wet);
            if (cost >= bestCost) continue;
            bestCost = cost;
            best = z;
            bestPath = path;
            path = new NavMeshPath();
        }
        return best;
    }

    // The nearest meeting place that stays dry in the highest flood, in a straight line
    public static SafeZone NearestDry(Vector3 from)
    {
        SafeZone best = null;
        foreach (SafeZone z in all)
            if ((z.safeFor & Current) != 0 && !z.name.StartsWith("Hospital") && !OverWater(z.transform.position) &&
                (!best || (z.transform.position - from).sqrMagnitude < (best.transform.position - from).sqrMagnitude)) best = z;
        return best;
    }

    // Length of the walk, counting dangerous parts as longer
    static float Cost(Vector3[] corners, System.Predicate<Vector3> wet)
    {
        float cost = 0;
        for (int i = 1; i < corners.Length; i++)
        {
            float length = Vector3.Distance(corners[i - 1], corners[i]);
            int pieces = Mathf.Max(1, Mathf.CeilToInt(length / (wet == null ? 6f : 2f)));
            for (int k = 0; k < pieces; k++)
            {
                Vector3 p = Vector3.Lerp(corners[i - 1], corners[i], (k + 0.5f) / pieces);
                cost += length / pieces * (wet != null && wet(p) ? 30f : Danger(p));
            }
        }
        return cost;
    }

    // How bad a parking place on the road is in this disaster: 0 is safe, 30 or more is not
    public static float DangerForVehicle(Vector3 p)
    {
        float danger = 0;
        if (Current == Disaster.Flood)
        {
            if (OverWater(p)) return 90f;
            danger = (FarFromFlood - FloodDistance(p)) * 1.2f;      // the further from the river, the better
        }
        else if (Current == Disaster.Landslide)
        {
            if (Slope(p) > 20f) return 60f;
            for (int i = 0; i < 8; i++)
                if (Slope(p + Quaternion.Euler(0, i * 45, 0) * Vector3.forward * 14f) > 25f) danger += 8f;
        }
        else if (Current == Disaster.Earthquake)
        {
            // walls and roofs can fall: the further from tall things, the better
            float nearest = 12f;
            int count = Physics.OverlapSphereNonAlloc(p, 12f, around, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider c = around[i];
                if (c is TerrainCollider || c.attachedRigidbody || c.bounds.size.y < 4f) continue;
                if (c.bounds.size.x > 60f || c.bounds.size.z > 60f) continue;      // ground and road pieces
                Vector3 gap = c.bounds.ClosestPoint(p) - p;
                gap.y = 0;
                nearest = Mathf.Min(nearest, gap.magnitude);
            }
            danger = (12f - nearest) * 4f;
        }
        // leave the meeting places free for people
        foreach (SafeZone z in all)
            if ((z.safeFor & Current) != 0 && (z.transform.position - p).magnitude < z.radius + 3f) danger += 25f;
        return danger;
    }

    // ---------- For vehicles in the flood ----------
    public const float FarFromFlood = 55f;

    // Metres to the nearest place the highest flood covers; FarFromFlood if there is none so near
    public static float FloodDistance(Vector3 p)
    {
        OverWater(p);                       // notices a change of scene
        if (distanceScene != waterScene) { distances.Clear(); distanceScene = waterScene; }
        // vehicles ask for the same places of the road again and again
        Vector2Int cell = new Vector2Int(Mathf.RoundToInt(p.x / 2f), Mathf.RoundToInt(p.z / 2f));
        float known;
        if (distances.TryGetValue(cell, out known)) return known;
        known = FarFromFlood;
        for (float r = 0; r < FarFromFlood && known == FarFromFlood; r += 5f)
            for (int i = 0, n = r == 0 ? 1 : 8 + (int)(r * 0.6f); i < n; i++)
                if (OverWater(p + Quaternion.Euler(0, 360f * i / n, 0) * Vector3.forward * r)) { known = r; break; }
        if (river && river.Ready) distances[cell] = known;
        return known;
    }
    static readonly Dictionary<Vector2Int, float> distances = new Dictionary<Vector2Int, float>();
    static int distanceScene;

    // Will the road be under water by the time a vehicle gets there? "p" is on the road, so a bridge counts as dry.
    public static bool RoadUnderWater(Vector3 p, float seconds)
    {
        OverWater(p);                       // finds the river of this scene
        if (!river || !river.Ready || !river.flood) return false;
        FloodController f = river.flood;
        float level = river.normalLevel + Mathf.Min(f.maxRise, f.CurrentRise + f.riseSpeed * seconds), high, land;
        return river.Sample(p, level, out high, out land) && high - Mathf.Max(land, p.y) > 0.25f;
    }

    // The safe place for this disaster that somebody is standing in
    public static SafeZone At(Vector3 p)
    {
        foreach (SafeZone z in all)
            if ((z.safeFor & Current) != 0 && Mathf.Abs(z.transform.position.y - p.y) < 5f &&
                new Vector2(z.transform.position.x - p.x, z.transform.position.z - p.z).magnitude < z.radius) return z;
        return null;
    }

    static readonly Collider[] around = new Collider[128];

    static float Danger(Vector3 p)
    {
        if (Current == Disaster.Flood && OverWater(p)) return 3f;
        if (Current == Disaster.Landslide && Slope(p) > 20f) return 4f;
        return 1f;
    }

    static bool OverWater(Vector3 p)
    {
        int scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
        if (water == null || waterScene != scene)
        {
            waterScene = scene;
            river = FindObjectOfType<FloodSurface>(true);
            FloodController flood = FindObjectOfType<FloodController>(true);
            water = flood && flood.waterRoot
                ? System.Array.ConvertAll(flood.waterRoot.GetComponentsInChildren<Renderer>(), r => r.bounds)
                : new Bounds[0];
        }
        float level, land;
        if (river && river.Ready && river.Sample(p, 1.9f, out level, out land) && level > land + 0.05f) return true;
        foreach (Bounds b in water)
            if (p.x > b.min.x && p.x < b.max.x && p.z > b.min.z && p.z < b.max.z) return true;
        return false;
    }

    static float Slope(Vector3 p)
    {
        if (!ground) ground = Terrain.activeTerrain;
        if (!ground) return 0;
        Vector3 local = p - ground.transform.position, size = ground.terrainData.size;
        return ground.terrainData.GetSteepness(local.x / size.x, local.z / size.z);
    }

    void OnDrawGizmos()
    {
        Gizmos.color = (safeFor & Disaster.Flood) != 0 ? Color.blue
                     : (safeFor & Disaster.Earthquake) != 0 ? Color.yellow : Color.green;
        Gizmos.DrawWireSphere(transform.position, radius);
    }
}

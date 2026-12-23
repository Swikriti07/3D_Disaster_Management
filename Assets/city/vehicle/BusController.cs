using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class BusController : MonoBehaviour
{
    public static List<BusController> AllVehicles = new List<BusController>();

    [Header("Route")]
    public VehicleRoute route;
    public bool smoothCurve = false;               // off = straight lines
    [Range(4, 30)] public int samplesPerSegment = 8;
    public float reachDistance = 3f;

    [Header("Speed")]
    public float cruiseSpeed = 10f;
    string lastWhy = "";
    public float cornerSpeed = 4f;
    public float acceleration = 4f;
    public float brakePower = 15f;
    public float turnRate = 90f;                   // degrees per second

    [Header("Ground (keeps vehicle on the road)")]
    public LayerMask groundMask = ~0;              // untick Water and Player
    public float groundOffset = 0.05f;
    public float groundRayStart = 3f;
    public float groundRayLength = 30f;

    [Header("Player Detection")]
    public Transform player;
    public float frontOffset = 5f;                 // centre to front bumper
    public float detectDistance = 15f;
    public float laneHalfWidth = 3f;

    [Header("Crossing Detection")]
    public float crossingLookAhead = 25f;
    public float crossingSideTolerance = 6f;
    public float crossingApproachSpeed = 4f;

    [Header("Vehicle Ahead")]
    public float safeGap = 9f;                     // stop if another vehicle is this close in front
    public float gapLaneWidth = 2.5f;

    [HideInInspector] public float zoneSpeedLimit = Mathf.Infinity;

    CrossingZone crossingAhead;
    float crossingSpeedLimit = Mathf.Infinity;
    List<Vector3> path = new List<Vector3>();
    bool loop;
    int index;
    float currentSpeed;
    float yaw;
    Vector3 smoothNormal = Vector3.up;

    void OnEnable()  { AllVehicles.Add(this); }
    void OnDisable() { AllVehicles.Remove(this); }

    void Awake()
    {
        GetComponent<Rigidbody>().isKinematic = true;
        yaw = transform.eulerAngles.y;

        if (player == null)
        {
            var p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) player = p.transform;
        }
        BuildPath();
    }

    // ---------- Build path from the route ----------
    void BuildPath()
    {
        path.Clear();
        if (route == null) return;

        var wp = route.Points;
        int n = wp.Length;
        if (n < 2) return;
        loop = route.loop;

        if (!smoothCurve)
        {
            for (int i = 0; i < n; i++) path.Add(wp[i].position);
        }
        else
        {
            int segments = loop ? n : n - 1;
            for (int i = 0; i < segments; i++)
            {
                Vector3 p0 = wp[Wrap(i - 1, n)].position;
                Vector3 p1 = wp[Wrap(i, n)].position;
                Vector3 p2 = wp[Wrap(i + 1, n)].position;
                Vector3 p3 = wp[Wrap(i + 2, n)].position;
                for (int s = 0; s < samplesPerSegment; s++)
                    path.Add(CatmullRom(p0, p1, p2, p3, s / (float)samplesPerSegment));
            }
            if (!loop) path.Add(wp[n - 1].position);
        }

        // start at the nearest point; if it is behind the vehicle, use the next one
        float best = Mathf.Infinity;
        for (int i = 0; i < path.Count; i++)
        {
            float d = Flat(path[i] - transform.position).sqrMagnitude;
            if (d < best) { best = d; index = i; }
        }
        if (Vector3.Dot(Forward(), Flat(path[index] - transform.position)) < 0f && index < path.Count - 1)
            index++;
    }

    int Wrap(int i, int n) => loop ? (i % n + n) % n : Mathf.Clamp(i, 0, n - 1);

    Vector3 CatmullRom(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * ((2f * b) + (-a + c) * t +
               (2f * a - 5f * b + 4f * c - d) * t2 +
               (-a + 3f * b - 3f * c + d) * t3);
    }

    Vector3 Forward() => Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    // ---------- Main loop ----------
   void Update()
{
    if (path.Count < 2) return;

    CheckCrossings();

    float targetSpeed = Mathf.Min(cruiseSpeed, zoneSpeedLimit, crossingSpeedLimit);
    targetSpeed = Mathf.Min(targetSpeed, CornerSpeedLimit());

    bool crossingBlocked = crossingAhead != null && crossingAhead.IsOccupied;
    bool playerBlocked   = PlayerOnPathAhead();
    bool vehicleBlocked  = VehicleAhead();

    if (crossingBlocked || playerBlocked || vehicleBlocked)
        targetSpeed = 0f;   // actually stop

    // optional debug, only logs when the reason changes
    string why = "";
    if (crossingBlocked) why += "CROSSING-OCCUPIED ";
    if (playerBlocked)   why += "PLAYER-ON-PATH ";
    if (vehicleBlocked)  why += "VEHICLE-AHEAD ";
    if (why != lastWhy) { Debug.Log(name + " blocked by: " + (why == "" ? "nothing" : why)); lastWhy = why; }

    float rate = targetSpeed < currentSpeed ? brakePower : acceleration;
    currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, rate * Time.deltaTime);

    Move();
}
    void Move()
    {
        float dt = Time.deltaTime;

        Vector3 toPoint = Flat(path[index] - transform.position);
        float dist = toPoint.magnitude;
        bool passed = Vector3.Dot(Forward(), toPoint) < 0f && dist < reachDistance * 3f;

        if (dist < reachDistance || passed)
        {
            index++;
            if (index >= path.Count)
            {
                if (loop) index = 0;
                else { currentSpeed = 0f; enabled = false; return; }
            }
            toPoint = Flat(path[index] - transform.position);
        }

        if (toPoint.sqrMagnitude > 0.01f)
        {
            float targetYaw = Mathf.Atan2(toPoint.x, toPoint.z) * Mathf.Rad2Deg;
            float turnFactor = Mathf.Clamp01(currentSpeed / 2f);
            yaw = Mathf.MoveTowardsAngle(yaw, targetYaw, turnRate * turnFactor * dt);
        }

        Vector3 pos = transform.position + Forward() * currentSpeed * dt;

        if (GetGround(pos, out Vector3 gPoint, out Vector3 gNormal))
        {
            pos.y = Mathf.Lerp(pos.y, gPoint.y + groundOffset, 10f * dt);
            smoothNormal = Vector3.Lerp(smoothNormal, gNormal, 5f * dt).normalized;
        }
        else
        {
            smoothNormal = Vector3.Lerp(smoothNormal, Vector3.up, 5f * dt).normalized;
        }

        transform.position = pos;
        transform.rotation = Quaternion.FromToRotation(Vector3.up, smoothNormal) * Quaternion.Euler(0f, yaw, 0f);
    }

    bool GetGround(Vector3 pos, out Vector3 point, out Vector3 normal)
    {
        point = pos; normal = Vector3.up;
        var hits = Physics.RaycastAll(pos + Vector3.up * groundRayStart, Vector3.down,
                                      groundRayLength, groundMask, QueryTriggerInteraction.Ignore);
        float best = Mathf.Infinity;
        bool found = false;
        foreach (var h in hits)
        {
            if (h.transform.IsChildOf(transform)) continue;
            if (player != null && h.transform.IsChildOf(player)) continue;
            if (h.distance < best) { best = h.distance; point = h.point; normal = h.normal; found = true; }
        }
        return found;
    }

    // ---------- Zebra crossings ----------
    void CheckCrossings()
    {
        crossingAhead = null;
        crossingSpeedLimit = Mathf.Infinity;
        float best = crossingLookAhead;
        Vector3 fwd = Forward();
        Vector3 right = Quaternion.Euler(0f, 90f, 0f) * fwd;

        foreach (var c in CrossingZone.All)
        {
            Vector3 to = Flat(c.transform.position - transform.position);
            float forward = Vector3.Dot(fwd, to);
            float side = Mathf.Abs(Vector3.Dot(right, to));
            if (forward < 0f || forward > best || side > crossingSideTolerance) continue;
            best = forward;
            crossingAhead = c;
        }
        if (crossingAhead != null) crossingSpeedLimit = crossingApproachSpeed;
    }

    // ---------- Slow down before corners ----------
    float CornerSpeedLimit()
    {
        int ahead = smoothCurve ? samplesPerSegment : 1;
        ahead = Mathf.Min(ahead, path.Count - 1);
        int i = loop ? (index + ahead) % path.Count : Mathf.Min(index + ahead, path.Count - 1);
        Vector3 far = Flat(path[i] - transform.position);
        if (far.sqrMagnitude < 0.01f) return cruiseSpeed;
        float angle = Vector3.Angle(Forward(), far);
        return Mathf.Lerp(cruiseSpeed, cornerSpeed, Mathf.Clamp01(angle / 60f));
    }

    // ---------- Player on the road ahead ----------
    bool PlayerOnPathAhead()
    {
        if (player == null) return false;

        Vector3 pl = Flat(player.position);
        float range = Mathf.Max(detectDistance, currentSpeed * currentSpeed / (2f * brakePower) + 6f);
        Vector3 prev = Flat(transform.position) + Forward() * frontOffset;
        float travelled = 0f;

        for (int k = 0; k < path.Count; k++)
        {
            int i = index + k;
            if (i >= path.Count)
            {
                if (loop) i %= path.Count;
                else break;
            }

            Vector3 p = Flat(path[i]);
            Vector3 seg = p - prev;
            float len = seg.magnitude;

            if (len > 0.001f)
            {
                float t = Mathf.Clamp01(Vector3.Dot(pl - prev, seg) / (len * len));
                Vector3 closest = prev + seg * t;
                if (Vector3.Distance(closest, pl) < laneHalfWidth) return true;
            }

            travelled += len;
            prev = p;
            if (travelled > range) break;
        }
        return false;
    }

    // ---------- Another vehicle in front ----------
    bool VehicleAhead()
    {
        Vector3 fwd = Forward();
        Vector3 right = Quaternion.Euler(0f, 90f, 0f) * fwd;
        foreach (var v in AllVehicles)
        {
            if (v == this) continue;
            Vector3 to = Flat(v.transform.position - transform.position);
            float f = Vector3.Dot(fwd, to);
            float s = Mathf.Abs(Vector3.Dot(right, to));
            if (f > 0f && f < safeGap + frontOffset && s < gapLaneWidth) return true;
        }
        return false;
    }
}
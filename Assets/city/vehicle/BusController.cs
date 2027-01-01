using System.Collections.Generic;
using UnityEngine;

// Drives any vehicle (car, bus, tractor, motorcycle...) along a VehicleRoute.
[RequireComponent(typeof(Rigidbody))]
public class BusController : MonoBehaviour
{
    public static List<BusController> AllVehicles = new List<BusController>();

    [Header("Route")]
    public VehicleRoute route;
    public bool smoothCurve = false;               // off = straight lines
    [Range(4, 30)] public int samplesPerSegment = 8;
    public bool reverseRoute = false;              // drive the points from last to first
    public float laneOffset = 0f;                  // metres to the left of the route line
    public bool driveBack = true;                  // at the end: park, turn round unseen, drive back
    public float parkSeconds = 20f;

    [Header("Speed")]
    public float cruiseSpeed = 10f;                // metres per second
    public float cornerSpeed = 4f;
    public float acceleration = 4f;
    public float brakePower = 15f;                 // emergency braking
    public float gentleBraking = 3.5f;             // braking for corners and traffic
    public float maxSteerAngle = 38f;

    [Header("Ground (keeps vehicle on the road)")]
    public LayerMask groundMask = ~0;              // untick Water and Player

    [Header("Player Detection")]
    public Transform player;
    public float detectDistance = 15f;

    [Header("Crossing Detection")]
    public float crossingLookAhead = 25f;
    public float crossingSideTolerance = 6f;
    public float crossingApproachSpeed = 4f;

    [Header("Traffic")]
    public float stopGap = 2.5f;                   // free space kept to whatever is in front
    public bool keepOffObstacles = false;          // looks for fences and stalls before moving over or parking

    [Header("Drawing")]
    public float drawDistance = 260f;
    public float detailDistance = 70f;             // small parts and shadows only this close

    [HideInInspector] public float zoneSpeedLimit = Mathf.Infinity;

    const float CheckInterval = 0.1f;
    const float SampleStep = 1.5f;
    const float MaxSidestep = 3.2f;
    static readonly RaycastHit[] groundHits = new RaycastHit[64];
    static Camera view;

    readonly List<Vector3> path = new List<Vector3>();
    readonly List<Vector3> ahead = new List<Vector3>();     // the road in front of the bumper
    bool loop, parked;
    int index;                                              // driving from path[index] to the next point
    float along;                                            // 0..1 between those points
    float currentSpeed, yaw, steer, lean;
    float sidestep, wantedSidestep;                         // moving over for something in the way
    float safeSpeed = Mathf.Infinity;                       // what the traffic ahead allows
    readonly List<Vector3> centreLine = new List<Vector3>();   // the route itself, without the lane
    bool headOn;
    float standing, parkedAt;
    BusController waitingFor;

    CrossingZone crossingAhead;
    float crossingSpeedLimit = Mathf.Infinity;

    VehicleWheels wheels;
    float wheelBase = 2.5f, halfLength = 2.5f, halfWidth = 1f;
    Vector3 groundPoint, groundNormal = Vector3.up, smoothNormal = Vector3.up;
    bool hasGround;
    float nextCheck, nextDraw;
    readonly List<Renderer> bigParts = new List<Renderer>(), smallParts = new List<Renderer>();
    int drawLevel = -1;
    Vector3 startPosition;
    float startYaw;
    bool evacuating;
    Vector3 safePlace;                                      // where it will stand after the siren
    bool hasSafePlace, planned;                             // planned: PlanFlood has already chosen the place
    int planIndex;

    public float Speed { get { return currentSpeed; } }
    public float SteerAngle { get { return steer; } }
    public bool IsParked { get { return parked; } }
    public int WheelCount { get { return wheels == null ? 0 : wheels.Count; } }
    public float HalfWidth { get { return halfWidth; } }
    public float HalfLength { get { return halfLength; } }
    public float TyreBottom { get { return wheels == null ? 0f : wheels.Bottom; } }

    void OnEnable()  { AllVehicles.Add(this); }
    void OnDisable() { AllVehicles.Remove(this); }

    void Awake()
    {
        Rigidbody body = GetComponent<Rigidbody>();
        body.isKinematic = true;

        // Some doors and wheels also have this script. Only the vehicle itself may drive,
        // and a part with its own physics body would not stay attached to the vehicle.
        if (transform.parent && transform.parent.GetComponentInParent<BusController>())
        {
            enabled = false;
            DestroyImmediate(this);
            DestroyImmediate(body);
            return;
        }

        body.interpolation = RigidbodyInterpolation.None;
        yaw = transform.eulerAngles.y;
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        MeasureBody();

        if (player == null)
        {
            var p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) player = p.transform;
        }
        nextCheck = Time.time + Random.value * CheckInterval;
        nextDraw = Time.time + Random.value * 0.3f;
    }

    void Start()
    {
        BuildPath();
        if (path.Count < 2) parked = true;      // no route: a parked vehicle
        CheckGround(true);
        if (hasGround)
            transform.position = new Vector3(transform.position.x, groundPoint.y - wheels.Bottom, transform.position.z);
        startPosition = transform.position;
        startYaw = yaw;
    }

    // Back to the menu: standing where it was at the beginning
    public void ResetToStart()
    {
        CancelInvoke();
        evacuating = hasSafePlace = planned = false;
        if (wheels == null) return;
        yaw = startYaw;
        transform.SetPositionAndRotation(startPosition, Quaternion.Euler(0f, yaw, 0f));
        currentSpeed = steer = lean = sidestep = wantedSidestep = standing = parkedAt = 0f;
        safeSpeed = crossingSpeedLimit = zoneSpeedLimit = Mathf.Infinity;
        crossingAhead = null;
        waitingFor = null;
        headOn = false;
        smoothNormal = Vector3.up;
        BuildPath();
        parked = path.Count < 2;
        CheckGround(true);
    }

    // ---------- Size, wheels and colliders ----------
    void MeasureBody()
    {
        Vector3 min = Vector3.one * 1e6f, max = -min;
        Quaternion turned = transform.rotation;
        transform.rotation = Quaternion.identity;       // so that world boxes fit the vehicle
        wheels = new VehicleWheels(transform);

        foreach (Renderer r in GetComponentsInChildren<Renderer>())
        {
            Bounds b = r.bounds;
            min = Vector3.Min(min, b.min - transform.position);
            max = Vector3.Max(max, b.max - transform.position);
            float size = Mathf.Max(b.size.x, b.size.y, b.size.z);
            (size < 0.6f && !VehicleWheels.IsWheel(r.name) ? smallParts : bigParts).Add(r);
        }

        // One box for the body (the tyres have their own colliders) instead of one per part
        foreach (Collider c in GetComponentsInChildren<Collider>())
            if (!c.isTrigger && c.name != "Wheel pivot") c.enabled = false;
        float clearance = Mathf.Min(0.25f, (max.y - min.y) * 0.2f);
        Vector3 size3 = max - min, centre = (max + min) / 2f;
        BoxCollider box = gameObject.AddComponent<BoxCollider>();
        float s = transform.lossyScale.y;
        box.center = new Vector3(centre.x, centre.y + clearance / 2f, centre.z) / s;
        box.size = new Vector3(size3.x, size3.y - clearance, size3.z) / s;
        transform.rotation = turned;

        // People on foot walk round the vehicle (the NavMesh is only cut where it stands still)
        var obstacle = GetComponent<UnityEngine.AI.NavMeshObstacle>();
        if (!obstacle) obstacle = gameObject.AddComponent<UnityEngine.AI.NavMeshObstacle>();
        obstacle.shape = UnityEngine.AI.NavMeshObstacleShape.Box;
        obstacle.carving = true;
        obstacle.carveOnlyStationary = true;
        obstacle.carvingTimeToStationary = 2f;
        obstacle.carvingMoveThreshold = 0.3f;
        obstacle.center = box.center;
        obstacle.size = box.size;

        halfLength = Mathf.Max(max.z, -min.z);
        halfWidth = Mathf.Min(size3.x / 2f, wheels.Count > 2 ? wheels.HalfTrack + 0.25f : 0.45f);
        if (wheels.Count > 0) wheelBase = Mathf.Max(0.8f, wheels.FrontZ - wheels.RearZ);
    }

    // ---------- Build path from the route ----------
    void BuildPath()
    {
        path.Clear();
        if (route == null) return;

        List<Vector3> wp = new List<Vector3>();
        foreach (Transform t in route.Points)           // two points on one spot have no direction
            if (wp.Count == 0 || Flat(t.position - wp[wp.Count - 1]).magnitude > 0.5f) wp.Add(t.position);
        int n = wp.Count;
        if (n < 2) return;
        loop = route.loop;
        if (reverseRoute) wp.Reverse();

        // A vehicle standing at the far end of its route drives it the other way
        float toFirst = Flat(wp[0] - transform.position).magnitude;
        float toLast = Flat(wp[n - 1] - transform.position).magnitude;
        if (!loop && toLast < 15f && toFirst > 15f) wp.Reverse();

        if (!smoothCurve) path.AddRange(wp);
        else
        {
            int segments = loop ? n : n - 1;
            for (int i = 0; i < segments; i++)
                for (int s = 0; s < samplesPerSegment; s++)
                    path.Add(CatmullRom(wp[Wrap(i - 1, n)], wp[Wrap(i, n)], wp[Wrap(i + 1, n)],
                                        wp[Wrap(i + 2, n)], s / (float)samplesPerSegment));
            if (!loop) path.Add(wp[n - 1]);
        }
        centreLine.Clear();
        centreLine.AddRange(path);
        MoveToLane();
        FindStart();
    }

    void MoveToLane()
    {
        if (Mathf.Abs(laneOffset) < 0.01f) return;
        int n = path.Count;
        Vector3[] moved = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            Vector3 into = Flat(path[i] - path[Wrap(i - 1, n)]).normalized;
            Vector3 onward = Flat(path[Wrap(i + 1, n)] - path[i]).normalized;
            Vector3 dir = (into + onward).normalized;
            float stretch = Mathf.Max(0.6f, Vector3.Dot(dir, onward == Vector3.zero ? into : onward));
            moved[i] = path[i] + new Vector3(-dir.z, 0f, dir.x) * laneOffset / stretch;
        }
        path.Clear();
        path.AddRange(moved);
    }

    // The nearest place on the route, in front of the vehicle if possible
    void FindStart()
    {
        float best = Mathf.Infinity;
        int count = loop ? path.Count : path.Count - 1;
        for (int i = 0; i < count; i++)
        {
            Vector3 a = path[i], b = path[Next(i)];
            float t = Project(a, b, transform.position);
            float d = Flat(Vector3.Lerp(a, b, t) - transform.position).magnitude;
            if (Vector3.Dot(Forward(), Flat(b - a)) < 0f) d += 12f;     // facing the wrong way
            if (!loop) d += i * 0.02f;                                  // a route that ends where it begins
            if (d < best) { best = d; index = i; along = t; }
        }
    }

    int Wrap(int i, int n) { return loop ? (i % n + n) % n : Mathf.Clamp(i, 0, n - 1); }
    int Next(int i) { return Wrap(i + 1, path.Count); }

    static float Project(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 d = Flat(b - a);
        return Mathf.Clamp01(Vector3.Dot(Flat(p - a), d) / Mathf.Max(0.0001f, d.sqrMagnitude));
    }

    static Vector3 CatmullRom(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * ((2f * b) + (-a + c) * t +
               (2f * a - 5f * b + 4f * c - d) * t2 +
               (-a + 3f * b - 3f * c + d) * t3);
    }

    Vector3 Forward() { return Quaternion.Euler(0f, yaw, 0f) * Vector3.forward; }
    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    // ---------- Main loop ----------
    void Update()
    {
        if (Time.time >= nextDraw) DrawByDistance();

        if (parked)
        {
            if (path.Count > 1 && driveBack && !hasSafePlace && Time.time > parkedAt + parkSeconds) TurnRoundUnseen();
            return;
        }

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        if (Time.time >= nextCheck)
        {
            nextCheck = Time.time + CheckInterval;
            CheckCrossings();
            LookAhead();
            CheckGround(drawLevel == 0);
        }

        float target = Mathf.Min(cruiseSpeed, zoneSpeedLimit, crossingSpeedLimit);
        target = Mathf.Min(target, SpeedForRoadAhead(), safeSpeed);
        if (crossingAhead != null && crossingAhead.IsOccupied) target = 0f;

        // brake gently when there is room, hard only when there isn't
        float rate = acceleration;
        if (target < currentSpeed)
            rate = Mathf.Lerp(gentleBraking * 1.3f, brakePower, (currentSpeed - target - 1f) / 4f);
        currentSpeed = Mathf.MoveTowards(currentSpeed, target, rate * dt);
        standing = currentSpeed < 0.1f ? standing + dt : 0f;

        // two vehicles nose to nose with no room to pass: turn back
        if (headOn && standing > 10f && !loop && driveBack && !route.loop) { TurnRoundUnseen(); return; }

        // no way past a parked vehicle: it stands safely behind it
        if (evacuating && hasSafePlace && standing > 15f && waitingFor && waitingFor.parked) { Park(); return; }

        Move(dt);
    }

    void Move(float dt)
    {
        // where on the route the vehicle is now
        for (int guard = 0; guard < 8; guard++)
        {
            along = Project(path[index], path[Next(index)], transform.position);
            if (along < 1f) break;
            if (!loop && index >= path.Count - 2)
            {
                if (currentSpeed < 0.6f) { Park(); return; }
                break;
            }
            index = Next(index);
        }
        if (!loop && currentSpeed < 0.05f && RemainingDistance() < 0.6f) { Park(); return; }

        sidestep = Mathf.MoveTowards(sidestep, wantedSidestep, Mathf.Min(1.2f, currentSpeed * 0.4f) * dt);

        // steer like a real vehicle: the front wheels aim at a point further along the road
        float reach = Mathf.Max(wheelBase * 1.3f, 2f + currentSpeed * 0.55f);
        Vector3 dir;
        Vector3 aim = PointAhead(reach, out dir);
        aim += new Vector3(-dir.z, 0f, dir.x) * sidestep;

        Vector3 rear = transform.position + Forward() * wheels.RearZ;
        Vector3 to = Flat(aim - rear);
        float angle = Vector3.SignedAngle(Forward(), to, Vector3.up) * Mathf.Deg2Rad;
        float wanted = Mathf.Abs(angle) > Mathf.PI / 2f
            ? Mathf.Sign(angle) * maxSteerAngle
            : Mathf.Atan2(2f * wheelBase * Mathf.Sin(angle), Mathf.Max(1f, to.magnitude)) * Mathf.Rad2Deg;
        steer = Mathf.MoveTowards(steer, Mathf.Clamp(wanted, -maxSteerAngle, maxSteerAngle), 70f * dt);

        // the rear axle rolls straight on; the turn comes only from the front wheels
        float step = currentSpeed * dt;
        float turn = step * Mathf.Tan(steer * Mathf.Deg2Rad) / wheelBase * Mathf.Rad2Deg;
        rear += Quaternion.Euler(0f, yaw + turn / 2f, 0f) * Vector3.forward * step;
        yaw += turn;
        Vector3 pos = rear - Forward() * wheels.RearZ;
        pos.y = transform.position.y;

        if (hasGround)
        {
            // follow the slope between two ground checks
            float y = groundPoint.y - (groundNormal.x * (pos.x - groundPoint.x) +
                                       groundNormal.z * (pos.z - groundPoint.z)) / groundNormal.y;
            pos.y = Mathf.Lerp(pos.y, y - wheels.Bottom, 14f * dt);
        }
        smoothNormal = Vector3.Slerp(smoothNormal, hasGround ? groundNormal : Vector3.up, 8f * dt);

        // two-wheelers lean into the corner
        float wantedLean = 0f;
        if (wheels.Count == 2)
            wantedLean = -Mathf.Clamp(Mathf.Atan(currentSpeed * turn * Mathf.Deg2Rad / dt / 9.8f) * Mathf.Rad2Deg, -30f, 30f);
        lean = Mathf.Lerp(lean, wantedLean, 5f * dt);

        transform.SetPositionAndRotation(pos,
            Quaternion.FromToRotation(Vector3.up, smoothNormal) * Quaternion.Euler(0f, yaw, lean));
        if (drawLevel <= 1) wheels.Roll(step, steer);
    }

    // ---------- The end of the route ----------
    void Park()
    {
        currentSpeed = 0f;
        parked = true;
        parkedAt = Time.time;
    }

    // There is often no room for a U-turn, so it turns round while nobody is looking
    void TurnRoundUnseen()
    {
        if (view)
        {
            Vector3 p = view.WorldToViewportPoint(transform.position);
            bool onScreen = p.z > 0f && p.x > -0.2f && p.x < 1.2f;
            float distance = Vector3.Distance(view.transform.position, transform.position);
            if (distance < 20f || (onScreen && distance < 150f)) { parkedAt += 2f; return; }
        }
        // back along the same road, but on the other side of it
        centreLine.Reverse();
        path.Clear();
        path.AddRange(centreLine);
        MoveToLane();
        yaw += 180f;
        FindStart();
        yaw = Quaternion.LookRotation(Flat(path[Next(index)] - path[index])).eulerAngles.y;
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        steer = sidestep = wantedSidestep = standing = 0f;
        parked = headOn = false;
        if (evacuating) DriveToSafety();
    }

    // ---------- After the siren ----------
    // Every vehicle drives on along its own road to a safe place and stays there
    public static void EvacuateAll(float longestDelay)
    {
        List<BusController> go = AllVehicles.FindAll(v => !v.evacuating && v.path.Count >= 2);
        if (SafeZone.Current == Disaster.Flood) PlanFlood(go);
        foreach (BusController v in go)
        {
            v.evacuating = true;
            v.Invoke("DriveToSafety", Random.Range(0.2f, longestDelay));
        }
    }

    class Stop { public int index; public Vector3 place, dir; public float left; }

    // The flood: they stand one behind the other on the part of the road that is far from the water.
    // The first of them goes on furthest, so nobody is stuck behind a parked one near the river.
    static void PlanFlood(List<BusController> all)
    {
        while (all.Exists(v => !v.planned && v.route))
        {
            VehicleRoute road = all.Find(v => !v.planned && v.route).route;
            List<KeyValuePair<BusController, List<Stop>>> queue = new List<KeyValuePair<BusController, List<Stop>>>();
            foreach (BusController v in all)
            {
                if (v.route != road || v.planned) continue;
                v.planned = true;
                v.planIndex = -1;
                List<Stop> stops = v.DryStops();
                if (stops.Count > 0) queue.Add(new KeyValuePair<BusController, List<Stop>>(v, stops));
            }
            queue.Sort((a, b) => a.Value[0].left.CompareTo(b.Value[0].left));      // the one in front first
            float taken = -1f;
            BusController last = null;
            for (int k = 0; k < queue.Count; k++)
            {
                BusController v = queue[k].Key;
                List<Stop> stops = queue[k].Value;
                // "left" is the way from a stop to the end of the dry part
                float from = last ? taken + last.halfLength + v.halfLength + 6f : Mathf.Max(0f, stops[0].left - (queue.Count - 1) * 15f);
                for (int i = stops.Count - 1; i >= 0; i--)
                {
                    if (stops[i].left < from || v.ParkingCost(stops[i].place, stops[i].dir) >= 55f) continue;
                    v.planIndex = stops[i].index;
                    v.safePlace = stops[i].place;
                    v.hasSafePlace = true;
                    taken = stops[i].left;
                    last = v;
                    break;
                }
            }
        }
    }

    // Places on the first part of the road ahead that is far from the flood. Empty if water is in the way.
    List<Stop> DryStops()
    {
        List<Stop> found = new List<Stop>();
        if (parked) return found;
        const float Step = 3f;
        float next = currentSpeed * currentSpeed / (2f * gentleBraking) + currentSpeed * 1.5f + halfLength + 5f, driven = 0f;
        int i = index;
        Vector3 from = Vector3.Lerp(path[i], path[Next(i)], along);
        List<float> at = new List<float>();
        for (int k = 0; k < path.Count; k++)
        {
            if (!loop && i >= path.Count - 1) break;
            Vector3 to = path[Next(i)];
            float length = Flat(to - from).magnitude;
            for (; next <= driven + length; next += Step)
            {
                Vector3 p = Vector3.Lerp(from, to, length > 0f ? (next - driven) / length : 0f);
                bool far = SafeZone.FloodDistance(p) >= SafeZone.FarFromFlood;
                if (!far && found.Count > 0) { k = path.Count; break; }
                if (SafeZone.RoadUnderWater(p, next / Mathf.Max(1f, cruiseSpeed * 0.7f))) { k = path.Count; break; }
                if (!far) continue;
                found.Add(new Stop { index = i, place = p, dir = Flat(to - path[i]).normalized });
                at.Add(next);
            }
            driven += length;
            from = to;
            i = Next(i);
        }
        for (int k = 0; k < found.Count; k++) found[k].left = at[at.Count - 1] - at[k];
        return found;
    }

    // Looks along the road ahead for the best place to stop, and ends the route there
    void DriveToSafety()
    {
        if (planned && planIndex >= 0) { int to = planIndex; planIndex = -1; EndRouteAt(to, safePlace); return; }
        hasSafePlace = false;
        if (path.Count < 2) return;
        // at the end of its road: good enough to stay, otherwise it drives back first
        if (parked && (!driveBack || SafeZone.DangerForVehicle(transform.position) < 20f))
        {
            safePlace = transform.position;
            hasSafePlace = true;
            return;
        }
        if (parked) return;                                 // TurnRoundUnseen calls this again

        const float Step = 3f, Furthest = 320f;
        float room = currentSpeed * currentSpeed / (2f * gentleBraking) + halfLength + 5f;
        int bestIndex = -1, i = index;
        bool wet = false;
        Vector3 from = Vector3.Lerp(path[i], path[Next(i)], along), best = from;
        float driven = 0f, next = room, bestCost = Mathf.Infinity;
        for (int k = 0; k < path.Count && driven < Furthest; k++)
        {
            if (!loop && i >= path.Count - 1) break;
            Vector3 to = path[Next(i)];
            float length = Flat(to - from).magnitude;
            while (next <= driven + length && next < Furthest)
            {
                Vector3 p = Vector3.Lerp(from, to, length > 0f ? (next - driven) / length : 0f);
                // a safe place nearby is better than a perfect one far away
                float cost = next * (SafeZone.Current == Disaster.Flood ? 0.05f : 0.12f) + ParkingCost(p, Flat(to - path[i]).normalized);
                if (SafeZone.Current == Disaster.Flood && SafeZone.RoadUnderWater(p, next / Mathf.Max(1f, cruiseSpeed * 0.7f))) wet = true;
                if (wet) cost += 500f;                       // not through deep water
                if (cost < bestCost) { bestCost = cost; best = p; bestIndex = i; }
                next += Step;
            }
            driven += length;
            from = to;
            i = Next(i);
        }
        if (bestIndex < 0) return;                          // the road ends here: Park() does the rest
        EndRouteAt(bestIndex, best);
    }

    void EndRouteAt(int bestIndex, Vector3 best)
    {
        List<Vector3> way = new List<Vector3>();
        for (int i = index; ; i = Next(i))
        {
            way.Add(path[i]);
            if (i == bestIndex && way.Count > 0 && (i != index || Ahead(best))) break;
            if (way.Count > path.Count) break;
        }
        if (Flat(best - way[way.Count - 1]).magnitude < 0.3f && way.Count > 1) way.RemoveAt(way.Count - 1);
        way.Add(best);
        path.Clear();
        path.AddRange(way);
        loop = false;
        index = 0;
        safePlace = best;
        hasSafePlace = true;
    }

    // The stopping place is in front of the vehicle on this same piece of road
    bool Ahead(Vector3 p) { return Project(path[index], path[Next(index)], p) >= along; }

    float ParkingCost(Vector3 p, Vector3 dir)
    {
        float cost = SafeZone.DangerForVehicle(p);
        if (keepOffObstacles && dir != Vector3.zero)
        {
            Vector3 half = new Vector3(halfWidth + 0.4f, 0.4f, halfLength + 0.5f);
            foreach (Collider c in Physics.OverlapBox(p + Vector3.up * 1f, half, Quaternion.LookRotation(dir), ~0, QueryTriggerInteraction.Ignore))
                if (IsObstacle(c, 0f)) { cost += 60f; break; }   // also small things on a stall
        }
        foreach (CrossingZone c in CrossingZone.All)        // not on a zebra crossing
            if (Flat(c.transform.position - p).magnitude < halfLength + 6f) cost += 60f;
        foreach (BusController v in AllVehicles)
        {
            if (v == this) continue;
            // not where another one stands or is going to stand
            if (!v.hasSafePlace && !v.parked) continue;
            Vector3 there = v.parked ? v.transform.position : v.safePlace;
            if (Mathf.Abs(there.y - p.y) < 4f && Flat(there - p).magnitude < halfLength + v.halfLength + 4f) cost += 200f;
        }
        return cost;
    }

    // ---------- Reading the route ----------
    float RemainingDistance()
    {
        float d = Flat(path[index + 1] - path[index]).magnitude * (1f - along);
        for (int i = index + 1; i < path.Count - 1; i++) d += Flat(path[i + 1] - path[i]).magnitude;
        return d;
    }

    Vector3 PointAhead(float distance, out Vector3 dir)
    {
        int i = index;
        Vector3 from = Vector3.Lerp(path[i], path[Next(i)], along);
        for (int k = 0; k < path.Count + 1; k++)
        {
            Vector3 to = path[Next(i)];
            float length = Flat(to - from).magnitude;
            bool last = !loop && i >= path.Count - 2;
            if (length >= distance || last)
            {
                dir = Flat(to - path[i]).normalized;
                return from + dir * distance;       // runs on past the last point
            }
            distance -= length;
            from = to;
            i = Next(i);
        }
        dir = Forward();
        return from;
    }

    // Slows down in good time for corners and for the end of the route
    float SpeedForRoadAhead()
    {
        float limit = cruiseSpeed;
        float horizon = currentSpeed * currentSpeed / (2f * gentleBraking) + 8f;
        float distance = Flat(path[Next(index)] - path[index]).magnitude * (1f - along);
        int i = index;

        for (int k = 0; k < path.Count && distance < horizon; k++)
        {
            int at = Next(i);
            if (!loop && at >= path.Count - 1)
                return Mathf.Min(limit, Mathf.Max(0.4f, Mathf.Sqrt(2f * gentleBraking * Mathf.Max(0f, distance - 0.3f))));

            Vector3 into = Flat(path[at] - path[i]), onward = Flat(path[Next(at)] - path[at]);
            float corner = Mathf.Lerp(cruiseSpeed, Mathf.Min(cornerSpeed, cruiseSpeed), Vector3.Angle(into, onward) / 60f);
            float room = Mathf.Max(0f, distance - 3f);      // the turn begins before the point itself
            limit = Mathf.Min(limit, Mathf.Sqrt(corner * corner + 2f * gentleBraking * room));
            distance += onward.magnitude;
            i = at;
        }

        // still turning: stay slow until the wheels are straight again
        return Mathf.Min(limit, Mathf.Lerp(cruiseSpeed, Mathf.Min(cornerSpeed, cruiseSpeed), Mathf.Abs(steer) / 25f));
    }

    // ---------- Vehicles and people on the road ahead ----------
    void LookAhead()
    {
        safeSpeed = Mathf.Infinity;
        waitingFor = null;
        headOn = false;
        // far enough to move over in time for oncoming traffic
        float range = Mathf.Max(detectDistance, currentSpeed * 2.5f + 8f, currentSpeed * currentSpeed / (2f * gentleBraking) + 8f);

        ahead.Clear();
        Vector3 dir;
        ahead.Add(transform.position + Forward() * halfLength);
        for (float d = halfLength + SampleStep; d < halfLength + range; d += SampleStep)
        {
            Vector3 p = PointAhead(d, out dir);
            ahead.Add(p + new Vector3(-dir.z, 0f, dir.x) * sidestep);
        }

        float wish = 0f;
        foreach (BusController v in AllVehicles)
        {
            if (v == this) continue;
            Vector3 fwd = v.Forward();
            float facing = Vector3.Dot(fwd, Forward());
            Vector3 centre = v.transform.position;
            bool goRound = v.parked || facing < -0.5f;

            // Side roads: one of the two has right of way, the other also keeps clear
            // of the place where the first will be in a moment.
            bool first = GetInstanceID() < v.GetInstanceID();
            if (first && !goRound && standing > 1.5f && v.standing > 1.5f && v.waitingFor == this) continue;
            float reach = v.halfLength;
            if (!goRound && !first && facing < 0.9f) reach += v.currentSpeed * 1.3f + 1f;

            if (Meet(centre - fwd * v.halfLength, centre + fwd * reach, v.halfWidth, goRound, ref wish, v.parked))
            {
                waitingFor = v;
                if (!v.parked && facing < -0.5f) headOn = true;
            }
        }

        foreach (SmartNPC npc in SmartNPC.All)
            Meet(npc.transform.position, npc.transform.position, 0.35f, standing > 4f, ref wish);
        if (player) Meet(player.position, player.position, 0.6f, false, ref wish);

        // a vehicle that already keeps left has less road left on that side
        wantedSidestep = Mathf.Clamp(wish, -MaxSidestep, laneOffset > 0f ? Mathf.Max(0.3f, 1.9f - laneOffset) : loop ? 0.5f : MaxSidestep);
        if (keepOffObstacles) wantedSidestep = FreeSidestep(wantedSidestep);
    }

    // How far it can really move over before it would touch a fence, a wall or a stall
    float FreeSidestep(float wish)
    {
        if (Mathf.Abs(wish) < 0.05f) return wish;
        float sign = Mathf.Sign(wish), free = Mathf.Abs(wish);
        for (float d = -halfLength; d < halfLength + 14f; d += 1.5f)
        {
            Vector3 dir, p = PointAhead(Mathf.Max(0f, d), out dir);
            if (d < 0f) p += dir * d;
            p.y = transform.position.y + wheels.Bottom + 0.6f;
            Vector3 side = new Vector3(-dir.z, 0f, dir.x) * sign;
            int n = Physics.SphereCastNonAlloc(p, 0.3f, side, groundHits, free + halfWidth + 0.3f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (IsObstacle(groundHits[i].collider))
                    free = Mathf.Min(free, Mathf.Max(0f, groundHits[i].distance - halfWidth));
        }
        return sign * free;
    }

    // Things that stand still. Vehicles and people are looked after elsewhere.
    static bool IsObstacle(Collider c, float lowest = 0.4f)
    {
        return !(c is TerrainCollider) && !(c is CharacterController) && !c.attachedRigidbody
            && c.bounds.size.y > lowest && !c.GetComponentInParent<SmartNPC>() && !c.GetComponentInParent<BusController>();
    }

    // Something lies between points a and b. Returns true if this vehicle has to slow down for it.
    bool Meet(Vector3 a, Vector3 b, float otherHalfWidth, bool goRound, ref float wish, bool standsThere = false)
    {
        Vector3 middle = (a + b) / 2f;
        float far = ahead.Count * SampleStep + halfLength + Flat(b - a).magnitude;
        if (Flat(middle - transform.position).sqrMagnitude > far * far) return false;
        if (Mathf.Abs(middle.y - transform.position.y) > 4f) return false;      // on a bridge above

        float need = halfWidth + otherHalfWidth;
        for (int i = 0; i < ahead.Count; i++)
        {
            Vector3 nearest = Vector3.Lerp(a, b, Project(a, b, ahead[i]));
            Vector3 gap = Flat(nearest - ahead[i]);
            Vector3 dir = i + 1 < ahead.Count ? Flat(ahead[i + 1] - ahead[i]).normalized : Forward();
            Vector3 left = new Vector3(-dir.z, 0f, dir.x);
            float side = Vector3.Dot(gap, left), front = Vector3.Dot(gap, dir);
            if (Mathf.Abs(front) > SampleStep || Mathf.Abs(side) > need + (goRound ? 0.6f : 0.25f)) continue;

            if (goRound)
            {
                // keep left for oncoming traffic, unless it is already on that side
                float direction = side > 0.4f ? -1f : 1f;
                // one parked at the kerb is passed on the road side
                if (standsThere && laneOffset > 0f) direction = -1f;
                float room = need + 0.7f - Mathf.Abs(side);
                float target = sidestep + direction * room;
                if (Mathf.Abs(target) > Mathf.Abs(wish)) wish = target;
            }
            if (Mathf.Abs(side) > need + 0.25f) return false;

            float free = i * SampleStep - stopGap;
            float speed = Mathf.Sqrt(2f * gentleBraking * Mathf.Max(0f, free));
            if (goRound && free > 0f) speed = Mathf.Max(speed, 1.5f);       // creep while moving over
            safeSpeed = Mathf.Min(safeSpeed, speed);
            return true;
        }
        if (goRound && Mathf.Abs(sidestep) > 0.1f && Vector3.Dot(Flat(middle - transform.position), Forward()) > -halfLength * 2f
            && Mathf.Abs(sidestep) > Mathf.Abs(wish)) wish = sidestep;    // stay out until it is behind
        return false;
    }

    // ---------- Ground ----------
    void CheckGround(bool everyWheel)
    {
        Vector3 pos = transform.position;
        Vector3 fwd = Forward(), right = Quaternion.Euler(0f, yaw + 90f, 0f) * Vector3.forward;
        float y;
        hasGround = false;
        if (wheels.Count == 0) return;

        Vector3 front = pos + fwd * wheels.FrontZ, back = pos + fwd * wheels.RearZ;
        if (!everyWheel)
        {
            float yb;
            if (!GroundHeight(front, out y) || !GroundHeight(back, out yb)) return;
            SetGround((front + back) / 2f, (y + yb) / 2f, Vector3.Cross(fwd * wheelBase + Vector3.up * (y - yb), right));
            return;
        }

        Vector3 r = right * wheels.HalfTrack;
        float fl, fr, bl, br;
        if (!GroundHeight(front - r, out fl) || !GroundHeight(front + r, out fr) ||
            !GroundHeight(back - r, out bl) || !GroundHeight(back + r, out br)) return;
        Vector3 length = fwd * wheelBase + Vector3.up * ((fl + fr - bl - br) / 2f);
        Vector3 width = right * Mathf.Max(0.2f, wheels.HalfTrack * 2f) + Vector3.up * ((fr + br - fl - bl) / 2f);
        if (wheels.Count == 2) width = right;
        SetGround((front + back) / 2f, (fl + fr + bl + br) / 4f, Vector3.Cross(length, width));
    }

    void SetGround(Vector3 at, float height, Vector3 normal)
    {
        groundPoint = new Vector3(at.x, height, at.z);
        groundNormal = normal.normalized;
        if (groundNormal.y < 0.6f) groundNormal = Vector3.up;
        hasGround = true;
    }

    // The highest surface that is not above the bumper, so branches and roofs don't count
    bool GroundHeight(Vector3 at, out float height)
    {
        float road = transform.position.y + wheels.Bottom;
        Vector3 from = new Vector3(at.x, road + 1f, at.z);
        int count = Physics.RaycastNonAlloc(from, Vector3.down, groundHits, 30f, groundMask, QueryTriggerInteraction.Ignore);
        height = float.MinValue;
        for (int i = 0; i < count; i++)
        {
            RaycastHit h = groundHits[i];
            if (h.rigidbody || h.collider is CapsuleCollider || h.collider is CharacterController) continue;
            if (h.normal.y > 0.5f) height = Mathf.Max(height, h.point.y);
        }
        return height > float.MinValue;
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

    // ---------- Drawing ----------
    // 0 = everything, 1 = no small parts or shadows, 2 = too far away to see
    void DrawByDistance()
    {
        nextDraw = Time.time + 0.3f;
        if (!view) view = Camera.main;
        if (!view) return;
        float d = Vector3.Distance(view.transform.position, transform.position);
        int level = d < detailDistance ? 0 : d < drawDistance ? 1 : 2;
        if (level == drawLevel) return;
        drawLevel = level;

        var shadows = level == 0 ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        foreach (Renderer r in bigParts)
        {
            r.forceRenderingOff = level == 2;
            r.shadowCastingMode = shadows;
        }
        foreach (Renderer r in smallParts)
        {
            r.forceRenderingOff = level > 0;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}

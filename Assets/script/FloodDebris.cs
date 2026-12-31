using System.Collections.Generic;
using UnityEngine;

// Strong floodwater moves things: trees by the river sway, some fall, a few drift away,
// and barrels, boxes and furniture are carried downstream.
// The menu switches this script on in Flood mode only. The lists are filled by
// Tools > Rebuild Flood Debris.
public class FloodDebris : MonoBehaviour
{
    public FloodController flood;
    public FloodSurface surface;
    public Transform bridge;

    [Tooltip("Middle of the river, from upstream to downstream.")]
    public Vector3[] course = new Vector3[0];

    [Header("Trees")]
    public Transform[] swayingTrees = new Transform[0];
    public Transform[] fallingTrees = new Transform[0];
    public Transform[] driftingTrees = new Transform[0];   // these fall first
    public float treeFallsAtRise = 0.5f;                   // no tree falls in a weak flood

    [Header("Barrels, boxes, furniture")]
    public Transform[] objects = new Transform[0];
    public float floatDepth = 0.25f;

    [Header("Current (metres per second)")]
    public float weakCurrent = 0.6f;
    public float strongCurrent = 2.6f;

    // For the damage report. Everything counts once.
    public static int TreesFallen { get; private set; }
    public static int ObjectsWashedAway { get; private set; }

    enum State { Waiting, Swaying, Falling, Lying, Floating, Settled, Gone }

    class Item
    {
        public Transform t;
        public bool tree, falls, drifts, counted;
        public State state;
        public Vector3 position;
        public Quaternion rotation;
        public float limit, phase, radius;
        public Rigidbody body;
        public Collider[] colliders;            // its own ones
        public bool[] colliderOn;
        public readonly List<Collider> added = new List<Collider>();
        public Vector3 axis, restPoint;
        public float angle, angularSpeed, endAngle, still, settledAt;
        public int freed;                       // times it was helped past something
    }

    readonly List<Item> items = new List<Item>();
    float[] distance;                           // along the course, at each of its points
    float bridgeAt = -1000;
    Collider[] bridgeColliders = new Collider[0];
    bool ready;
    static readonly Collider[] near = new Collider[64];

    float Level { get { return surface.normalLevel + flood.CurrentRise; } }
    float Strength { get { return Mathf.InverseLerp(0.25f, 1f, flood.CurrentRise); } }

    // Rigidbodies that are moving now
    public int Moving
    {
        get { int n = 0; foreach (Item i in items) if (i.state == State.Floating) n++; return n; }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ClearCounters() { TreesFallen = ObjectsWashedAway = 0; }

    void SetUp()
    {
        ready = true;
        TreesFallen = ObjectsWashedAway = 0;
        distance = new float[course.Length];
        for (int i = 1; i < course.Length; i++) distance[i] = distance[i - 1] + Flat(course[i] - course[i - 1]).magnitude;
        if (bridge)
        {
            bridgeColliders = bridge.GetComponentsInChildren<Collider>();
            Bounds b = new Bounds();
            foreach (Renderer r in bridge.GetComponentsInChildren<Renderer>())
                if (b.size == Vector3.zero) b = r.bounds; else b.Encapsulate(r.bounds);
            Vector3 middle, along;
            bridgeAt = OnCourse(b.center, out middle, out along);
        }
        foreach (Transform t in swayingTrees) Add(t, true, false, false);
        foreach (Transform t in fallingTrees) Add(t, true, true, false);
        foreach (Transform t in driftingTrees) Add(t, true, true, true);
        foreach (Transform t in objects) Add(t, false, false, true);
    }

    void Add(Transform t, bool tree, bool falls, bool drifts)
    {
        if (!t) return;
        Item i = new Item { t = t, tree = tree, falls = falls, drifts = drifts };
        i.position = t.position;
        i.rotation = t.rotation;
        i.phase = Random.value * 10f;
        i.limit = tree ? Random.Range(0.35f, 0.55f) : floatDepth * Random.Range(0.8f, 1.4f);
        i.colliders = t.GetComponentsInChildren<Collider>();
        i.colliderOn = System.Array.ConvertAll(i.colliders, c => c.enabled);
        i.radius = 0.6f;
        if (!tree)
            foreach (Collider c in i.colliders)
                if (c.enabled) i.radius = Mathf.Clamp(c.bounds.extents.y, 0.15f, 0.5f);
        items.Add(i);
    }

    // Everything back in its place, nothing counted
    public void ResetToStart()
    {
        TreesFallen = ObjectsWashedAway = 0;
        foreach (Item i in items)
        {
            if (!i.t) continue;
            if (i.body) { i.body.isKinematic = true; Destroy(i.body); }
            i.body = null;
            foreach (Collider c in i.added) if (c) Destroy(c);
            i.added.Clear();
            for (int k = 0; k < i.colliders.Length; k++) if (i.colliders[k]) i.colliders[k].enabled = i.colliderOn[k];
            i.t.SetPositionAndRotation(i.position, i.rotation);
            i.t.gameObject.SetActive(true);
            i.state = State.Waiting;
            i.counted = false;
            i.angle = i.angularSpeed = i.still = 0;
            i.freed = 0;
        }
    }

    void Update()
    {
        if (!flood || !surface || !surface.Ready || course.Length < 2) return;
        if (!ready) SetUp();
        float rise = flood.CurrentRise, level = Level, strength = Strength;
        foreach (Item i in items)
        {
            if (!i.t || i.state == State.Gone) continue;
            float water, ground;
            switch (i.state)
            {
                case State.Waiting:
                    if (rise < 0.05f || !surface.Sample(i.position, level, out water, out ground)) break;
                    if (i.tree) { if (water > ground + 0.08f) StartSwaying(i); }
                    else if (water - ground > i.limit) StartFloating(i);
                    break;
                case State.Swaying: Sway(i, level, strength, rise); break;
                case State.Falling: Fall(i); break;
                case State.Lying:
                    if (i.drifts && surface.Sample(i.t.TransformPoint(0, 3, 0), level, out water, out ground)
                        && water - ground > 0.6f) StartFloating(i);
                    break;
                case State.Settled:
                    // the water has changed: it may move again
                    if (surface.Sample(i.t.position, level, out water, out ground) && Mathf.Abs(water - i.settledAt) > 0.08f)
                    {
                        i.body.isKinematic = false;
                        i.still = 0;
                        i.restPoint = i.t.position;
                        i.state = State.Floating;
                    }
                    break;
            }
        }
    }

    // ---------- Trees ----------
    void StartSwaying(Item i)
    {
        // one simple moving trunk instead of two detailed fixed colliders
        foreach (Collider c in i.colliders) c.enabled = false;
        i.body = i.t.gameObject.AddComponent<Rigidbody>();
        i.body.isKinematic = true;
        CapsuleCollider trunk = i.t.gameObject.AddComponent<CapsuleCollider>();
        trunk.center = new Vector3(0, 2.7f, 0);
        trunk.height = 5.4f;
        trunk.radius = 0.2f;
        i.added.Add(trunk);

        Vector3 middle, along;
        OnCourse(i.position, out middle, out along);
        Vector3 down = (along + Flat(middle - i.position).normalized * 0.8f).normalized;
        i.axis = Vector3.Cross(Vector3.up, down);
        i.state = State.Swaying;
    }

    void Sway(Item i, float level, float strength, float rise)
    {
        float water, ground;
        surface.Sample(i.position, level, out water, out ground);
        float depth = Mathf.Max(0, water - ground);
        if (i.falls && rise >= treeFallsAtRise && depth >= i.limit) { StartFalling(i, level); return; }

        float push = Mathf.Clamp01(depth / 0.8f) * (0.3f + 0.7f * strength), t = Time.time + i.phase;
        float lean = push * (3f + 2.5f * Mathf.Sin(t * 1.9f) + 1.2f * Mathf.Sin(t * 4.7f));
        i.angle = Mathf.MoveTowards(i.angle, lean, 12f * Time.deltaTime);
        i.t.rotation = Quaternion.AngleAxis(i.angle, i.axis) * i.rotation;
    }

    void StartFalling(Item i, float level)
    {
        // it comes to rest on the ground or in the water, whichever is higher there
        Vector3 tip = i.position + Vector3.Cross(i.axis, Vector3.up) * 4.2f;
        float water, ground, rest = i.position.y;
        if (surface.Sample(tip, level, out water, out ground)) rest = Mathf.Max(ground, water - 0.5f);
        i.endAngle = 90f - Mathf.Asin(Mathf.Clamp((rest + 0.6f - i.position.y) / 4.2f, -0.3f, 0.5f)) * Mathf.Rad2Deg;
        i.angularSpeed = 2f;
        i.state = State.Falling;
    }

    void Fall(Item i)
    {
        // slow at first, then faster, like a real tree
        i.angularSpeed += (6f + 70f * Mathf.Sin(Mathf.Max(0, i.angle) * Mathf.Deg2Rad)) * Time.deltaTime;
        i.angularSpeed = Mathf.Min(i.angularSpeed, Mathf.Max(8f, (i.endAngle - i.angle) * 4f));   // the water softens the end
        i.angle = Mathf.MoveTowards(i.angle, i.endAngle, i.angularSpeed * Time.deltaTime);
        i.t.rotation = Quaternion.AngleAxis(i.angle, i.axis) * i.rotation;
        if (i.angle < i.endAngle) return;
        i.state = State.Lying;
        if (!i.counted) { i.counted = true; TreesFallen++; }
    }

    // ---------- Floating ----------
    void StartFloating(Item i)
    {
        if (!i.body) i.body = i.t.gameObject.AddComponent<Rigidbody>();
        if (i.tree)
        {
            SphereCollider crown = i.t.gameObject.AddComponent<SphereCollider>();
            crown.center = new Vector3(0, 4.2f, 0);
            crown.radius = 0.8f;
            i.added.Add(crown);
            Free(i, 3f);                            // of the rocks it stood between
        }
        else
        {
            // small things are pulled under the bridge
            foreach (Collider c in i.colliders)
                if (c && c.enabled) foreach (Collider o in bridgeColliders) if (o) Physics.IgnoreCollision(c, o);
        }
        i.body.mass = i.tree ? 150 : 20;
        i.body.drag = 0.1f;
        i.body.angularDrag = i.tree ? 1.5f : 1f;
        i.body.maxDepenetrationVelocity = 1f;       // is never shot out of a rock
        i.body.interpolation = RigidbodyInterpolation.Interpolate;
        i.body.isKinematic = false;
        i.restPoint = i.t.position;
        i.still = 0;
        i.state = State.Floating;
    }

    // The current washes it past the rocks and trunks right beside it. Never through houses,
    // the bridge or the ground.
    void Free(Item i, float reach)
    {
        Vector3 a = i.t.position, b = i.tree ? i.t.TransformPoint(0, 5f, 0) : a;
        int n = Physics.OverlapCapsuleNonAlloc(a, b, reach, near, ~0, QueryTriggerInteraction.Ignore);
        for (int k = 0; k < n; k++)
        {
            Collider o = near[k];
            if (o is TerrainCollider || o.transform == i.t || o.bounds.size.y > 7f) continue;
            if (!o.transform.parent || !(o.name.StartsWith("rock") || o.name.StartsWith("Rock") || o.name.StartsWith("Stone") || o.name.StartsWith("tree_01"))) continue;
            foreach (Collider c in i.tree ? i.added.ToArray() : i.colliders) if (c && c.enabled) Physics.IgnoreCollision(c, o);
        }
    }

    void FixedUpdate()
    {
        if (!ready) return;
        float level = Level, strength = Strength, dt = Time.fixedDeltaTime;
        foreach (Item i in items)
        {
            if (i.state != State.Floating || !i.t) continue;
            Vector3 centre = i.body.worldCenterOfMass, middle, along;
            float s = OnCourse(centre, out middle, out along);
            if (s > distance[distance.Length - 1] - 8f) { Leave(i); continue; }

            Vector3 off = Flat(middle - centre);
            Vector3 flow = along * Mathf.Lerp(weakCurrent, strongCurrent, strength)
                         + off.normalized * Mathf.Clamp01((off.magnitude - 4f) / 6f) * 1.1f;
            float dive = i.tree ? 0 : 1.1f * Mathf.SmoothStep(0, 1, (15f - Mathf.Abs(s - bridgeAt)) / 6f);
            if (i.tree)
            {
                Push(i, i.t.TransformPoint(0, 0.8f, 0), level, flow, dive, 0.5f);
                Push(i, i.t.TransformPoint(0, 4.4f, 0), level, flow, dive, 0.5f);
            }
            else
            {
                Push(i, centre, level, flow, dive, 1f);
                float t = Time.time + i.phase;
                i.body.AddTorque(new Vector3(Mathf.Sin(t * 1.3f), 0.5f * Mathf.Sin(t * 0.7f), Mathf.Cos(t * 1.7f)) * 1.2f, ForceMode.Acceleration);
            }
            Vector3 v = Vector3.ClampMagnitude(i.body.velocity, 4f);
            v.y = Mathf.Clamp(v.y, -3f, 1f);        // lifted gently, never thrown up
            i.body.velocity = v;

            if (!i.tree && !i.counted && Flat(i.t.position - i.position).sqrMagnitude > 9f)
            {
                i.counted = true;
                ObjectsWashedAway++;
            }

            // caught somewhere: no more physics until the water changes
            i.still += dt;
            if (Flat(i.t.position - i.restPoint).sqrMagnitude > 0.09f) { i.restPoint = i.t.position; i.still = 0; }
            if (i.still > 1.5f && i.freed < 6) { i.freed++; i.still = 0; Free(i, i.tree ? 3f : 1.5f); }
            if (i.still > 4f && i.body.velocity.sqrMagnitude < 0.1f)
            {
                float water, ground;
                surface.Sample(i.t.position, level, out water, out ground);
                i.settledAt = water;
                i.body.isKinematic = true;
                i.state = State.Settled;
            }
        }
    }

    // How fast the water moves where it is this deep: slower in shallow water
    public float SpeedAt(float depth)
    {
        return depth <= 0 ? 0 : Mathf.Lerp(weakCurrent, strongCurrent, Strength) * Mathf.Clamp01(0.3f + 0.9f * depth);
    }

    // The same water for pieces of broken houses. lift under 1 sinks. False: at the far end of the river.
    public bool Carry(Rigidbody body, float radius, float lift, float pull)
    {
        if (!ready) return true;
        Vector3 centre = body.worldCenterOfMass, middle, along;
        float water, ground;
        if (!surface.Sample(centre, Level, out water, out ground)) return true;
        float s = OnCourse(centre, out middle, out along);
        if (s > distance[distance.Length - 1] - 8f) return false;
        float dive = lift > 1 ? 1.1f * Mathf.SmoothStep(0, 1, (15f - Mathf.Abs(s - bridgeAt)) / 6f) : 0;
        float under = Mathf.Clamp01((water - dive - (centre.y - radius)) / (2f * radius));
        if (under <= 0) return true;
        Vector3 off = Flat(middle - centre), v = body.velocity;
        Vector3 flow = along * Mathf.Lerp(weakCurrent, strongCurrent, Strength)
                     + off.normalized * Mathf.Clamp01((off.magnitude - 4f) / 6f) * 1.1f;
        Vector3 a = Vector3.up * (-Physics.gravity.y * lift - v.y * 2.5f) * under;
        a += (flow * Mathf.Clamp01((water - ground) / 0.5f) - Flat(v)) * 1.2f * under * pull;
        body.AddForce(a, ForceMode.Acceleration);
        body.AddTorque(-body.angularVelocity * under, ForceMode.Acceleration);
        return true;
    }

    // Floating things are pulled under the bridge instead of piling up on it
    public void PassBridge(Collider c)
    {
        if (c) foreach (Collider o in bridgeColliders) if (o) Physics.IgnoreCollision(c, o);
    }

    // Lift and current at one point of a floating thing
    void Push(Item i, Vector3 at, float level, Vector3 flow, float dive, float share)
    {
        float water, ground;
        if (!surface.Sample(at, level, out water, out ground)) return;
        float under = Mathf.Clamp01((water - dive - (at.y - i.radius)) / (2f * i.radius));
        if (under <= 0) return;
        Vector3 v = i.body.GetPointVelocity(at);
        Vector3 a = Vector3.up * (-Physics.gravity.y * 1.8f - v.y * 2.5f) * under;
        a += (flow * Mathf.Clamp01((water - ground) / 0.5f) - Flat(v)) * 1.2f * under;
        i.body.AddForceAtPosition(a * i.body.mass * share, at);
    }

    // At the far end of the river
    void Leave(Item i)
    {
        i.body.isKinematic = true;
        i.state = State.Gone;
        i.t.gameObject.SetActive(false);
    }

    // How far along the river a point is, the middle of the river there, and its direction
    public float OnCourse(Vector3 p, out Vector3 middle, out Vector3 along)
    {
        float best = float.MaxValue, at = 0;
        middle = p;
        along = Vector3.forward;
        for (int k = 0; k < course.Length - 1; k++)
        {
            Vector3 a = course[k], d = Flat(course[k + 1] - a);
            float t = Mathf.Clamp01(Vector3.Dot(Flat(p - a), d) / Mathf.Max(0.01f, d.sqrMagnitude));
            Vector3 q = a + d * t;
            float gap = Flat(q - p).sqrMagnitude;
            if (gap >= best) continue;
            best = gap;
            middle = q;
            along = d.normalized;
            if (distance != null) at = distance[k] + d.magnitude * t;
        }
        return at;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0; return v; }
}

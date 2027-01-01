using UnityEngine;

// A house that floodwater can damage. The broken pieces are made beforehand by
// Tools > Rebuild Breakable Houses and wait switched off; when the water is deep enough at
// the wall, parts of the house are exchanged for their pieces and fall.
// The menu switches this script on in Flood mode only.
public class BreakableHouse : MonoBehaviour
{
    [System.Serializable]
    public class Chunk
    {
        public Rigidbody body;
        public int level = 3;           // damage level at which it breaks off, 9 = stays
        public float delay;             // seconds after the level is reached
        public bool floats;
        public bool hollow;             // beams and stairs: other pieces fall through them
        [System.NonSerialized] public Vector3 position, rest;
        [System.NonSerialized] public Quaternion rotation;
        [System.NonSerialized] public float still, water;
        [System.NonSerialized] public bool loose, settled, gone;
        [System.NonSerialized] public int pushes;
    }

    [System.Serializable]
    public class Piece
    {
        public Renderer[] renderers = new Renderer[0];     // the undamaged part
        public Collider[] colliders = new Collider[0];
        public Chunk[] chunks = new Chunk[0];              // what it breaks into
        [System.NonSerialized] public bool broken;
        [System.NonSerialized] public bool[] rendererOn, colliderOn;
    }

    public FloodController flood;
    public FloodSurface surface;
    public FloodDebris debris;
    [Tooltip("Places at the walls that the flood reaches.")]
    public Vector3[] probes = new Vector3[0];
    public Piece[] pieces = new Piece[0];

    [Header("Damage")]
    public bool canCollapse;
    public bool counts = true;                  // false: only a garden fence, not the house
    [Tooltip("Water at the wall: depth in metres and speed in metres per second, held for this many seconds.")]
    public float lightDepth = 0.3f;
    public float lightSpeed = 1.2f, lightSeconds = 5f;
    public float heavyDepth = 0.55f, heavySpeed = 1.8f, heavySeconds = 6f;
    public float collapseDepth = 0.8f, collapseSpeed = 2.2f, collapseSeconds = 8f;
    public static int mostMoving = 60;          // pieces of all houses together

    // For the damage report. A destroyed house no longer counts as damaged.
    public static int HousesDamaged { get; private set; }
    public static int HousesDestroyed { get; private set; }
    static float nextCollapse;                  // two houses never fall in the same moment

    public int Level { get; private set; }
    readonly float[] reachedAt = new float[4];
    float hit, nextLook;                        // seconds of strong water towards the next level
    bool ready, anyLoose;
    Vector3 middle;
    float floor = float.MaxValue;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ClearCounters() { HousesDamaged = HousesDestroyed = 0; nextCollapse = 0; }

    static readonly System.Collections.Generic.List<BreakableHouse> all = new System.Collections.Generic.List<BreakableHouse>();
    void OnEnable() { all.Add(this); }
    void OnDisable() { all.Remove(this); }

    // ---------- For the tour of the damage report ----------
    public static System.Collections.Generic.IEnumerable<BreakableHouse> All { get { return all; } }
    public bool IsDamaged { get { return counts && (Level == 1 || Level == 2); } }
    public bool IsDestroyed { get { return counts && Level == 3; } }
    public Bounds Area { get { return area; } }
    Bounds area;                                // of the undamaged house

    // From the middle of the house to where it is broken; zero if it is broken all round
    public Vector3 BrokenSide()
    {
        Vector3 sum = Vector3.zero;
        int n = 0;
        foreach (Piece p in pieces)
            foreach (Chunk c in p.chunks)
                if (c.loose) { sum += c.position - middle; n++; }
        sum.y = 0;
        return n > 0 && sum.magnitude / n > 0.8f ? sum / n : Vector3.zero;
    }

    // Everything of the house that can be seen now, with the broken parts that still lie near it
    public void Visible(System.Collections.Generic.List<Renderer> list)
    {
        foreach (Renderer r in GetComponentsInChildren<Renderer>()) if (r.enabled) list.Add(r);
        Bounds near = area;
        near.Expand(6f);
        foreach (Piece p in pieces)
            foreach (Chunk c in p.chunks)
                if (c.body && c.body.gameObject.activeInHierarchy)
                    foreach (Renderer r in c.body.GetComponentsInChildren<Renderer>())
                        if (r.enabled && near.Intersects(r.bounds) && !list.Contains(r)) list.Add(r);
    }

    void SetUp()
    {
        ready = true;
        foreach (Piece p in pieces)
        {
            p.rendererOn = System.Array.ConvertAll(p.renderers, r => r && r.enabled);
            p.colliderOn = System.Array.ConvertAll(p.colliders, c => c && c.enabled);
            foreach (Chunk c in p.chunks)
            {
                c.position = c.body.transform.position;
                c.rotation = c.body.transform.rotation;
                floor = Mathf.Min(floor, c.position.y);
            }
        }
        area = new Bounds();
        foreach (Renderer r in GetComponentsInChildren<Renderer>())
            if (area.size == Vector3.zero) area = r.bounds; else area.Encapsulate(r.bounds);
        middle = area.center;
    }

    // The house stands again as before
    public void ResetToStart()
    {
        HousesDamaged = HousesDestroyed = 0;
        nextCollapse = 0;
        Level = 0;
        hit = 0;
        anyLoose = false;
        if (!ready) return;
        foreach (Piece p in pieces)
        {
            foreach (Chunk c in p.chunks)
            {
                c.body.isKinematic = true;
                c.body.transform.SetPositionAndRotation(c.position, c.rotation);
                c.body.gameObject.SetActive(false);
                c.loose = c.settled = c.gone = false;
                c.still = 0;
                c.pushes = 0;
            }
            if (!p.broken) continue;
            p.broken = false;
            for (int i = 0; i < p.renderers.Length; i++) if (p.renderers[i]) p.renderers[i].enabled = p.rendererOn[i];
            for (int i = 0; i < p.colliders.Length; i++) if (p.colliders[i]) p.colliders[i].enabled = p.colliderOn[i];
        }
    }

    // Deepest water at the walls
    public float Depth()
    {
        float deepest = 0, level = surface.normalLevel + flood.CurrentRise, water, ground;
        if (flood.CurrentRise < 0.05f) return 0;
        foreach (Vector3 p in probes)
            if (surface.Sample(p, level, out water, out ground)) deepest = Mathf.Max(deepest, water - ground);
        return deepest;
    }

    void Update()
    {
        if (!flood || !surface || !surface.Ready) return;
        if (!ready) SetUp();
        float now = Time.time;
        if (now >= nextLook)
        {
            nextLook = now + 0.25f;
            Look(now);
        }
        if (Level == 0) return;
        int room = mostMoving;
        foreach (BreakableHouse h in all) room -= h.Moving;

        foreach (Piece p in pieces)
            foreach (Chunk c in p.chunks)
                if (room > 0 && !c.loose && c.level <= Level && now >= reachedAt[c.level] + c.delay)
                {
                    if (!p.broken) Break(p);
                    Release(c);
                    room--;
                }
    }

    void Look(float now)
    {
        if (Level == 3 || (Level == 2 && !canCollapse)) return;
        float depth = Depth(), speed = debris.SpeedAt(depth);
        bool strong = Level == 0 ? depth >= lightDepth && speed >= lightSpeed
                    : Level == 1 ? depth >= heavyDepth && speed >= heavySpeed
                    : depth >= collapseDepth && speed >= collapseSpeed;
        hit = Mathf.Max(0, hit + (strong ? 0.25f : -0.25f));
        if (hit < (Level == 0 ? lightSeconds : Level == 1 ? heavySeconds : collapseSeconds)) return;
        if (Level == 0)
        {
            Reach(1, now);
            if (counts) HousesDamaged++;
        }
        else if (Level == 1) Reach(2, now);
        else if (now >= nextCollapse)
        {
            nextCollapse = now + 8f;
            Reach(3, now);
            HousesDamaged--;
            HousesDestroyed++;
            // what came to rest on the house falls with it
            foreach (Piece p in pieces)
                foreach (Chunk c in p.chunks)
                    if (c.settled && !c.gone)
                    {
                        c.settled = false;
                        c.still = 0;
                        c.body.isKinematic = false;
                    }
        }
    }

    void Reach(int level, float now)
    {
        Level = level;
        hit = 0;
        reachedAt[level] = now;
    }

    // The undamaged part gives way to its pieces, still in their places
    void Break(Piece p)
    {
        p.broken = true;
        foreach (Renderer r in p.renderers) if (r) r.enabled = false;
        foreach (Collider c in p.colliders) if (c) c.enabled = false;
        foreach (Chunk c in p.chunks)
        {
            c.body.isKinematic = true;
            c.body.gameObject.SetActive(true);
        }
        // pieces that already overlap in the standing house must not throw each other into the air
        Physics.SyncTransforms();
        foreach (Chunk c in p.chunks)
        {
            Collider a = c.body.GetComponent<Collider>();
            Bounds box = a.bounds;
            box.Expand(0.15f);
            foreach (Piece o in pieces)
                if (o.broken)
                    foreach (Chunk e in o.chunks)
                    {
                        Collider b = e.body.GetComponent<Collider>();
                        if (b != a && (c.hollow || e.hollow || box.Intersects(b.bounds))) Physics.IgnoreCollision(a, b);
                    }
        }
    }

    void Release(Chunk c)
    {
        c.loose = anyLoose = true;
        c.rest = c.position;
        c.still = 0;
        c.body.maxDepenetrationVelocity = 1f;
        c.body.isKinematic = false;
        c.body.WakeUp();
        c.body.AddTorque(Random.insideUnitSphere * 0.6f, ForceMode.VelocityChange);
        Topple(c);
        if (c.floats && debris) debris.PassBridge(c.body.GetComponent<Collider>());
    }

    // Tips a standing piece over, away from the middle of the house
    void Topple(Chunk c)
    {
        c.pushes++;
        Bounds b = c.body.GetComponent<Collider>().bounds;
        Vector3 away = c.body.worldCenterOfMass - middle;
        away.y = 0;
        away = Quaternion.Euler(0, Random.Range(-40f, 40f) + (c.pushes > 2 ? 90 * c.pushes : 0), 0) * (away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward);
        c.body.AddForceAtPosition(away * (0.7f + 0.5f * c.pushes), b.center + Vector3.up * b.extents.y, ForceMode.VelocityChange);
    }

    // A piece that hangs on a tree or a wall slips past it
    void LetGo(Chunk c, Bounds b)
    {
        foreach (Collider o in Physics.OverlapBox(b.center, b.extents + Vector3.one * 0.1f, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
            if (o.attachedRigidbody != c.body && !(o is TerrainCollider)) Physics.IgnoreCollision(c.body.GetComponent<Collider>(), o);
    }

    void FixedUpdate()
    {
        if (!anyLoose) return;
        float level = surface.normalLevel + flood.CurrentRise, dt = Time.fixedDeltaTime, water, ground;
        foreach (Piece p in pieces)
            foreach (Chunk c in p.chunks)
            {
                if (!c.loose || c.gone) continue;
                Vector3 at = c.body.position;
                Vector3 speed = c.body.velocity;
                if (!c.body.isKinematic && speed.y > 0.6f) { speed.y = 0.6f; c.body.velocity = speed; }     // nothing flies up
                if (c.settled)
                {
                    // only floating things move again when the water changes
                    if (!c.floats || !surface.Sample(at, level, out water, out ground) || Mathf.Abs(water - c.water) < 0.08f) continue;
                    c.settled = false;
                    c.still = 0;
                    c.rest = at;
                    c.body.isKinematic = false;
                }
                if (debris && !debris.Carry(c.body, 0.3f, c.floats ? 1.6f : 0.35f, c.floats ? 1f : 0.15f))
                {
                    c.gone = true;                      // at the far end of the river
                    c.body.isKinematic = true;
                    c.body.gameObject.SetActive(false);
                    continue;
                }
                c.still += dt;
                if ((at - c.rest).sqrMagnitude > 0.02f) { c.rest = at; c.still = 0; }
                if (c.still < 2f) continue;
                Bounds b = c.body.GetComponent<Collider>().bounds;
                bool high = Level == 3 && b.min.y > floor + 1.5f;
                if (c.pushes < 7 && (high || c.pushes < 5 && b.size.y > (Level == 3 ? 1.3f : 0.9f)))
                {
                    if (high && c.pushes > 1) LetGo(c, b);
                    Topple(c);                          // still standing: the water pushes again
                    c.still = 0.5f;
                    continue;
                }
                c.water = surface.Sample(at, level, out water, out ground) ? water : -100;
                c.settled = true;
                c.body.isKinematic = true;              // rubble costs no more physics
            }
    }

    // Pieces that are moving now
    public int Moving
    {
        get
        {
            int n = 0;
            foreach (Piece p in pieces) foreach (Chunk c in p.chunks) if (c.loose && !c.settled && !c.gone) n++;
            return n;
        }
    }
}

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// Villagers in the flood: they run from rising water, wade slowly, and those caught by deep,
// fast water lose their balance and are carried downstream.
// The menu switches this script on in Flood mode only.
[DefaultExecutionOrder(200)]                    // after SmartNPC, which sets the walking speed
public class FloodPeople : MonoBehaviour
{
    public FloodController flood;
    public FloodSurface surface;
    public FloodDebris debris;                  // knows the course of the river

    [Header("Escape")]
    public float alarmRise = 0.15f;             // metres above the normal level
    public float alarmDistance = 8f;            // from the water; grows with the flood
    public float spreadDistance = 10f;          // others see them run
    public float newsRise = 0.3f;               // from here on the news goes round, and everybody who can walk leaves
    [Tooltip("At most this many people do not notice the flood on their way to a low place, and freeze with fear when the water reaches their feet. The siren makes them run at once.")]
    public int mostFrozen = 3;
    public float frozenSeconds = 20f;
    public float waitAfter = 50f;               // seconds in the safe places after the water has stopped rising

    [Tooltip("These go back to their house by the river and are cut off there, with or without the siren. FloodRescue knows the houses.")]
    public int mostTrapped = 3;
    public FloodRescue rescue;

    [Header("Caught by the water")]
    public float force = 0.9f;                  // depth x current that knocks somebody over
    public int mostActive = 5;                  // ragdolls that move at the same time
    [Tooltip("After so many seconds in the current they drift to the edge of the water and hold on there, until the player throws the rope.")]
    public float driftSeconds = 6f;
    public float towardsBank = 1.3f;            // metres per second

    // For the damage report. Everybody counts once.
    public static int PeopleSweptAway { get; private set; }

    class Person
    {
        public SmartNPC npc;
        public NavMeshAgent agent;
        public Animator anim;
        public CapsuleCollider capsule;
        public Renderer[] renderers;
        public float alarmAt = -1, distance, strength, nextLook, news;
        public bool late, swept, settled, counted, trapped, back;
        public BreakableHouse house;            // they live there
        public Transform place;                 // where a late one stays
        public float visitAt, backAt;
        public Transform[] bones;               // their pose when the water took them
        public Vector3[] positions;
        public Quaternion[] rotations;
        public readonly List<Rigidbody> bodies = new List<Rigidbody>();
        public readonly List<float> lifts = new List<float>();
        public Vector3 from, rest;
        public float still, water, sweptAt;
        public int freed;                       // times the current washed them past a rock
        public bool caught, pulled, ashore;     // has a place to hold on; on the rope; on dry ground
        public Vector3 hold, bank, pullTo;
        public float nextCatch, pullAt;
    }

    readonly List<Person> people = new List<Person>();
    float length;                               // of the river
    bool ready, chosen, warnedDrivers;
    float highest, highestAt, sirenAt;          // when the water rose for the last time

    static FloodPeople current;
    void OnEnable() { current = this; }

    // The water has stopped rising for a while
    public bool Over { get { return highest > 0.3f && Time.time > highestAt + 10f; } }

    // Their house is destroyed
    public bool LostHouse(SmartNPC n)
    {
        foreach (Person p in people) if (p.npc == n) return Homeless(p);
        return false;
    }

    // FloodWarning calls this just before everybody starts to run
    public static void SirenSounded()
    {
        FloodPeople f = current;
        if (!f || !f.isActiveAndEnabled || !f.surface || !f.surface.Ready || SmartNPC.All.Count == 0) return;
        if (!f.ready) f.SetUp();
        f.sirenAt = Time.time;
        if (!f.chosen) f.Choose();
    }

    float Level { get { return surface.normalLevel + flood.CurrentRise; } }
    float Current { get { return Mathf.Lerp(debris.weakCurrent, debris.strongCurrent, Mathf.InverseLerp(0.25f, 1f, flood.CurrentRise)); } }

    // Ragdolls that are moving now
    public int Active { get { int n = 0; foreach (Person p in people) if (p.swept && !p.settled) n++; return n; } }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ClearCounter() { PeopleSweptAway = 0; }

    void SetUp()
    {
        ready = true;
        chosen = warnedDrivers = false;
        highest = highestAt = 0;
        sirenAt = -100;
        people.Clear();
        length = 0;
        for (int i = 1; i < debris.course.Length; i++) length += Flat(debris.course[i] - debris.course[i - 1]).magnitude;
        foreach (SmartNPC n in SmartNPC.All)
        {
            Person p = new Person { npc = n, agent = n.GetComponent<NavMeshAgent>(), anim = n.GetComponentInChildren<Animator>(), capsule = n.GetComponent<CapsuleCollider>() };
            if (!p.anim || !p.anim.isHuman) continue;
            p.renderers = p.anim.GetComponentsInChildren<Renderer>();
            n.PreferDryGround(true);
            n.isWet = Wet;
            p.distance = alarmDistance * Random.Range(0.6f, 1.4f);
            p.strength = Random.Range(0.85f, 1.15f);
            p.nextLook = Time.time + Random.value * 0.4f;
            p.news = newsRise + Random.value * 0.25f;
            people.Add(p);
        }
        // the two nearest villagers live in each house that can break
        foreach (BreakableHouse h in BreakableHouse.All)
        {
            if (!h.counts) continue;
            for (int i = 0; i < 2; i++)
            {
                Person best = null;
                foreach (Person p in people)
                    if (!p.house && Flat(p.npc.Home - h.transform.position).magnitude < 65f &&
                        (best == null || Flat(p.npc.Home - h.transform.position).sqrMagnitude < Flat(best.npc.Home - h.transform.position).sqrMagnitude)) best = p;
                if (best != null) best.house = h;
            }
        }
    }

    static bool Homeless(Person p) { return p.house && p.house.IsDestroyed; }

    // More than wet shoes at this place on the walking map now
    bool Wet(Vector3 at)
    {
        float water, ground;
        return flood.CurrentRise > 0.02f && surface.Sample(at, Level, out water, out ground) && water - Mathf.Max(at.y - 0.1f, ground) > 0.1f;
    }

    // Deep water on several sides of somebody standing there
    public bool CutOff(Vector3 at)
    {
        int n = 0;
        float water, ground;
        for (int i = 0; i < 8; i++)
            if (surface.Sample(at + Quaternion.Euler(0, i * 45, 0) * Vector3.forward * 5f, Level, out water, out ground) && water - ground > 0.25f) n++;
        return n >= 3;
    }

    // Who does not get away: some at their houses, a few others beside the river
    void Choose()
    {
        chosen = true;
        if (rescue)
            foreach (FloodRescue.Place place in rescue.Pick(mostTrapped))
            {
                Person best = null;
                foreach (Person p in people)
                {
                    if (!p.npc || p.npc.state != SmartNPC.State.Normal || p.trapped) continue;
                    if (best == null || Flat(p.npc.transform.position - place.at).sqrMagnitude < Flat(best.npc.transform.position - place.at).sqrMagnitude) best = p;
                }
                if (best == null) break;
                best.trapped = best.npc.staysBehind = true;
                best.npc.Trap(place.at);
                rescue.Add(best.npc, place);
            }
        ChooseFrozen();
    }

    // Everybody is whole again and stands at home. SmartNPC.ResetToStart does the rest.
    public void ResetToStart()
    {
        PeopleSweptAway = 0;
        foreach (Person p in people) if (p.swept && p.npc) Restore(p);
        foreach (Person p in people) if (p.npc) p.npc.PreferDryGround(false);
        people.Clear();
        ready = false;
    }

    void Update()
    {
        if (!flood || !surface || !debris || !surface.Ready || SmartNPC.All.Count == 0) return;
        if (!ready) SetUp();
        float level = Level, rise = flood.CurrentRise;
        if (rise < 0.05f) return;
        if (rise > highest + 0.02f) { highest = rise; highestAt = Time.time; }
        if (!chosen && rise >= alarmRise) Choose();
        if (!warnedDrivers && rise >= 0.25f) { warnedDrivers = true; BusController.EvacuateAll(2f); }   // before the low road by the bridge is under water
        foreach (Person p in people)
        {
            if (!p.npc || p.swept) continue;
            float depth = Depth(p, level);
            if (depth > 0.15f && p.npc.state != SmartNPC.State.Safe)
            {
                float speed = p.npc.state == SmartNPC.State.Normal ? p.npc.walkSpeed : p.npc.runSpeed;
                p.agent.speed = Mathf.Min(p.agent.speed, speed * Mathf.Lerp(1f, 0.25f, depth / 1.1f));
            }
            if (p.late && p.alarmAt > 0 && p.npc.state == SmartNPC.State.Normal) p.agent.speed = 0.01f;      // frozen
            if (Time.time < p.nextLook) continue;
            p.nextLook = Time.time + 0.4f;
            if (p.npc.state == SmartNPC.State.Trapped) continue;     // FloodRescue looks after them
            if (Over) BackToWork(p);
            if (p.late && p.alarmAt < 0 && p.place && Time.time > p.visitAt)
            {
                p.visitAt = Time.time + 20f;
                if (Flat(p.npc.transform.position - p.place.position).magnitude > 4f) p.npc.Visit(p.place);
            }

            if (rise > 0.3f && depth > 0.3f && (depth * Current > force * p.strength || depth > 1.3f))
            {
                if (Active < mostActive) { Sweep(p); continue; }
            }
            if (p.npc.state != SmartNPC.State.Normal) continue;
            if (p.alarmAt < 0 && Notices(p, depth, level, rise)) p.alarmAt = Time.time + (p.late ? frozenSeconds * Random.Range(0.7f, 1.3f) : Random.Range(0.3f, 1.8f));
            if (p.late && p.alarmAt > 0) p.agent.velocity = Vector3.zero;
            if (p.alarmAt > 0 && Time.time > p.alarmAt) { p.npc.staysBehind = false; p.npc.StartEmergency(); }
        }
    }

    // The water has stopped rising. Who still has a house and dry work goes back to it;
    // who lost the house, or had to be rescued, stays in the safe place.
    void BackToWork(Person p)
    {
        if (p.npc.state == SmartNPC.State.Normal)
        {
            if (Homeless(p)) { p.npc.staysBehind = false; p.npc.StartEmergency(); }
            return;
        }
        if (p.npc.state != SmartNPC.State.Safe || p.trapped || Homeless(p) || Time.time < Mathf.Max(sirenAt + 30f, highestAt + waitAfter) || (rescue && rescue.Keeps(p.npc))) { p.backAt = 0; return; }
        if (p.backAt == 0) { p.backAt = Time.time + Random.Range(2f, 20f); return; }        // not all at the same moment
        if (Time.time < p.backAt) return;
        p.backAt = Time.time + 20f;
        if (!p.npc.HasDryWork()) return;
        p.back = true;
        p.backAt = 0;
        p.alarmAt = -1;
        p.late = p.npc.staysBehind = false;
        p.npc.Resume();
    }

    // A few people whose daily place is low, still dry now but deep later
    void ChooseFrozen()
    {
        List<Person> order = new List<Person>(people);
        int count = 0;
        while (order.Count > 0 && count < mostFrozen)
        {
            Person p = order[Random.Range(0, order.Count)];
            order.Remove(p);
            if (!p.npc || p.npc.state != SmartNPC.State.Normal) continue;
            Transform place = p.npc.DailyPlace(LowButDry, 90f);
            if (!place) continue;
            p.late = p.npc.staysBehind = true;
            p.place = place;
            p.visitAt = Time.time + 20f;
            p.npc.Visit(place);
            count++;
        }
    }

    bool LowButDry(Vector3 at)
    {
        float now, later, ground;
        return surface.Sample(at, Level, out now, out ground) && surface.Sample(at, surface.normalLevel + flood.maxRise, out later, out ground)
            && now < ground && later > ground + 0.45f;
    }

    // Water above the feet; people on the bridge stay dry
    float Depth(Person p, float level)
    {
        Vector3 at = p.npc.transform.position;
        float water, ground;
        if (!surface.Sample(at, level, out water, out ground)) return 0;
        float feet = at.y - p.agent.baseOffset * p.npc.transform.lossyScale.y;
        return Mathf.Max(0, water - Mathf.Max(feet, ground));
    }

    bool Notices(Person p, float depth, float level, float rise)
    {
        if (rise < alarmRise) return false;
        if (p.late) return depth > 0.05f;
        if (p.back) return depth > 0.15f;           // knows the water, and keeps to dry ground
        if (depth > 0.1f || rise > p.news) return true;
        Vector3 at = p.npc.transform.position;
        foreach (Person o in people)
            if (o != p && o.npc && (o.swept || o.npc.state == SmartNPC.State.Emergency)
                && (o.npc.transform.position - at).sqrMagnitude < spreadDistance * spreadDistance) return true;
        float reach = p.distance * (0.5f + 2f * rise), water, ground;
        for (int ring = 1; ring <= 3; ring++)
            for (int i = 0; i < 8; i++)
                if (surface.Sample(at + Quaternion.Euler(0, i * 45 + ring * 15, 0) * Vector3.forward * (reach * ring / 3f), level, out water, out ground)
                    && water > ground + 0.05f) return true;
        return false;
    }

    // ---------- Falling and floating ----------
    void Sweep(Person p)
    {
        Vector3 speed = p.agent.velocity, middle, along;
        debris.OnCourse(p.npc.transform.position, out middle, out along);
        p.swept = true;
        p.settled = false;
        p.sweptAt = Time.time;
        p.npc.Swept();
        p.npc.enabled = false;
        p.agent.enabled = false;
        if (p.capsule) p.capsule.enabled = false;
        p.anim.enabled = false;

        p.bones = p.anim.GetComponentsInChildren<Transform>();
        p.positions = System.Array.ConvertAll(p.bones, b => b.localPosition);
        p.rotations = System.Array.ConvertAll(p.bones, b => b.localRotation);
        foreach (Renderer r in p.renderers)
        {
            r.forceRenderingOff = false;            // never vanishes on the way
            SkinnedMeshRenderer s = r as SkinnedMeshRenderer;
            if (s) s.updateWhenOffscreen = true;
        }
        Build(p);
        Vector3 fall = speed * 0.7f + along * Current * 0.5f;
        foreach (Rigidbody b in p.bodies) b.velocity = fall;
        p.bodies[1].AddForce((along + Random.insideUnitSphere * 0.3f) * 0.8f, ForceMode.VelocityChange);   // the chest goes first
        p.from = p.rest = p.bodies[0].position;
        p.freed = 0;
        p.caught = p.pulled = p.ashore = false;
        p.nextCatch = 0;
        p.still = 0;
    }

    void Build(Person p)
    {
        p.bodies.Clear();
        p.lifts.Clear();
        Vector3 right = p.npc.transform.right;
        Transform hips = Bone(p, HumanBodyBones.Hips), chest = Bone(p, HumanBodyBones.Chest) ?? Bone(p, HumanBodyBones.Spine), head = Bone(p, HumanBodyBones.Head);
        Rigidbody low = Limb(p, hips, chest, 0.13f, 15, 1.8f, null, right, 0, 0, 0);
        Rigidbody up = Limb(p, chest, head, 0.14f, 20, 2.1f, low, right, -20, 25, 15);
        Limb(p, head, null, 0.1f, 5, 2.1f, up, right, -30, 30, 25);
        for (int side = 0; side < 2; side++)
        {
            bool l = side == 0;
            Transform arm = Bone(p, l ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm), fore = Bone(p, l ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm),
                hand = Bone(p, l ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand), leg = Bone(p, l ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg),
                shin = Bone(p, l ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg), foot = Bone(p, l ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
            Rigidbody a = Limb(p, arm, fore, 0.05f, 2.5f, 1.4f, up, right, -60, 60, 60);
            Limb(p, fore, hand, 0.045f, 2f, 1.4f, a, right, -40, 40, 25);
            Rigidbody b = Limb(p, leg, shin, 0.075f, 8, 1.4f, low, right, -40, 40, 25);
            Limb(p, shin, foot, 0.06f, 5, 1.2f, b, right, -60, 10, 8);
        }
        // the parts of one body do not push each other
        List<Collider> own = p.bodies.ConvertAll(b => b.GetComponent<Collider>());
        for (int i = 0; i < own.Count; i++)
        {
            debris.PassBridge(own[i]);
            for (int k = 0; k < i; k++) Physics.IgnoreCollision(own[i], own[k]);
        }
    }

    static Transform Bone(Person p, HumanBodyBones b) { return p.anim.GetBoneTransform(b); }

    // One part of the body, from its joint to the next one
    Rigidbody Limb(Person p, Transform bone, Transform next, float radius, float mass, float lift, Rigidbody parent, Vector3 right, float back, float front, float swing)
    {
        float size = 1f / bone.lossyScale.x;
        if (!next)
        {
            SphereCollider ball = bone.gameObject.AddComponent<SphereCollider>();
            ball.radius = radius * size;
            ball.center = bone.InverseTransformPoint(bone.position + (parent ? (bone.position - parent.position).normalized : Vector3.up) * radius * 0.8f);
        }
        else
        {
            Vector3 way = bone.InverseTransformPoint(next.position);
            CapsuleCollider c = bone.gameObject.AddComponent<CapsuleCollider>();
            Vector3 w = new Vector3(Mathf.Abs(way.x), Mathf.Abs(way.y), Mathf.Abs(way.z));
            c.direction = w.x > w.y && w.x > w.z ? 0 : w.y > w.z ? 1 : 2;
            c.center = way / 2;
            c.radius = radius * size;
            c.height = way.magnitude + radius * size;
        }
        Rigidbody body = bone.gameObject.AddComponent<Rigidbody>();
        body.mass = mass;
        body.drag = 0.1f;
        body.angularDrag = 1f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.maxDepenetrationVelocity = 1f;
        body.maxAngularVelocity = 5f;
        if (parent)
        {
            CharacterJoint j = bone.gameObject.AddComponent<CharacterJoint>();
            j.connectedBody = parent;
            j.axis = bone.InverseTransformDirection(right);
            Vector3 along = next ? bone.InverseTransformPoint(next.position).normalized : Vector3.up;
            j.swingAxis = Vector3.Cross(j.axis, along);
            j.lowTwistLimit = new SoftJointLimit { limit = back };
            j.highTwistLimit = new SoftJointLimit { limit = front };
            j.swing1Limit = new SoftJointLimit { limit = swing };
            j.swing2Limit = new SoftJointLimit { limit = swing };
            j.enableProjection = true;
            j.enablePreprocessing = false;
        }
        p.bodies.Add(body);
        p.lifts.Add(lift);
        return body;
    }

    void FixedUpdate()
    {
        if (!ready || !surface.Ready) return;
        float level = Level, current = Current;
        foreach (Person p in people)
        {
            if (!p.swept || !p.npc) continue;
            if (p.bodies[0].position.y < level - 12f)
            {
                // fell past the edge of the land: back to the water
                Vector3 back = (p.caught ? p.hold : p.from) - p.bodies[0].position;
                back.y = level - p.bodies[0].position.y;
                foreach (Rigidbody b in p.bodies) { b.position += back; b.velocity = Vector3.zero; }
                continue;
            }
            if (p.pulled) { Pull(p, level); continue; }
            Vector3 hips = p.bodies[0].position;
            float water, ground;
            bool wet = surface.Sample(hips, level, out water, out ground);
            if (p.settled)
            {
                // the water carries it further, or lets it down as it falls
                if (!wet || Mathf.Abs(water - p.water) < 0.08f || (water < p.water && hips.y - ground < 0.35f) || Active >= mostActive) continue;
                p.settled = false;
                p.still = 0;
                p.rest = hips;
                foreach (Rigidbody b in p.bodies) b.isKinematic = false;
            }
            Vector3 middle, along;
            float s = debris.OnCourse(hips, out middle, out along);
            Vector3 off = Flat(middle - hips);
            // the stream gets weak where the river ends, so nobody leaves the village
            Vector3 flow = (along * current + off.normalized * Mathf.Clamp01((off.magnitude - 4f) / 6f)) * Mathf.InverseLerp(length - 12f, length - 40f, s);
            bool holding = false;
            if (Time.time > p.sweptAt + driftSeconds)
            {
                if (Time.time > p.nextCatch) { p.nextCatch = Time.time + 1.5f; FindHold(p, hips, level); }
                if (p.caught)
                {
                    Vector3 way = Flat(p.hold - hips);
                    holding = way.magnitude < 1.5f;
                    flow = way.normalized * Mathf.Min(towardsBank, way.magnitude);
                }
            }
            for (int i = 0; i < p.bodies.Count; i++) Float(p.bodies[i], p.lifts[i], flow, level);
            if (holding && wet && water - ground > 0.3f)
            {
                // head up, and one arm after the other out of the water
                p.bodies[2].AddForce(Vector3.up * 9f, ForceMode.Acceleration);
                p.bodies[1].AddForce(Vector3.up * 3f, ForceMode.Acceleration);
                p.bodies[3].AddForce(Vector3.up * Mathf.Max(0, Mathf.Sin(Time.time * 3f)) * 16f, ForceMode.Acceleration);
                p.bodies[7].AddForce(Vector3.up * Mathf.Max(0, -Mathf.Sin(Time.time * 3f)) * 16f, ForceMode.Acceleration);
                p.still = 0;
            }

            // the first seconds they fight the water with their arms
            float t = Time.time - p.sweptAt;
            if (t < 12f)
                for (int i = 3; i < p.bodies.Count; i += 4)
                    p.bodies[i].AddTorque(p.bodies[0].transform.right * Mathf.Sin(t * 6f + i) * 14f * (1 - t / 12f), ForceMode.Acceleration);

            if (!p.counted && Flat(hips - p.from).sqrMagnitude > 9f) { p.counted = true; PeopleSweptAway++; }

            p.still += Time.fixedDeltaTime;
            if (Flat(hips - p.rest).sqrMagnitude > 0.09f) { p.rest = hips; p.still = 0; }
            if (p.still > 1.5f && p.freed < 12) { p.freed++; p.still = 0; PassRocks(p, hips, p.caught && p.freed > 2); }
            if (p.still < 4f || p.bodies[0].velocity.sqrMagnitude > 0.1f) continue;
            p.water = wet ? water : -100;
            p.settled = true;
            foreach (Rigidbody b in p.bodies) b.isKinematic = true;
        }
    }

    // The current washes them past the rocks and trunks right beside them.
    // Never through houses, the bridge or the ground; "all" is for somebody who hangs on a fence or a wall near the bank.
    void PassRocks(Person p, Vector3 at, bool all)
    {
        int n = Physics.OverlapSphereNonAlloc(at, 1.6f, near, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            string name = near[i].name.ToLower();
            if (near[i] is TerrainCollider || near[i].bounds.size.y > 7f || !(all || name.StartsWith("rock") || name.StartsWith("stone") || name.StartsWith("tree_01"))) continue;
            foreach (Rigidbody b in p.bodies) Physics.IgnoreCollision(b.GetComponent<Collider>(), near[i]);
        }
    }
    static readonly Collider[] near = new Collider[64];

    void Float(Rigidbody b, float lift, Vector3 flow, float level)
    {
        Vector3 at = b.worldCenterOfMass, v = b.velocity;
        float water, ground;
        if (surface.Sample(at, level, out water, out ground))
        {
            float under = Mathf.Clamp01((water - at.y + 0.12f) / 0.24f);
            if (water > ground && under > 0)
            {
                Vector3 a = Vector3.up * (-Physics.gravity.y * lift - v.y * 3f);
                a += (flow * Mathf.Clamp01((water - ground) / 0.5f) - Flat(v)) * 1.5f;
                b.AddForce(a * under, ForceMode.Acceleration);
                b.AddTorque(-b.angularVelocity * under * 1.5f, ForceMode.Acceleration);
            }
        }
        v = Vector3.ClampMagnitude(v, 4f);
        v.y = Mathf.Clamp(v.y, -4f, 1f);            // never thrown into the air
        b.velocity = v;
    }

    // ---------- Out of the water. FloodRescue uses these. ----------
    public float DepthAt(Vector3 feet)
    {
        float water, ground;
        return surface.Ready && surface.Sample(feet, Level, out water, out ground) ? Mathf.Max(0, water - Mathf.Max(feet.y, ground)) : 0;
    }

    Person Find(SmartNPC n) { foreach (Person p in people) if (p.npc == n) return p; return null; }

    // Everybody the water has taken and nobody has rescued yet
    public void Swept(List<SmartNPC> list)
    {
        list.Clear();
        foreach (Person p in people) if (p.swept && p.npc && Time.time > p.sweptAt + 1f) list.Add(p.npc);
    }
    public Vector3 BodyOf(SmartNPC n) { Person p = Find(n); return p != null && p.swept ? p.bodies[1].position : n.transform.position; }
    public bool Ashore(SmartNPC n) { Person p = Find(n); return p != null && p.ashore; }

    // The nearest place at the edge of the water, rather on the side of the player:
    // deep enough to float, with dry ground beside it from where the rope reaches them
    void FindHold(Person p, Vector3 from, float level)
    {
        float water, ground;
        if (p.caught && Time.time > p.sweptAt + driftSeconds + 1f && DepthAt(p.bank) < 0.25f &&
            surface.Sample(p.hold, level, out water, out ground) && water - ground > 0.4f && water - ground < 1.3f) return;
        if (!player) { GameObject g = GameObject.FindGameObjectWithTag("Player"); if (g) player = g.transform; }
        float least = float.MaxValue;
        for (float r = 2f; r < 50f && r < least; r += 2.5f)
            for (int i = 0, n = 10 + (int)r; i < n; i++)
            {
                Vector3 bank = from + Quaternion.Euler(0, 360f * i / n, 0) * Vector3.forward * r, spot = Vector3.zero;
                if (surface.Sample(bank, level, out water, out ground) && water > ground + 0.1f) continue;
                bool deep = false;
                for (float k = 1f; k <= 6f && !deep; k += 1f)
                {
                    spot = Vector3.MoveTowards(bank, new Vector3(from.x, bank.y, from.z), k);
                    deep = surface.Sample(spot, level, out water, out ground) && water - ground > 0.55f;
                }
                if (!deep) continue;
                float cost = r + (player ? Flat(spot - player.position).magnitude * 0.6f : 0);
                if (cost >= least) continue;
                NavMeshHit hit;
                if (!NavMesh.SamplePosition(new Vector3(bank.x, water, bank.z), out hit, 1.5f, NavMesh.AllAreas) || DepthAt(hit.position + Vector3.down * 3f) > 0.15f) continue;      // dry ground, not a floor above the water
                Vector3 a = new Vector3(from.x, water + 0.3f, from.z), b = new Vector3(spot.x, water + 0.3f, spot.z);
                RaycastHit wall;
                if (Physics.Linecast(a, b, out wall, ~0, QueryTriggerInteraction.Ignore) && !wall.rigidbody) cost += 12f;
                if (cost >= least) continue;
                least = cost;
                p.hold = spot;
                p.bank = hit.position;
                p.caught = true;
            }
    }
    Transform player;

    // On the rope, to dry ground between them and the player
    public void StartPull(SmartNPC n, Vector3 thrower)
    {
        Person p = Find(n);
        if (p == null || !p.swept) return;
        Vector3 body = p.bodies[1].position;
        NavMeshHit hit;
        p.pullTo = p.caught ? p.bank : thrower;
        Vector3 near = thrower + Flat(body - thrower).normalized * 1.6f;
        if (NavMesh.SamplePosition(near, out hit, 1.2f, NavMesh.AllAreas) && DepthAt(hit.position + Vector3.down * 3f) < 0.15f && Mathf.Abs(hit.position.y - thrower.y) < 1f)
            p.pullTo = hit.position;                // not up to the bridge
        p.pulled = true;
        p.settled = p.ashore = false;
        p.pullAt = Time.time;
        foreach (Rigidbody b in p.bodies) b.isKinematic = false;
    }

    void Pull(Person p, float level)
    {
        foreach (Rigidbody b in p.bodies) Float(b, 1.5f, Vector3.zero, level);
        if (p.ashore) return;
        Rigidbody chest = p.bodies[1];
        Vector3 way = Flat(p.pullTo - chest.position);
        if (way.magnitude < 0.5f || Time.time > p.pullAt + 8f)
        {
            p.ashore = true;
            foreach (Rigidbody b in p.bodies) b.detectCollisions = true;
            return;
        }
        // fences, rocks and fallen trees do not stop the rope; whoever still hangs on something slips past it
        if (Time.time > p.pullAt + 2.5f && chest.detectCollisions && Flat(chest.velocity).magnitude < 1f)
            foreach (Rigidbody b in p.bodies) b.detectCollisions = false;
        int n = Physics.OverlapSphereNonAlloc(p.bodies[0].position, 2.2f, near, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            if (near[i] is TerrainCollider || p.bodies.Contains(near[i].attachedRigidbody)) continue;
            foreach (Rigidbody b in p.bodies) Physics.IgnoreCollision(b.GetComponent<Collider>(), near[i]);
        }
        float water, ground, floor = p.pullTo.y;
        Terrain land = Terrain.activeTerrain;
        if (land) floor = land.SampleHeight(chest.position) + land.transform.position.y;
        if (surface.Sample(chest.position, level, out water, out ground)) floor = Mathf.Max(floor, ground, water - 0.25f);
        float speed = Mathf.Min(2.4f, (Time.time - p.pullAt) * 2.4f);
        Vector3 v = way.normalized * Mathf.Min(speed, way.magnitude * 2f + 0.4f);
        v.y = Mathf.Clamp((floor + 0.35f - chest.position.y) * 4f, -2f, 2f);
        chest.velocity = Vector3.Lerp(chest.velocity, v, 0.25f);
        p.bodies[0].velocity = Vector3.Lerp(p.bodies[0].velocity, v, 0.15f);
    }

    // Sits hurt in the safe place, and no longer counts as swept away
    public void Rescue(SmartNPC n, SafeZone zone)
    {
        Person p = Find(n);
        if (p == null || !p.swept) return;
        Restore(p);
        if (p.counted) { p.counted = false; PeopleSweptAway--; }
        p.trapped = true;                           // stays there like the others who were rescued
        p.late = p.npc.staysBehind = false;
        p.npc.injured = true;
        p.npc.PlaceIn(zone);
    }

    void Restore(Person p)
    {
        for (int i = p.bodies.Count - 1; i >= 0; i--)
        {
            GameObject g = p.bodies[i].gameObject;
            CharacterJoint j = g.GetComponent<CharacterJoint>();
            if (j) DestroyImmediate(j);
            DestroyImmediate(p.bodies[i]);
            DestroyImmediate(g.GetComponent<Collider>());
        }
        p.bodies.Clear();
        for (int i = 0; i < p.bones.Length; i++)
            if (p.bones[i])
            {
                p.bones[i].localPosition = p.positions[i];
                p.bones[i].localRotation = p.rotations[i];
            }
        foreach (Renderer r in p.renderers)
        {
            SkinnedMeshRenderer s = r as SkinnedMeshRenderer;
            if (s) s.updateWhenOffscreen = false;
        }
        p.npc.transform.position = p.npc.Home;      // on the walking map before the agent starts
        p.anim.enabled = true;
        if (p.capsule) p.capsule.enabled = true;
        p.agent.enabled = true;
        p.npc.enabled = true;
        p.swept = p.caught = p.pulled = p.ashore = false;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0; return v; }
}

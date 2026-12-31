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
    [Tooltip("At most this many people do not notice the flood on their way to a low place, and freeze with fear when the water reaches their feet. The siren makes them run at once.")]
    public int mostFrozen = 3;
    public float frozenSeconds = 20f;

    [Header("Caught by the water")]
    public float force = 0.9f;                  // depth x current that knocks somebody over
    public int mostActive = 5;                  // ragdolls that move at the same time

    // For the damage report. Everybody counts once.
    public static int PeopleSweptAway { get; private set; }

    class Person
    {
        public SmartNPC npc;
        public NavMeshAgent agent;
        public Animator anim;
        public CapsuleCollider capsule;
        public Renderer[] renderers;
        public float alarmAt = -1, distance, strength, nextLook;
        public bool late, swept, settled, counted;
        public Transform[] bones;               // their pose when the water took them
        public Vector3[] positions;
        public Quaternion[] rotations;
        public readonly List<Rigidbody> bodies = new List<Rigidbody>();
        public readonly List<float> lifts = new List<float>();
        public Vector3 from, rest;
        public float still, water, sweptAt;
        public int freed;                       // times the current washed them past a rock
    }

    readonly List<Person> people = new List<Person>();
    float length;                               // of the river
    bool ready, chosen, warnedDrivers;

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
        people.Clear();
        length = 0;
        for (int i = 1; i < debris.course.Length; i++) length += Flat(debris.course[i] - debris.course[i - 1]).magnitude;
        foreach (SmartNPC n in SmartNPC.All)
        {
            Person p = new Person { npc = n, agent = n.GetComponent<NavMeshAgent>(), anim = n.GetComponentInChildren<Animator>(), capsule = n.GetComponent<CapsuleCollider>() };
            if (!p.anim || !p.anim.isHuman) continue;
            p.renderers = p.anim.GetComponentsInChildren<Renderer>();
            n.PreferDryGround(true);
            p.distance = alarmDistance * Random.Range(0.6f, 1.4f);
            p.strength = Random.Range(0.85f, 1.15f);
            p.nextLook = Time.time + Random.value * 0.4f;
            people.Add(p);
        }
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
        if (!chosen && rise >= alarmRise) ChooseFrozen();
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

            if (rise > 0.3f && depth > 0.3f && (depth * Current > force * p.strength || depth > 1.3f))
            {
                if (Active < mostActive) { Sweep(p); continue; }
            }
            if (p.npc.state != SmartNPC.State.Normal) continue;
            if (p.alarmAt < 0 && Notices(p, depth, level, rise)) p.alarmAt = Time.time + (p.late ? frozenSeconds * Random.Range(0.7f, 1.3f) : Random.Range(0.3f, 1.8f));
            if (p.late && p.alarmAt > 0) p.agent.velocity = Vector3.zero;
            if (p.alarmAt > 0 && Time.time > p.alarmAt) p.npc.StartEmergency();
        }
    }

    // A few people whose daily place is low, still dry now but deep later
    void ChooseFrozen()
    {
        chosen = true;
        List<Person> order = new List<Person>(people);
        int count = 0;
        while (order.Count > 0 && count < mostFrozen)
        {
            Person p = order[Random.Range(0, order.Count)];
            order.Remove(p);
            if (!p.npc || p.npc.state != SmartNPC.State.Normal) continue;
            Transform place = p.npc.DailyPlace(LowButDry, 90f);
            if (!place) continue;
            p.late = true;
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
        if (depth > 0.1f) return true;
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
            for (int i = 0; i < p.bodies.Count; i++) Float(p.bodies[i], p.lifts[i], flow, level);

            // the first seconds they fight the water with their arms
            float t = Time.time - p.sweptAt;
            if (t < 12f)
                for (int i = 3; i < p.bodies.Count; i += 4)
                    p.bodies[i].AddTorque(p.bodies[0].transform.right * Mathf.Sin(t * 6f + i) * 14f * (1 - t / 12f), ForceMode.Acceleration);

            if (!p.counted && Flat(hips - p.from).sqrMagnitude > 9f) { p.counted = true; PeopleSweptAway++; }

            p.still += Time.fixedDeltaTime;
            if (Flat(hips - p.rest).sqrMagnitude > 0.09f) { p.rest = hips; p.still = 0; }
            if (p.still > 1.5f && p.freed < 12) { p.freed++; p.still = 0; PassRocks(p, hips); }
            if (p.still < 4f || p.bodies[0].velocity.sqrMagnitude > 0.1f) continue;
            p.water = wet ? water : -100;
            p.settled = true;
            foreach (Rigidbody b in p.bodies) b.isKinematic = true;
        }
    }

    // The current washes them past the rocks and trunks right beside them.
    // Never through houses, the bridge or the ground.
    void PassRocks(Person p, Vector3 at)
    {
        int n = Physics.OverlapSphereNonAlloc(at, 1.6f, near, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            string name = near[i].name.ToLower();
            if (near[i] is TerrainCollider || near[i].bounds.size.y > 7f || !(name.StartsWith("rock") || name.StartsWith("stone") || name.StartsWith("tree_01"))) continue;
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
        p.swept = false;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0; return v; }
}

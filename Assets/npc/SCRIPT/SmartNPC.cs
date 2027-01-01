using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(NavMeshAgent))]
public class SmartNPC : MonoBehaviour
{
    public enum State { Normal, Emergency, Safe, Swept, Trapped }

    // Points NPCs stop at, by the start of the name: "Door" = go inside (hidden),
    // "Home", "Work", "Shop", "Park", "Stop" = stay there for a while
    public Transform[] dailyPoints;
    public Transform startPoint;      // optional: set start and end only
    public Transform endPoint;
    public VehicleRoute route;        // optional: fills Daily Points for you
    public Transform shelter;
    public Transform hospital;
    [Range(0, 100)] public float health = 100;
    [Range(0, 1)] public float kindness = 0.5f;
    public float walkSpeed = 2f;
    public float runSpeed = 5.3f;
    public State state = State.Normal;
    public float wanderRadius = 20f;
    public float minWait = 3f;
    public float maxWait = 8f;

    [Header("Talking")]
    public float talkDistance = 3f;     // stop and talk when another NPC is this close
    public float talkCooldown = 40f;    // seconds before talking again

    [Header("Drawing")]
    public float drawDistance = 120f;   // further away the NPC still moves but isn't drawn
    public float shadowDistance = 40f;

    static readonly List<SmartNPC> all = new List<SmartNPC>();
    public static List<SmartNPC> All { get { return all; } }   // vehicles brake for them
    NavMeshAgent agent;
    Animator anim;
    Vector3 home;
    int index;
    int step = 1;
    float blockedTime, ignoreUntil;
    float thinkTimer, waitTimer;
    bool travelling, waiting, hasTalking;
    Transform currentPoint;
    readonly HashSet<Transform> warned = new HashSet<Transform>();
    List<SmartNPC> circle;              // the two or three people talking together
    const int MostInCircle = 3;
    bool gathering, stayLong;
    float nextIdleLook;

    static readonly int SpeedId = Animator.StringToHash("Speed");
    static readonly int MotionSpeedId = Animator.StringToHash("MotionSpeed");
    static readonly int TalkingId = Animator.StringToHash("Talking");
    static readonly Collider[] nearby = new Collider[128];
    static readonly RaycastHit[] groundHits = new RaycastHit[32];
    static Transform[] shelters;
    float vehicleWait, walkRoundUntil;      // a standing vehicle: wait a little, then walk round it
    float nextVehicleCheck, nextGroundCheck, nextTalk, nextTalkCheck, nextRoute;
    float bodyOffset, bodyTarget;       // height of the model relative to this object
    bool vehicleAhead, resumeRoute, hasGoal;
    Vector3 goal;
    SafeZone zone;                      // where it is running to
    Vector3 spot;                       // its own standing place there
    float stuckTime, nextSafeTalk;
    int stuckCount;
    Renderer[] body;
    static Camera view;
    float nextDrawCheck;
    Quaternion homeTurn;
    float healthStart;
    Transform shelterStart;

    void OnEnable() { all.Add(this); }
    void OnDisable() { all.Remove(this); LeaveCircle(); }

    // ---------- Talking in groups of two or three ----------
    public bool Talking { get { return circle != null && circle.Count > 1; } }
    public int CircleSize { get { return Talking ? circle.Count : 0; } }

    bool HasRoom { get { return !speaking && !injured && (circle == null || circle.Count < MostInCircle); } }

    void JoinCircle(SmartNPC other)
    {
        LeaveCircle();
        if (other.circle == null) other.circle = new List<SmartNPC> { other };
        other.circle.Add(this);
        circle = other.circle;
    }

    void LeaveCircle()
    {
        gathering = false;
        if (circle == null) return;
        circle.Remove(this);
        if (circle.Count == 1) { circle[0].gathering = false; circle[0].circle = null; }
        circle = null;
    }

    Vector3 Others()
    {
        Vector3 sum = Vector3.zero;
        foreach (SmartNPC n in circle) if (n != this) sum += n.transform.position;
        return sum / (circle.Count - 1);
    }

    // Walks up to the others, then stands facing them
    void StandTogether()
    {
        Vector3 middle = Others();
        float gap = Vector3.Distance(middle, transform.position);
        if (gathering)
        {
            if (gap > 1.7f && !agent.pathPending && agent.hasPath) return;
            if (agent.pathPending) return;
            gathering = false;
            agent.ResetPath();
        }
        else if (gap > 2.4f && state == State.Normal && circle[0] != this) { gathering = agent.SetDestination(middle); return; }
        Face(middle);
    }

    // ---------- Where to walk ----------
    // Roads first, then dry ground. The river itself is not on the walking map,
    // and in a flood they do not go over the low ground beside it either.
    public void PreferDryGround(bool flood)
    {
        int road = NavMesh.GetAreaFromName("Road"), low = NavMesh.GetAreaFromName("Low ground");
        if (road < 0 || low < 0) return;
        agent.SetAreaCost(0, 2.5f);
        agent.SetAreaCost(road, 1f);
        agent.SetAreaCost(low, flood ? 6f : 2.5f);
    }

    void Start()
    {
        agent = GetComponent<NavMeshAgent>();
        anim = GetComponentInChildren<Animator>();
        home = transform.position;
        homeTurn = transform.rotation;
        healthStart = health;
        shelterStart = shelter;
        agent.angularSpeed = Mathf.Max(agent.angularSpeed, 240f);   // turn without wide curves
        agent.obstacleAvoidanceType = ObstacleAvoidanceType.MedQualityObstacleAvoidance;
        agent.autoTraverseOffMeshLink = false;   // GoThroughDoor does it at a natural speed
        PreferDryGround(false);

        // spread the slow checks so the NPCs don't all do them in the same frame
        nextVehicleCheck = Time.time + Random.value * 0.2f;
        nextGroundCheck = Time.time + Random.value * 0.2f;
        nextTalkCheck = Time.time + Random.value * 0.5f;
        nextTalk = Time.time + Random.Range(3f, 10f);
        bodyOffset = bodyTarget = -agent.baseOffset * transform.lossyScale.y;
        if (route) dailyPoints = route.Points;
        ReadStartToEnd();
        body = anim ? anim.GetComponentsInChildren<Renderer>() : new Renderer[0];
        nextDrawCheck = Time.time + Random.value * 0.4f;
        if (anim)
        {
            anim.applyRootMotion = false;
            anim.SetFloat("MotionSpeed", 1f);   // needed by the player's controller
            anim.SetBool("Grounded", true);
            hasTalking = System.Array.Exists(anim.parameters, p => p.name == "Talking");

            // Unity skips the bones of characters no camera has seen yet, which leaves
            // them in a T-pose. Pose them once now, then go back to the cheaper mode.
            AnimatorCullingMode culling = anim.cullingMode;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            anim.Update(0f);
            anim.cullingMode = culling;
        }
    }

    void Update()
    {

        if (state == State.Normal) DailyLife();
        else if (state == State.Emergency)
        {
            thinkTimer -= Time.deltaTime;
            if (thinkTimer <= 0) { KeepDry(); Think(); thinkTimer = 0.5f; }
            WatchForStuck();
        }
        else if (state == State.Trapped) WaitForHelp();
        else WaitInSafety();

        StopForVehicles();
        DrawOnlyWhenNear();
        bool inDoor = agent.isOnOffMeshLink;
        if (inDoor) GoThroughDoor();

        if (anim)
        {
            float v = inDoor ? agent.speed : agent.velocity.magnitude;
            bool slowWalk = v > 0.1f && v < 2f;      // 2 = speed of the walk animation
            // the 0.15 blends idle, walk and run instead of switching suddenly
            anim.SetFloat(SpeedId, slowWalk ? 2f : (v <= 0.1f ? 0f : v), 0.15f, Time.deltaTime);
            anim.SetFloat(MotionSpeedId, slowWalk ? Mathf.Max(0.5f, v / 2f) : 1f, 0.1f, Time.deltaTime);
            if (hasTalking) anim.SetBool(TalkingId, (Talking || speaking) && !injured);
        }
    }

    // Saves drawing people who are too far away to notice
    void DrawOnlyWhenNear()
    {
        if (Time.time < nextDrawCheck) return;
        nextDrawCheck = Time.time + 0.4f;
        if (!view) view = Camera.main;
        if (!view) return;
        float distance = (view.transform.position - transform.position).sqrMagnitude;
        bool hide = distance > drawDistance * drawDistance;
        var shadows = distance < shadowDistance * shadowDistance
            ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        foreach (Renderer r in body)
        {
            r.forceRenderingOff = hide;
            if (r.shadowCastingMode != shadows) r.shadowCastingMode = shadows;
        }
    }

    // Doorways of furnished houses are links between the floor inside and the ground outside
    void GoThroughDoor()
    {
        Vector3 end = agent.currentOffMeshLinkData.endPos + Vector3.up * agent.baseOffset * transform.lossyScale.y;
        Vector3 way = end - transform.position;
        way.y = 0;
        if (way.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.RotateTowards(transform.rotation,
                Quaternion.LookRotation(way), 360f * Time.deltaTime);
        transform.position = Vector3.MoveTowards(transform.position, end, agent.speed * Time.deltaTime);
        if ((transform.position - end).sqrMagnitude < 0.01f) agent.CompleteOffMeshLink();
    }

    // Keeps the feet on the real ground, whatever height the model was placed at
    void LateUpdate()
    {
        if (!anim || anim.transform == transform) return;

        if (Time.time >= nextGroundCheck)
        {
            nextGroundCheck = Time.time + 0.2f;
            FindGround();
        }
        bodyOffset = Mathf.Lerp(bodyOffset, bodyTarget, 10f * Time.deltaTime);

        Vector3 p = anim.transform.position;
        p.y = transform.position.y + bodyOffset;
        anim.transform.position = p;
        WaveArm();
        HurtPose();
    }

    void FindGround()
    {
        float feet = transform.position.y - agent.baseOffset * transform.lossyScale.y;
        float best = float.MinValue;
        Vector3 from = new Vector3(transform.position.x, feet + 0.6f, transform.position.z);
        int count = Physics.RaycastNonAlloc(from, Vector3.down, groundHits, 1.2f, ~0, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            Collider c = groundHits[i].collider;
            if (c.attachedRigidbody || c is CapsuleCollider || c is CharacterController) continue;
            best = Mathf.Max(best, groundHits[i].point.y);
        }
        bodyTarget = (best > float.MinValue ? best : feet) - transform.position.y;
    }

    void StopForVehicles()
    {
        if (Time.time >= nextVehicleCheck)
        {
            nextVehicleCheck = Time.time + 0.2f;
            vehicleAhead = VehicleAhead();
            vehicleWait = vehicleAhead ? vehicleWait + 0.2f : 0f;
            if (vehicleWait > 3f) { walkRoundUntil = Time.time + 6f; vehicleAhead = false; }
        }
        bool stop = state != State.Safe && Time.time > ignoreUntil && vehicleAhead;
        agent.isStopped = stop;

        if (!stop) { blockedTime = 0; return; }

        // don't wait forever behind a parked vehicle
        blockedTime += Time.deltaTime;
        if (blockedTime > 6f) ignoreUntil = Time.time + 3f;
    }

    bool VehicleAhead()
    {
        Vector3 look = transform.position + transform.forward * 2.5f;
        int count = Physics.OverlapSphereNonAlloc(look, 2f, nearby);
        for (int i = 0; i < count; i++)
            for (Transform t = nearby[i].transform; t; t = t.parent)
            {
                if (!t.CompareTag("Vehicle")) continue;
                // while walking round a standing vehicle, only one that moves off matters
                BusController driver = t.GetComponent<BusController>();
                if (Time.time < walkRoundUntil && driver && driver.Speed < 0.2f) break;
                return true;
            }
        return false;
    }

    // For a UI button: the rescue team declares an emergency
    public void RescueTeamAlert()
    {
        foreach (SmartNPC npc in all) npc.StartEmergency();
    }

    public void StartEmergency()
    {
        if (state != State.Normal || staysBehind) return;
        stayLong = false;
        StopActivity();
        agent.stoppingDistance = 0;
        agent.autoBraking = true;
        agent.speed = runSpeed;
        agent.ResetPath();
        hasGoal = false;
        if (!FindSafeZone(null)) FindNearestShelter();
        state = State.Emergency;
    }

    // One of their own daily places that is near, and that the test says yes to. FloodPeople uses it.
    public Transform DailyPlace(System.Predicate<Vector3> test, float farthest)
    {
        NavMeshPath path = new NavMeshPath();
        foreach (Transform p in dailyPoints)
        {
            if (!p || !test(p.position) || !NavMesh.SamplePosition(p.position, out NavMeshHit hit, 3f, NavMesh.AllAreas) ||
                !agent.CalculatePath(hit.position, path) || path.status != NavMeshPathStatus.PathComplete) continue;
            float way = 0;
            for (int i = 1; i < path.corners.Length; i++) way += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            if (way < farthest) return p;
        }
        return null;
    }

    // Goes there now and stays a while
    public void Visit(Transform p)
    {
        if (state != State.Normal || !NavMesh.SamplePosition(p.position, out NavMeshHit hit, 3f, NavMesh.AllAreas)) return;
        currentPoint = null;
        StopActivity();
        currentPoint = p;
        stayLong = true;
        nextTalk = Time.time + 60f;
        agent.autoBraking = true;
        travelling = agent.SetDestination(hit.position);
    }

    public Vector3 Home { get { return home; } }

    // ---------- In the flood. FloodPeople and FloodRescue use these. ----------
    [System.NonSerialized] public bool staysBehind;                     // the siren does not make this person run
    [System.NonSerialized] public bool speaking;                        // talks to the player
    [System.NonSerialized] public bool calling;                         // waves for help, or to the player
    [System.NonSerialized] public System.Predicate<Vector3> isWet;      // daily life keeps away from these places
    [System.NonSerialized] public bool injured;                         // holds an arm; sits in the safe place
    Vector3 trapSpot;
    Transform leader;                   // looks at this one
    float wave, hurt, sit;

    public bool AtTrapSpot { get { return state == State.Trapped && Flat(transform.position - trapSpot).sqrMagnitude < 2.5f; } }
    static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

    void Begin(State next)
    {
        stayLong = false;
        CancelInvoke();
        currentPoint = null;
        StopActivity();
        agent.ResetPath();
        agent.stoppingDistance = 0;
        agent.autoBraking = true;
        zone = null;
        hasGoal = calling = speaking = false;
        state = next;
    }

    // Goes back to a house near the river and cannot get away from there
    public void Trap(Vector3 at)
    {
        Begin(State.Trapped);
        trapSpot = at;
    }

    void WaitForHelp()
    {
        if (!AtTrapSpot)
        {
            agent.speed = runSpeed;
            GoTo(trapSpot);
            return;
        }
        if (agent.hasPath) agent.ResetPath();
        hasGoal = false;
        if (leader) Face(leader.position);
    }

    public void LookAt(Transform who) { leader = who; }

    // Is there at once, and stays
    public void PlaceIn(SafeZone z)
    {
        Begin(State.Safe);
        leader = null;
        zone = z;
        shelter = z.transform;
        agent.Warp(z.TakeSpot());
        Vector3 way = Flat(z.transform.position - transform.position);      // faces the others
        if (way.sqrMagnitude > 0.1f) transform.rotation = Quaternion.LookRotation(way);
        bodyOffset = bodyTarget;
        nextGroundCheck = 0;
        sit = 1;
    }

    // Takes a place among the others there
    public void GoToZone(SafeZone z)
    {
        Begin(State.Emergency);
        leader = null;
        zone = z;
        shelter = z.transform;
        spot = z.TakeSpot();
        stuckCount = 0;
        stuckTime = thinkTimer = 0;
    }

    // Is there any work that can be reached with dry feet?
    public bool HasDryWork()
    {
        NavMeshPath path = new NavMeshPath();
        foreach (Transform p in dailyPoints)
            if (p && NavMesh.SamplePosition(p.position, out NavMeshHit hit, 3f, NavMesh.AllAreas) && agent.CalculatePath(hit.position, path)
                && path.status == NavMeshPathStatus.PathComplete && !WetWay(path)) return true;
        return false;
    }

    bool WetWay(NavMeshPath path)
    {
        if (isWet == null) return false;
        Vector3[] c = path.corners;
        for (int i = 1; i < c.Length; i++)
        {
            int n = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(c[i - 1], c[i]) / 1.5f));
            for (int k = 1; k <= n; k++) if (isWet(Vector3.Lerp(c[i - 1], c[i], (float)k / n))) return true;
        }
        return false;
    }

    // The water rises while they run. When it reaches the way ahead they look for another safe place.
    void KeepDry()
    {
        if (isWet == null || !zone || Time.time < nextDryLook || agent.pathPending || !agent.hasPath) return;
        nextDryLook = Time.time + Random.Range(1.5f, 2.5f);
        if (!WetWay(agent.path)) return;
        SafeZone other = SafeZone.FindNearest(agent, null, out NavMeshPath path, isWet);
        if (!other || other == zone) return;
        zone = other;
        shelter = zone.transform;
        spot = zone.TakeSpot();
        hasGoal = false;
    }
    float nextDryLook;

    // The danger is over: back to daily life
    public void Resume()
    {
        if (state != State.Safe) return;
        Begin(State.Normal);
        nextRoute = 0;
        nextTalk = Time.time + Random.Range(5f, 20f);
    }

    // There is no waving animation, so the right arm is raised here, after the Animator has moved the body
    void WaveArm()
    {
        wave = Mathf.MoveTowards(wave, calling && !speaking ? 1 : 0, Time.deltaTime * 3f);
        if (wave <= 0 || injured || !anim.isHuman) return;
        Transform arm = anim.GetBoneTransform(HumanBodyBones.RightUpperArm), fore = anim.GetBoneTransform(HumanBodyBones.RightLowerArm),
                  hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
        if (!arm || !fore || !hand) return;
        float swing = Mathf.Sin(Time.time * 7f) * 28f;
        Vector3 up = Quaternion.AngleAxis(swing * 0.3f, transform.forward) * (Vector3.up + transform.right * 0.45f);
        arm.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(fore.position - arm.position, up), wave) * arm.rotation;
        up = Quaternion.AngleAxis(swing, transform.forward) * (Vector3.up + transform.right * 0.1f);
        fore.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(hand.position - fore.position, up), wave) * fore.rotation;
    }

    // Hurt, also without an animation: bent over and holding the right arm; in the safe place they sit on the ground.
    // Every direction is set anew, because Unity does not move the bones of people nobody sees.
    void HurtPose()
    {
        hurt = Mathf.MoveTowards(hurt, injured ? 1 : 0, Time.deltaTime * 2f);
        sit = Mathf.MoveTowards(sit, injured && state == State.Safe ? 1 : 0, Time.deltaTime * 2f);
        if (hurt <= 0 || !anim.isHuman) return;
        Vector3 front = transform.forward, right = transform.right, up = Vector3.up;
        Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
        if (sit > 0)
        {
            float high = hips.position.y - (transform.position.y + bodyOffset);
            anim.transform.position += Vector3.down * Mathf.Max(0, high - 0.13f) * sit;
            for (int side = 0; side < 2; side++)
            {
                bool l = side == 0;
                Transform foot = anim.GetBoneTransform(l ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                Quaternion flat = foot.rotation;
                Vector3 out_ = right * (l ? -0.25f : 0.25f);
                Aim(l ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg, l ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg, front * 0.85f + up * 0.55f + out_, sit);
                Aim(l ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg, l ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot, front * 0.45f - up * 0.75f, sit);
                foot.rotation = flat;
            }
        }
        Aim(HumanBodyBones.Spine, HumanBodyBones.Neck, up + front * Mathf.Lerp(0.42f, 0.25f, sit), hurt);
        Aim(HumanBodyBones.Neck, HumanBodyBones.Head, up * 0.8f + front * 0.6f, hurt);
        // the left hand holds the right arm
        Aim(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, -up + front * 0.25f + right * 0.12f, hurt);
        Aim(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, front * 0.8f - right * 0.65f + up * 0.05f, hurt);
        Aim(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, -up + front * 0.45f - right * 0.05f, hurt);
        Aim(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, front * 0.45f + right * 0.95f + up * 0.1f, hurt);
    }

    void Aim(HumanBodyBones from, HumanBodyBones to, Vector3 way, float part)
    {
        Transform a = anim.GetBoneTransform(from), b = anim.GetBoneTransform(to);
        if (a && b) a.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(b.position - a.position, way), part) * a.rotation;
    }

    // The flood took this person: FloodPeople moves them from now on
    public void Swept()
    {
        stayLong = false;
        CancelInvoke();
        currentPoint = null;
        StopActivity();
        zone = null;
        state = State.Swept;
    }

    // Back to the menu: home again, as if nothing had happened
    public void ResetToStart()
    {
        if (!agent) return;
        stayLong = staysBehind = speaking = calling = injured = false;
        isWet = null;
        leader = null;
        wave = hurt = sit = 0;
        CancelInvoke();
        currentPoint = null;
        StopActivity();
        state = State.Normal;
        health = healthStart;
        shelter = shelterStart;
        zone = null;
        hasGoal = vehicleAhead = false;
        index = 0;
        step = 1;
        stuckCount = 0;
        stuckTime = blockedTime = vehicleWait = thinkTimer = ignoreUntil = walkRoundUntil = nextRoute = 0;
        nextTalk = Time.time + Random.Range(3f, 10f);
        if (agent.isOnOffMeshLink) agent.CompleteOffMeshLink();
        agent.Warp(home);
        agent.ResetPath();
        transform.rotation = homeTurn;
    }

    // Runs to the nearest zone made for the current disaster
    bool FindSafeZone(SafeZone except)
    {
        SafeZone found = SafeZone.FindNearest(agent, except, out NavMeshPath path, isWet);
        if (!found) return false;
        zone = found;
        shelter = zone.transform;
        spot = zone.TakeSpot();
        if (agent.SetPath(path))   // start running at once
        {
            goal = shelter.position;
            hasGoal = true;
        }
        return true;
    }

    // Blocked for two seconds: search again, and after three times try another zone
    void WatchForStuck()
    {
        if (agent.isStopped || agent.isOnOffMeshLink || agent.velocity.sqrMagnitude > 0.25f)
        {
            stuckTime = 0;
            return;
        }
        stuckTime += Time.deltaTime;
        if (stuckTime < 2f) return;

        stuckTime = 0;
        hasGoal = false;
        agent.ResetPath();
        // already among the others in the zone: this is close enough
        if (zone && Vector3.Distance(transform.position, zone.transform.position) < zone.radius + 2f)
            state = State.Safe;
        else if (++stuckCount % 3 == 0) FindSafeZone(zone);
    }

    // Safe people stand and now and then talk to somebody next to them
    void WaitInSafety()
    {
        if (speaking || injured)
        {
            LeaveCircle();
            if (speaking && leader) Face(leader.position);
            return;
        }
        if (Talking)
        {
            StandTogether();
            if (Time.time > nextSafeTalk)
                foreach (SmartNPC n in circle.ToArray())
                {
                    n.nextSafeTalk = Time.time + Random.Range(5f, 15f);
                    n.LeaveCircle();
                }
            return;
        }
        if (Time.time < nextSafeTalk) return;
        bool flood = SafeZone.Current == Disaster.Flood;        // there they wait long and talk more
        nextSafeTalk = Time.time + (flood ? Random.Range(2f, 6f) : Random.Range(5f, 15f));
        foreach (SmartNPC other in all)
            if (other != this && other.state == State.Safe && other.HasRoom &&
                (other.transform.position - transform.position).sqrMagnitude < 9f)
            {
                JoinCircle(other);
                float until = Time.time + (flood ? Random.Range(12f, 25f) : Random.Range(5f, 10f));
                foreach (SmartNPC n in circle) n.nextSafeTalk = until;
                return;
            }
    }

    // Takes every point from Start to End, in Hierarchy order
    void ReadStartToEnd()
    {
        if (!startPoint || !endPoint) return;
        if (!startPoint.parent || startPoint.parent != endPoint.parent)
        {
            Debug.LogWarning(name + ": Start and End must be under the same parent");
            return;
        }

        int first = startPoint.GetSiblingIndex();
        int last = endPoint.GetSiblingIndex();
        int dir = last >= first ? 1 : -1;
        List<Transform> points = new List<Transform>();

        for (int i = first; i != last + dir; i += dir)
            points.Add(startPoint.parent.GetChild(i));

        dailyPoints = points.ToArray();
        index = 0;
    }

    // start -> end -> start (a route with Loop ticked goes round instead)
    void NextIndex()
    {
        int count = dailyPoints.Length;
        bool backAndForth = !(route && route.loop);
        if (backAndForth && count > 1)
        {
            if (index + step < 0 || index + step >= count) step = -step;
            index += step;
        }
        else index = (index + 1) % count;
    }

    // Picks the shortest walk to any object whose name starts with "Shelter"
    void FindNearestShelter()
    {
        float best = float.MaxValue;
        NavMeshPath path = new NavMeshPath(), bestPath = null;

        // searching the whole scene is slow, so do it once and share the result
        if (shelters == null || shelters.Length == 0 || !shelters[0])
            shelters = System.Array.FindAll(FindObjectsOfType<Transform>(), t => t.name.StartsWith("Shelter"));

        foreach (Transform t in shelters)
        {
            if (!t) continue;
            if (!agent.CalculatePath(t.position, path) ||
                path.status != NavMeshPathStatus.PathComplete) continue;

            float length = 0;
            for (int i = 1; i < path.corners.Length; i++)
                length += Vector3.Distance(path.corners[i - 1], path.corners[i]);

            if (length < best)
            {
                best = length;
                shelter = t;
                bestPath = path;
                path = new NavMeshPath();
            }
        }

        // use the route just found, so everyone starts running at once
        if (bestPath != null && agent.SetPath(bestPath))
        {
            goal = shelter.position;
            hasGoal = true;
        }
    }

    void DailyLife()
    {
        agent.speed = walkSpeed;
        agent.isStopped = false;
        agent.stoppingDistance = 1.2f;

        if (waiting)
        {
            if (Talking) StandTogether();
            else if (JoinIdlePeople()) { }
            else if (currentPoint && IsPlace(currentPoint.name))
                Face(transform.position + currentPoint.forward);
            waitTimer -= Time.deltaTime;
            if (waitTimer <= 0) StopActivity();
            return;
        }

        if (TryToTalk()) return;
        if (!Arrived() || Time.time < nextRoute) return;
        if (travelling && (stayLong || IsStopPoint())) StartActivity();
        else GoSomewhere();
    }

    // Two NPCs that meet on their way stop for a short talk, then walk on
    bool TryToTalk()
    {
        if (!travelling || agent.isOnOffMeshLink || Time.time < nextTalk || Time.time < nextTalkCheck) return false;
        nextTalkCheck = Time.time + 0.5f;
        if (vehicleAhead) return false;

        foreach (SmartNPC other in all)
        {
            if (other == this || other.state != State.Normal || other.vehicleAhead || other.agent.isOnOffMeshLink) continue;
            // somebody else on the way, or two people already talking
            bool joining = other.Talking && other.HasRoom && other.waiting && other.waitTimer > 3f;
            if (!joining && (other.waiting || !other.travelling || Time.time < other.nextTalk)) continue;
            if ((other.transform.position - transform.position).sqrMagnitude > talkDistance * talkDistance) continue;
            if (WallBetween(other)) continue;

            float time = joining ? other.waitTimer : Random.Range(minWait, maxWait) + 4f;
            if (!joining) other.BeginTalk(time);
            BeginTalk(time);
            JoinCircle(other);
            return true;
        }
        return false;
    }

    // Stops people talking through the wall of a house
    bool WallBetween(SmartNPC other)
    {
        Vector3 a = anim ? anim.transform.position : transform.position;
        Vector3 b = other.anim ? other.anim.transform.position : other.transform.position;
        return Physics.Linecast(a + Vector3.up, b + Vector3.up, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore)
               && !hit.transform.IsChildOf(other.transform);
    }

    void BeginTalk(float time)
    {
        resumeRoute = true;
        waiting = true;
        travelling = false;
        waitTimer = time;
        nextTalk = Time.time + time + talkCooldown;
        agent.ResetPath();
    }

    bool IsStopPoint()
    {
        if (!currentPoint) return false;
        string n = currentPoint.name;
        return n.StartsWith("Stop") || n.StartsWith("Door") || IsPlace(n);
    }

    // Places for a daily activity. Their blue arrow is the way the NPC faces.
    static bool IsPlace(string n)
    {
        return n.StartsWith("Home") || n.StartsWith("Work") || n.StartsWith("Shop") || n.StartsWith("Park");
    }

    // How long an activity takes, in seconds
    float ActivityTime()
    {
        string n = currentPoint ? currentPoint.name : "";
        if (n.StartsWith("Home")) return Random.Range(15f, 45f);
        if (n.StartsWith("Work")) return Random.Range(15f, 35f);
        if (n.StartsWith("Park")) return Random.Range(12f, 25f);
        if (n.StartsWith("Shop")) return Random.Range(8f, 16f);
        return Random.Range(minWait, maxWait);
    }

    void GoSomewhere()
    {
        agent.autoBraking = false;   // don't slow down at pass-through points
        currentPoint = null;
        if (dailyPoints.Length > 0)
        {
            Transform p = dailyPoints[index];
            NextIndex();

            NavMeshPath path = new NavMeshPath();
            if (!p)
                return;   // empty box: go on to the next point
            else if (!NavMesh.SamplePosition(p.position, out NavMeshHit near, 3f, NavMesh.AllAreas)
                     || !agent.CalculatePath(near.position, path)
                     || path.status != NavMeshPathStatus.PathComplete)
            {
                nextRoute = Time.time + 0.5f;   // don't search for a path every frame
                if (warned.Add(p))   // say it only once per point
                    Debug.LogWarning(name + ": cannot reach " + p.name + ", put it on the blue road");
            }
            else if (WetWay(path)) nextRoute = Time.time + 0.5f;     // the flood is in the way: another place
            else
            {
                currentPoint = p;
                agent.autoBraking = IsStopPoint();
                travelling = agent.SetDestination(near.position);
            }
            return;   // stay on the route, never wander off it
        }

        // no route points at all: wander near the start position
        Vector3 random = home + Random.insideUnitSphere * wanderRadius;
        if (NavMesh.SamplePosition(random, out NavMeshHit hit, 5f, NavMesh.AllAreas))
            travelling = agent.SetDestination(hit.position);
    }

    void StartActivity()
    {
        travelling = false;
        waiting = true;
        waitTimer = stayLong ? 120f : ActivityTime();
        stayLong = false;
        agent.ResetPath();

        if (currentPoint && currentPoint.name.StartsWith("Door")) { Show(false); return; }

        JoinIdlePeople();
    }

    // People with nothing to do walk up to others nearby and talk
    bool JoinIdlePeople()
    {
        if (Time.time < nextIdleLook || !Visible()) return false;
        nextIdleLook = Time.time + Random.Range(1.5f, 2.5f);
        foreach (SmartNPC other in all)
        {
            if (other == this || !other.waiting || other.state != State.Normal || !other.HasRoom || !other.Visible() ||
                (other.transform.position - transform.position).sqrMagnitude > 100f || WallBetween(other)) continue;
            JoinCircle(other);
            // they stay together for a while
            float time = Mathf.Max(Random.Range(10f, 18f), Mathf.Min(25f, other.waitTimer));
            foreach (SmartNPC n in circle) n.waitTimer = Mathf.Max(n.waitTimer, time);
            return true;
        }
        return false;
    }

    void StopActivity()
    {
        waiting = false;
        travelling = false;
        bool resume = resumeRoute && currentPoint;
        resumeRoute = false;
        LeaveCircle();
        Show(true);

        // after a talk, carry on to the point it was walking to
        if (resume && NavMesh.SamplePosition(currentPoint.position, out NavMeshHit hit, 3f, NavMesh.AllAreas))
            travelling = agent.SetDestination(hit.position);
    }

    bool Visible()
    {
        return !(currentPoint && currentPoint.name.StartsWith("Door"));
    }

    void Show(bool visible)
    {
        if (!anim) return;
        foreach (Renderer r in anim.GetComponentsInChildren<Renderer>()) r.enabled = visible;
    }

    void Face(Vector3 target)
    {
        Vector3 dir = target - transform.position;
        dir.y = 0;
        if (dir != Vector3.zero)
            transform.rotation = Quaternion.Slerp(transform.rotation,
                Quaternion.LookRotation(dir), 5f * Time.deltaTime);
    }

    bool Arrived()
    {
        return !agent.pathPending &&
               agent.remainingDistance <= agent.stoppingDistance + 0.3f;
    }

    // Utility AI: score each action and do the highest one
    void Think()
    {
        SmartNPC patient = FindInjured();

        float shelterScore = 0.6f;
        float hospitalScore = health < 60 ? 0.4f + (100 - health) / 100f : 0;
        float helpScore = (patient != null && health >= 60) ? kindness : 0;

        if (hospitalScore > shelterScore && hospital)
            MoveTo(hospital, walkSpeed * 0.6f);
        else if (helpScore > shelterScore)
        {
            agent.speed = runSpeed;
            GoTo(patient.transform.position);
            if (Vector3.Distance(transform.position, patient.transform.position) < 2f)
                patient.health = 70;
        }
        else if (zone)
        {
            agent.speed = runSpeed;
            GoTo(spot);
            if ((transform.position - spot).sqrMagnitude < 2.5f)   // the pivot is 1 m up
            {
                state = State.Safe;
                agent.ResetPath();
            }
        }
        else if (shelter)
            MoveTo(shelter, runSpeed);
    }

    // Asks for a new path only when the goal has moved. Asking again and again
    // restarts the search, and on long trips it would never finish.
    void GoTo(Vector3 position)
    {
        if (hasGoal && (goal - position).sqrMagnitude < 1f && (agent.pathPending || agent.hasPath)) return;
        goal = position;
        hasGoal = agent.SetDestination(position);
    }

    void MoveTo(Transform target, float speed)
    {
        agent.speed = speed;
        GoTo(target.position);
        if (Vector3.Distance(transform.position, target.position) < 8f)
        {
            state = State.Safe;
            agent.ResetPath();
        }
    }

    SmartNPC FindInjured()
    {
        foreach (SmartNPC other in all)
            if (other != this && other.health < 60 && other.state == State.Emergency &&
                Vector3.Distance(transform.position, other.transform.position) < 15f)
                return other;
        return null;
    }
}
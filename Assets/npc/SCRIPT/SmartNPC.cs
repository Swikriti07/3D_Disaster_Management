using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(NavMeshAgent))]
public class SmartNPC : MonoBehaviour
{
    public enum State { Normal, Emergency, Safe }

    public Transform[] dailyPoints;   // names starting with "Door" = go inside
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

    static readonly List<SmartNPC> all = new List<SmartNPC>();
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
    SmartNPC partner;

    void OnEnable() { all.Add(this); }
    void OnDisable() { all.Remove(this); }

    void Start()
    {
        agent = GetComponent<NavMeshAgent>();
        anim = GetComponentInChildren<Animator>();
        home = transform.position;
        if (route) dailyPoints = route.Points;
        ReadStartToEnd();
        if (anim)
        {
            anim.applyRootMotion = false;
            anim.SetFloat("MotionSpeed", 1f);   // needed by the player's controller
            anim.SetBool("Grounded", true);
            hasTalking = System.Array.Exists(anim.parameters, p => p.name == "Talking");
        }
    }

    void Update()
    {

        if (state == State.Normal) DailyLife();
        else if (state == State.Emergency)
        {
            thinkTimer -= Time.deltaTime;
            if (thinkTimer <= 0) { Think(); thinkTimer = 0.5f; }
        }

        StopForVehicles();

        if (anim)
        {
            float v = agent.velocity.magnitude;
            bool slowWalk = v > 0.1f && v < 2f;      // 2 = speed of the walk animation
            anim.SetFloat("Speed", slowWalk ? 2f : (v <= 0.1f ? 0f : v));
            anim.SetFloat("MotionSpeed", slowWalk ? Mathf.Max(0.5f, v / 2f) : 1f);
            if (hasTalking) anim.SetBool("Talking", partner != null);
        }
    }

    void StopForVehicles()
    {
        bool stop = state != State.Safe && Time.time > ignoreUntil && VehicleAhead();
        agent.isStopped = stop;

        if (!stop) { blockedTime = 0; return; }
        agent.velocity = Vector3.zero;

        // don't wait forever behind a parked vehicle
        blockedTime += Time.deltaTime;
        if (blockedTime > 6f) ignoreUntil = Time.time + 3f;
    }

    bool VehicleAhead()
    {
        Vector3 look = transform.position + transform.forward * 2.5f;
        foreach (Collider c in Physics.OverlapSphere(look, 2f))
            for (Transform t = c.transform; t; t = t.parent)
                if (t.CompareTag("Vehicle")) return true;
        return false;
    }

    // For a UI button: the rescue team declares an emergency
    public void RescueTeamAlert()
    {
        foreach (SmartNPC npc in all) npc.StartEmergency();
    }

    public void StartEmergency()
    {
        if (state != State.Normal) return;
        StopActivity();
        agent.stoppingDistance = 0;
        FindNearestShelter();
        state = State.Emergency;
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
        NavMeshPath path = new NavMeshPath();

        foreach (Transform t in FindObjectsOfType<Transform>())
        {
            if (!t.name.StartsWith("Shelter")) continue;
            if (!agent.CalculatePath(t.position, path) ||
                path.status != NavMeshPathStatus.PathComplete) continue;

            float length = 0;
            for (int i = 1; i < path.corners.Length; i++)
                length += Vector3.Distance(path.corners[i - 1], path.corners[i]);

            if (length < best) { best = length; shelter = t; }
        }
    }

    void DailyLife()
    {
        agent.speed = walkSpeed;
        agent.isStopped = false;
        agent.stoppingDistance = 1.2f;

        if (waiting)
        {
            if (partner) Face(partner.transform.position);
            waitTimer -= Time.deltaTime;
            if (waitTimer <= 0) StopActivity();
            return;
        }

        if (!Arrived()) return;
        if (travelling && IsStopPoint()) StartActivity();
        else GoSomewhere();
    }

    bool IsStopPoint()
    {
        return currentPoint &&
               (currentPoint.name.StartsWith("Stop") || currentPoint.name.StartsWith("Door"));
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
                if (warned.Add(p))   // say it only once per point
                    Debug.LogWarning(name + ": cannot reach " + p.name + ", put it on the blue road");
            }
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
        waitTimer = Random.Range(minWait, maxWait);
        agent.ResetPath();

        if (currentPoint && currentPoint.name.StartsWith("Door")) { Show(false); return; }

        foreach (SmartNPC other in all)
            if (other != this && other.waiting && !other.partner && other.Visible() &&
                Vector3.Distance(transform.position, other.transform.position) < 4f)
            {
                partner = other;
                other.partner = this;
                other.waitTimer = waitTimer;
                break;
            }
    }

    void StopActivity()
    {
        waiting = false;
        travelling = false;
        if (partner) partner.partner = null;
        partner = null;
        Show(true);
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
            agent.SetDestination(patient.transform.position);
            if (Vector3.Distance(transform.position, patient.transform.position) < 2f)
                patient.health = 70;
        }
        else if (shelter)
            MoveTo(shelter, runSpeed);
    }

    void MoveTo(Transform target, float speed)
    {
        agent.speed = speed;
        agent.SetDestination(target.position);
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
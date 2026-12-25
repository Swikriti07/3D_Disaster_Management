using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(NavMeshAgent))]
public class SmartNPC : MonoBehaviour
{
    public enum State { Normal, Emergency, Safe }

    public Transform[] dailyPoints;   // names starting with "Door" = go inside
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
    float thinkTimer, waitTimer;
    bool travelling, waiting, hasTalking;
    Transform currentPoint;
    SmartNPC partner;

    void OnEnable() { all.Add(this); }
    void OnDisable() { all.Remove(this); }

    void Start()
    {
        agent = GetComponent<NavMeshAgent>();
        anim = GetComponentInChildren<Animator>();
        home = transform.position;
        if (route) dailyPoints = route.Points;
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
        if (Input.GetKeyDown(KeyCode.E)) StartEmergency();   // test key

        if (state == State.Normal) DailyLife();
        else if (state == State.Emergency)
        {
            thinkTimer -= Time.deltaTime;
            if (thinkTimer <= 0) { Think(); thinkTimer = 0.5f; }
        }

        if (anim)
        {
            anim.SetFloat("Speed", agent.velocity.magnitude);
            if (hasTalking) anim.SetBool("Talking", partner != null);
        }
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
        state = State.Emergency;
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
            index = (index + 1) % dailyPoints.Length;

            NavMeshPath path = new NavMeshPath();
            if (!p)
                Debug.LogWarning(name + ": a Daily Points box is empty");
            else if (!NavMesh.SamplePosition(p.position, out NavMeshHit near, 3f, NavMesh.AllAreas)
                     || !agent.CalculatePath(near.position, path)
                     || path.status != NavMeshPathStatus.PathComplete)
                Debug.LogWarning(name + ": cannot reach " + p.name + ", put it on the blue road");
            else
            {
                currentPoint = p;
                agent.autoBraking = IsStopPoint();
                travelling = agent.SetDestination(near.position);
                Debug.Log(name + " walking to " + p.name);
                return;
            }
        }

        // no usable route point: wander near the start position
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
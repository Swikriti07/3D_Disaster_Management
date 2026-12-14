using UnityEngine;

public class AnimalMovement : MonoBehaviour
{
    [Header("Movement")]
    public float speed = 0.8f;          // body walking speed
    public float wanderRadius = 3f;     // size of the area it stays in
    public float waitTime = 3f;         // pause between walks
    public float turnSpeed = 5f;
    public float yawOffset = 0f;        // try 90 / -90 / 180 if the model faces the wrong way

    [Header("Ground")]
    public bool snapToGround = true;
    public float groundCheckHeight = 5f;
    public LayerMask groundMask = ~0;

    [Header("Animation")]
    public Animator animator;           // leave empty to auto-find
    public string walkBoolName = "IsWalking";
    public float legSyncSpeed = 1.5f;   // body speed at which the legs look right (tune this)

    [Header("Procedural walk (only used if there is no Animator controller)")]
    public Transform visual;
    public float bobSpeed = 10f;
    public float bobHeight = 0.05f;
    public float swayAngle = 5f;

    private Vector3 startPosition;
    private Vector3 targetPosition;
    private bool isWalking;
    private bool hasWalkParam;

    private Vector3 visualBasePos;
    private Quaternion visualBaseRot;

    void Start()
    {
        startPosition = transform.position;

        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        if (animator != null && animator.runtimeAnimatorController != null)
        {
            animator.applyRootMotion = false;

            foreach (var p in animator.parameters)
            {
                if (p.name == walkBoolName && p.type == AnimatorControllerParameterType.Bool)
                {
                    hasWalkParam = true;
                    break;
                }
            }
        }

        if (!hasWalkParam)
        {
            if (visual == null)
            {
                var skinned = GetComponentInChildren<SkinnedMeshRenderer>();
                if (skinned != null && skinned.rootBone != null)
                    visual = skinned.rootBone;
                else if (transform.childCount > 0)
                    visual = transform.GetChild(transform.childCount - 1);
            }

            if (visual != null)
            {
                visualBasePos = visual.localPosition;
                visualBaseRot = visual.localRotation;
            }
        }

        SyncLegs();
        ChooseNewPosition();
    }

    void Update()
    {
        SyncLegs();

        if (isWalking)
            MoveAndTurn();

        if (!hasWalkParam)
            UpdateProceduralWalk();
    }

    void SyncLegs()
    {
        // Makes the leg animation speed follow the body speed so feet don't slide
        if (hasWalkParam && legSyncSpeed > 0.01f)
            animator.speed = speed / legSyncSpeed;
    }

    void MoveAndTurn()
    {
        Vector3 direction = targetPosition - transform.position;
        direction.y = 0f;

        if (direction.sqrMagnitude > 0.001f)
        {
            Quaternion lookRot = Quaternion.LookRotation(direction) * Quaternion.Euler(0f, yawOffset, 0f);
            transform.rotation = Quaternion.Slerp(transform.rotation, lookRot, turnSpeed * Time.deltaTime);
        }

        Vector3 newPos = Vector3.MoveTowards(transform.position, targetPosition, speed * Time.deltaTime);

        if (snapToGround)
            newPos.y = GetGroundY(newPos);

        transform.position = newPos;

        Vector3 flatDiff = targetPosition - transform.position;
        flatDiff.y = 0f;

        if (flatDiff.magnitude < 0.1f)
        {
            SetWalking(false);
            Invoke(nameof(ChooseNewPosition), waitTime);
        }
    }

    void ChooseNewPosition()
    {
        Vector2 random = Random.insideUnitCircle * wanderRadius;

        targetPosition = new Vector3(
            startPosition.x + random.x,
            transform.position.y,
            startPosition.z + random.y
        );

        SetWalking(true);
    }

    void SetWalking(bool value)
    {
        isWalking = value;

        if (hasWalkParam)
            animator.SetBool(walkBoolName, value);
    }

    float GetGroundY(Vector3 pos)
    {
        Vector3 origin = pos + Vector3.up * groundCheckHeight;

        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, groundCheckHeight * 3f, groundMask, QueryTriggerInteraction.Ignore);
        float bestDist = float.MaxValue;
        float y = pos.y;

        foreach (var hit in hits)
        {
            if (hit.transform == transform || hit.transform.IsChildOf(transform)) continue;
            if (hit.distance < bestDist)
            {
                bestDist = hit.distance;
                y = hit.point.y;
            }
        }

        return y;
    }

    void UpdateProceduralWalk()
    {
        if (visual == null) return;

        if (isWalking)
        {
            float t = Time.time * bobSpeed;
            float bob   = Mathf.Abs(Mathf.Sin(t)) * bobHeight;
            float roll  = Mathf.Sin(t) * swayAngle;
            float pitch = Mathf.Sin(t * 2f) * swayAngle * 0.6f;

            visual.localPosition = visualBasePos + Vector3.up * bob;
            visual.localRotation = visualBaseRot * Quaternion.Euler(pitch, 0f, roll);
        }
        else
        {
            visual.localPosition = Vector3.Lerp(visual.localPosition, visualBasePos, Time.deltaTime * 8f);
            visual.localRotation = Quaternion.Slerp(visual.localRotation, visualBaseRot, Time.deltaTime * 8f);
        }
    }

    void OnDrawGizmosSelected()
    {
        Vector3 center = Application.isPlaying ? startPosition : transform.position;
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(center, wanderRadius);
    }
}
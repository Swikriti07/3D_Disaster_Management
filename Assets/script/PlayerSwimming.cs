using UnityEngine;
using StarterAssets;

[DefaultExecutionOrder(-100)]
[RequireComponent(typeof(CharacterController))]
public class PlayerSwimming : MonoBehaviour
{
    [Header("Swim Settings")]
    public float swimDepthOffset = 1.0f;     // how deep the player sits below the surface
    public float floatSpeed = 4f;            // how fast the player rises or sinks to the surface
    public float swimSpeedMultiplier = 0.5f; // slower movement in water

    public bool isInWater;

    private CharacterController controller;
    private ThirdPersonController tpc;
    private StarterAssetsInputs inputs;
    private Animator animator;

    private float surfaceY;
    private float baseMove, baseSprint, baseGravity, baseJump;
    private int waterContacts;

    // Animator parameter IDs
    private int animSwimming;
    private int animJump;
    private int animFreeFall;
    private int animGrounded;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        tpc = GetComponent<ThirdPersonController>();
        inputs = GetComponent<StarterAssetsInputs>();
        animator = GetComponent<Animator>();

        baseMove = tpc.MoveSpeed;
        baseSprint = tpc.SprintSpeed;
        baseGravity = tpc.Gravity;
        baseJump = tpc.JumpHeight;

        animSwimming = Animator.StringToHash("Swimming");
        animJump = Animator.StringToHash("Jump");
        animFreeFall = Animator.StringToHash("FreeFall");
        animGrounded = Animator.StringToHash("Grounded");
    }

    void OnTriggerEnter(Collider other)
    {
        if (!other.CompareTag("Water")) return;
        waterContacts++;
        surfaceY = other.bounds.max.y;
        if (!isInWater) SetSwimming(true);
    }

    void OnTriggerStay(Collider other)
    {
        if (other.CompareTag("Water"))
            surfaceY = other.bounds.max.y; // follows the water if it rises (flood)
    }

    void OnTriggerExit(Collider other)
    {
        if (!other.CompareTag("Water")) return;
        waterContacts = Mathf.Max(0, waterContacts - 1);
        if (waterContacts == 0) SetSwimming(false);
    }

    void SetSwimming(bool swimming)
    {
        isInWater = swimming;
        tpc.MoveSpeed = swimming ? baseMove * swimSpeedMultiplier : baseMove;
        tpc.SprintSpeed = swimming ? baseSprint * swimSpeedMultiplier : baseSprint;
        tpc.Gravity = swimming ? 0f : baseGravity;
        tpc.JumpHeight = swimming ? 0f : baseJump;

        if (swimming)
            tpc.VerticalVelocity = 0f;

        if (animator != null)
            animator.SetBool(animSwimming, swimming);
    }

    // The player was moved away from the water
    public void LeaveWater()
    {
        waterContacts = 0;
        if (isInWater) SetSwimming(false);
    }

    void Update()
    {
        // no jumping while in water
        if (isInWater && inputs != null) inputs.jump = false;
    }

    void LateUpdate()
    {
        if (!isInWater) return;

        // keep the controller from pushing the player up or down by itself
        tpc.VerticalVelocity = 0f;

        // stop jump / fall animations while swimming
        if (animator != null)
        {
            animator.SetBool(animJump, false);
            animator.SetBool(animFreeFall, false);
            animator.SetBool(animGrounded, true);
        }

        float targetY = surfaceY - swimDepthOffset;

        // start the ray inside the player's own collider so it ignores the player
        Vector3 rayStart = transform.position + Vector3.up * 0.5f;
        if (Physics.Raycast(rayStart, Vector3.down, out RaycastHit hit, 50f,
            ~0, QueryTriggerInteraction.Ignore))
        {
            targetY = Mathf.Max(targetY, hit.point.y);
        }

        Vector3 pos = transform.position;
        pos.y = Mathf.MoveTowards(pos.y, targetY, floatSpeed * Time.deltaTime);
        transform.position = pos;
        Physics.SyncTransforms(); // lets the CharacterController accept the new position
    }
}
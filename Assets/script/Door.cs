using UnityEngine;

public class Door : MonoBehaviour
{
    public Transform hinge;        // empty object placed at the hinge edge
    public float openAngle = 90f;
    public float speed = 100f;
    public KeyCode interactKey = KeyCode.E;

    private bool isOpen = false;
    private bool playerNear = false;
    private float currentAngle = 0f;

    void Update()
    {
        if (playerNear && Input.GetKeyDown(interactKey))
            isOpen = !isOpen;

        float targetAngle = isOpen ? openAngle : 0f;
        float newAngle = Mathf.MoveTowards(currentAngle, targetAngle, speed * Time.deltaTime);
        transform.RotateAround(hinge.position, Vector3.up, newAngle - currentAngle);
        currentAngle = newAngle;
    }

    void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Player")) playerNear = true;
    }

    void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Player")) playerNear = false;
    }
}
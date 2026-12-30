using UnityEngine;

public class Door : MonoBehaviour
{
    public float openAngle = 90f;     // use -90 if it opens the wrong way
    public float speed = 3f;
    public bool isOpen = false;

    private Quaternion closedRot;
    private Quaternion openRot;

    void Start()
    {
        closedRot = transform.localRotation;
        openRot = closedRot * Quaternion.Euler(0, openAngle, 0);
    }

    void Update()
    {
        Quaternion target = isOpen ? openRot : closedRot;
        transform.localRotation = Quaternion.Slerp(transform.localRotation, target, Time.deltaTime * speed);
    }

    void OnMouseDown()
    {
        isOpen = !isOpen;   // click toggles open/close
    }
}
using UnityEngine;

public class FloodHouse : MonoBehaviour
{
    public float collapseRise = 1.5f;   // water rise that destroys this house
    public float sinkDepth = 3f;
    public float collapseTime = 5f;

    Vector3 startPosition;
    Quaternion startRotation, fallenRotation;
    float progress;
    bool collapsing;

    void Start()
    {
        startPosition = transform.position;
        startRotation = transform.rotation;
        fallenRotation = Quaternion.Euler(Random.Range(-20f, 20f), 0,
                                          Random.Range(-20f, 20f)) * startRotation;
    }

    void Update()
    {
        if (FloodWarning.Rise >= collapseRise) collapsing = true;
        if (!collapsing || progress >= 1) return;

        progress = Mathf.Min(1, progress + Time.deltaTime / collapseTime);
        transform.position = startPosition + Vector3.down * sinkDepth * progress;
        transform.rotation = Quaternion.Slerp(startRotation, fallenRotation, progress);
    }
}
using UnityEngine;

public class FloodHouse : MonoBehaviour
{
    public Transform water;          // the water object that rises
    public float touchDepth = 0.3f;  // how far up the house the water must reach
    public float sinkDepth = 3f;
    public float collapseTime = 5f;

    Vector3 startPosition, basePoint;
    Quaternion startRotation, tilt;
    Bounds house;
    Renderer[] waterParts;
    float progress;
    bool collapsing;
    float nextCheck;

    void Start()
    {
        startPosition = transform.position;
        startRotation = transform.rotation;
        tilt = Quaternion.Euler(Random.Range(-20f, 20f), 0, Random.Range(-20f, 20f));

        Renderer[] parts = GetComponentsInChildren<Renderer>();
        if (parts.Length == 0 || !water) { enabled = false; return; }

        house = parts[0].bounds;
        foreach (Renderer r in parts) house.Encapsulate(r.bounds);
        basePoint = new Vector3(house.center.x, house.min.y, house.center.z);

        waterParts = water.GetComponentsInChildren<Renderer>(true);
    }

    void Update()
    {
        if (waterParts == null) { enabled = false; return; }   // nothing to watch, also when switched on again

        // 254 houses: check the slow-moving water about twice a second, not every frame
        if (!collapsing && Time.time >= nextCheck)
        {
            nextCheck = Time.time + Random.Range(0.4f, 0.6f);
            collapsing = WaterTouches();
        }
        if (!collapsing || progress >= 1) return;

        progress = Mathf.Min(1, progress + Time.deltaTime / collapseTime);
        Quaternion lean = Quaternion.Slerp(Quaternion.identity, tilt, progress);
        transform.rotation = lean * startRotation;
        transform.position = basePoint + lean * (startPosition - basePoint)
                             + Vector3.down * sinkDepth * progress;
    }

    // Stands the house up again
    public void ResetToStart()
    {
        if (progress > 0) transform.SetPositionAndRotation(startPosition, startRotation);
        progress = 0;
        collapsing = false;
    }

    bool WaterTouches()
    {
        foreach (Renderer w in waterParts)
        {
            if (!w.enabled || !w.gameObject.activeInHierarchy) continue;
            Bounds b = w.bounds;
            bool overlaps = b.min.x <= house.max.x && b.max.x >= house.min.x &&
                            b.min.z <= house.max.z && b.max.z >= house.min.z;
            if (overlaps && b.max.y >= house.min.y + touchDepth) return true;
        }
        return false;
    }
}
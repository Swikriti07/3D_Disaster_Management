using UnityEngine;

public class FloodController : MonoBehaviour
{
    [Header("References")]
    public RainSystem rain;
    public Transform waterRoot;

    [Tooltip("Other water that belongs to the same river and rises with it.")]
    public Transform[] otherWater = new Transform[0];

    [Header("Flood Settings")]
    public float riseSpeed = 0.05f;

    [Tooltip("How fast the water goes back down after rain stops (units per second).")]
    public float drainSpeed = 0.1f;

    public float maxRise = 3f;

    [Tooltip("Part of riseSpeed in light rain. Almost nothing: the river does not visibly rise.")]
    [Range(0f, 1f)] public float lightRise = 0.02f;

    [Tooltip("Part of riseSpeed in moderate rain. Heavy rain uses all of it.")]
    [Range(0f, 1f)] public float moderateRise = 0.25f;

    private float baseY;
    private float speed;      // metres per second, now
    private float[] otherBase;
    private bool started;

    public float CurrentRise =>
        started ? waterRoot.position.y - baseY : 0f;

    // Every group of river blocks
    public System.Collections.Generic.IEnumerable<Transform> AllRoots
    {
        get
        {
            if (waterRoot) yield return waterRoot;
            foreach (Transform t in otherWater) if (t) yield return t;
        }
    }

    void Start()
    {
        if (waterRoot == null)
        {
            Debug.LogError("Water Root is not assigned!");
            enabled = false;
            return;
        }

        baseY = waterRoot.position.y;
        otherBase = System.Array.ConvertAll(otherWater, t => t ? t.position.y : 0f);
        started = true;
    }

    // Water back to its normal level
    public void ResetToStart()
    {
        speed = 0f;
        if (started) SetLevel(baseY);
    }

    // Moves all of the river by the same amount
    void SetLevel(float y)
    {
        Vector3 position = waterRoot.position;
        position.y = y;
        waterRoot.position = position;
        for (int i = 0; i < otherWater.Length; i++)
        {
            if (!otherWater[i]) continue;
            position = otherWater[i].position;
            position.y = otherBase[i] + y - baseY;
            otherWater[i].position = position;
        }
    }

    // How fast the river rises in this rain, as a part of riseSpeed.
    // The limits are the ones already set on the RainSystem.
    float RisePart(float amount)
    {
        float light = rain.lightRain, heavy = Mathf.Max(light + 0.01f, rain.floodThreshold);
        if (amount <= light) return lightRise * amount / Mathf.Max(light, 0.01f);
        if (amount <= heavy) return Mathf.Lerp(lightRise, moderateRise, (amount - light) / (heavy - light));
        return Mathf.Lerp(moderateRise, 1f, (amount - heavy) / Mathf.Max(1f - heavy, 0.01f));
    }

    void Update()
    {
        if (rain == null) return;

        float rise = CurrentRise;
        float wanted = rain.CurrentRain > 0f ? riseSpeed * RisePart(rain.CurrentRain) : -drainSpeed;

        // Slow down softly just before the highest and the normal level
        wanted = Mathf.Clamp(wanted, -rise / 3f - 0.0005f, (maxRise - rise) / 3f + 0.0005f);

        // The speed itself changes slowly, so the water never starts or stops suddenly
        speed = Mathf.MoveTowards(speed, wanted, riseSpeed * 0.5f * Time.deltaTime);

        // Never go below the normal level or above the max flood level
        SetLevel(baseY + Mathf.Clamp(rise + speed * Time.deltaTime, 0f, maxRise));
    }
}

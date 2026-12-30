using UnityEngine;

public class FloodController : MonoBehaviour
{
    [Header("References")]
    public RainSystem rain;
    public Transform waterRoot;

    [Header("Flood Settings")]
    public float riseSpeed = 0.05f;

    [Tooltip("How fast the water goes back down after rain stops (units per second).")]
    public float drainSpeed = 0.1f;

    public float maxRise = 3f;

    private float baseY;
    private bool started;

    public float CurrentRise =>
        waterRoot.position.y - baseY;

    void Start()
    {
        if (waterRoot == null)
        {
            Debug.LogError("Water Root is not assigned!");
            enabled = false;
            return;
        }

        baseY = waterRoot.position.y;
        started = true;
    }

    // Water back to its normal level
    public void ResetToStart()
    {
        if (!started) return;
        Vector3 position = waterRoot.position;
        position.y = baseY;
        waterRoot.position = position;
    }

    void Update()
    {
        if (rain == null) return;

        float y = waterRoot.position.y;

        if (rain.CurrentRain > 0f)
        {
            // Water rises during rainfall
            y += riseSpeed *
                 rain.CurrentRain *
                 Time.deltaTime;
        }
        else
        {
            // Rain stopped: water drains back to the normal level
            y -= drainSpeed * Time.deltaTime;
        }

        // Never go below the normal level or above the max flood level
        y = Mathf.Clamp(y, baseY, baseY + maxRise);

        Vector3 position = waterRoot.position;
        position.y = y;
        waterRoot.position = position;
    }
}
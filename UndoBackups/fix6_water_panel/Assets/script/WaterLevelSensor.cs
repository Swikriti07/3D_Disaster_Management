
using UnityEngine;

public class WaterLevelSensor : MonoBehaviour
{
    public enum SensorState
    {
        Normal,
        Warning,
        Danger
    }

    [Header("References")]
    public FloodController flood;
    public RainSystem rain;

    [Header("Water Thresholds")]
    public float warningLevel = 0.5f;
    public float dangerLevel = 1.5f;

    [Header("Sensor Reading")]
    public SensorState state = SensorState.Normal;
    public float levelReading;

    public event System.Action<SensorState> OnStateChanged;

    void Update()
    {
        if (flood == null) return;

        // Read current flood height
        levelReading = flood.CurrentRise;

        SensorState newState;

        if (levelReading >= dangerLevel)
        {
            newState = SensorState.Danger;
        }
        else if (levelReading >= warningLevel)
        {
            newState = SensorState.Warning;
        }
        else
        {
            newState = SensorState.Normal;
        }

        // Only update when the state changes
        if (newState != state)
        {
            state = newState;

            OnStateChanged?.Invoke(state);

            Debug.Log(
                "Water Sensor: " + state +
                " (" + levelReading.ToString("F2") + " m)"
            );
        }
    }

    public void ResetToStart()
    {
        levelReading = 0f;
        state = SensorState.Normal;
    }

    void OnGUI()
    {
        GUI.color =
            state == SensorState.Danger ? Color.red :
            state == SensorState.Warning ? Color.yellow :
            Color.green;

        GUI.Label(
            new Rect(15, 15, 450, 25),
            "Water Level: +" +
            levelReading.ToString("F2") +
            " m [" + state + "]"
        );

        GUI.color = Color.white;

        GUI.Label(
            new Rect(15, 40, 450, 25),
            "Rain: " +
            (rain != null && rain.isRaining ? "ON" : "OFF") 
        );
    }
}

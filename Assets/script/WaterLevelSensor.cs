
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

    // A small panel in the corner: level, status in colour and words, and what to do
    void OnGUI()
    {
        if (flood == null || Event.current.type != EventType.Repaint) return;
        HudStyle.BeginPanel();

        Color colour = state == SensorState.Danger ? HudStyle.Danger
                     : state == SensorState.Warning ? HudStyle.Warning : HudStyle.Safe;
        string status = state == SensorState.Danger ? "DANGER"
                      : state == SensorState.Warning ? "WARNING" : "SAFE";
        string advice = FloodWarning.Sounded ? "Siren sounded. Leave the riverside."
                      : state == SensorState.Danger ? "Go to high ground now. Q: siren"
                      : state == SensorState.Warning ? "Move away from the river. Q: siren"
                      : "Water is at a normal level.";

        const float X = 16, Y = 16, W = 292, H = 128;
        HudStyle.Box(new Rect(X, Y, W, H), HudStyle.Panel, 8);
        HudStyle.Box(new Rect(X, Y + 10, 4, H - 20), colour, 2);

        HudStyle.Label(new Rect(X + 18, Y + 10, 160, 20), "WATER LEVEL", 13, HudStyle.Soft, TextAnchor.MiddleLeft, true);
        HudStyle.Box(new Rect(X + W - 104, Y + 10, 90, 22), colour, 11);
        HudStyle.Label(new Rect(X + W - 104, Y + 10, 90, 22), status, 13, new Color(0.05f, 0.06f, 0.08f), TextAnchor.MiddleCenter, true);

        HudStyle.Label(new Rect(X + 18, Y + 32, 150, 36), "+" + levelReading.ToString("F2") + " m", 27, HudStyle.Text, TextAnchor.MiddleLeft, true);
        string rainText = rain == null || !rain.isRaining ? "No rain"
                        : rain.intensity <= rain.lightRain ? "Light rain"
                        : rain.intensity < rain.floodThreshold ? "Moderate rain" : "Heavy rain";
        HudStyle.Label(new Rect(X + W - 134, Y + 40, 120, 22), rainText, 14, HudStyle.Soft, TextAnchor.MiddleRight);

        // the bar runs to the highest flood, with marks where Warning and Danger begin
        float full = Mathf.Max(dangerLevel * 1.2f, flood.maxRise), barX = X + 18, barW = W - 32;
        HudStyle.Box(new Rect(barX, Y + 76, barW, 8), new Color(1, 1, 1, 0.14f), 4);
        float filled = barW * Mathf.Clamp01(levelReading / full);
        if (filled > 1) HudStyle.Box(new Rect(barX, Y + 76, Mathf.Max(8, filled), 8), colour, 4);
        HudStyle.Box(new Rect(barX + barW * warningLevel / full, Y + 72, 2, 16), HudStyle.Warning);
        HudStyle.Box(new Rect(barX + barW * dangerLevel / full, Y + 72, 2, 16), HudStyle.Danger);

        HudStyle.Label(new Rect(X + 18, Y + 94, W - 32, 24), advice, 14, HudStyle.Text);
    }
}

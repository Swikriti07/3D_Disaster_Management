using UnityEngine;

public class SensorIndicator : MonoBehaviour
{
    public WaterLevelSensor sensor;
    public Renderer lamp;
    public Light lampLight; // optional

    void Update()
    {
        Color c = sensor.state == WaterLevelSensor.SensorState.Danger ? Color.red
                : sensor.state == WaterLevelSensor.SensorState.Warning ? Color.yellow
                : Color.green;

        lamp.material.color = c;
        if (lampLight != null) lampLight.color = c;
    }
}
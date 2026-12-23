using UnityEngine;

public class SpeedBreakerZone : MonoBehaviour
{
    public float speedLimit = 4f;

    void OnTriggerEnter(Collider other)
    {
        var bus = other.GetComponentInParent<BusController>();
        if (bus != null) bus.zoneSpeedLimit = speedLimit;
    }

    void OnTriggerExit(Collider other)
    {
        var bus = other.GetComponentInParent<BusController>();
        if (bus != null) bus.zoneSpeedLimit = Mathf.Infinity;
    }
}

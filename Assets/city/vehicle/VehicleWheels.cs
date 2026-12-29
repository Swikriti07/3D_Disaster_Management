using System.Collections.Generic;
using UnityEngine;

// Finds the wheels of a vehicle by name, then makes them roll and steer.
// A wheel can be many loose parts (tyre, rim, disc...): they are grouped into one
// wheel when the game starts. Nothing in the saved scene or the models is changed.
public class VehicleWheels
{
    class Wheel
    {
        public Transform steer, spin;
        public Vector3 centre;      // in the vehicle's own space
        public float radius;        // in metres
        public bool front;
        public readonly List<Renderer> parts = new List<Renderer>();
    }

    readonly List<Wheel> wheels = new List<Wheel>();
    float rolled;

    public int Count { get { return wheels.Count; } }
    public float Bottom { get; private set; }       // lowest point of the tyres, metres from the pivot
    public float FrontZ { get; private set; }       // axles, metres from the pivot
    public float RearZ { get; private set; }
    public float HalfTrack { get; private set; }

    public static bool IsWheel(string name)
    {
        name = name.ToLower();
        return name.Contains("wheel") && !name.Contains("steering");
    }

    public VehicleWheels(Transform vehicle)
    {
        float scale = vehicle.lossyScale.y;
        foreach (Renderer r in vehicle.GetComponentsInChildren<Renderer>())
        {
            if (!IsWheel(r.name)) continue;
            Vector3 c = vehicle.InverseTransformPoint(r.bounds.center);
            Wheel wheel = wheels.Find(w => Mathf.Abs(w.centre.z - c.z) < 0.45f && Mathf.Abs(w.centre.x - c.x) < 0.45f);
            if (wheel == null) wheels.Add(wheel = new Wheel { centre = c });
            wheel.parts.Add(r);
            if (r.bounds.extents.y > wheel.radius)      // the tyre is the biggest part
            {
                wheel.radius = r.bounds.extents.y;
                wheel.centre = c;
            }
        }
        if (wheels.Count == 0) return;

        // a spare wheel on the back door hangs higher than the others
        float lowest = float.MaxValue;
        foreach (Wheel w in wheels) lowest = Mathf.Min(lowest, w.centre.y * scale - w.radius);
        wheels.RemoveAll(w => w.centre.y * scale - w.radius > lowest + 0.25f);
        Bottom = lowest;

        FrontZ = float.MinValue;
        RearZ = float.MaxValue;
        foreach (Wheel w in wheels)
        {
            FrontZ = Mathf.Max(FrontZ, w.centre.z * scale);
            RearZ = Mathf.Min(RearZ, w.centre.z * scale);
            HalfTrack = Mathf.Max(HalfTrack, Mathf.Abs(w.centre.x) * scale);
        }

        foreach (Wheel w in wheels)
        {
            w.front = w.centre.z * scale > (FrontZ + RearZ) / 2f;
            w.steer = NewPivot("Wheel pivot", vehicle, w.centre);
            w.spin = NewPivot("Wheel spin", w.steer, Vector3.zero);
            foreach (Renderer r in w.parts) r.transform.SetParent(w.spin, true);

            SphereCollider tyre = w.steer.gameObject.AddComponent<SphereCollider>();
            tyre.radius = w.radius / scale;
        }
    }

    static Transform NewPivot(string name, Transform parent, Vector3 position)
    {
        Transform t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.localPosition = position;
        t.gameObject.layer = parent.gameObject.layer;
        return t;
    }

    // Turns the wheels by exactly the distance driven, so they never slide
    public void Roll(float distance, float steerAngle)
    {
        rolled += distance;
        foreach (Wheel w in wheels)
        {
            float degrees = rolled / w.radius * Mathf.Rad2Deg % 360f;
            w.spin.localRotation = Quaternion.Euler(degrees, 0f, 0f);
            if (w.front) w.steer.localRotation = Quaternion.Euler(0f, steerAngle, 0f);
        }
    }
}

using System.Collections.Generic;
using UnityEngine;

public class CrossingZone : MonoBehaviour
{
    public static List<CrossingZone> All = new List<CrossingZone>();

    int pedestrianCount;
    public bool IsOccupied => pedestrianCount > 0;

    void OnEnable()  { All.Add(this); }
    void OnDisable() { All.Remove(this); pedestrianCount = 0; }

    void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Player")) pedestrianCount++;
    }

    void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Player")) pedestrianCount = Mathf.Max(0, pedestrianCount - 1);
    }
}
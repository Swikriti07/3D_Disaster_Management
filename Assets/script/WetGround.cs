using UnityEngine;

// The ground gets darker and shiny in the rain, with puddles on level places, and dries slowly afterwards.
// Uses a copy of the terrain's material with the shader "Village/Wet Terrain". The original stays as it is.
public class WetGround : MonoBehaviour
{
    public RainSystem rain;             // the one with the sun
    public float soakSeconds = 40f;     // heavy rain makes dry ground wet in this time
    public float drySeconds = 110f;

    public float Wetness { get; private set; }
    static readonly int Id = Shader.PropertyToID("_GroundWetness"), Sky = Shader.PropertyToID("_GroundSky");

    void Start()
    {
        Set(0);
        Shader wet = Resources.Load<Shader>("WetTerrain");
        if (!wet || !wet.isSupported) { Debug.LogWarning("WetGround: shader WetTerrain is missing"); enabled = false; return; }
        foreach (Terrain t in Terrain.activeTerrains)
            if (t.materialTemplate) t.materialTemplate = new Material(t.materialTemplate) { shader = wet };
    }

    void Update()
    {
        if (!rain || SafeZone.Current != Disaster.Flood) { if (Wetness > 0) Set(0); return; }
        float amount = rain.CurrentRain;
        Set(amount > 0.02f ? Mathf.MoveTowards(Wetness, Mathf.Max(Wetness, Mathf.Clamp01(amount * 1.6f)), amount * 1.6f / soakSeconds * Time.deltaTime)
                           : Mathf.MoveTowards(Wetness, 0, Time.deltaTime / drySeconds));
    }

    void Set(float wetness)
    {
        Wetness = wetness;
        Shader.SetGlobalFloat(Id, wetness);
        Shader.SetGlobalVector(Sky, RenderSettings.fogColor.linear * Mathf.Clamp01(1 - RenderSettings.reflectionIntensity));
    }

    public void ResetToStart() { Set(0); }
    void OnDisable() { Set(0); }
}

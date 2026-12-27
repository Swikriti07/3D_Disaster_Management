using UnityEngine;

public class RainSystem : MonoBehaviour
{
    [Header("References")]
    public ParticleSystem rainParticles;
    public Light sun;                    // your Directional Light
    public GameObject floodSwitch;       // your FloodWarning object

    [Header("Timing (seconds)")]
    public float darkenTime = 12f;       // sky darkens before rain
    public float buildUpTime = 45f;      // light rain -> heavy rain
    public float heavyTime = 60f;
    public float fadeTime = 30f;         // heavy rain -> stopped

    [Header("Rain")]
    public float maxEmission = 5000f;
    [Range(0f, 1f)] public float floodThreshold = 0.6f;

    [Header("Live values")]
    public bool isRaining;
    [Range(0f, 1f)] public float intensity;

    // The flood only receives rain when it is heavy
    public float CurrentRain => intensity >= floodThreshold ? intensity : 0f;

    float timer, darkness, sunStart, ambientStart, exposureStart;
    Color fogColourStart;
    Material sky;
    AudioSource rainSound;               // created by the script

    void Start()
    {
        if (sun) sunStart = sun.intensity;
        ambientStart = RenderSettings.ambientIntensity;
        fogColourStart = RenderSettings.fogColor;

        if (RenderSettings.skybox)
        {
            sky = new Material(RenderSettings.skybox);   // copy, so the asset isn't changed
            RenderSettings.skybox = sky;
            if (sky.HasProperty("_Exposure")) exposureStart = sky.GetFloat("_Exposure");
        }

        SetUpSound();
        SetUpParticles();
    }

    void SetUpSound()
    {
        AudioClip clip = Resources.Load<AudioClip>("rain_loop");
        if (!clip)
        {
            Debug.LogWarning("rain_loop not found in a Resources folder");
            return;
        }

        rainSound = gameObject.AddComponent<AudioSource>();
        rainSound.clip = clip;
        rainSound.loop = true;
        rainSound.playOnAwake = false;
        rainSound.spatialBlend = 0f;     // same volume everywhere
    }

    void SetUpParticles()
    {
        if (!rainParticles) return;

        var main = rainParticles.main;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = 1f;
        main.startSpeed = 0f;
        main.startSize = 0.04f;
        main.startColor = new Color(0.75f, 0.8f, 0.9f, 0.5f);
        main.maxParticles = 10000;

        var shape = rainParticles.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(40f, 1f, 40f);
        shape.rotation = Vector3.zero;

        var velocity = rainParticles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = 2f;       // slight wind
        velocity.y = -22f;
        velocity.z = 0f;

        var look = rainParticles.GetComponent<ParticleSystemRenderer>();
        look.renderMode = ParticleSystemRenderMode.Stretch;
        look.lengthScale = 4f;
        look.velocityScale = 0.03f;

        rainParticles.Stop();
    }

    void Update()
    {
        if (floodSwitch && !floodSwitch.activeInHierarchy) return;
        timer += Time.deltaTime;

        float rainStart = darkenTime;
        float heavyStart = rainStart + buildUpTime;
        float fadeStart = heavyStart + heavyTime;
        float end = fadeStart + fadeTime;

        if (timer < rainStart) intensity = 0f;
        else if (timer < heavyStart) intensity = (timer - rainStart) / buildUpTime;
        else if (timer < fadeStart) intensity = 1f;
        else intensity = Mathf.Clamp01((end - timer) / fadeTime);

        // dark before the rain, bright again after it
        if (timer < fadeStart) darkness = Mathf.Clamp01(timer / darkenTime);
        else darkness = Mathf.Clamp01((end + darkenTime - timer) / (fadeTime + darkenTime));

        isRaining = intensity > 0f;
        UpdateSky();
        UpdateRain();
    }

    void UpdateSky()
    {
        if (sun) sun.intensity = Mathf.Lerp(sunStart, sunStart * 0.25f, darkness);
        RenderSettings.ambientIntensity = Mathf.Lerp(ambientStart, ambientStart * 0.45f, darkness);

        RenderSettings.fog = darkness > 0f;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = Color.Lerp(fogColourStart, new Color(0.25f, 0.28f, 0.32f), darkness);
        RenderSettings.fogDensity = darkness * 0.008f;

        if (sky && sky.HasProperty("_Exposure"))
            sky.SetFloat("_Exposure", Mathf.Lerp(exposureStart, exposureStart * 0.3f, darkness));
    }

    void UpdateRain()
    {
        if (rainSound)
        {
            rainSound.volume = Mathf.Lerp(0.4f, 1f, intensity);
            if (isRaining && !rainSound.isPlaying) rainSound.Play();
            if (!isRaining) rainSound.Stop();
        }
        if (!rainParticles) return;

        if (Camera.main)   // rain follows the camera
        {
            rainParticles.transform.position = Camera.main.transform.position + Vector3.up * 14f;
            rainParticles.transform.rotation = Quaternion.identity;
        }

        var emission = rainParticles.emission;
        emission.rateOverTime = intensity * maxEmission;

        if (isRaining && !rainParticles.isPlaying) rainParticles.Play();
        if (!isRaining && rainParticles.isPlaying)
            rainParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
    }
}
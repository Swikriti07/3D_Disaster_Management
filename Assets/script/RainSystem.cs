using UnityEngine;

public class RainSystem : MonoBehaviour
{
    [Header("References")]
    public ParticleSystem rainParticles;
    public Light sun;                    // your Directional Light
    public GameObject floodSwitch;       // your FloodWarning object

    [Header("Timing (seconds)")]
    public float darkenTime = 12f;       // sky darkens before rain
    public float lightRainTime = 20f;    // light rain only
    public float buildUpTime = 45f;      // light rain -> heavy rain
    public float heavyTime = 60f;
    public float fadeTime = 30f;         // heavy rain -> stopped

    [Header("Rain")]
    public float maxEmission = 5000f;
    [Range(0f, 1f)] public float lightRain = 0.25f;       // intensity at the end of the light rain
    [Range(0f, 1f)] public float floodThreshold = 0.6f;   // from here it is a storm: more thunder

    [Header("Storm look")]
    [Range(0f, 1f)] public float stormSun = 0.3f;        // part of the sunlight left
    [Range(0f, 1f)] public float stormAmbient = 0.85f;
    [Range(0f, 1f)] public float stormReflections = 0.2f; // bright reflections turn people white
    public Color stormSunColour = new Color(0.72f, 0.80f, 0.92f);
    public Color stormFogColour = new Color(0.36f, 0.39f, 0.43f);

    [Header("Sound")]
    [Range(0f, 1f)] public float rainVolume = 1f;
    [Range(0f, 1f)] public float thunderVolume = 0.9f;
    public AudioClip[] thunderClips;     // optional: made automatically if empty

    [Header("Live values")]
    public bool isRaining;
    [Range(0f, 1f)] public float intensity;

    // The water rises in step with this: light rain = slowly, heavy rain = fast
    public float CurrentRain => intensity;

    float timer, darkness, sunStart, ambientStart, exposureStart, reflectionStart, shadowStart;
    float flash, nextThunder = 3f;
    Color fogColourStart, sunColourStart;
    Material sky, clouds;
    Transform cloudDome;
    AudioSource rainSound;               // created by the script
    readonly AudioSource[] thunderSounds = new AudioSource[2];   // two, so claps can overlap
    int nextSound;
    bool started, fogStart;
    FogMode fogModeStart;
    float fogDensityStart;
    RainSystem leader;                   // set when another RainSystem already runs the weather

    void Start()
    {
        // Two of these run in this scene. Only the one with the sun controls the
        // weather, the other copies its rain. Otherwise sky and sound are done twice.
        if (!sun)
            foreach (RainSystem other in FindObjectsOfType<RainSystem>())
                if (other != this && other.sun) leader = other;
        if (leader) return;

        if (sun)
        {
            sunStart = sun.intensity;
            sunColourStart = sun.color;
            shadowStart = sun.shadowStrength;
        }
        ambientStart = RenderSettings.ambientIntensity;
        reflectionStart = RenderSettings.reflectionIntensity;
        fogColourStart = RenderSettings.fogColor;
        fogStart = RenderSettings.fog;
        fogModeStart = RenderSettings.fogMode;
        fogDensityStart = RenderSettings.fogDensity;

        if (RenderSettings.skybox)
        {
            sky = new Material(RenderSettings.skybox);   // copy, so the asset isn't changed
            RenderSettings.skybox = sky;
            if (sky.HasProperty("_Exposure")) exposureStart = sky.GetFloat("_Exposure");
        }

        SetUpClouds();
        SetUpSound();
        SetUpParticles();
        started = true;
    }

    // Clear sky, no rain, and the weather begins from the start next time
    public void ResetToStart()
    {
        intensity = 0f;
        isRaining = false;
        if (!started) return;
        timer = darkness = flash = 0f;
        nextThunder = 3f;
        UpdateSky();
        RenderSettings.fog = fogStart;
        RenderSettings.fogMode = fogModeStart;
        RenderSettings.fogDensity = fogDensityStart;
        if (rainSound) rainSound.Stop();
        foreach (AudioSource s in thunderSounds) if (s) s.Stop();
        if (rainParticles) rainParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    // A large dome around the camera, showing clouds in front of the normal sky
    void SetUpClouds()
    {
        Shader shader = Resources.Load<Shader>("StormClouds");
        if (!shader) return;

        GameObject dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        dome.name = "Storm Clouds";
        Destroy(dome.GetComponent<Collider>());
        clouds = new Material(shader);
        MeshRenderer look = dome.GetComponent<MeshRenderer>();
        look.sharedMaterial = clouds;
        look.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        look.receiveShadows = false;
        cloudDome = dome.transform;
        cloudDome.localScale = Vector3.one * 200f;
        dome.SetActive(false);
    }

    void SetUpSound()
    {
        for (int i = 0; i < thunderSounds.Length; i++)
        {
            thunderSounds[i] = gameObject.AddComponent<AudioSource>();
            thunderSounds[i].playOnAwake = false;
            thunderSounds[i].spatialBlend = 0f;
        }
        if (thunderClips == null || thunderClips.Length == 0)
            thunderClips = new[] { MakeThunder(1), MakeThunder(2), MakeThunder(3) };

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
        rainSound.volume = 0f;
    }

    // A crack followed by a long, deep, rolling rumble
    AudioClip MakeThunder(int seed)
    {
        const int rate = 22050;
        var random = new System.Random(seed);
        float[] samples = new float[rate * 7];

        float[] start = new float[6], power = new float[6];
        for (int k = 0; k < start.Length; k++)
        {
            start[k] = k == 0 ? 0.05f : (float)random.NextDouble() * 2.8f;
            power[k] = k == 0 ? 1f : 0.35f + (float)random.NextDouble() * 0.5f;
        }

        float deep = 0f, soft = 0f, peak = 0.001f;
        for (int i = 0; i < samples.Length; i++)
        {
            float t = (float)i / rate;
            float white = (float)random.NextDouble() * 2f - 1f;
            deep += 0.012f * (white - deep);      // very low sound
            soft += 0.10f * (white - soft);       // a little brighter

            float rumble = 0f;
            for (int k = 0; k < start.Length; k++)
            {
                float age = t - start[k];
                if (age > 0f) rumble += power[k] * Mathf.Min(1f, age * 12f) * Mathf.Exp(-age * 1.1f);
            }
            float crack = t > 0.05f ? Mathf.Exp(-(t - 0.05f) * 7f) : 0f;
            float fadeOut = Mathf.Clamp01((7f - t) / 1.5f);

            samples[i] = (deep * 9f * rumble + soft * 1.3f * crack) * fadeOut;
            peak = Mathf.Max(peak, Mathf.Abs(samples[i]));
        }
        for (int i = 0; i < samples.Length; i++) samples[i] *= 0.95f / peak;

        AudioClip clip = AudioClip.Create("Thunder" + seed, samples.Length, 1, rate, false);
        clip.SetData(samples, 0);
        return clip;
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
        Material drop = Resources.Load<Material>("RainDrop");   // see-through, not solid white
        if (drop) look.sharedMaterial = drop;
        look.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        rainParticles.Stop();
    }

    void Update()
    {
        if (leader)
        {
            intensity = leader.intensity;
            isRaining = leader.isRaining;
            return;
        }
        if (floodSwitch && !floodSwitch.activeInHierarchy) return;
        timer += Time.deltaTime;

        float rainStart = darkenTime;
        float buildStart = rainStart + lightRainTime;
        float heavyStart = buildStart + buildUpTime;
        float fadeStart = heavyStart + heavyTime;
        float end = fadeStart + fadeTime;

        if (timer < rainStart) intensity = 0f;
        else if (timer < buildStart) intensity = lightRain * (timer - rainStart) / lightRainTime;
        else if (timer < heavyStart) intensity = Mathf.Lerp(lightRain, 1f, (timer - buildStart) / buildUpTime);
        else if (timer < fadeStart) intensity = 1f;
        else intensity = Mathf.Clamp01((end - timer) / fadeTime);

        // dark before the rain, bright again after it
        if (timer < fadeStart) darkness = Mathf.Clamp01(timer / darkenTime);
        else darkness = Mathf.Clamp01((end + darkenTime - timer) / (fadeTime + darkenTime));

        isRaining = intensity > 0f;
        UpdateThunder(fadeStart);
        UpdateSky();
        UpdateRain();
    }

    void UpdateThunder(float fadeStart)
    {
        flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 3f);
        if (timer < nextThunder || timer > fadeStart) return;

        // before the rain and in heavy rain it thunders more often
        bool often = !isRaining || intensity >= floodThreshold;
        nextThunder = timer + (often ? Random.Range(4f, 8f) : Random.Range(12f, 20f));

        flash = Random.Range(0.6f, 1f);
        AudioSource thunderSound = thunderSounds[nextSound];
        nextSound = (nextSound + 1) % thunderSounds.Length;
        thunderSound.clip = thunderClips[Random.Range(0, thunderClips.Length)];
        thunderSound.pitch = Random.Range(0.85f, 1.05f);
        thunderSound.volume = thunderVolume * Random.Range(0.75f, 1f);
        thunderSound.PlayDelayed(Random.Range(0.4f, 1.2f));   // light arrives before sound
    }

    void UpdateSky()
    {
        if (sun)
        {
            sun.intensity = sunStart * (Mathf.Lerp(1f, stormSun, darkness) + flash * 0.35f);
            sun.color = Color.Lerp(sunColourStart, stormSunColour, darkness);
            sun.shadowStrength = Mathf.Lerp(shadowStart, shadowStart * 0.45f, darkness);   // soft, cloudy
        }
        RenderSettings.ambientIntensity = Mathf.Lerp(ambientStart, ambientStart * stormAmbient, darkness);
        RenderSettings.reflectionIntensity = Mathf.Lerp(reflectionStart, reflectionStart * stormReflections, darkness);

        RenderSettings.fog = darkness > 0f;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = Color.Lerp(fogColourStart, stormFogColour, darkness);
        RenderSettings.fogDensity = darkness * 0.003f + intensity * 0.005f;   // heavy rain hides the distance

        if (sky && sky.HasProperty("_Exposure"))
            sky.SetFloat("_Exposure", Mathf.Lerp(exposureStart, exposureStart * 0.3f, darkness));

        if (!cloudDome) return;
        cloudDome.gameObject.SetActive(darkness > 0f);
        clouds.SetFloat("_Cover", darkness);
        clouds.SetFloat("_Flash", flash);
        if (Camera.main) cloudDome.position = Camera.main.transform.position;
    }

    void UpdateRain()
    {
        if (rainSound)
        {
            rainSound.volume = rainVolume * intensity;   // light rain = quiet, heavy rain = loud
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
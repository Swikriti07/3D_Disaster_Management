using UnityEngine;

public class FloodWarning : MonoBehaviour
{
    public FloodController flood;           // found automatically if empty
    public Transform[] riverPoints;         // empty objects along the river
    public float warningRise = 0.5f;        // metres above the starting level
    public float villageRange = 100f;       // only people this close to the river
    public float secondsPerMetre = 0.15f;   // further from river = leaves later
    public AudioSource siren;               // optional: made automatically if empty

    public float sirenSeconds = 60f;        // siren switches off after this
    public float longestDelay = 1.5f;         // everybody reacts within this many seconds

    public static float Rise { get; private set; }
    bool sounded, wasHigh;

    void Start()
    {
        Rise = 0;
        if (!flood) flood = FindObjectOfType<FloodController>();
        if (!flood)
        {
            Debug.LogError("FloodWarning: no FloodController in the scene.");
            enabled = false;
            return;
        }

        if (!siren) siren = gameObject.AddComponent<AudioSource>();
        if (!siren.clip) siren.clip = MakeSiren();
        siren.playOnAwake = false;
        siren.loop = true;
        siren.spatialBlend = 0f;   // heard everywhere
    }

    void Update()
    {
        Rise = flood.CurrentRise;

        // Q works at any time during the flood (the menu switches "flood" off otherwise)
        if (!sounded && flood.enabled && Input.GetKeyDown(KeyCode.Q))
            SoundSiren();
        if (Rise >= warningRise) wasHigh = true;

        // Water has drained: stop the siren and allow it again
        if (sounded && wasHigh && Rise < warningRise)
        {
            sounded = wasHigh = false;
            CancelInvoke(nameof(StopSiren));
            StopSiren();
        }
    }

    void SoundSiren()
    {
        sounded = true;
        siren.Play();
        Invoke(nameof(StopSiren), sirenSeconds);

        foreach (SmartNPC npc in FindObjectsOfType<SmartNPC>())
        {
            float distance = DistanceToRiver(npc.transform.position);
            // everyone runs; people near the river react first
            float delay = Mathf.Min(distance * secondsPerMetre * 0.2f, longestDelay);
            npc.Invoke(nameof(SmartNPC.StartEmergency), delay);
        }
        BusController.EvacuateAll(longestDelay);
    }

    // Back to the menu: silent, and Q works again next time
    void OnDisable()
    {
        CancelInvoke();
        if (siren) siren.Stop();
        sounded = wasHigh = false;
        Rise = 0;
    }

    void StopSiren()
    {
        siren.Stop();
        sounded = false;   // Q can be pressed again
    }

    // A rising and falling wail that repeats every 4 seconds
    public static AudioClip MakeSiren()
    {
        int rate = 44100;
        float[] samples = new float[rate * 4];
        double phase = 0;

        for (int i = 0; i < samples.Length; i++)
        {
            float t = (float)i / rate;
            float frequency = 700f - 200f * Mathf.Cos(2f * Mathf.PI * t / 4f);
            phase += 2.0 * System.Math.PI * frequency / rate;
            samples[i] = 0.3f * (float)System.Math.Sin(phase);
        }

        AudioClip clip = AudioClip.Create("Siren", samples.Length, 1, rate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    float DistanceToRiver(Vector3 position)
    {
        float nearest = float.MaxValue;
        foreach (Transform point in riverPoints)
            if (point) nearest = Mathf.Min(nearest, Vector3.Distance(position, point.position));
        return nearest;
    }

    void OnGUI()
    {
        if (Rise < warningRise && !sounded) return;
        string message = sounded ? "Siren sounded: evacuate the riverside!"
                                 : "FLOOD WARNING! Press Q to sound the siren";
        GUI.color = Color.red;
        GUI.Box(new Rect(Screen.width / 2 - 180, 70, 360, 30), message);
    }
}
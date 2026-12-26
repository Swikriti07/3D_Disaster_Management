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

    public static float Rise { get; private set; }
    bool sounded;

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

        if (!sounded && Rise >= warningRise && Input.GetKeyDown(KeyCode.Q))
            SoundSiren();

        // Water has drained: stop the siren and allow it again
        if (sounded && Rise < warningRise)
        {
            sounded = false;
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
            if (distance <= villageRange)
                npc.Invoke(nameof(SmartNPC.StartEmergency), distance * secondsPerMetre);
        }
    }

    void StopSiren()
    {
        siren.Stop();
    }

    // A rising and falling wail that repeats every 4 seconds
    AudioClip MakeSiren()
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
        if (Rise < warningRise) return;
        string message = sounded ? "Siren sounded: evacuate the riverside!"
                                 : "FLOOD WARNING! Press Q to sound the siren";
        GUI.color = Color.red;
        GUI.Box(new Rect(Screen.width / 2 - 180, 70, 360, 30), message);
    }
}
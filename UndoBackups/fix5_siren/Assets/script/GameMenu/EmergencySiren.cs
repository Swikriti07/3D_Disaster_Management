using UnityEngine;

// Q sounds the siren in the Earthquake and Landslide modes.
// (FloodWarning does the same job in the Flood mode.)
public class EmergencySiren : MonoBehaviour
{
    public float sirenSeconds = 60f;
    public float longestDelay = 1.5f;   // everybody reacts within this many seconds

    AudioSource siren;
    float stopTime;

    void Start()
    {
        siren = gameObject.AddComponent<AudioSource>();
        siren.clip = FloodWarning.MakeSiren();
        siren.playOnAwake = false;
        siren.loop = true;
        siren.spatialBlend = 0f;   // heard everywhere
    }

    void Update()
    {
        if (siren.isPlaying)
        {
            if (Time.time > stopTime) siren.Stop();
            return;
        }
        bool active = SafeZone.Current == Disaster.Earthquake || SafeZone.Current == Disaster.Landslide;
        if (active && Input.GetKeyDown(KeyCode.Q)) SoundSiren();
    }

    public void ResetToStart()
    {
        if (siren) siren.Stop();
    }

    void SoundSiren()
    {
        stopTime = Time.time + sirenSeconds;
        siren.Play();
        foreach (SmartNPC npc in FindObjectsOfType<SmartNPC>())
            npc.Invoke(nameof(SmartNPC.StartEmergency), Random.Range(0.1f, longestDelay));
    }

    void OnGUI()
    {
        if (!siren || !siren.isPlaying) return;
        GUI.color = Color.red;
        GUI.Box(new Rect(Screen.width / 2 - 180, 70, 360, 30),
            SafeZone.Current == Disaster.Earthquake
                ? "Siren sounded: go to open ground, away from buildings!"
                : "Siren sounded: move away from the hills!");
    }
}

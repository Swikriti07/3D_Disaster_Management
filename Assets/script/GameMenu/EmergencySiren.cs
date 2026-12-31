using UnityEngine;

// Q sounds the siren in the Earthquake and Landslide modes.
// (FloodWarning does the same job in the Flood mode.)
public class EmergencySiren : MonoBehaviour
{
    public float sirenSeconds = 8f;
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
        BusController.EvacuateAll(longestDelay);
    }

    // Top middle, in the same style as the menu and the controls box
    void OnGUI()
    {
        if (SceneLoader.Busy || !siren || !siren.isPlaying) return;
        const float W = 420, H = 66;
        float x = (HudStyle.BeginPanel() - W) / 2, y = 16;
        HudStyle.Box(new Rect(x, y, W, H), HudStyle.Panel, 8);
        HudStyle.Box(new Rect(x, y + 10, 4, H - 20), HudStyle.Danger);
        HudStyle.Label(new Rect(x + 22, y + 9, W - 40, 20), "SIREN SOUNDED", 13, HudStyle.Danger, TextAnchor.MiddleLeft, true);
        HudStyle.Label(new Rect(x + 22, y + 31, W - 40, 26),
            SafeZone.Current == Disaster.Earthquake
                ? "Go to open ground, away from buildings."
                : "Move away from the hills and steep slopes.",
            17, HudStyle.Text, TextAnchor.MiddleLeft, true);
    }
}

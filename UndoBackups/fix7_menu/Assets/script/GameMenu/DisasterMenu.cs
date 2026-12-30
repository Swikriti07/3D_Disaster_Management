using UnityEngine;
using UnityEngine.SceneManagement;

public class DisasterMenu : MonoBehaviour
{
    public Transform player;              // PlayerArmature
    public Transform villagePoint;        // flood start
    public Transform cityPoint;           // earthquake start
    public Transform hillPoint;           // landslide start
    public GameObject floodObjects;       // your FloodWarning object

    [Header("Separate scenes (leave empty to stay in this scene)")]
    public string villageScene = "";      // flood and landslide
    public string cityScene = "";         // earthquake
    public string menuScene = "";         // where Back goes

    static string pending = "";           // chosen in another scene, starts after loading
    bool loading;
    Vector3 playerStart;
    Quaternion playerTurn;
    bool menuOpen = true, showHelp = true, resetting;
    string chosen = "";

    void Awake()
    {
        SetFlood(false);                  // flood is off until chosen
    }

    void Start()
    {
        if (floodObjects) floodObjects.SetActive(false);
        if (player) { playerStart = player.position; playerTurn = player.rotation; }
        Time.timeScale = 0;               // pause while choosing
        DynamicGI.UpdateEnvironment();    // light from the sky: without it shadows are black after a scene change

        string start = pending;
        pending = "";
        if (start != "" && IsHere(SceneFor(start))) Choose(start, SpawnFor(start));
    }

    string SceneFor(string disaster) { return disaster == "Earthquake" ? cityScene : villageScene; }

    Transform SpawnFor(string disaster)
    {
        return disaster == "Earthquake" ? cityPoint : disaster == "Landslide" ? hillPoint : villagePoint;
    }

    static bool IsHere(string scene)
    {
        return string.IsNullOrEmpty(scene) || SceneManager.GetActiveScene().name == scene;
    }

    // Single mode: the old scene is unloaded, so village and city are never both in memory
    void Load(string scene)
    {
        loading = true;
        SceneLoader.Load(scene, pending == "" ? "Loading" : "Loading " + pending.ToLower() + " scenario");
    }

    void Update()
    {
        if (menuOpen)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            return;
        }
        if (Input.GetKeyDown(KeyCode.H)) showHelp = !showHelp;
        if (Input.GetKeyDown(KeyCode.M) || Input.GetKeyDown(KeyCode.Escape)) BackToMenu();
    }

    void BackToMenu()
    {
        if (loading) return;
        pending = "";
        if (!string.IsNullOrEmpty(menuScene)) { Load(menuScene); return; }

        // The menu shows in this very frame. Everything is then put back where it started,
        // which takes a moment instead of the many seconds of loading the scene again.
        menuOpen = true;
        chosen = "";
        Time.timeScale = 0;
        StartCoroutine(PutBack());
    }

    System.Collections.IEnumerator PutBack()
    {
        resetting = true;
        yield return null;                 // the menu is on the screen now
        foreach (EmergencySiren s in FindObjectsOfType<EmergencySiren>(true)) s.ResetToStart();
        foreach (FloodController f in FindObjectsOfType<FloodController>(true)) f.ResetToStart();
        foreach (FloodHouse h in FindObjectsOfType<FloodHouse>(true)) h.ResetToStart();
        foreach (RainSystem r in FindObjectsOfType<RainSystem>(true)) r.ResetToStart();
        foreach (WaterLevelSensor s in FindObjectsOfType<WaterLevelSensor>(true)) s.ResetToStart();
        SetFlood(false);
        if (floodObjects) floodObjects.SetActive(false);
        SafeZone.ResetToStart();
        yield return null;
        foreach (BusController v in BusController.AllVehicles.ToArray()) v.ResetToStart();
        foreach (SmartNPC n in SmartNPC.All.ToArray()) n.ResetToStart();
        if (player)
        {
            MovePlayer(playerStart);
            player.rotation = playerTurn;
            PlayerSwimming swim = player.GetComponent<PlayerSwimming>();
            if (swim) swim.LeaveWater();
        }
        resetting = false;
    }

    void MovePlayer(Vector3 to)
    {
        CharacterController body = player.GetComponent<CharacterController>();
        if (body) body.enabled = false;   // otherwise the move is ignored
        player.position = to;
        if (body) body.enabled = true;
    }

    // Turns every flood script on or off
    void SetFlood(bool on)
    {
        foreach (RainSystem r in FindObjectsOfType<RainSystem>(true))
        {
            r.enabled = on;
            if (!on && r.rainParticles)
                r.rainParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        foreach (FloodController f in FindObjectsOfType<FloodController>(true)) f.enabled = on;
        foreach (WaterLevelSensor s in FindObjectsOfType<WaterLevelSensor>(true)) s.enabled = on;
        foreach (FloodHouse h in FindObjectsOfType<FloodHouse>(true)) h.enabled = on;
    }

    void Choose(string disaster, Transform spawn)
    {
        if (loading || resetting) return;
        if (!IsHere(SceneFor(disaster)))
        {
            pending = disaster;
            Load(SceneFor(disaster));
            return;
        }

        chosen = disaster;
        System.Enum.TryParse(disaster, out SafeZone.Current);   // people pick safe zones for this
        menuOpen = false;
        Time.timeScale = 1;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        if (floodObjects) floodObjects.SetActive(disaster == "Flood");
        SetFlood(disaster == "Flood");
        if (!player || !spawn) return;

        MovePlayer(spawn.position);
    }

    GUIStyle quake, slide, flood, exit, title, panel;

    // Draws a wooden sign with a dark edge and four screws
    Texture2D Plank(Color colour, int w, int h)
    {
        Texture2D t = new Texture2D(w, h);
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                Color c = colour;
                if (Mathf.Sin(y * 0.45f + Mathf.Sin(x * 0.03f) * 3f) > 0.93f) c *= 0.9f;
                if (y < 10 || x < 4 || x > w - 5 || y > h - 4) c = colour * 0.6f;

                Vector2 screw = new Vector2(x < w / 2 ? 18 : w - 19, y < h / 2 ? 24 : h - 17);
                if (Vector2.Distance(new Vector2(x, y), screw) < 6) c = new Color(0.25f, 0.25f, 0.28f);

                c.a = 1;
                t.SetPixel(x, y, c);
            }
        t.Apply();
        return t;
    }

    GUIStyle Sign(Color colour, int w, int h, int fontSize)
    {
        GUIStyle style = new GUIStyle(GUI.skin.box);
        style.normal.background = Plank(colour, w, h);
        style.hover.background = Plank(Color.Lerp(colour, Color.white, 0.25f), w, h);
        style.active.background = style.normal.background;
        style.normal.textColor = style.hover.textColor = style.active.textColor = Color.white;
        style.border = new RectOffset(0, 0, 0, 0);
        style.alignment = TextAnchor.MiddleCenter;
        style.fontStyle = FontStyle.Bold;
        style.fontSize = fontSize;
        return style;
    }

    void MakeStyles()
    {
        if (title != null) return;    // only build them once
        title = Sign(new Color(0.45f, 0.26f, 0.12f), 520, 80, 36);
        quake = Sign(new Color(0.86f, 0.45f, 0.18f), 440, 90, 38);
        slide = Sign(new Color(0.38f, 0.60f, 0.22f), 440, 90, 38);
        flood = Sign(new Color(0.16f, 0.50f, 0.80f), 440, 90, 38);
        exit  = Sign(new Color(0.75f, 0.22f, 0.18f), 260, 70, 30);
        panel = Sign(new Color(0.40f, 0.23f, 0.11f), 380, 300, 24);
    }

    void OnGUI()
    {
        MakeStyles();
        float scale = Screen.height / 720f;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
        float width = Screen.width / scale;
        float mid = width / 2;

        if (loading || SceneLoader.Busy) return;     // SceneLoader draws the progress bar

        if (menuOpen)
        {
            GUI.Box(new Rect(mid - 260, 80, 520, 80), "CHOOSE A DISASTER", title);
            if (GUI.Button(new Rect(mid - 220, 190, 440, 90), "EARTHQUAKE", quake)) Choose("Earthquake", cityPoint);
            if (GUI.Button(new Rect(mid - 220, 300, 440, 90), "LANDSLIDE", slide)) Choose("Landslide", hillPoint);
            if (GUI.Button(new Rect(mid - 220, 410, 440, 90), "FLOOD", flood)) Choose("Flood", villagePoint);
            if (GUI.Button(new Rect(mid - 130, 530, 260, 70), "EXIT", exit)) Application.Quit();
            return;
        }

        if (GUI.Button(new Rect(width - 280, 630, 260, 70), "BACK  (M)", exit)) BackToMenu();

        if (showHelp)
        {
            string text = chosen.ToUpper() + " CONTROLS\n\nW A S D  -  Move\nShift  -  Run\n";
            text += "Q  -  Siren\n";
            text += "H  -  Hide / Show\nM  -  Menu";
            GUI.Box(new Rect(width - 400, 20, 380, 300), text, panel);
        }
    }
}
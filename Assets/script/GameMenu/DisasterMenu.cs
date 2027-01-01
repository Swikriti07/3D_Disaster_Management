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
    bool menuOpen = true, showHelp = true, resetting, mouseFree;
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
            if (!mouseFree || Cursor.lockState != CursorLockMode.None) ShowMouse(true);
            return;
        }
        // holding Alt shows the mouse, so that Back can be clicked while playing
        bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        if (alt != mouseFree) ShowMouse(alt);
        if (Input.GetKeyDown(KeyCode.H)) showHelp = !showHelp;
        if (Input.GetKeyDown(KeyCode.Escape) && DamageReport.EndTour()) return;     // Esc ends the tour of the houses first
        if (Input.GetKeyDown(KeyCode.M) || Input.GetKeyDown(KeyCode.Escape)) BackToMenu();
    }

    void ShowMouse(bool show)
    {
        mouseFree = show;
        Cursor.lockState = show ? CursorLockMode.None : CursorLockMode.Locked;
        Cursor.visible = show;
        StarterAssets.StarterAssetsInputs input = player ? player.GetComponent<StarterAssets.StarterAssetsInputs>() : null;
        if (!input) return;
        input.cursorInputForLook = !show;          // the view stands still while pointing
        if (show) input.look = Vector2.zero;
    }

    void BackToMenu()
    {
        if (loading) return;
        DamageReport.EndTour(true);
        pending = "";
        if (!string.IsNullOrEmpty(menuScene)) { Load(menuScene); return; }

        // The menu shows in this very frame. Everything is then put back where it started,
        // which takes a moment instead of the many seconds of loading the scene again.
        menuOpen = true;
        chosen = "";
        System.Array.Clear(lit, 0, lit.Length);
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
        foreach (FloodDebris d in FindObjectsOfType<FloodDebris>(true)) d.ResetToStart();
        foreach (BreakableHouse b in FindObjectsOfType<BreakableHouse>(true)) b.ResetToStart();
        foreach (FloodRescue r in FindObjectsOfType<FloodRescue>(true)) r.ResetToStart();
        foreach (FloodPeople p in FindObjectsOfType<FloodPeople>(true)) p.ResetToStart();
        foreach (RainSystem r in FindObjectsOfType<RainSystem>(true)) r.ResetToStart();
        foreach (WetGround g in FindObjectsOfType<WetGround>(true)) g.ResetToStart();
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
        foreach (FloodDebris d in FindObjectsOfType<FloodDebris>(true)) d.enabled = on;
        foreach (BreakableHouse b in FindObjectsOfType<BreakableHouse>(true)) b.enabled = on;
        foreach (FloodPeople p in FindObjectsOfType<FloodPeople>(true)) p.enabled = on;
        foreach (FloodWarning w in FindObjectsOfType<FloodWarning>(true)) w.enabled = on;   // off = siren silent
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
        System.Array.Clear(lit, 0, lit.Length);
        Time.timeScale = 1;
        ShowMouse(false);

        if (floodObjects) floodObjects.SetActive(disaster == "Flood");
        SetFlood(disaster == "Flood");
        if (!player || !spawn) return;

        MovePlayer(spawn.position);
    }

    // ---------- What is drawn ----------
    readonly string[] names = { "Earthquake", "Landslide", "Flood" };
    readonly string[] texts =
    {
        "City. Sound the siren and lead people to open ground, away from buildings.",
        "Hillside village. Warn residents and move them away from the steep slopes.",
        "Riverside village. Watch the water level rise in heavy rain and evacuate in time."
    };
    readonly float[] lit = new float[5];      // how far each hover effect is: 3 cards, Exit, Back
    Texture2D[] pictures;
    Texture2D background;

    // Moves the hover effect smoothly, also while the game is paused
    float Hover(int i, Rect area, bool allowed = true)
    {
        if (Event.current.type == EventType.Repaint)
            lit[i] = Mathf.MoveTowards(lit[i], allowed && area.Contains(Event.current.mousePosition) ? 1 : 0,
                                       Time.unscaledDeltaTime * 6f);
        return Mathf.SmoothStep(0, 1, lit[i]);
    }

    void OnGUI()
    {
        if (loading || SceneLoader.Busy) return;     // SceneLoader draws the progress bar
        float width = menuOpen ? HudStyle.Begin() : HudStyle.BeginPanel();
        if (menuOpen) DrawMenu(width);
        else DrawControls(width);
    }

    void DrawMenu(float width)
    {
        if (pictures == null)
        {
            pictures = System.Array.ConvertAll(names, n => Resources.Load<Texture2D>("Menu/" + n.ToLower()));
            background = Resources.Load<Texture2D>("Menu/background");
        }
        HudStyle.Box(new Rect(0, 0, width, 720), new Color(0.05f, 0.06f, 0.08f));
        if (background) GUI.DrawTexture(new Rect(0, 0, width, 720), background, ScaleMode.ScaleAndCrop);

        float all = Mathf.Min(1120, width - 48), left = (width - all) / 2;
        const float Gap = 26, Height = 424;
        float card = (all - 2 * Gap) / 3;

        HudStyle.Label(new Rect(left, 56, all, 46), "Disaster Simulation", 34, HudStyle.Text, TextAnchor.MiddleLeft, true);
        HudStyle.Label(new Rect(left, 106, all, 28), "Choose a scenario", 17, HudStyle.Soft);

        for (int i = 0; i < names.Length; i++)
        {
            Rect place = new Rect(left + i * (card + Gap), 168, card, Height);
            float on = Hover(i, place);
            Rect a = place;
            a.y -= 6 * on;

            HudStyle.Box(a, new Color(0.05f, 0.07f, 0.09f, 0.92f), 8);
            if (pictures[i])
            {
                float shade = Mathf.Lerp(0.62f, 1f, on);
                Rect view = new Rect(a.x, a.y, a.width, 200);
                // show the middle of the picture when the card is narrower than it
                float part = Mathf.Min(1, view.width / view.height * pictures[i].height / pictures[i].width);
                GUI.color = new Color(shade, shade, shade);
                GUI.DrawTextureWithTexCoords(view, pictures[i], new Rect((1 - part) / 2, 0, part, 1));
                GUI.color = Color.white;
            }
            HudStyle.Outline(a, Color.Lerp(new Color(1, 1, 1, 0.12f), HudStyle.Accent, on), 8, 1 + on);
            HudStyle.Label(new Rect(a.x + 22, a.y + 216, card - 44, 32), names[i], 23, HudStyle.Text, TextAnchor.MiddleLeft, true);
            HudStyle.Label(new Rect(a.x + 22, a.y + 254, card - 44, 84), texts[i], 15, HudStyle.Soft, TextAnchor.UpperLeft, false, true);
            HudStyle.Button(new Rect(a.x + 22, a.y + 352, 84, 40), "Start", on, HudStyle.Accent);

            if (GUI.Button(place, GUIContent.none, GUIStyle.none)) Choose(names[i], SpawnFor(names[i]));
        }

        HudStyle.Label(new Rect(left, 644, all - 120, 40), "In a scenario: Q siren, H controls, Esc back to this menu", 15, HudStyle.Soft);
        Rect exit = new Rect(left + all - 90, 644, 90, 40);
        HudStyle.Button(exit, "Exit", Hover(3, exit), HudStyle.Danger);
        if (GUI.Button(exit, GUIContent.none, GUIStyle.none)) Quit();
    }

    void DrawControls(float width)
    {
        Rect back = new Rect(width - 136, HudStyle.Height - 56, 120, 40);
        HudStyle.Box(back, HudStyle.Panel, 5);
        HudStyle.Button(back, "Back  (Esc)", Hover(4, back, mouseFree), HudStyle.Accent);
        if (GUI.Button(back, GUIContent.none, GUIStyle.none)) { BackToMenu(); return; }
        if (!showHelp) return;

        bool flood = chosen == "Flood";
        string[] keys = flood ? floodKeys : this.keys, actions = flood ? floodActions : this.actions;
        const float W = 232, Row = 25;
        float x = width - W - 16, y = 16;
        HudStyle.Box(new Rect(x, y, W, 52 + keys.Length * Row), HudStyle.Panel, 8);
        HudStyle.Label(new Rect(x + 18, y + 10, W - 36, 24), chosen.ToUpper() + " CONTROLS", 13, HudStyle.Soft, TextAnchor.MiddleLeft, true);
        for (int i = 0; i < keys.Length; i++)
        {
            float at = y + 40 + i * Row;
            HudStyle.Label(new Rect(x + 18, at, 80, Row), keys[i], 14, HudStyle.Accent, TextAnchor.MiddleLeft, true);
            HudStyle.Label(new Rect(x + 98, at, W - 110, Row), actions[i], 14, HudStyle.Text);
        }
    }

    readonly string[] keys = { "W A S D", "Shift", "Q", "H", "Hold Alt", "Esc or M" };
    readonly string[] floodKeys = { "W A S D", "Shift", "Q", "G  /  I", "R", "1  2  3", "H", "Hold Alt", "Esc or M" };
    readonly string[] floodActions = { "Move", "Run", "Siren", "Go / ignore a call", "Rescue / throw rope", "Reply", "Show or hide this", "Mouse: click a box", "Back to the menu" };
    readonly string[] actions = { "Move", "Run", "Siren", "Show or hide this", "Show the mouse", "Back to the menu" };

    void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;     // in the Editor, Exit ends Play mode
#else
        Application.Quit();
#endif
    }
}

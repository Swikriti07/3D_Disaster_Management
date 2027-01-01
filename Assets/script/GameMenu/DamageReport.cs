using System.Collections.Generic;
using Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

// What the flood has done so far, as the boxes of an inventory. Shown only in the Flood mode, top middle.
// The numbers belong to BreakableHouse and FloodPeople, which count everything once
// and go back to zero with the Back button.
// A click on one of the house boxes flies the camera past those houses. The flood goes on meanwhile.
[DefaultExecutionOrder(-50)]
public class DamageReport : MonoBehaviour
{
    public float secondsPerHouse = 2f;
    public float flySeconds = 0.8f;

    static DamageReport tour;                   // the one that is on a tour now
    public static bool Touring { get { return tour; } }

    // Esc and the menu call this. Returns false if there was no tour.
    public static bool EndTour(bool atOnce = false)
    {
        if (!tour) return false;
        if (atOnce) tour.Finish(); else tour.FlyBack();
        return true;
    }

    enum Step { Fly, Look, Back }
    Step step;
    bool destroyed, clickUsed;
    int number, total;
    float time;
    readonly HashSet<BreakableHouse> seen = new HashSet<BreakableHouse>();
    BreakableHouse house;

    Camera view;
    CinemachineBrain brain;                     // moves the camera behind the player; off during a tour
    PlayerInput keys;
    StarterAssets.StarterAssetsInputs input;
    Vector3 from, to, home;
    Quaternion fromTurn, toTurn, homeTurn;

    readonly List<Renderer> lit = new List<Renderer>();
    readonly List<MaterialPropertyBlock> before = new List<MaterialPropertyBlock>();   // one for each lit material
    MaterialPropertyBlock block;
    static readonly int BaseColour = Shader.PropertyToID("_BaseColor"), Colour = Shader.PropertyToID("_Color");
    readonly float[] hover = new float[2];

    static bool Active { get { return SafeZone.Current == Disaster.Flood && Time.timeScale > 0 && !SceneLoader.Busy; } }   // time stands still in the menu

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Clear() { tour = null; }

    void OnDisable() { if (tour == this) Finish(); }

    // ---------- The tour ----------
    void Update()
    {
        if (Input.GetMouseButtonDown(0)) clickUsed = false;
        if (tour != this) return;
        if (!Active || !view) { Finish(); return; }
        if (Input.GetMouseButtonDown(0)) { clickUsed = true; FlyBack(); }      // the same click must not start a new tour
    }

    void StartTour(bool showDestroyed)
    {
        if (Touring || !Active) return;
        destroyed = showDestroyed;
        seen.Clear();
        number = 0;
        view = Camera.main;
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (!view || !player || !Next()) return;

        tour = this;
        brain = view.GetComponent<CinemachineBrain>();
        if (brain) brain.enabled = false;
        home = view.transform.position;
        homeTurn = view.transform.rotation;
        // the player stands still, or floats, and does not walk into the water unseen
        keys = player.GetComponent<PlayerInput>();
        input = player.GetComponent<StarterAssets.StarterAssetsInputs>();
        if (keys) keys.DeactivateInput();
        if (input) { input.move = input.look = Vector2.zero; input.jump = input.sprint = false; }
    }

    // The nearest house not shown yet. The list is alive: a house that falls meanwhile joins or leaves it.
    bool Next()
    {
        BreakableHouse best = null;
        int left = 0;
        foreach (BreakableHouse h in BreakableHouse.All)
        {
            if (seen.Contains(h) || !(destroyed ? h.IsDestroyed : h.IsDamaged)) continue;
            left++;
            if (!best || Flat(h.Area.center - view.transform.position) < Flat(best.Area.center - view.transform.position)) best = h;
        }
        if (!best) return false;
        house = best;
        seen.Add(best);
        number++;
        total = number - 1 + left;
        FindView(best);
        Go(Step.Fly);
        return true;
    }

    void Go(Step next)
    {
        step = next;
        time = 0;
        from = view.transform.position;
        fromTurn = view.transform.rotation;
    }

    void FlyBack()
    {
        if (step == Step.Back) return;
        Unlight();
        house = null;
        to = home;
        toTurn = homeTurn;
        Go(Step.Back);
    }

    // The camera belongs to the player again
    void Finish()
    {
        Unlight();
        tour = null;
        house = null;
        if (view) view.transform.SetPositionAndRotation(home, homeTurn);
        if (brain) brain.enabled = true;
        if (keys) keys.ActivateInput();                 // keys that are still held work at once
    }

    void LateUpdate()
    {
        if (tour != this || !view) return;
        time += Time.deltaTime;
        if (step == Step.Look)
        {
            Light();
            if (time >= secondsPerHouse) { Unlight(); if (!Next()) FlyBack(); }
            return;
        }
        float t = Mathf.Clamp01(time / flySeconds), s = Mathf.SmoothStep(0, 1, t);
        Vector3 at = Vector3.Lerp(from, to, s);
        at.y += Mathf.Sin(s * Mathf.PI) * Mathf.Min(14f, Flat(to - from) * 0.15f);      // over the roofs
        view.transform.SetPositionAndRotation(at, Quaternion.Slerp(fromTurn, toTurn, s));
        if (t < 1) return;
        if (step == Step.Back) { Finish(); return; }
        Go(Step.Look);
        Light();
    }

    // A place around the house from where nothing hides it
    void FindView(BreakableHouse h)
    {
        Bounds area = h.Area;
        Vector3 aim = area.center;
        if (destroyed) aim.y = area.min.y + area.size.y * 0.25f;                        // the rubble lies low
        float distance = area.extents.magnitude / Mathf.Sin(view.fieldOfView * 0.5f * Mathf.Deg2Rad) * 0.95f;

        // leaves and roofs hide a house even without a collider
        List<Bounds> things = new List<Bounds>();
        foreach (Renderer r in FindObjectsOfType<Renderer>())
        {
            if (!r.enabled || r is ParticleSystemRenderer || r.transform.IsChildOf(h.transform)) continue;
            Bounds b = r.bounds;
            if (b.size.y < 1.5f || Mathf.Max(b.size.x, b.size.z) > 30f || area.Contains(b.center)) continue;
            if (Flat(b.center - aim) < distance + 6f) things.Add(b);
        }
        Vector3[] marks = { aim, aim + new Vector3(area.extents.x, 0, area.extents.z) * 0.8f, aim - new Vector3(area.extents.x, 0, area.extents.z) * 0.8f,
                            aim + new Vector3(-area.extents.x, 0, area.extents.z) * 0.8f, aim + new Vector3(area.extents.x, 0, -area.extents.z) * 0.8f };
        Vector3 come = view.transform.position - aim;
        Vector3 broken = destroyed ? Vector3.zero : h.BrokenSide();
        float least = float.MaxValue;
        for (int up = 0; up < 3; up++)
            for (int i = 0; i < 16; i++)
            {
                Vector3 way = Quaternion.Euler(-(20 + up * 14), i * 22.5f, 0) * Vector3.forward;
                Vector3 p = aim + way * distance;
                Terrain land = Terrain.activeTerrain;
                if (land) p.y = Mathf.Max(p.y, land.SampleHeight(p) + land.transform.position.y + 3f);
                float cost = up * 1.5f + Vector3.Angle(new Vector3(way.x, 0, way.z), new Vector3(come.x, 0, come.z)) / 180f;
                if (broken != Vector3.zero) cost += Vector3.Angle(new Vector3(way.x, 0, way.z), broken) / 180f * 9f;      // show the damage
                if (Physics.CheckSphere(p, 1f, ~0, QueryTriggerInteraction.Ignore)) cost += 20;
                foreach (Vector3 m in marks)
                {
                    Ray ray = new Ray(p, m - p);
                    float far = Vector3.Distance(p, m), hit;
                    foreach (Bounds b in things)
                        if (b.Contains(p)) { cost += 4; break; }
                        else if (b.IntersectRay(ray, out hit) && hit < far) { cost += 1.5f; break; }
                }
                if (cost >= least) continue;
                least = cost;
                to = p;
                toTurn = Quaternion.LookRotation(aim - p);
            }
    }

    static float Flat(Vector3 v) { v.y = 0; return v.magnitude; }

    // ---------- Highlight ----------
    Color Mark { get { return destroyed ? DestroyedColour : DamagedColour; } }

    // Tints the house with a slow pulse. Its materials stay as they are.
    void Light()
    {
        if (block == null) block = new MaterialPropertyBlock();
        if (lit.Count == 0)
        {
            house.Visible(lit);
            foreach (Renderer r in lit)
                for (int i = 0; i < r.sharedMaterials.Length; i++)
                {
                    MaterialPropertyBlock old = new MaterialPropertyBlock();
                    r.GetPropertyBlock(old, i);
                    before.Add(old);
                }
        }
        float strength = 0.27f + 0.14f * Mathf.Sin(time * 6f);
        int k = 0;
        foreach (Renderer r in lit)
        {
            if (!r) continue;
            Material[] all = r.sharedMaterials;
            for (int i = 0; i < all.Length; i++, k++)
            {
                if (!all[i]) continue;
                int id = all[i].HasProperty(BaseColour) ? BaseColour : Colour;
                if (!all[i].HasProperty(id)) continue;
                Color own = all[i].GetColor(id), c = Color.Lerp(own, Mark * 1.7f, strength);
                c.a = own.a;
                block.Clear();
                block.SetColor(id, c);
                r.SetPropertyBlock(block, i);
            }
        }
    }

    void Unlight()
    {
        int k = 0;
        foreach (Renderer r in lit)
        {
            if (!r) continue;
            for (int i = 0; i < r.sharedMaterials.Length && k < before.Count; i++, k++)
                r.SetPropertyBlock(before[k].isEmpty ? null : before[k], i);
        }
        lit.Clear();
        before.Clear();
    }

    // ---------- What is drawn ----------
    const float Slot = 88, High = 54, Gap = 5, Top = 12;
    public const float Bottom = Top + High + 2 * Gap;       // other panels at the top start below this

    // Bright and easy to tell apart
    static readonly Color DamagedColour = new Color(1f, 0.80f, 0.10f);
    static readonly Color DestroyedColour = new Color(1f, 0.33f, 0.30f);
    static readonly Color SweptColour = new Color(0.25f, 0.80f, 1f);

    void OnGUI()
    {
        if (!Active) return;
        float width = HudStyle.BeginPanel();

        float all = 3 * Slot + 4 * Gap, x = (width - all) / 2;
        HudStyle.Box(new Rect(x, Top, all, Bottom - Top), HudStyle.Panel, 7);
        HudStyle.Outline(new Rect(x, Top, all, Bottom - Top), HudStyle.Edge, 7);
        x += Gap;
        HouseSlot(0, x, "Damaged", HudIcons.HouseDamaged, BreakableHouse.HousesDamaged, DamagedColour);
        HouseSlot(1, x + Slot + Gap, "Destroyed", HudIcons.HouseDestroyed, BreakableHouse.HousesDestroyed, DestroyedColour);
        DrawSlot(new Rect(x + 2 * (Slot + Gap), Top + Gap, Slot, High), "Swept away", HudIcons.PersonSwept, FloodPeople.PeopleSweptAway, SweptColour, 0);

        if (tour == this)
        {
            if (step == Step.Look) DrawFrame(width);
            DrawTour(width);
        }
    }

    void HouseSlot(int i, float x, string name, Texture2D icon, int number, Color colour)
    {
        Rect slot = new Rect(x, Top + Gap, Slot, High);
        bool free = Cursor.lockState != CursorLockMode.Locked && number > 0 && !Touring;
        if (Event.current.type == EventType.Repaint)
            hover[i] = Mathf.MoveTowards(hover[i], free && slot.Contains(Event.current.mousePosition) ? 1 : 0, Time.unscaledDeltaTime * 6f);
        DrawSlot(slot, name, icon, number, colour, hover[i]);
        if (GUI.Button(slot, GUIContent.none, GUIStyle.none) && free && !clickUsed) StartTour(i == 1);
    }

    // One box of the inventory: picture and number, with a short name below
    static void DrawSlot(Rect a, string name, Texture2D icon, int number, Color colour, float on)
    {
        bool any = number > 0;
        HudStyle.Box(a, new Color(0.13f, 0.16f, 0.20f, 0.95f), 5);
        HudStyle.Box(a, new Color(colour.r, colour.g, colour.b, (any ? 0.20f : 0.07f) + 0.18f * on), 5);
        HudStyle.Outline(a, Color.Lerp(new Color(colour.r, colour.g, colour.b, any ? 0.95f : 0.45f), HudStyle.Text, on), 5, 1 + on);
        HudIcons.Draw(new Rect(a.x + 11, a.y + 5, 28, 28), icon, any ? colour : new Color(colour.r, colour.g, colour.b, 0.7f));
        HudStyle.Label(new Rect(a.x + 42, a.y + 3, a.width - 48, 32), number.ToString(), 23, any ? HudStyle.Text : HudStyle.Soft, TextAnchor.MiddleCenter, true);
        HudStyle.Label(new Rect(a.x, a.yMax - 20, a.width, 18), name, 11, any ? HudStyle.Text : HudStyle.Soft, TextAnchor.MiddleCenter, true);
    }

    // Coloured corners around the house
    void DrawFrame(float width)
    {
        Bounds b = house.Area;
        if (destroyed) { b.SetMinMax(b.min, new Vector3(b.max.x, b.min.y + b.size.y * 0.5f, b.max.z)); b.Expand(new Vector3(3, 0, 3)); }
        float units = width / Screen.width, left = float.MaxValue, top = float.MaxValue, right = 0, bottom = 0;
        for (int i = 0; i < 8; i++)
        {
            Vector3 p = view.WorldToScreenPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1)));
            if (p.z <= 0) return;
            left = Mathf.Min(left, p.x * units); right = Mathf.Max(right, p.x * units);
            top = Mathf.Min(top, (Screen.height - p.y) * units); bottom = Mathf.Max(bottom, (Screen.height - p.y) * units);
        }
        const float Long = 34, Thick = 4;
        for (int i = 0; i < 4; i++)
        {
            float x = i % 2 == 0 ? left : right, y = i < 2 ? top : bottom;
            HudStyle.Box(new Rect(i % 2 == 0 ? x : x - Long, i < 2 ? y : y - Thick, Long, Thick), Mark);
            HudStyle.Box(new Rect(i % 2 == 0 ? x : x - Thick, i < 2 ? y : y - Long, Thick, Long), Mark);
        }
    }

    void DrawTour(float width)
    {
        const float Wide = 340, High = 66;
        float x = (width - Wide) / 2, y = HudStyle.Height - High - 24;
        HudStyle.Box(new Rect(x, y, Wide, High), HudStyle.Panel, 8);
        HudStyle.Box(new Rect(x, y + 10, 4, High - 20), Mark);
        string text = step == Step.Back ? "Back to the player" : (destroyed ? "Destroyed " : "Damaged ") + number + " of " + total;
        HudStyle.Label(new Rect(x + 22, y + 8, Wide - 40, 28), text, 20, HudStyle.Text, TextAnchor.MiddleLeft, true);
        HudStyle.Label(new Rect(x + 22, y + 37, Wide - 40, 20), "Esc or click to end", 13, HudStyle.Soft);
    }
}

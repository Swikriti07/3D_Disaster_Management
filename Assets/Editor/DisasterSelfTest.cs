using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using StarterAssets;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// Play-mode check of one disaster, started from the menu: scene switch, spawn, walking,
// traffic, siren, evacuation, FPS and Console messages. Result: Temp/test_<disaster>.txt
public static class DisasterSelfTest
{
    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    static readonly Dictionary<string, int> messages = new Dictionary<string, int>();
    static string disaster, from, timeline;
    static bool begun, sounded;
    static float began, asked, prev, nextLine, nextTouch, walked, calledAt, slowest;
    static int frame0;
    static float real0;
    static Vector3 spawn;
    static List<Transform> cars, people;
    static Vector3[] carWas, manWas;
    static float[] carWay, carStand, carWorst, manWay;
    static readonly Dictionary<string, int> touches = new Dictionary<string, int>();

    public static void Begin(string name)
    {
        EditorApplication.update -= Step;
        Application.logMessageReceived -= Note;
        messages.Clear();
        touches.Clear();
        disaster = name;
        from = SceneManager.GetActiveScene().name;
        timeline = "";
        begun = sounded = false;
        slowest = 0;
        asked = Time.realtimeSinceStartup;
        Application.runInBackground = true;
        Application.logMessageReceived += Note;
        EditorApplication.update += Step;
        File.WriteAllText(Path(), "waiting\n");
        Choose();
    }

    static string Path() { return "Temp/test_" + disaster + ".txt"; }

    static void Choose()
    {
        DisasterMenu menu = Object.FindObjectOfType<DisasterMenu>();
        object point = typeof(DisasterMenu).GetMethod("SpawnFor", Hidden).Invoke(menu, new object[] { disaster });
        typeof(DisasterMenu).GetMethod("Choose", Hidden).Invoke(menu, new[] { disaster, point });
    }

    static void Note(string text, string stack, LogType type)
    {
        if (type == LogType.Log) return;
        string key = type + ": " + text.Substring(0, Mathf.Min(170, text.Length));
        messages[key] = messages.ContainsKey(key) ? messages[key] + 1 : 1;
    }

    static void Step()
    {
        if (!Application.isPlaying) { EditorApplication.update -= Step; Application.logMessageReceived -= Note; return; }
        if (!begun)
        {
            string wanted = disaster == "Earthquake" ? "CityScene" : "VillageScene";
            if (SceneManager.GetActiveScene().name != wanted || SafeZone.Current.ToString() != disaster ||
                Time.timeScale == 0 || SmartNPC.All.Count == 0 || !GameObject.FindGameObjectWithTag("Player")) return;
            Start();
            return;
        }
        float now = Time.time, dt = now - prev;
        if (dt <= 0) return;
        prev = now;
        float t = now - began;
        if (t > 3) slowest = Mathf.Max(slowest, Time.unscaledDeltaTime);
        Measure(cars, carWas, carWay, dt, true);
        Measure(people, manWas, manWay, dt, false);

        // the player walks forward for four seconds, as with the W key
        Transform player = GameObject.FindGameObjectWithTag("Player").transform;
        StarterAssetsInputs keys = player.GetComponent<StarterAssetsInputs>();
        if (t > 2 && t < 6) keys.move = Vector2.up;
        else if (walked < 0 && t >= 6) { keys.move = Vector2.zero; walked = Vector3.Distance(player.position, spawn); }

        if (now > nextTouch) { nextTouch = now + 0.5f; Touch(); }
        if (!sounded && t > 25)
        {
            sounded = true;
            calledAt = t;
            MonoBehaviour siren = disaster == "Flood" ? (MonoBehaviour)Object.FindObjectOfType<FloodWarning>() : Object.FindObjectOfType<EmergencySiren>();
            siren.GetType().GetMethod("SoundSiren", Hidden).Invoke(siren, null);
        }
        if (t > nextLine) { nextLine += 5; Report(t, player, false); }
        if (t > 68)
        {
            Report(t, player, true);
            EditorApplication.update -= Step;
            Application.logMessageReceived -= Note;
        }
    }

    static void Start()
    {
        begun = true;
        began = prev = Time.time;
        nextLine = nextTouch = 0;
        walked = -1;
        frame0 = Time.frameCount;
        real0 = Time.realtimeSinceStartup;
        spawn = GameObject.FindGameObjectWithTag("Player").transform.position;
        cars = BusController.AllVehicles.Select(v => v.transform).ToList();
        people = SmartNPC.All.Select(n => n.transform).ToList();
        carWas = cars.Select(c => c.position).ToArray();
        manWas = people.Select(c => c.position).ToArray();
        carWay = new float[cars.Count];
        carStand = new float[cars.Count];
        carWorst = new float[cars.Count];
        manWay = new float[people.Count];
    }

    static void Measure(List<Transform> who, Vector3[] was, float[] way, float dt, bool car)
    {
        for (int i = 0; i < who.Count; i++)
        {
            float d = Vector3.Distance(who[i].position, was[i]);
            was[i] = who[i].position;
            way[i] += d;
            if (!car) continue;
            carStand[i] = d / dt < 0.1f ? carStand[i] + dt : 0;
            carWorst[i] = Mathf.Max(carWorst[i], carStand[i]);
        }
    }

    // What the body of each vehicle runs into
    static void Touch()
    {
        foreach (Transform c in cars)
        {
            BoxCollider box = c.GetComponents<BoxCollider>().LastOrDefault();
            if (!box) continue;
            Vector3 half = Vector3.Scale(box.size, c.lossyScale) / 2 - new Vector3(0.12f, 0.2f, 0.12f);
            foreach (Collider o in Physics.OverlapBox(c.TransformPoint(box.center), half, c.rotation, ~0, QueryTriggerInteraction.Ignore))
            {
                if (o.transform.IsChildOf(c) || o is TerrainCollider) continue;
                string key = c.name + " x " + o.name + " @" + c.position.x.ToString("F0") + "," + c.position.z.ToString("F0");
                touches[key] = touches.ContainsKey(key) ? touches[key] + 1 : 1;
            }
        }
    }

    static void Report(float t, Transform player, bool last)
    {
        int safe = SmartNPC.All.Count(n => n.state == SmartNPC.State.Safe);
        timeline += t.ToString("F0") + "s:" + safe + " ";
        var s = new System.Text.StringBuilder();
        s.AppendLine(disaster + ", chosen in " + from + ", running in " + SceneManager.GetActiveScene().name +
            ", scenes loaded " + SceneManager.sceneCount + ", switch took " + (real0 - asked).ToString("F1") + "s");
        s.AppendLine("spawn " + spawn + " walked " + walked.ToString("F1") + "m, now " + player.position +
            " grounded " + player.GetComponent<ThirdPersonController>().Grounded);
        s.AppendLine("average FPS " + ((Time.frameCount - frame0) / (Time.realtimeSinceStartup - real0)).ToString("F0") +
            ", slowest frame " + (slowest * 1000).ToString("F0") + "ms");
        s.AppendLine("safe people (siren at " + calledAt.ToString("F0") + "s, of " + people.Count + "): " + timeline);
        s.Append("vehicles: ");
        for (int i = 0; i < cars.Count; i++) s.Append(cars[i].name + " " + carWay[i].ToString("F0") + "m/stop" + carWorst[i].ToString("F0") + "s; ");
        s.Append("\nhardly moved: ");
        for (int i = 0; i < people.Count; i++) if (manWay[i] < 3) s.Append(people[i].name + people[i].position + " ");
        s.Append("\nnot safe: ");
        foreach (SmartNPC n in SmartNPC.All) if (sounded && n.state != SmartNPC.State.Safe) s.Append(n.name + n.transform.position + " ");
        s.Append("\ntouches: ");
        foreach (var k in touches.OrderByDescending(k => k.Value).Take(14)) s.Append(k.Value + "x " + k.Key + "; ");
        s.AppendLine("\nconsole: " + messages.Count);
        foreach (var m in messages) s.AppendLine("  " + m.Value + "x " + m.Key);
        if (last) s.AppendLine("FINISHED");
        File.WriteAllText(Path(), s.ToString());
    }
}

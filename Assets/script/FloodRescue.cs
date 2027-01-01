using System.Collections.Generic;
using UnityEngine;

// The player and the villagers in the flood, one notice at a time.
// Somebody in the water: the player throws a rope from dry ground and pulls them out.
// Trapped people call from damaged houses. R, or the button, rescues them: they are hurt, and
// after a short fade they sit in the nearest dry safe place and stay there.
// People in the safe places call the player and ask about their situation. A helpful reply
// calms them, a poor one worries them and the player can try again.
// The menu puts everything back with ResetToStart.
public class FloodRescue : MonoBehaviour
{
    [System.Serializable]
    public class Place
    {
        public Vector3 at;              // in the open beside a house that the flood damages
        public string where = "near the river";
        public BreakableHouse house;    // they call when it is damaged
    }

    public Place[] places = new Place[0];
    public FloodPeople people;
    public float firstCallAfter = 6f, nextCallAfter = 12f;      // seconds
    public float speakDistance = 4f;
    public float ropeLength = 8f;
    [Tooltip("So many people in the safe places ask something, besides those who are hurt or have lost their house.")]
    public int mostAsking = 6;
    public float talkPause = 45f;               // seconds between two questions
    public float ignoredFor = 180f;             // so long somebody the player ignored does not call again

    public enum Kind { Safe, Homeless, Injured, Trapped, Water }
    class Contact { public SmartNPC npc; public Kind kind; public Place place; public bool ignored, shown; }

    enum Phase { Quiet, Notice, Going, Near, Asking, Water, Rope, Rescuing }
    Phase phase;
    readonly List<Contact> victims = new List<Contact>();
    readonly HashSet<SmartNPC> done = new HashSet<SmartNPC>();                      // who has asked already
    readonly Dictionary<SmartNPC, float> quietUntil = new Dictionary<SmartNPC, float>();
    readonly List<SmartNPC> waiting = new List<SmartNPC>();                         // stay a little longer, to ask something
    Contact now;
    int asked;                                  // by people who are only waiting
    readonly HashSet<string> used = new HashSet<string>();                          // each question once
    SmartNPC talker;                            // the next one who wants to ask something
    Kind talkerKind;
    float shownAt, closest;
    int question = -1;
    readonly int[] order = new int[3];          // 0 = the helpful reply
    readonly bool[] tried = new bool[3];
    string message = "", messageTitle = "";
    float messageUntil, nextCall, nextTalk, noticeUntil, rescueTime, nextLook;
    bool moved;
    Color messageColour;
    Transform player;
    Camera view;
    readonly List<SmartNPC> floating = new List<SmartNPC>();
    readonly HashSet<SmartNPC> known = new HashSet<SmartNPC>();             // the player has seen the notice about them
    readonly HashSet<SmartNPC> leftAlone = new HashSet<SmartNPC>();          // in the water, but the player ignored the notice
    LineRenderer rope;
    float ropeTime;
    char clicked;                               // a key clicked with the mouse

    static bool Active { get { return SafeZone.Current == Disaster.Flood && Time.timeScale > 0 && !SceneLoader.Busy; } }

    // For tests and other scripts
    public string PhaseName { get { return phase.ToString(); } }
    public SmartNPC Current { get { return now == null ? null : now.npc; } }
    public int RightKey { get { return System.Array.IndexOf(order, 0) + 1; } }

    // ---------- Who is trapped. FloodPeople calls these. ----------
    public List<Place> Pick(int count)
    {
        List<Place> left = new List<Place>(places), found = new List<Place>();
        while (left.Count > 0 && found.Count < count)
        {
            int i = Random.Range(0, left.Count);
            found.Add(left[i]);
            left.RemoveAt(i);
        }
        return found;
    }

    public void Add(SmartNPC npc, Place place) { victims.Add(new Contact { npc = npc, place = place, kind = Kind.Trapped }); }

    public void ResetToStart()
    {
        victims.Clear();
        floating.Clear();
        leftAlone.Clear();
        known.Clear();
        quietUntil.Clear();
        waiting.Clear();
        talker = null;
        shownAt = closest = 0;
        ropeTime = 0;
        if (rope) rope.enabled = false;
        done.Clear();
        used.Clear();
        now = null;
        phase = Phase.Quiet;
        message = "";
        question = -1;
        asked = 0;
        clicked = '\0';
        moved = false;
        messageUntil = nextCall = nextTalk = noticeUntil = rescueTime = nextLook = 0;
        trend = Trend.Steady;
        trendRise = trendAt = 0;
    }

    // ---------- What the water does now, so that the replies are true ----------
    [System.Flags] enum Trend { Rising = 1, Steady = 2, Falling = 4, Gone = 8, High = 7, Any = 15 }
    Trend trend = Trend.Steady;
    float trendRise, trendAt;

    void WatchWater()
    {
        if (Time.time < trendAt) return;
        float rise = people.flood.CurrentRise, change = rise - trendRise;
        trendAt = Time.time + 3f;
        trendRise = rise;
        trend = rise < 0.05f ? Trend.Gone : change > 0.004f ? Trend.Rising : change < -0.004f ? Trend.Falling : Trend.Steady;
    }

    // ---------- What happens ----------
    void Update()
    {
        if (!Active || !people || !people.flood) { clicked = '\0'; return; }
        if (!player)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (!p) return;
            player = p.transform;
        }
        WatchWater();
        bool keys = !DamageReport.Touring;          // the player does not see the notices during the tour

        foreach (Contact v in victims)
        {
            if (v.npc.state != SmartNPC.State.Trapped || v.npc.injured) continue;
            bool cut = v.npc.AtTrapSpot && people.CutOff(v.npc.transform.position);
            if (cut && !v.npc.calling && (!v.place.house || v.place.house.Level > 0))
            {
                v.npc.calling = true;
                if (nextCall == 0) nextCall = Time.time + firstCallAfter;
            }
            if (!cut && v.npc.calling && people.Over) { LetGo(v); continue; }      // the water has gone down: they get away alone
            // whoever the player reaches can be rescued, also somebody they ignored before
            if (v.npc.calling && v != now && keys && (phase == Phase.Quiet || phase == Phase.Notice || phase == Phase.Going || phase == Phase.Water && !InReach(now)) && Near(v) < speakDistance)
            {
                Leave();
                now = v;
                phase = Phase.Near;
            }
        }
        LookAtWater(keys);
        // somebody who went on with their day no longer waits for the player
        if (now != null && now.kind != Kind.Trapped && now.kind != Kind.Water && now.npc.state != SmartNPC.State.Safe) Close(nextCallAfter);

        switch (phase)
        {
            case Phase.Quiet:
                if (Time.time < messageUntil || !keys) break;
                Call();
                break;

            case Phase.Notice:
                if (!keys) break;
                if (now.kind != Kind.Trapped && nextCall > 0 && Time.time > nextCall && NextTrapped() != null && !NextTrapped().shown) { Leave(); phase = Phase.Quiet; break; }   // that is more urgent
                if (Pressed('G', KeyCode.G)) phase = Phase.Going;
                else if (Pressed('I', KeyCode.I)) Ignore();
                else if (now.kind != Kind.Trapped && Time.time > noticeUntil) Ignore();
                else if (now.kind == Kind.Trapped && GivesWay()) Talk();
                else if (Near(now) < speakDistance) Reach();
                break;

            case Phase.Going:
                if (!keys) break;
                if (Pressed('I', KeyCode.I)) Ignore();
                else if (Near(now) < speakDistance) Reach();
                break;

            case Phase.Near:
                if (Near(now) > speakDistance * 1.6f) { phase = Phase.Going; break; }
                if (keys && Pressed('R', KeyCode.R)) Rescue();
                break;

            case Phase.Asking:
                if (Near(now) > speakDistance * 2.5f) { now.npc.speaking = false; phase = Phase.Going; break; }
                if ((questions[question].when & trend) == 0 && !ChangeReplies()) { Close(nextCallAfter); break; }
                if (!keys) break;
                for (int i = 0; i < 3; i++)
                    if (Pressed((char)('1' + i), KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i)) { Answer(i); break; }
                break;

            case Phase.Water:
                if (!keys) break;
                if (InReach(now) && OnSafeGround) { if (Pressed('R', KeyCode.R)) { phase = Phase.Rope; ropeTime = 0; messageUntil = 0; } }
                else if (Pressed('I', KeyCode.I)) { leftAlone.Add(now.npc); Close(3f); }
                else if (GivesWay()) Talk();
                break;

            case Phase.Rope:
                bool thrown = ropeTime >= Throw;
                ropeTime += Time.deltaTime;
                if (!thrown && ropeTime >= Throw) people.StartPull(now.npc, player.position);
                if (!people.Ashore(now.npc)) break;
                phase = Phase.Rescuing;
                rescueTime = Hurt - 1.2f;
                moved = false;
                break;

            case Phase.Rescuing:
                rescueTime += Time.deltaTime;
                if (!moved && rescueTime > Hurt + Fade)
                {
                    moved = true;
                    SafeZone z = SafeZone.NearestDry(Where(now));
                    if (now.kind == Kind.Water) { if (rope) rope.enabled = false; if (z) people.Rescue(now.npc, z); }
                    else if (z) now.npc.PlaceIn(z);
                }
                if (rescueTime < Hurt + 2 * Fade + Dark) break;
                Say("RESCUED", "Moved to a safe place.", HudStyle.Safe, 5);
                Close(nextCallAfter);
                break;
        }
        clicked = '\0';
    }

    bool Pressed(char key, KeyCode code) { return Input.GetKeyDown(code) || clicked == key; }

    // ---------- People in the water ----------
    const float Throw = 0.55f;                  // seconds until the rope reaches them

    Vector3 Where(Contact v) { return v.kind == Kind.Water ? people.BodyOf(v.npc) : v.npc.transform.position; }
    bool InReach(Contact v) { return v != null && v.kind == Kind.Water && Far(Where(v)) <= ropeLength; }
    bool OnSafeGround { get { return people.DepthAt(player.position) < 0.45f; } }

    // This notice comes before all others, but does not break off a rescue or a conversation
    void LookAtWater(bool keys)
    {
        people.Swept(floating);
        if (phase == Phase.Near || phase == Phase.Asking || phase == Phase.Rope || phase == Phase.Rescuing || !keys) return;
        SmartNPC best = null;
        float least = float.MaxValue;
        foreach (SmartNPC n in floating)
        {
            float far = Far(people.BodyOf(n));
            if (leftAlone.Contains(n) && far > ropeLength + 2f) continue;
            bool talking = (phase == Phase.Notice || phase == Phase.Going) && now.kind != Kind.Trapped;
            if (known.Contains(n) && far > ropeLength && (talking || phase == Phase.Quiet && TalkReady())) continue;      // comes back afterwards
            if (phase == Phase.Water && n == now.npc) far = far > ropeLength ? far * 0.8f : 0;      // no jumping between two people
            if (far < least) { least = far; best = n; }
        }
        if (!best) { if (phase == Phase.Water) Close(3f); return; }
        if (phase == Phase.Water && now.npc == best) return;
        Leave();
        now = new Contact { npc = best, kind = Kind.Water };
        known.Add(best);
        Show();
        messageUntil = 0;
        phase = Phase.Water;
    }

    // The rope hangs from the player's hand. It flies over in an arc and is tight while it pulls.
    void LateUpdate()
    {
        bool show = Active && player && now != null && now.kind == Kind.Water && (phase == Phase.Rope || phase == Phase.Rescuing && !moved);
        if (rope && rope.enabled && !show) rope.enabled = false;
        if (!show) return;
        if (!rope)
        {
            rope = new GameObject("Rescue rope").AddComponent<LineRenderer>();
            rope.transform.SetParent(transform, false);
            rope.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.85f, 0.66f, 0.36f) };
            rope.generateLightingData = true;
            rope.widthMultiplier = 0.045f;
            rope.positionCount = 20;
            rope.numCapVertices = 2;
        }
        Vector3 end = people.BodyOf(now.npc) + Vector3.up * 0.12f, way = end - player.position;
        way.y = 0;
        if (way.sqrMagnitude > 0.5f) player.rotation = Quaternion.Slerp(player.rotation, Quaternion.LookRotation(way), 8f * Time.deltaTime);
        Vector3 hand = player.position + Vector3.up * 1.2f + player.forward * 0.4f;
        Animator body = player.GetComponentInChildren<Animator>();
        if (body && body.isHuman)
        {
            // both arms reach out for the rope; there is no animation for it
            Reach(body, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, 0.10f);
            Reach(body, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, -0.10f);
            Transform h = body.GetBoneTransform(HumanBodyBones.RightHand);
            if (h) hand = h.position;
        }
        float t = Mathf.Clamp01(ropeTime / Throw), arc = Mathf.Lerp(1.4f, -0.12f, t);
        end = Vector3.Lerp(hand, end, t);
        for (int i = 0; i < rope.positionCount; i++)
        {
            float k = i / (rope.positionCount - 1f);
            rope.SetPosition(i, Vector3.Lerp(hand, end, k) + Vector3.up * arc * 4 * k * (1 - k));
        }
        rope.enabled = true;
    }

    void Reach(Animator body, HumanBodyBones a, HumanBodyBones b, HumanBodyBones c, float side)
    {
        Transform upper = body.GetBoneTransform(a), fore = body.GetBoneTransform(b), hand = body.GetBoneTransform(c);
        if (!upper || !fore || !hand) return;
        float pull = phase == Phase.Rope ? 0.15f * Mathf.Sin(ropeTime * 6f) : 0;
        upper.rotation = Quaternion.FromToRotation(fore.position - upper.position, player.forward * (0.75f + pull) - Vector3.up * 0.55f) * upper.rotation;
        fore.rotation = Quaternion.FromToRotation(hand.position - fore.position, player.forward - player.right * side * 3f + Vector3.up * 0.1f) * fore.rotation;
    }

    Contact NextTrapped()
    {
        Contact best = null;
        foreach (Contact v in victims)
            if (v.npc.state == SmartNPC.State.Trapped && v.npc.calling && !v.ignored && (best == null || Near(v) < Near(best))) best = v;
        return best;
    }

    // The next notice: new calls of trapped people first, then the safe places
    void Call()
    {
        Contact trapped = nextCall > 0 && Time.time > nextCall ? NextTrapped() : null;
        if (trapped != null && (!trapped.shown || !TalkReady()))
        {
            now = trapped;
            now.shown = true;
            Show();
            phase = Phase.Notice;
        }
        else if (TalkReady()) Talk();
    }

    // Questions come only after the water has stopped rising, with or without the siren
    bool TalkReady()
    {
        if (!people.Over || trend == Trend.Rising || Time.time < nextTalk) { talker = null; return false; }
        if (talker && talker.state == SmartNPC.State.Safe && Time.time < nextLook) return true;
        if (Time.time < nextLook) return false;
        nextLook = Time.time + 1f;
        talker = null;
        float least = float.MaxValue, until;
        foreach (SmartNPC n in SmartNPC.All)
        {
            if (n.state != SmartNPC.State.Safe || done.Contains(n) || quietUntil.TryGetValue(n, out until) && Time.time < until) continue;
            Kind k = n.injured ? Kind.Injured : people.LostHouse(n) ? Kind.Homeless : Kind.Safe;
            if (k == Kind.Safe && asked >= mostAsking || Pick(k) < 0) continue;
            float far = Far(n.transform.position) * (k == Kind.Safe ? 1f : 0.5f);
            if (far >= least) continue;
            least = far;
            talker = n;
            talkerKind = k;
        }
        return talker;
    }

    void Talk()
    {
        Leave();
        now = new Contact { npc = talker, kind = talkerKind };
        talker.calling = true;
        talker = null;
        question = -1;
        phase = Phase.Notice;
        noticeUntil = Time.time + 30f;
    }

    // A notice about an emergency that nobody does anything about lets a question pass after a while, and comes back
    void Show() { shownAt = Time.time; closest = Far(Where(now)); }
    bool GivesWay()
    {
        float far = Far(Where(now));
        if (far < closest - 2f) { closest = far; shownAt = Time.time; }          // the player is on the way
        return Time.time > shownAt + 20f && TalkReady();
    }

    // A few of those who are only waiting do not go back to work before they have asked
    public bool Keeps(SmartNPC n)
    {
        if (now != null && now.npc == n) return true;
        if (done.Contains(n) || quietUntil.ContainsKey(n) || trend == Trend.Gone) return false;
        if (!waiting.Contains(n) && waiting.Count < 3) waiting.Add(n);
        return waiting.Contains(n);
    }

    float Far(Vector3 to)
    {
        Vector3 way = to - player.position;
        way.y = 0;
        return way.magnitude;
    }

    float Near(Contact v) { return Mathf.Abs(v.npc.transform.position.y - player.position.y) > 4f ? 1000 : Far(v.npc.transform.position); }

    // The villager stops waving, unless trapped
    void Leave()
    {
        if (now == null) return;
        now.npc.speaking = false;
        now.npc.LookAt(null);
        if (now.kind != Kind.Trapped) now.npc.calling = false;
        if (now.kind != Kind.Trapped && now.kind != Kind.Water) nextTalk = Time.time + talkPause;
        now = null;
    }

    void Close(float pause)
    {
        Leave();
        phase = Phase.Quiet;
        if (nextCall > 0) nextCall = Time.time + pause;
        nextTalk = Mathf.Max(nextTalk, Time.time + 5f);
    }

    void Ignore()
    {
        if (now.kind == Kind.Trapped) now.ignored = true; else quietUntil[now.npc] = Time.time + ignoredFor;
        Close(nextCallAfter);
    }

    void Done()
    {
        if (now.kind == Kind.Safe) asked++;
        done.Add(now.npc);
    }

    void LetGo(Contact v)
    {
        UnityEngine.AI.NavMeshPath path;
        SafeZone z = SafeZone.FindNearest(v.npc.GetComponent<UnityEngine.AI.NavMeshAgent>(), null, out path, v.npc.isWet);
        if (!z) return;
        if (v == now) Close(nextCallAfter);
        v.npc.GoToZone(z);
    }

    void Say(string title, string text, Color colour, float seconds)
    {
        messageTitle = title;
        message = text;
        messageColour = colour;
        messageUntil = Time.time + seconds;
    }

    void Reach()
    {
        if (now.kind == Kind.Trapped) { phase = Phase.Near; return; }
        phase = Phase.Asking;
        now.npc.speaking = true;
        now.npc.LookAt(player);
        messageUntil = 0;
        if (question < 0) Choose(Pick(now.kind));   // otherwise the player came back: the same question again
        if (question < 0) Close(nextCallAfter);
    }

    // ---------- The rescue ----------
    const float Hurt = 2.6f, Fade = 0.5f, Dark = 0.25f;

    void Rescue()
    {
        phase = Phase.Rescuing;
        rescueTime = 0;
        moved = false;
        messageUntil = 0;
        now.npc.calling = false;
        now.npc.injured = true;
        now.npc.LookAt(player);
    }

    float Darkness
    {
        get
        {
            if (phase != Phase.Rescuing) return 0;
            return Mathf.Clamp01(Mathf.Min((rescueTime - Hurt) / Fade, (Hurt + 2 * Fade + Dark - rescueTime) / Fade));
        }
    }

    // ---------- The conversation ----------
    // A question for this kind of person that nobody has asked yet and that fits the water now
    int Pick(Kind kind)
    {
        int found = -1, n = 0;
        for (int i = 0; i < questions.Length; i++)
            if (questions[i].who == kind && (questions[i].when & trend) != 0 && !used.Contains(questions[i].ask) && Random.Range(0, ++n) == 0) found = i;
        return found;
    }

    void Choose(int i)
    {
        question = i;
        if (i < 0) return;
        used.Add(questions[i].ask);
        Done();
        Mix();
    }

    void Mix()
    {
        messageUntil = 0;
        for (int i = 0; i < 3; i++) { order[i] = i; tried[i] = false; }
        for (int i = 2; i > 0; i--) { int j = Random.Range(0, i + 1), t = order[i]; order[i] = order[j]; order[j] = t; }
    }

    // The water has changed while they talk, and with it what is true: the same question with other replies
    bool ChangeReplies()
    {
        for (int i = 0; i < questions.Length; i++)
            if (questions[i].ask == questions[question].ask && (questions[i].when & trend) != 0) { question = i; Mix(); return true; }
        return trend != Trend.Gone;
    }

    void Answer(int i)
    {
        if (tried[i]) return;
        Question q = questions[question];
        if (order[i] != 0)
        {
            tried[i] = true;
            Say("", "\"" + q.worried[order[i] - 1] + "\"  Try another reply.", HudStyle.Warning, 1000);
            return;
        }
        Say("THEY FEEL CALMER", "\"" + q.calm + "\"", HudStyle.Safe, 6);
        Close(nextCallAfter);
    }

    class Question
    {
        public Kind who;
        public Trend when = Trend.Any;
        public string ask, helpful, calm;
        public string[] poor, worried;          // worried[i]: what they say to poor[i]
    }

    // The helpful replies promise nothing that the player cannot know
    static readonly Question[] questions =
    {
        // ----- waiting in a safe place -----
        new Question { who = Kind.Safe, when = Trend.Rising, ask = "Is the water still rising?", helpful = "Yes, it is. This is higher ground, so please stay here.",
            poor = new[] { "No, it is all over. You can go home.", "How should I know?" },
            worried = new[] { "But I can see it coming up! Now I don't know what to believe.", "Nobody tells us anything. That frightens me." },
            calm = "Thank you for telling me the truth. I'll stay here." },
        new Question { who = Kind.Safe, when = Trend.Steady, ask = "Is the water still rising?", helpful = "Not at the moment, but it is still deep. Please wait here.",
            poor = new[] { "It will be gone in five minutes.", "Go down to the river and look." },
            worried = new[] { "It is still so deep. That can't be true.", "Down to the river? That sounds dangerous!" },
            calm = "All right. I'll wait here with the others." },
        new Question { who = Kind.Safe, when = Trend.Falling, ask = "Is the water still rising?", helpful = "No, it is going down slowly. Please wait a little longer.",
            poor = new[] { "Yes, and it will reach all of us!", "It doesn't matter. Just walk through it." },
            worried = new[] { "Oh no! Where can we go then?", "Through the flood? I could be swept away!" },
            calm = "Good to know. I can wait a little longer." },
        new Question { who = Kind.Safe, when = Trend.Rising | Trend.Steady, ask = "Will the water reach us here?", helpful = "We are on higher ground. We watch the water and move if we must.",
            poor = new[] { "Nothing can ever happen here.", "Yes, we are all lost." },
            worried = new[] { "Nobody can be so sure. What if it does?", "Please don't say that! I'm shaking." },
            calm = "Good, somebody is watching. That helps." },
        new Question { who = Kind.Safe, when = Trend.High, ask = "Can I go back quickly to get my things?", helpful = "Not now. The water is dangerous, and your life matters more.",
            poor = new[] { "Yes, but hurry.", "Your things are worthless anyway." },
            worried = new[] { "Through that water? I could be swept away!", "They are all I have..." },
            calm = "You are right. Things can wait." },
        new Question { who = Kind.Safe, when = Trend.High, ask = "I can't find my neighbour. What should I do?", helpful = "Tell me where you last saw them, and stay here.",
            poor = new[] { "Go down and search in the water.", "I'm sure they are fine." },
            worried = new[] { "Alone, in that water? I can't do that!", "How can you know? Nobody has seen them." },
            calm = "By the river. Thank you for listening to me." },
        new Question { who = Kind.Safe, when = Trend.High, ask = "I'm scared. What should we do now?", helpful = "Stay together, keep warm and dry, and listen for news.",
            poor = new[] { "Just stop being scared.", "Everybody run somewhere else!" },
            worried = new[] { "I can't just stop. My hands are shaking.", "Run? Where to? Now I'm even more scared." },
            calm = "Yes. It is better when we are together." },

        // ----- the house is destroyed -----
        new Question { who = Kind.Homeless, ask = "My house is destroyed. What will happen to us?", helpful = "I don't know yet, but you are not alone. We will look for help.",
            poor = new[] { "You will get a new house tomorrow.", "That is your own problem." },
            worried = new[] { "Tomorrow? Please be honest with me.", "So nobody will help us?" },
            calm = "Thank you for being honest. I'm glad I'm not alone." },
        new Question { who = Kind.Homeless, ask = "Where will we sleep tonight?", helpful = "Stay here for now. We will look for a dry place together.",
            poor = new[] { "At home, as always.", "Somewhere. I don't care." },
            worried = new[] { "I have no home any more. It fell down!", "It is cold and wet, and I have nowhere to go." },
            calm = "All right. Together it feels less hard." },
        new Question { who = Kind.Homeless, ask = "Everything I had was in that house. What now?", helpful = "I'm so sorry. You got out alive. We take it step by step.",
            poor = new[] { "Go and dig in the ruins.", "It was only a house." },
            worried = new[] { "The walls that are left could fall on me!", "It was my home..." },
            calm = "Step by step. Yes, I can try that." },
        new Question { who = Kind.Homeless, ask = "Will I ever be able to go home?", helpful = "I can't promise that. First, experts must check if it is safe.",
            poor = new[] { "Yes, tonight. I promise!", "No, never." },
            worried = new[] { "You can't know that. I saw it fall.", "Never? Please don't say that." },
            calm = "I understand. Then I'll wait for that." },

        // ----- rescued and hurt -----
        new Question { who = Kind.Injured, ask = "My arm hurts. What should I do?", helpful = "Rest here, hold the arm still, and keep warm and dry.",
            poor = new[] { "Ignore it and walk around.", "Stop complaining." },
            worried = new[] { "It hurts more when I move!", "But it really hurts..." },
            calm = "It is better when I hold it still. Thank you." },
        new Question { who = Kind.Injured, ask = "I was so afraid in the water. Is it over now?", helpful = "You are out of the water now, and you are not alone.",
            poor = new[] { "Nothing bad will ever happen again.", "You should have left earlier." },
            worried = new[] { "You can't know that. I'm still shaking.", "I know... I was too frightened to move." },
            calm = "Out of the water. Yes. I can breathe again." },
        new Question { who = Kind.Injured, when = Trend.High, ask = "Can I walk home now?", helpful = "No, please rest here. You are hurt, and the water is still there.",
            poor = new[] { "Yes, go. It is only a bit of water.", "Do what you like." },
            worried = new[] { "Back into the water? I can't do that again!", "Please, I need somebody to help me decide." },
            calm = "All right. I'll rest here." },
    };

    // ---------- What is drawn ----------
    void OnGUI()
    {
        EventType type = Event.current.type;
        if (!Active || DamageReport.Touring || !player || (type != EventType.Repaint && type != EventType.MouseDown)) return;
        float width = HudStyle.BeginPanel(), bottom = HudStyle.Height - 24;
        bool talk = Time.time < messageUntil;

        if (type == EventType.Repaint && now != null && (phase == Phase.Going || phase == Phase.Near || phase == Phase.Asking))
            Guide(width, now.npc.transform.position + Vector3.up * 1.3f, now.place != null ? now.place.where : "in the safe place", now.kind == Kind.Trapped ? HudStyle.Warning : HudStyle.Safe);

        if (phase == Phase.Notice)
        {
            bool trapped = now.kind == Kind.Trapped;
            Color colour = trapped ? HudStyle.Danger : HudStyle.Accent;
            string text = trapped ? "A villager is calling for help " + now.place.where + "."
                        : now.kind == Kind.Injured ? "The injured villager wants to talk to you."
                        : now.kind == Kind.Homeless ? "Somebody who lost their house wants to talk to you."
                        : "A villager in the safe place wants to ask you something.";
            Rect a = Panel(width, bottom, 560, 104, colour);
            HudStyle.Label(new Rect(a.x + 22, a.y + 8, 300, 20), trapped ? "CALL FOR HELP" : "SOMEBODY CALLS YOU", 13, colour, TextAnchor.MiddleLeft, true);
            HudStyle.Label(new Rect(a.xMax - 142, a.y + 8, 124, 20), Metres(now.npc.transform.position) + " m away", 14, HudStyle.Soft, TextAnchor.MiddleRight, true);
            HudStyle.Label(new Rect(a.x + 22, a.y + 29, a.width - 40, 28), text, 17, HudStyle.Text, TextAnchor.MiddleLeft, true);
            Key(a.x + 22, a.y + 64, 'G', "Go");
            Key(a.x + 122, a.y + 64, 'I', "Ignore");
        }
        else if (phase == Phase.Going)
        {
            Rect a = Panel(width, bottom, 400, 48, HudStyle.Warning);
            HudStyle.Label(new Rect(a.x + 22, a.y, 220, 48), "Follow the arrow to the villager", 14, HudStyle.Text);
            Key(a.xMax - 126, a.y + 10, 'I', "Stop");
        }
        else if (phase == Phase.Near)
        {
            Rect a = Panel(width, bottom, 420, 62, HudStyle.Danger);
            HudStyle.Label(new Rect(a.x + 22, a.y, 200, 62), "\"Help! I can't get out!\"", 16, HudStyle.Text, TextAnchor.MiddleLeft, true);
            Rect b = new Rect(a.xMax - 176, a.y + 11, 160, 40);
            HudStyle.Box(b, HudStyle.Safe, 6);
            HudStyle.Label(b, "Rescue  (R)", 17, new Color(0.04f, 0.07f, 0.05f), TextAnchor.MiddleCenter, true);
            Click(b, 'R');
        }
        else if (phase == Phase.Water)
        {
            Vector3 at = Where(now);
            bool dry = people.DepthAt(at + Vector3.down * 3f) < 0.15f;       // the water has gone down meanwhile
            if (type == EventType.Repaint) Guide(width, at + Vector3.up * 0.5f, dry ? "person on the bank" : "person in the water", HudStyle.Danger);
            bool near = InReach(now);
            Rect a = Panel(width, bottom, 560, 62, HudStyle.Danger);
            HudStyle.Label(new Rect(a.x + 22, a.y + 8, 300, 24), dry ? "Person washed ashore!" : "Person in the water!", 18, HudStyle.Text, TextAnchor.MiddleLeft, true);
            HudStyle.Label(new Rect(a.x + 22, a.y + 33, 330, 20), Metres(at) + " m away" + (near && !OnSafeGround ? ". Stand on dry ground to throw the rope." : ""), 14, HudStyle.Soft);
            if (near && OnSafeGround)
            {
                Rect b = new Rect(a.xMax - 246, a.y + 11, 230, 40);
                HudStyle.Box(b, HudStyle.Safe, 6);
                HudStyle.Label(b, "Press R to throw rope", 17, new Color(0.04f, 0.07f, 0.05f), TextAnchor.MiddleCenter, true);
                Click(b, 'R');
            }
            else Key(a.xMax - 122, a.y + 17, 'I', "Ignore");
        }
        else if (phase == Phase.Rope)
        {
            Rect a = Panel(width, bottom, 400, 48, HudStyle.Safe);
            HudStyle.Label(new Rect(a.x + 22, a.y, a.width - 40, 48), ropeTime < Throw ? "Throwing the rope..." : "Hold on! Pulling them out...", 16, HudStyle.Text, TextAnchor.MiddleLeft, true);
        }
        else if (phase == Phase.Rescuing)
        {
            if (!moved)
            {
                Rect a = Panel(width, bottom, 460, 48, HudStyle.Safe);
                HudStyle.Label(new Rect(a.x + 22, a.y, a.width - 40, 48), "You got them out. They are hurt and need to rest.", 15, HudStyle.Text, TextAnchor.MiddleLeft, true);
            }
            if (Darkness > 0) HudStyle.Box(new Rect(0, 0, width, HudStyle.Height), new Color(0, 0, 0, Darkness));
        }
        else if (phase == Phase.Asking)
        {
            Question q = questions[question];
            float extra = talk ? 34 : 0;
            Rect a = Panel(640 + 2 * 24, bottom, 640, 168 + extra, HudStyle.Accent);      // on the left: the villager stays in sight
            string who = now.kind == Kind.Injured ? "THE INJURED VILLAGER ASKS" : now.kind == Kind.Homeless ? "SOMEBODY WHO LOST THEIR HOUSE ASKS" : "A VILLAGER ASKS";
            HudStyle.Label(new Rect(a.x + 22, a.y + 8, 400, 20), who, 13, HudStyle.Accent, TextAnchor.MiddleLeft, true);
            HudStyle.Label(new Rect(a.x + 22, a.y + 28, a.width - 40, 30), q.ask, 18, HudStyle.Text, TextAnchor.MiddleLeft, true);
            for (int i = 0; i < 3; i++)
                Key(a.x + 22, a.y + 64 + i * 32, (char)('1' + i), order[i] == 0 ? q.helpful : q.poor[order[i] - 1], tried[i], a.width - 70);
            if (talk) HudStyle.Label(new Rect(a.x + 22, a.y + 162, a.width - 40, 32), message, 14, HudStyle.Warning, TextAnchor.MiddleLeft, true);
        }
        else if (talk)
        {
            Rect a = Panel(width, bottom, 560, 66, messageColour);
            HudStyle.Label(new Rect(a.x + 22, a.y + 8, 300, 20), messageTitle, 13, messageColour, TextAnchor.MiddleLeft, true);
            HudStyle.Label(new Rect(a.x + 22, a.y + 29, a.width - 40, 28), message, 16, HudStyle.Text, TextAnchor.MiddleLeft, true);
        }
    }

    static Rect Panel(float width, float bottom, float w, float h, Color edge)
    {
        Rect a = new Rect((width - w) / 2, bottom - h, w, h);
        HudStyle.Box(a, HudStyle.Panel, 8);
        HudStyle.Box(new Rect(a.x, a.y + 10, 4, h - 20), edge, 2);
        return a;
    }

    // A key with its text. Both can be clicked while the mouse is free (hold Alt).
    void Key(float x, float y, char key, string text, bool off = false, float w = 60)
    {
        Rect k = new Rect(x, y, 28, 28);
        HudStyle.Box(k, off ? new Color(1, 1, 1, 0.10f) : HudStyle.Accent, 5);
        HudStyle.Label(k, key.ToString(), 15, off ? HudStyle.Soft : new Color(0.08f, 0.09f, 0.11f), TextAnchor.MiddleCenter, true);
        HudStyle.Label(new Rect(x + 38, y, w, 28), text, 15, off ? new Color(0.6f, 0.64f, 0.68f) : HudStyle.Text);
        if (!off) Click(new Rect(x, y, 38 + w, 28), key);
    }

    void Click(Rect area, char key)
    {
        Event e = Event.current;
        if (e.type != EventType.MouseDown || e.button != 0 || Cursor.lockState == CursorLockMode.Locked || !area.Contains(e.mousePosition)) return;
        clicked = key;
        e.Use();
    }

    int Metres(Vector3 to) { return Mathf.RoundToInt(Far(to)); }

    // An arrow under the inventory box that points the way, and a pin over the place itself
    void Guide(float width, Vector3 to, string name, Color colour)
    {
        if (!view) view = Camera.main;
        if (!view) return;
        string far = Metres(to) + " m";
        Vector3 way = to - player.position, front = view.transform.forward;
        way.y = front.y = 0;

        Rect a = new Rect(width / 2 - 145, DamageReport.Bottom + 8, 290, 48);
        HudStyle.Box(a, HudStyle.Panel, 8);
        HudIcons.Draw(new Rect(a.x + 12, a.y + 7, 34, 34), HudIcons.Arrow, colour, Vector3.SignedAngle(front, way, Vector3.up));
        HudStyle.Label(new Rect(a.x + 58, a.y + 5, 226, 20), char.ToUpper(name[0]) + name.Substring(1), 13, HudStyle.Soft);
        HudStyle.Label(new Rect(a.x + 58, a.y + 23, 120, 22), far, 16, HudStyle.Text, TextAnchor.MiddleLeft, true);

        Vector3 p = view.WorldToScreenPoint(to);
        float units = width / Screen.width, x = p.x * units, y = (Screen.height - p.y) * units;
        if (p.z <= 0 || x < 20 || x > width - 20 || y < a.yMax + 50 || y > HudStyle.Height - 20) return;
        HudIcons.Draw(new Rect(x - 17, y - 40, 34, 40), HudIcons.Pin, colour);
        Rect tag = new Rect(x - 30, y - 62, 60, 20);
        HudStyle.Box(tag, HudStyle.Panel, 5);
        HudStyle.Label(tag, far, 13, HudStyle.Text, TextAnchor.MiddleCenter, true);
    }
}

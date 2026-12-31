using UnityEngine;

// What the flood has done so far. Shown only in the Flood mode, below the water level panel.
// The numbers belong to BreakableHouse and FloodPeople, which count everything once
// and go back to zero with the Back button.
public class DamageReport : MonoBehaviour
{
    void OnGUI()
    {
        // time stands still in the menu
        if (SafeZone.Current != Disaster.Flood || Time.timeScale == 0 || SceneLoader.Busy || Event.current.type != EventType.Repaint) return;
        HudStyle.BeginPanel();

        const float X = 16, Y = 152, W = 292, H = 112;
        HudStyle.Box(new Rect(X, Y, W, H), HudStyle.Panel, 8);
        HudStyle.Label(new Rect(X + 18, Y + 8, W - 36, 20), "DAMAGE REPORT", 13, HudStyle.Soft, TextAnchor.MiddleLeft, true);
        Line(X, Y + 32, W, "Houses Destroyed", BreakableHouse.HousesDestroyed, HudStyle.Danger);
        Line(X, Y + 57, W, "Houses Damaged", BreakableHouse.HousesDamaged, HudStyle.Warning);
        Line(X, Y + 82, W, "Villagers Swept Away", FloodPeople.PeopleSweptAway, HudStyle.Danger);
    }

    static void Line(float x, float y, float width, string name, int number, Color colour)
    {
        HudStyle.Label(new Rect(x + 18, y, width - 80, 25), name, 14, HudStyle.Text);
        HudStyle.Label(new Rect(x + width - 62, y, 44, 25), number.ToString(), 17, number > 0 ? colour : HudStyle.Soft, TextAnchor.MiddleRight, true);
    }
}
